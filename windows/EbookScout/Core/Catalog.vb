Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports System.Net.Http
Imports System.Text.Json
Imports System.Text.Json.Nodes
Imports System.Text.RegularExpressions
Imports System.Threading
Imports System.Threading.Tasks

''' <summary>Titles, covers and texts from Open Library. No key and no account are needed.</summary>
Public Module Catalog
    Public Const PageSize As Integer = 40
    Private Const Site As String = "https://openlibrary.org"
    Private Const Fields As String = "key,title,author_name,first_publish_year,cover_i,ratings_average,editions,editions.title,editions.language,editions.cover_i"
    Private ReadOnly Gate As New SemaphoreSlim(1, 1)
    Private _last As Date

    ''' <summary>The shelves of the first page: a name for the program and what Open Library is asked.</summary>
    Public ReadOnly Shelves As (Name As String, Query As String)() = {
        ("trending", ""), ("greek", "language:gre"), ("classics", "subject:""classic literature"""), ("crime", "subject:""detective and mystery stories"""), ("thriller", "subject:thriller"),
        ("fantasy", "subject:fantasy"), ("scifi", "subject:""science fiction"""), ("romance", "subject:romance"), ("historical", "subject:""historical fiction"""),
        ("horror", "subject:horror"), ("biography", "subject:biography"), ("history", "subject:history"), ("science", "subject:science"), ("children", "subject:""children's fiction""")}

    ' One connection pool for everything. A new connection for every picture was most of the waiting.
    Private ReadOnly Web As HttpClient = Client()

    ' Open Library asks programs to say who they are, and to ask no more than once a second. Pictures by their number have no such limit.
    Private Async Function GetAsync(url As String, ct As CancellationToken) As Task(Of String)
        Await Gate.WaitAsync(ct).ConfigureAwait(False)
        Try
            Dim wait = _last.AddSeconds(1) - Date.UtcNow
            If wait > TimeSpan.Zero Then Await Task.Delay(wait, ct).ConfigureAwait(False)
            ' It is overloaded now and then for a moment, and answers the next time.
            For i = 1 To 3
                Using r = Await Web.GetAsync(url, ct).ConfigureAwait(False)
                    If i = 3 OrElse (CInt(r.StatusCode) < 500 AndAlso r.StatusCode <> Net.HttpStatusCode.TooManyRequests) Then
                        r.EnsureSuccessStatusCode()
                        Return Await r.Content.ReadAsStringAsync(ct).ConfigureAwait(False)
                    End If
                End Using
                Await Task.Delay(i * 2000, ct).ConfigureAwait(False)
            Next
            Return ""
        Finally
            _last = Date.UtcNow
            Gate.Release()
        End Try
    End Function

    Private Function Client() As HttpClient
        Dim c As New HttpClient(NetEngine.Handler()) With {.Timeout = TimeSpan.FromSeconds(40), .DefaultRequestVersion = Net.HttpVersion.Version20, .DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower}
        c.DefaultRequestHeaders.UserAgent.ParseAdd("EbookScout/1.0 (+https://github.com/polemarxos/EbookScout)")
        Return c
    End Function

    Public Function Address(query As String, language As String, page As Integer, Optional size As Integer = PageSize) As String
        Dim u = $"{Site}/search.json?q={Uri.EscapeDataString(query)}&fields={Fields}&limit={size}&page={page}"
        ' With a language Open Library shows the edition in it, when there is one. That gives the translated title.
        ' It does not change which books come, or their order. BookWalk does that.
        Return u & If(language = "", "", "&lang=" & language)
    End Function

    Friend Async Function AskAsync(address1 As String, ct As CancellationToken) As Task(Of List(Of Book))
        Return Parse(Await GetAsync(address1, ct).ConfigureAwait(False))
    End Function

    Friend Function TrendingAddress(page As Integer) As String
        Return $"{Site}/trending/weekly.json?limit={PageSize}&page={page}"
    End Function

    ''' <summary>Answers of the search ("docs") and of the trending list ("works").</summary>
    Public Function Parse(json As String) As List(Of Book)
        Dim res As New List(Of Book), seen As New HashSet(Of String)
        Dim n = TryCast(JsonNode.Parse(json), JsonObject)
        Dim all = If(TryCast(n?("docs"), JsonArray), TryCast(n?("works"), JsonArray))
        If all Is Nothing Then Return res
        For Each d In all.OfType(Of JsonObject)()
            Dim b As New Book With {.Id = Text(d, "key").Replace("/works/", ""), .Title = Text(d, "title"), .Year = CInt(Number(d, "first_publish_year")), .Cover = CLng(Number(d, "cover_i")), .Rating = Number(d, "ratings_average")}
            If b.Title = "" OrElse b.Id = "" OrElse Not seen.Add(b.Id) Then Continue For
            b.Authors.AddRange(If(TryCast(d("author_name"), JsonArray), New JsonArray()).Select(Function(a) If(a?.ToString(), "")).Where(Function(a) a <> "").Take(4))
            Dim e = TryCast(TryCast(TryCast(d("editions"), JsonObject)?("docs"), JsonArray)?.FirstOrDefault(), JsonObject)
            If e IsNot Nothing Then
                Dim t = Text(e, "title")
                If t <> "" AndAlso TextTools.Normalize(t) <> TextTools.Normalize(b.Title) Then b.Original = b.Title : b.Title = t
                If Number(e, "cover_i") > 0 Then b.Cover = CLng(Number(e, "cover_i"))
            End If
            res.Add(b)
        Next
        Return res
    End Function

    Private Function Text(o As JsonObject, k As String) As String
        Return If(o(k)?.ToString(), "").Trim()
    End Function

    Private Function Number(o As JsonObject, k As String) As Double
        Dim v = 0.0
        Double.TryParse(Text(o, k), Globalization.NumberStyles.Float, Globalization.CultureInfo.InvariantCulture, v)
        Return Math.Max(0, v)
    End Function

    ''' <summary>What the book is about, or "".</summary>
    Public Async Function AboutAsync(id As String, ct As CancellationToken) As Task(Of String)
        If Not Regex.IsMatch(id, "^OL\d+W$") Then Return ""
        Return ParseAbout(Await GetAsync($"{Site}/works/{id}.json", ct).ConfigureAwait(False))
    End Function

    Public Function ParseAbout(json As String) As String
        Dim d = TryCast(JsonNode.Parse(json), JsonObject)?("description")
        Dim t = If(TypeOf d Is JsonObject, If(d("value")?.ToString(), ""), If(d?.ToString(), ""))
        ' Below a line of dashes come lists of links, and links are written [text](address) or [text][1].
        t = Regex.Split(t, "\r?\n\s*-{5,}")(0)
        t = Regex.Replace(t, "\[([^\]]+)\](\([^)]*\)|\[\d+\])", "$1")
        t = Regex.Replace(t, "\(\[?source\]?[^)]*\)?|\*\*|__", "", RegexOptions.IgnoreCase)
        Return t.Trim()
    End Function

    ''' <summary>Where answers and pictures are kept, "" = nowhere.</summary>
    Public Property Store As String = ""

    ''' <summary>The picture of the cover, or Nothing when there is none. Kept on the disk, so the second time needs no internet.</summary>
    Public Async Function CoverAsync(number As Long, ct As CancellationToken) As Task(Of Byte())
        If number <= 0 Then Return Nothing
        Dim kept = If(Store = "", "", Path.Combine(Store, "covers", number.ToString(Globalization.CultureInfo.InvariantCulture) & ".jpg"))
        If kept <> "" AndAlso File.Exists(kept) Then
            Try
                Return Await File.ReadAllBytesAsync(kept, ct).ConfigureAwait(False)
            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            End Try
        End If
        Using r = Await Web.GetAsync($"https://covers.openlibrary.org/b/id/{number}-M.jpg?default=false", ct).ConfigureAwait(False)
            If r.StatusCode = Net.HttpStatusCode.NotFound Then Return Nothing
            r.EnsureSuccessStatusCode()
            Dim data = Await r.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(False)
            If data.Length < 300 Then Return Nothing
            If kept <> "" Then Keep(kept, data)
            Return data
        End Using
    End Function

    Private Sub Keep(name As String, data As Byte())
        Try
            Directory.CreateDirectory(Path.GetDirectoryName(name))
            Dim half = name & "." & Guid.NewGuid().ToString("N") & ".part"
            File.WriteAllBytes(half, data)
            File.Move(half, name, True)
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
        End Try
    End Sub

    ''' <summary>A shelf as it was last time, shown at once while the new one is on its way.</summary>
    Public Function OldShelf(key As String) As List(Of Book)
        Try
            Dim f = Path.Combine(Store, "shelves", key & ".json")
            If Store <> "" AndAlso File.Exists(f) Then Return If(JsonSerializer.Deserialize(Of List(Of Book))(File.ReadAllText(f)), New List(Of Book))
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is JsonException OrElse TypeOf ex Is UnauthorizedAccessException
        End Try
        Return New List(Of Book)
    End Function

    Public Sub KeepShelf(key As String, l As List(Of Book))
        If Store <> "" AndAlso l.Count > 0 Then Keep(Path.Combine(Store, "shelves", key & ".json"), JsonSerializer.SerializeToUtf8Bytes(l.Take(PageSize).ToList()))
    End Sub

    ''' <summary>At most 300 MB of pictures: the ones that were not used for the longest time go.</summary>
    Public Sub Tidy()
        Try
            Dim d = Path.Combine(Store, "covers")
            If Store = "" OrElse Not Directory.Exists(d) Then Return
            Dim sum = 0L
            For Each f In New DirectoryInfo(d).GetFiles().OrderByDescending(Function(x) x.LastAccessTimeUtc)
                sum += f.Length
                If sum > 300_000_000 OrElse f.Extension = ".part" Then f.Delete()
            Next
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
        End Try
    End Sub
