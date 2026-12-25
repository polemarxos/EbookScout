Imports System.Collections.Generic
Imports System.IO
Imports System.IO.Compression
Imports System.Linq
Imports System.Net.Http
Imports System.Text.Json.Serialization
Imports System.Threading.Tasks

Public Enum DownloadState
    Waiting
    Finding
    Choosing
    Loading
    Paused
    Done
    Failed
End Enum

''' <summary>One book that comes down, or that is already in the folder.</summary>
Public Class DownloadItem
    Public Property Id As String = ""
    Public Property Book As New Book
    ''' <summary>To listen to. Many parts lie in a folder of their own, and File is then its playlist.</summary>
    Public Property Audio As Boolean
    Public Property Release As String = ""
    Public Property Magnet As String = ""
    Public Property Folder As String = ""
    ''' <summary>File name without its ending.</summary>
    Public Property Name As String = ""
    ''' <summary>The chosen file of the torrent. It is remembered, so that nobody is asked twice.</summary>
    Public Property Inside As String = ""
    Public Property State As DownloadState = DownloadState.Waiting
    Public Property ErrorCode As String = ""
    Public Property ErrorText As String = ""
    Public Property File As String = ""
    ''' <summary>What is written in the finished book: "el", "en", "other", "?" = can't be told, "" = not looked at yet.</summary>
    Public Property Language As String = ""
    Public Property Size As Long
    Public Property Have As Long
    <JsonIgnore> Public Property Speed As Long
    <JsonIgnore> Public Property Peers As Integer
    ''' <summary>The books of the torrent, when the reader has to say which one it is.</summary>
    <JsonIgnore> Public Property Books As New List(Of BookFile)

    <JsonIgnore> Public ReadOnly Property Active As Boolean
        Get
            Return State <= DownloadState.Loading
        End Get
    End Property

    <JsonIgnore> Public ReadOnly Property Percent As Integer
        Get
            Return If(State = DownloadState.Done, 100, If(Size > 0, CInt(Math.Min(99, Have * 100 \ Size)), 0))
        End Get
    End Property

    <JsonIgnore> Public ReadOnly Property HasList As Boolean
        Get
            Return Audio AndAlso File.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase)
        End Get
    End Property

    <JsonIgnore> Public ReadOnly Property Format As String
        Get
            Return Path.GetExtension(If(File <> "" AndAlso Not HasList, File, Inside)).TrimStart("."c).ToUpperInvariant()
        End Get
    End Property
End Class

