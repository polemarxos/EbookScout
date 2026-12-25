Imports System.IO
Imports System.IO.Compression
Imports System.Linq
Imports System.Net.Http
Imports System.Security.Cryptography
Imports System.Text.Json.Nodes
Imports System.Threading
Imports System.Threading.Tasks

''' <summary>
''' Brings Prowlarr and its new versions. Prowlarr's own updater must stay off: on Windows it ends every Prowlarr of the
''' computer by its name, also those of other programs.
''' </summary>
Partial Public Class PortableServer
    Private Shared ReadOnly Property Feed As String
        Get
            Return $"https://prowlarr.servarr.com/v1/update/master/changes?os={If(OperatingSystem.IsWindows(), "windows", "linux")}&arch=x64&runtime=netcore"
        End Get
    End Property

    Friend ReadOnly Property OldDir As String
        Get
            Return ProgramDir & ".old"
        End Get
    End Property

    Friend ReadOnly Property NewDir As String
        Get
            Return ProgramDir & ".new"
        End Get
    End Property

    ''' <summary>Downloads the newest stable Prowlarr, checks its SHA-256 and unpacks it. Data is never touched.</summary>
    Public Async Function InstallAsync(progress As IProgress(Of Double), ct As CancellationToken) As Task
        Using http As New HttpClient(NetEngine.Handler()) With {.Timeout = TimeSpan.FromMinutes(30)}
            Await FetchAsync(http, Await LatestAsync(http, ct).ConfigureAwait(False), progress, ct).ConfigureAwait(False)
        End Using
        If Directory.Exists(ProgramDir) Then Directory.Delete(ProgramDir, True)
        Await MoveDirAsync(NewDir, ProgramDir).ConfigureAwait(False)
        If Not File.Exists(ConfigPath) Then WriteFirstConfig(FreePort(FirstPort))
        WriteStarter()
    End Function

    Private Shared Async Function LatestAsync(http As HttpClient, ct As CancellationToken) As Task(Of (Url As String, Hash As String, Version As Version))
        Dim n = JsonNode.Parse(Await http.GetStringAsync(Feed, ct).ConfigureAwait(False)).AsArray().First()
        Dim url = n("url").ToString()
        If Not url.StartsWith("https://github.com/Prowlarr/Prowlarr/releases/", StringComparison.Ordinal) Then Throw New InvalidDataException("Unexpected download address")
        Return (url, n("hash").ToString(), Version.Parse(n("version").ToString()))
    End Function

    ' Into NewDir, next to the program that may still run.
    Private Async Function FetchAsync(http As HttpClient, latest As (Url As String, Hash As String, Version As Version), progress As IProgress(Of Double), ct As CancellationToken) As Task
        Directory.CreateDirectory(_tools)
        Dim part = Path.Combine(_tools, "prowlarr-download.part"), box = Path.Combine(_tools, "Prowlarr.unpack")
        Try
            Using resp = Await http.GetAsync(latest.Url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(False)
                resp.EnsureSuccessStatusCode()
                Dim total = If(resp.Content.Headers.ContentLength, 0L)
                Using src = Await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(False), dst = File.Create(part)
                    Dim buf(131071) As Byte, done = 0L
                    Do
                        Dim n = Await src.ReadAsync(buf.AsMemory(), ct).ConfigureAwait(False)
                        If n = 0 Then Exit Do
                        Await dst.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(False)
                        done += n
                        If total > 0 Then progress?.Report(done / total)
                    Loop
                End Using
            End Using
            Using f = File.OpenRead(part)
                Dim got = Convert.ToHexString(Await SHA256.HashDataAsync(f, ct).ConfigureAwait(False))
                If Not got.Equals(latest.Hash, StringComparison.OrdinalIgnoreCase) Then Throw New InvalidDataException("SHA-256 mismatch")
            End Using
            For Each d In {box, NewDir}
                If Directory.Exists(d) Then Directory.Delete(d, True)
            Next
            Directory.CreateDirectory(box)
            If OperatingSystem.IsWindows() Then
                Await Task.Run(Sub() ZipFile.ExtractToDirectory(part, box), ct).ConfigureAwait(False)
            Else
                Using f = File.OpenRead(part), gz As New GZipStream(f, CompressionMode.Decompress)
                    System.Formats.Tar.TarFile.ExtractToDirectory(gz, box, True)
                End Using
            End If
            Dim inner = Directory.GetFiles(box, ExeName, SearchOption.AllDirectories).FirstOrDefault()
            If inner Is Nothing Then Throw New InvalidDataException(ExeName & " is missing from the download")
            Await MoveDirAsync(Path.GetDirectoryName(inner), NewDir).ConfigureAwait(False)
        Finally
            If File.Exists(part) Then File.Delete(part)
            If Directory.Exists(box) Then Directory.Delete(box, True)
        End Try
    End Function

    ''' <summary>
    ''' A newer Prowlarr takes the place of this one. Only this one is stopped, through its own address and key.
    ''' If the new one does not start, the old one comes back. Returns the new version, or Nothing when there is none.
    ''' </summary>
    Public Async Function UpdateAsync(ct As CancellationToken) As Task(Of Version)
        If Not IsInstalled OrElse Not Await IsRunningAsync().ConfigureAwait(False) Then Return Nothing
        Dim now As Version = Nothing, latest As (Url As String, Hash As String, Version As Version)
        Using c As New ProwlarrClient(LocalUrl, ApiKey)
            If Not Version.TryParse(Await c.VersionAsync(ct).ConfigureAwait(False), now) Then Return Nothing
        End Using
        Using http As New HttpClient(NetEngine.Handler()) With {.Timeout = TimeSpan.FromMinutes(30)}
            latest = Await LatestAsync(http, ct).ConfigureAwait(False)
            If latest.Version <= now Then Return Nothing
            Await FetchAsync(http, latest, Nothing, ct).ConfigureAwait(False)
        End Using
        DebugLog.Write("prowlarr", $"update from {now} to {latest.Version}")
        Await SwapProgramAsync(ct).ConfigureAwait(False)
        Return latest.Version
    End Function

    ''' <summary>NewDir becomes the program. Used by UpdateAsync, and by the tests with a broken program.</summary>
    Friend Async Function SwapProgramAsync(ct As CancellationToken) As Task
        Await StopAsync().ConfigureAwait(False)
        If Directory.Exists(OldDir) Then Directory.Delete(OldDir, True)
        Await MoveDirAsync(ProgramDir, OldDir).ConfigureAwait(False)
        Dim problem As Exception = Nothing
        Try
            Await MoveDirAsync(NewDir, ProgramDir).ConfigureAwait(False)
            Await StartAsync(ct).ConfigureAwait(False)
        Catch ex As Exception
            problem = ex
        End Try
        If problem IsNot Nothing Then
            DebugLog.Write("prowlarr", "the new version did not start, the old one comes back: " & problem.Message)
            If Directory.Exists(ProgramDir) Then Await MoveDirAsync(ProgramDir, NewDir).ConfigureAwait(False)
            Await MoveDirAsync(OldDir, ProgramDir).ConfigureAwait(False)
            Await StartAsync(CancellationToken.None).ConfigureAwait(False)
            Directory.Delete(NewDir, True)
            Throw New InvalidOperationException(problem.Message, problem)
        End If
        Try
            Directory.Delete(OldDir, True)
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
        End Try
    End Function

    ' Windows can hold files for a moment after the program has ended.
    Private Shared Async Function MoveDirAsync(source As String, target As String) As Task
        For i = 1 To 40
            Try
                Directory.Move(source, target)
                Return
            Catch ex As Exception When i < 40 AndAlso (TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException) AndAlso Directory.Exists(source)
            End Try
            Await Task.Delay(250).ConfigureAwait(False)
        Next
    End Function
End Class