End Module

''' <summary>
''' One shelf or one search, read part by part. With a wished language the books that exist in it come first,
''' and when there are no more of them all the others follow.
''' </summary>
Public Class BookWalk
    Private Const Big As Integer = 100
    Private ReadOnly _base, _sort, _language As String, _onlyWished, _trending As Boolean
    Private _wished As Boolean, _page As Integer
    Private ReadOnly _seen As New HashSet(Of String)
    Public Property Ended As Boolean

    Public Sub New(text As String, shelf As String, language As String)
        If text <> "" Then
            ' A colon or a bracket would be read as a command.
            _base = Regex.Replace(text, "[^\p{L}\p{N}'\- ]+", " ").Trim() : _sort = ""
            Ended = _base = ""
        Else
            _base = Catalog.Shelves.First(Function(s) s.Name = shelf).Query : _sort = "&sort=readinglog"
            If shelf = "greek" Then _base = "" : language = "el" : _onlyWished = True
            _trending = _base = "" AndAlso Not _onlyWished
        End If
        _language = If(language = "" AndAlso TextTools.HasGreek(text), "el", language)
        _wished = language <> ""
    End Sub

    ''' <summary>The address of the next part.</summary>
    Public Function NextAddress() As String
        If _wished Then Return Catalog.Address((_base & " language:" & If(_language = "el", "gre", "eng")).Trim(), _language, _page + 1, Big) & If(_trending, "&sort=trending", _sort)
        If _trending Then Return Catalog.TrendingAddress(_page + 1)
        Return Catalog.Address(_base, _language, _page + 1) & _sort
    End Function

    ''' <summary>Notes what came and keeps what is new. Of the Greek ones those whose Greek title is known come first.</summary>
    Public Function Take(l As List(Of Book)) As List(Of Book)
        Dim size = If(_wished, Big, Catalog.PageSize), last = l.Count < size \ 2
        ' The same book is often in the catalogue twice, with another number.
        Dim fresh = l.Where(Function(b) _seen.Add(b.Id) AndAlso (b.Author = "" OrElse _seen.Add(TextTools.Normalize(b.Title & "|" & b.Author)))).ToList()
        If _wished AndAlso _language = "el" Then
            For Each b In fresh
                b.InGreek = True
            Next
        End If
        If _wished AndAlso _language = "el" Then fresh = fresh.OrderBy(Function(b) If(TextTools.HasGreek(b.Title), 0, 1)).ToList()
        _page += 1
        If last AndAlso _wished AndAlso Not _onlyWished Then
            _wished = False : _page = 0
        ElseIf last Then
            Ended = True
        End If
        Return fresh
    End Function

    Public Async Function NextAsync(ct As CancellationToken) As Task(Of List(Of Book))
        Dim all As New List(Of Book)
        While Not Ended AndAlso all.Count < Catalog.PageSize \ 2
            all.AddRange(Take(Await Catalog.AskAsync(NextAddress(), ct).ConfigureAwait(False)))
        End While
        Return all
    End Function
End Class