''' <summary>
''' Keeps the list of downloads and the engine in step. The engine may end or change network at any time;
''' whatever is not finished is simply given to it again and goes on from the parts on the disk.
''' </summary>
Public Class DownloadManager
    Public Const AtOnce As Integer = 3
    Private ReadOnly _torrents As String
    Private _busy As Boolean
    Public ReadOnly Items As List(Of DownloadItem)
    Public Property Wish As New BookWish
    ''' <summary>Only for the tests: people of a torrent that nobody else knows.</summary>
    Friend Property Peers As String()
    ''' <summary>Something worth saving changed.</summary>
    Public Event Changed()
    Public Event Finished(d As DownloadItem)
    ''' <summary>The torrent has many books and it is not clear which one is meant.</summary>
    Public Event Asks(d As DownloadItem)

    Public Sub New(items As List(Of DownloadItem), torrents As String)
        Me.Items = items : _torrents = torrents
    End Sub

    Public ReadOnly Property ActiveCount As Integer
        Get
            Return Items.Where(Function(d) d.Active).Count()
        End Get
    End Property

    Public Shared Function CleanName(s As String) As String
        Dim bad = Path.GetInvalidFileNameChars().Concat("<>:""/\|?*").ToHashSet()
        Dim n = String.Join(" ", String.Concat(s.Select(Function(c) If(bad.Contains(c) OrElse Char.IsControl(c), " "c, c))).Split(" "c, StringSplitOptions.RemoveEmptyEntries))
        If n.Length > 120 Then n = n.Substring(0, 120)
        n = n.Trim(" "c, "."c)
        If n = "" OrElse Text.RegularExpressions.Regex.IsMatch(n, "^(con|prn|aux|nul|com\d|lpt\d)$", Text.RegularExpressions.RegexOptions.IgnoreCase) Then n = "Book " & n
        Return n.Trim()
    End Function

    Public Function Add(b As Book, release As String, target As DownloadTarget, folder As String, Optional audio As Boolean = False) As DownloadItem
        Dim d As New DownloadItem With {
            .Id = Convert.ToHexString(Security.Cryptography.RandomNumberGenerator.GetBytes(8)).ToLowerInvariant(),
            .Book = b, .Audio = audio, .Release = release, .Magnet = target.Magnet, .Folder = folder, .Name = CleanName(b.Display())}
        If target.Magnet = "" Then
            Directory.CreateDirectory(_torrents)
            File.WriteAllBytes(TorrentFile(d), target.Data)
        End If
        Items.Insert(0, d)
        RaiseEvent Changed()
        Return d
    End Function

    Private Function TorrentFile(d As DownloadItem) As String
        Return Path.Combine(_torrents, d.Id & ".torrent")
    End Function

    ''' <summary>The download of this book that runs, waits or is ready.</summary>
    Public Function Find(b As Book, Optional audio As Boolean = False) As DownloadItem
        Dim k = b.Key()
        Return Items.FirstOrDefault(Function(d) d.Book.Key() = k AndAlso d.Audio = audio AndAlso (d.Active OrElse d.State = DownloadState.Paused OrElse (d.State = DownloadState.Done AndAlso File.Exists(d.File))))
    End Function

    Public Async Function PauseAsync(d As DownloadItem) As Task
        If Not d.Active Then Return
        d.State = DownloadState.Paused : d.Speed = 0 : d.Peers = 0
        RaiseEvent Changed()
        Await NetEngine.DropAsync(d.Id, "").ConfigureAwait(False)
    End Function

    Public Sub [Resume](d As DownloadItem)
        If d.State <> DownloadState.Paused AndAlso d.State <> DownloadState.Failed Then Return
        d.State = DownloadState.Waiting : d.ErrorCode = "" : d.ErrorText = "" : d.Have = 0
        RaiseEvent Changed()
    End Sub

    ''' <summary>The reader said which book of the torrent it is.</summary>
    Public Async Function TakeAsync(d As DownloadItem, f As BookFile) As Task
        If d.State <> DownloadState.Choosing Then Return
        d.Inside = f.Path : d.Books = New List(Of BookFile)
        ' The name on the disk must not promise another book than the one that was picked.
        If BookMatcher.Score(New Book With {.Title = d.Book.Title, .Original = d.Book.Original}, Path.GetFileNameWithoutExtension(f.Name)) < 2 Then d.Name = CleanName(Path.GetFileNameWithoutExtension(f.Name))
        d.State = DownloadState.Finding
        RaiseEvent Changed()
        ' With another name the job starts again, now with its file known.
        Await NetEngine.DropAsync(d.Id, "")
    End Function

    ''' <summary>Parts are deleted. A finished book stays unless asked otherwise.</summary>
    Public Async Function RemoveAsync(d As DownloadItem, files As Boolean) As Task
        Items.Remove(d)
        Await NetEngine.DropAsync(d.Id, If(d.State = DownloadState.Done, "", d.Folder))
        Try
            If d.State <> DownloadState.Done AndAlso Directory.Exists(Parts(d)) Then Directory.Delete(Parts(d), True)
            If files AndAlso d.State = DownloadState.Done Then DeleteBook(d)
            If File.Exists(TorrentFile(d)) Then File.Delete(TorrentFile(d))
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
        End Try
        RaiseEvent Changed()
    End Function

    ''' <summary>Of an audiobook only the parts that its playlist names, and the folder only when nothing else is in it.</summary>
    Private Shared Sub DeleteBook(d As DownloadItem)
        If Not File.Exists(d.File) Then Return
        Dim folder = Path.GetDirectoryName(d.File)
        If d.HasList Then
            For Each n In File.ReadAllLines(d.File).Where(Function(x) x <> "" AndAlso Not x.StartsWith("#"c) AndAlso Path.GetFileName(x) = x)
                File.Delete(Path.Combine(folder, n))
            Next
        End If
        File.Delete(d.File)
        If d.HasList AndAlso Not Directory.EnumerateFileSystemEntries(folder).Any() Then Directory.Delete(folder)
    End Sub

    Public Shared Function Parts(d As DownloadItem) As String
        Return Path.Combine(d.Folder, ".ebookscout-" & d.Id)
    End Function

    ''' <summary>Called once a second.</summary>
    Public Async Function TickAsync() As Task
        If _busy OrElse ActiveCount = 0 Then Return
        _busy = True
        Dim now As DownloadItem = Nothing
        Try
            If Not NetEngine.Running Then
                For Each d In Items
                    d.Speed = 0 : d.Peers = 0
                Next
                Return
            End If
            Dim jobs = Await NetEngine.JobsAsync()
            Dim room = AtOnce
            ' The oldest first; new ones are put on top of the list.
            For Each d In Items.Where(Function(x) x.Active).Reverse().ToArray()
                now = d
                If room = 0 AndAlso d.State <> DownloadState.Choosing Then d.State = DownloadState.Waiting : Continue For
                Dim j As EngineJob = Nothing
                If jobs.TryGetValue(d.Id, j) Then
                    Await FollowAsync(d, j)
                    ' One that waits for an answer of the reader takes nobody's place.
                    If d.Active AndAlso d.State <> DownloadState.Choosing Then room -= 1
                Else
                    Dim t As New DownloadTarget With {.Magnet = d.Magnet}
                    If d.Magnet = "" Then t.Data = Await File.ReadAllBytesAsync(TorrentFile(d))
                    If Not d.Active Then Continue For ' paused or removed meanwhile
                    Directory.CreateDirectory(d.Folder)
                    Await NetEngine.AddAsync(d, t, Free(d), Peers)
                    d.State = DownloadState.Finding
                    HideParts(d)
                    room -= 1
                End If
            Next
        Catch ex As Exception When TypeOf ex Is NetException OrElse TypeOf ex Is HttpRequestException OrElse TypeOf ex Is OperationCanceledException
            ' The engine is starting again; the next tick tries once more.
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            If now IsNot Nothing Then now.State = DownloadState.Failed : now.ErrorCode = "disk" : now.ErrorText = ex.Message : RaiseEvent Changed()
        Finally
            _busy = False
        End Try
    End Function

    Private Async Function FollowAsync(d As DownloadItem, j As EngineJob) As Task
        If j.Size > 0 Then d.Size = j.Size
        d.Have = j.Have : d.Speed = j.Speed : d.Peers = j.Peers
        Select Case j.State
            Case "done"
                d.State = DownloadState.Done : d.File = j.File
                Await LookAsync(d)
                Await NetEngine.DropAsync(d.Id, "")
                If File.Exists(TorrentFile(d)) Then File.Delete(TorrentFile(d))
                RaiseEvent Changed()
                RaiseEvent Finished(d)
            Case "error"
                d.State = DownloadState.Failed : d.ErrorCode = j.ErrorCode : d.ErrorText = j.Detail
                Await NetEngine.DropAsync(d.Id, "")
                RaiseEvent Changed()
            Case "choosing"
                If d.State = DownloadState.Choosing Then Return
                Dim f = BookMatcher.Choose(d.Book, j.Books, Wish)
                If f IsNot Nothing Then
                    d.Inside = f.Path
                    Await NetEngine.ChooseAsync(d.Id, f.Index)
                Else
                    d.Books = j.Books : d.State = DownloadState.Choosing
                    RaiseEvent Asks(d)
                End If
                RaiseEvent Changed()
            Case Else
                Dim s = If(j.State = "loading", DownloadState.Loading, DownloadState.Finding)
                If d.State <> s Then d.State = s : RaiseEvent Changed()
        End Select
    End Function

    Private Shared Async Function LookAsync(d As DownloadItem) As Task
        d.Language = If(d.Audio, "?", Await Task.Run(Function() BookLanguage.OfFile(d.File)))
    End Function

    ''' <summary>Books that came before the app looked at their language.</summary>
    Public Async Function LookAtOldAsync() As Task
        For Each d In Items.Where(Function(x) x.State = DownloadState.Done AndAlso x.Language = "" AndAlso File.Exists(x.File)).ToArray()
            Await LookAsync(d)
        Next
    End Function

    Private Shared Sub HideParts(d As DownloadItem)
        Try
            If OperatingSystem.IsWindows() Then Directory.CreateDirectory(Parts(d)).Attributes = FileAttributes.Directory Or FileAttributes.Hidden
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
        End Try
    End Sub

    Private Shared Function Free(d As DownloadItem) As Long
        Try
            Dim root = Path.GetPathRoot(Path.GetFullPath(d.Folder))
            If Directory.Exists(Parts(d)) OrElse root.StartsWith("\\", StringComparison.Ordinal) Then Return 0
            Return New DriveInfo(root).AvailableFreeSpace
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is ArgumentException OrElse TypeOf ex Is UnauthorizedAccessException
            Return 0
        End Try
    End Function

    ''' <summary>A book with copy protection opens only in the program of the shop that sold it.</summary>
    Public Shared Function IsProtected(name As String) As Boolean
        If Not name.EndsWith(".epub", StringComparison.OrdinalIgnoreCase) Then Return False
        Try
            Using z = ZipFile.OpenRead(name)
                Return z.Entries.Any(Function(e) e.FullName.Equals("META-INF/rights.xml", StringComparison.OrdinalIgnoreCase) OrElse e.FullName.Equals("META-INF/license.lcpl", StringComparison.OrdinalIgnoreCase))
            End Using
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is InvalidDataException OrElse TypeOf ex Is UnauthorizedAccessException
            Return False
        End Try
    End Function
End Class
