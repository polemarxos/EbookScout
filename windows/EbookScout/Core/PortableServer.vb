Imports System.Diagnostics
Imports System.IO
Imports System.IO.Compression
Imports System.Linq
Imports System.Net
Imports System.Net.Http
Imports System.Net.NetworkInformation
Imports System.Net.Sockets
Imports System.Security.Cryptography
Imports System.Text
Imports System.Text.Json.Nodes
Imports System.Threading
Imports System.Threading.Tasks
Imports System.Xml.Linq

''' <summary>
''' A portable Prowlarr: program and data live in the "tools" folder next to the app.
''' No Windows service and no administrator rights; copy the folder and it moves with you.
''' </summary>
Partial Public Class PortableServer
    Public ReadOnly Property ProgramDir As String
    Public ReadOnly Property DataDir As String
    Private ReadOnly _tools As String
    ''' <summary>Never near 9696: another program on this computer, such as CineScout, may have written that port down for its own Prowlarr.</summary>
    Public Const FirstPort As Integer = 9896
    ''' <summary>Prowlarr names its cookie after this, and cookies don't tell ports apart. With another Prowlarr's name, signing in to one would sign out of the other.</summary>
    Public Const Instance As String = "Prowlarr EbookScout"

    Public Sub New(toolsDir As String)
        _tools = toolsDir
        ProgramDir = Path.Combine(toolsDir, "Prowlarr")
        DataDir = Path.Combine(toolsDir, "Prowlarr-data")
    End Sub

    Public Shared ReadOnly Property ExeName As String
        Get
            Return If(OperatingSystem.IsWindows(), "Prowlarr.Console.exe", "Prowlarr")
        End Get
    End Property

    Public ReadOnly Property ExePath As String
        Get
            Return Path.Combine(ProgramDir, ExeName)
        End Get
    End Property

    Public ReadOnly Property IsInstalled As Boolean
        Get
            Return File.Exists(ExePath)
        End Get
    End Property

    Private ReadOnly Property ConfigPath As String
        Get
            Return Path.Combine(DataDir, "config.xml")
        End Get
    End Property

    Private Function ReadConfig(name As String, fallback As String) As String
        For i = 1 To 5
            Try
                If Not File.Exists(ConfigPath) Then Return fallback
                Dim v = XDocument.Load(ConfigPath).Root.Element(name)?.Value
                Return If(String.IsNullOrWhiteSpace(v), fallback, v)
            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is System.Xml.XmlException
                Thread.Sleep(80)
            End Try
        Next
        Return fallback
    End Function

    Public ReadOnly Property ApiKey As String
        Get
            Return ReadConfig("ApiKey", "")
        End Get
    End Property

    Public ReadOnly Property Port As Integer
        Get
            Return Integer.Parse(ReadConfig("Port", FirstPort.ToString()))
        End Get
    End Property

    Public ReadOnly Property LanAllowed As Boolean
        Get
            Return ReadConfig("BindAddress", "*") = "*"
        End Get
    End Property

    Public ReadOnly Property LocalUrl As String
        Get
            Return "http://127.0.0.1:" & Port & BasePath()
        End Get
    End Property

    ''' <summary>The address for a phone in the home network.</summary>
    Public Function LanUrl(ip As String) As String
        Return If(ip = "", "", "http://" & ip & ":" & Port & BasePath())
    End Function

    Private Function BasePath() As String
        Dim b = ReadConfig("UrlBase", "").Trim("/"c)
        Return If(b = "", "", "/" & b)
    End Function

    ''' <summary>The user pressed Stop, so the app does not start it again by itself.</summary>
    Public Property UserStopped As Boolean

    Private Shared Function Taken(port As Integer) As Boolean
        Try
            Dim l As New TcpListener(IPAddress.Any, port) With {.ExclusiveAddressUse = True}
            l.Start() : l.Stop()
            Return False
        Catch ex As SocketException
            Return True
        End Try
    End Function

    Public Shared Function FreePort(first As Integer) As Integer
        For p = first To first + 50
            Try
                Dim l As New TcpListener(IPAddress.Any, p) With {.ExclusiveAddressUse = True}
                l.Start() : l.Stop()
                Return p
            Catch ex As SocketException
            End Try
        Next
        Return first
    End Function

    ''' <summary>Open to the home network when WantLan is on. Signing in is always required, and the API key is random.</summary>
    Public Sub WriteFirstConfig(port As Integer)
        Directory.CreateDirectory(DataDir)
        Dim x As New XDocument(New XElement("Config",
            New XElement("BindAddress", If(WantLan, "*", "127.0.0.1")), New XElement("Port", port), New XElement("EnableSsl", "False"),
            New XElement("LaunchBrowser", "False"), New XElement("ApiKey", Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant()),
            New XElement("AuthenticationMethod", "Forms"), New XElement("AuthenticationRequired", "Enabled"),
            New XElement("Branch", "master"), New XElement("LogLevel", If(WantDebug, "debug", "info")), New XElement("AnalyticsEnabled", "False"),
            New XElement("UrlBase", ""), New XElement("InstanceName", Instance), New XElement("UpdateAutomatically", "False")))
        x.Save(ConfigPath)
    End Sub

    ''' <summary>"*" is every address of this computer. It keeps working when the router gives another one.</summary>
    Public Property WantLan As Boolean = False
    ''' <summary>Prowlarr then writes logs\prowlarr.debug.txt.</summary>
    Public Property WantDebug As Boolean = True

    Public ReadOnly Property Settled As Boolean
        Get
            If _way IsNot Nothing AndAlso _way <> Way() Then Return False
            Return LanAllowed = WantLan AndAlso (ReadConfig("LogLevel", "info") = "debug") = WantDebug
        End Get
    End Property

    ' The proxy that the running Prowlarr was started with, Nothing when it was not started here.
    Private _way As String

    Private Shared Function Way() As String
        Return If(ServerNet.Wanted, $"http://ebookscout:{NetEngine.Token}@127.0.0.1:{ServerNet.Port}", "")
    End Function

    ' Only while Prowlarr is stopped, otherwise it writes its own file over it.
    Private Sub Settle()
        If Not File.Exists(ConfigPath) Then Return
        Dim x = XDocument.Load(ConfigPath)
        x.Root.SetElementValue("BindAddress", If(WantLan, "*", "127.0.0.1"))
        x.Root.SetElementValue("LogLevel", If(WantDebug, "debug", "info"))
        ' Prowlarr's own updater ends every Prowlarr of the computer by name. EbookScout brings new versions itself, see UpdateAsync.
        x.Root.SetElementValue("UpdateAutomatically", "False")
        x.Root.SetElementValue("InstanceName", Instance)
        If Taken(Port) Then
            Dim p = FreePort(FirstPort)
            DebugLog.Write("prowlarr", $"port {Port} belongs to another program now, taking {p}")
            x.Root.SetElementValue("Port", p)
        End If
        x.Save(ConfigPath)
    End Sub

    ''' <summary>Starts it again when it runs with other choices.</summary>
    Public Async Function SettleAsync() As Task
        If Settled OrElse Not Await IsRunningAsync().ConfigureAwait(False) Then Return
        DebugLog.Write("prowlarr", $"starting again: home network {WantLan}, debug {WantDebug}")
        Await StopAsync().ConfigureAwait(False)
        Await StartAsync(CancellationToken.None).ConfigureAwait(False)
    End Function

    ''' <summary>The newest logs of Prowlarr itself.</summary>
    Public Function LogFiles() As IEnumerable(Of String)
        Dim d = Path.Combine(DataDir, "logs")
        If Not Directory.Exists(d) Then Return Array.Empty(Of String)()
        Return Directory.GetFiles(d, "*.txt").OrderByDescending(Function(f) File.GetLastWriteTimeUtc(f)).Take(8)
    End Function

    ''' <summary>A small file to start the server by double click, without the app.</summary>
    Private Sub WriteStarter()
        File.WriteAllText(Path.Combine(_tools, "Start-Prowlarr.cmd"),
            "@echo off" & vbCrLf & "start """" ""%~dp0Prowlarr\Prowlarr.exe"" -nobrowser ""-data=%~dp0Prowlarr-data""" & vbCrLf, New UTF8Encoding(False))
    End Sub

    Public Async Function IsRunningAsync() As Task(Of Boolean)
        If ApiKey = "" Then Return False
        Using c As New ProwlarrClient(LocalUrl, ApiKey), cts As New CancellationTokenSource(2500)
            Try
                Await c.VersionAsync(cts.Token).ConfigureAwait(False)
                Return True
            Catch ex As Exception When TypeOf ex Is HttpRequestException OrElse TypeOf ex Is OperationCanceledException OrElse TypeOf ex Is ProwlarrException
                Return False
            End Try
        End Using
    End Function

    Public Async Function StartAsync(ct As CancellationToken) As Task
        If Await IsRunningAsync().ConfigureAwait(False) Then Return
        Settle()
        DebugLog.Write("prowlarr", "start on port " & Port & ", open to the home network: " & LanAllowed)
        Dim psi As New ProcessStartInfo(ExePath) With {.UseShellExecute = False, .CreateNoWindow = True, .WorkingDirectory = ProgramDir}
        psi.ArgumentList.Add("-nobrowser")
        psi.ArgumentList.Add("-data=" & DataDir)
        ' From its very first request, before its own proxy setting can be written.
        Dim w = Way()
        If w <> "" Then
            For Each v In {"http_proxy", "https_proxy", "all_proxy"}
                psi.Environment.Remove(v.ToUpperInvariant()) : psi.Environment(v) = w
            Next
            psi.Environment.Remove("NO_PROXY") : psi.Environment("no_proxy") = "localhost,127.0.0.1"
        End If
        Dim p = Process.Start(psi)
        _way = w
        _process = p
        Dim clock = Stopwatch.StartNew()
        DebugLog.Hide(ApiKey)
        Do While clock.Elapsed.TotalSeconds < 120
            Await Task.Delay(500, ct).ConfigureAwait(False)
            If Await IsRunningAsync().ConfigureAwait(False) Then DebugLog.Write("prowlarr", $"answers after {clock.ElapsedMilliseconds} ms") : Return
            If p.HasExited Then Throw New InvalidOperationException("Prowlarr stopped (exit code " & p.ExitCode & "). See " & Path.Combine(DataDir, "logs"))
        Loop
        ' On Windows a Prowlarr that failed to start stays open and keeps its files locked. Only the one started here is closed.
        Try
            p.Kill(True) : p.WaitForExit(10000)
        Catch ex As Exception When TypeOf ex Is InvalidOperationException OrElse TypeOf ex Is ComponentModel.Win32Exception OrElse TypeOf ex Is AggregateException
        End Try
        Throw New TimeoutException("Prowlarr did not answer within two minutes")
    End Function

    Private _process As Process

    ''' <summary>Something holds the port, even when it is too busy to answer.</summary>
    Private Async Function ListensAsync() As Task(Of Boolean)
        Using c As New TcpClient(), cts As New CancellationTokenSource(3000)
            Try
                Await c.ConnectAsync(IPAddress.Loopback, Port, cts.Token).ConfigureAwait(False)
                Return True
            Catch ex As SocketException
                Return False
            Catch ex As OperationCanceledException
                Return False
            End Try
        End Using
    End Function

    Public Async Function StopAsync() As Task
        If ApiKey = "" OrElse Not Await ListensAsync().ConfigureAwait(False) Then Return
        For i = 1 To 3
            Try
                Using c As New ProwlarrClient(LocalUrl, ApiKey), cts As New CancellationTokenSource(15000)
                    Await c.ShutdownAsync(cts.Token).ConfigureAwait(False)
                End Using
                Exit For
            Catch ex As ProwlarrException
                Return ' another program, or a Prowlarr that is not this one
            Catch ex As HttpRequestException
                Exit For ' it closed before it answered
            Catch ex As OperationCanceledException
                DebugLog.Write("prowlarr", "too busy to stop, try " & i)
            End Try
        Next
        For i = 1 To 80
            If Not Await ListensAsync().ConfigureAwait(False) Then Exit For
            Await Task.Delay(250).ConfigureAwait(False)
        Next
        ' It answers nobody any more, but its files are free only when the program has ended.
        Dim p = _process
        If p IsNot Nothing Then
            Try
                If Not p.WaitForExit(15000) Then p.Kill(True) : p.WaitForExit(5000)
            Catch ex As Exception When TypeOf ex Is InvalidOperationException OrElse TypeOf ex Is ComponentModel.Win32Exception
            End Try
            _process = Nothing
        Else
            Await Task.Delay(1200).ConfigureAwait(False)
        End If
    End Function

    Public Const User As String = "ebookscout"

    ''' <summary>Start after installing: with the kept backup when there is one, and with a sign-in.</summary>
    Public Async Function FirstStartAsync(password As String, ct As CancellationToken) As Task(Of (Indexers As Integer, Clients As Integer))
        Dim found As (Indexers As Integer, Clients As Integer) = (0, 0)
        If File.Exists(DefaultsPath) Then
            found = Await ImportAsync(DefaultsPath, If(ServerNet.Wanted, ServerNet.Port, 0), NetEngine.Token, ct).ConfigureAwait(False)
        Else
            Await StartAsync(ct).ConfigureAwait(False)
        End If
        Using c As New ProwlarrClient(LocalUrl, ApiKey)
            Await c.SetLoginAsync(User, password, ct).ConfigureAwait(False)
        End Using
        Return found
    End Function

    Public Shared Function NewPassword() As String
        Return RandomNumberGenerator.GetString("abcdefghjkmnpqrstuvwxyz23456789", 12)
    End Function
End Class
