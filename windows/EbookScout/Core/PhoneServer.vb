Imports System.Collections.Generic
Imports System.IO
Imports System.Net
Imports System.Net.Sockets
Imports System.Security.Cryptography
Imports System.Text
Imports System.Text.Json
Imports System.Text.Json.Nodes
Imports System.Threading
Imports System.Threading.Tasks

''' <summary>The text of the QR code: where Prowlarr is, its key, and how the phone finds this computer again.</summary>
Public Module Pairing
    Public Function Create(url As String, key As String, phone As String, phoneKey As String) As String
        Return $"ebookscout://pair?u={Uri.EscapeDataString(url)}&k={Uri.EscapeDataString(key)}&s={Uri.EscapeDataString(phone)}&sk={phoneKey}"
    End Function
End Module

''' <summary>AES-256-GCM: 12 random bytes, the text, 16 bytes of proof. The key is made fresh with every four digits.</summary>
Public Module PhoneCrypt
    Public Function NewKey() As String
        Return Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant()
    End Function

    Public Function Seal(key As String, text As String, purpose As String) As Byte()
        Dim plain = Encoding.UTF8.GetBytes(text), r(12 + plain.Length + 15) As Byte
        RandomNumberGenerator.Fill(r.AsSpan(0, 12))
        Using a As New AesGcm(Convert.FromHexString(key), 16)
            a.Encrypt(r.AsSpan(0, 12), plain, r.AsSpan(12, plain.Length), r.AsSpan(12 + plain.Length, 16), Encoding.ASCII.GetBytes(purpose))
        End Using
        Return r
    End Function

    ''' <summary>Throws CryptographicException when the key is another one or a byte was changed.</summary>
    Public Function Open(key As String, data As Byte(), purpose As String) As String
        If data.Length < 28 Then Throw New CryptographicException()
        Dim plain(data.Length - 29) As Byte
        Using a As New AesGcm(Convert.FromHexString(key), 16)
            a.Decrypt(data.AsSpan(0, 12), data.AsSpan(12, plain.Length), data.AsSpan(data.Length - 16), plain, Encoding.ASCII.GetBytes(purpose))
        End Using
        Return Encoding.UTF8.GetString(plain)
    End Function
End Module

''' <summary>
''' Answers phones in the home network. POST /find says who is here. /code1 and /code2 connect a phone
''' that knows the four digits which this computer shows. /pair1 and /pair2 connect a phone that found this
''' computer by itself, but only after the person here has said yes.
''' </summary>
Public Class PhoneServer
    Implements IDisposable
    Private ReadOnly _cts As New CancellationTokenSource()
    Private ReadOnly _gate As New SemaphoreSlim(4, 4)
    Private _listener As TcpListener
    Public ReadOnly Property Port As Integer
    ''' <summary>The answer to a question with this random part.</summary>
    Public Property Find As Func(Of String, String)
    ''' <summary>The four digits on the screen now, or Nothing. CodeText gives the text of the QR code for the address that the device reached.</summary>
    Public Property Code As TempCode
    Public Property CodeText As Func(Of String, String)
    ''' <summary>A device connected with the digits; its name.</summary>
    Public Event Joined(name As String)
    ''' <summary>Asks the person: name of the phone, six digits, address of this computer that the phone reached. Gives back the text of the QR code, "" for no.</summary>
    Public Property Pair As Func(Of String, String, String, Task(Of String))
    Private ReadOnly _one As New Object()
    Private _pairing As PhonePairing
    Private _notBefore As Date

    Public Sub New(wanted As Integer)
        For p = wanted To wanted + 20
            Try
                Dim l As New TcpListener(IPAddress.Any, p)
                l.Start()
                _listener = l : Port = p
                Exit For
            Catch ex As SocketException
            End Try
        Next
        If _listener Is Nothing Then Throw New IOException("no free port")
        Dim t = RunAsync()
    End Sub

    Private Async Function RunAsync() As Task
        While Not _cts.IsCancellationRequested
            Try
                Dim c = Await _listener.AcceptTcpClientAsync(_cts.Token).ConfigureAwait(False)
                Dim t = ServeAsync(c)
            Catch ex As OperationCanceledException
                Return
            Catch ex As ObjectDisposedException
                Return
            Catch ex As SocketException
            End Try
        End While
    End Function

    Private Async Function ServeAsync(c As TcpClient) As Task
        Dim entered = False
        Try
            Using client = c, stop1 = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token)
                stop1.CancelAfter(20000) ' /pair2 gets more, because a person has to answer
                If Not Await _gate.WaitAsync(2000, stop1.Token).ConfigureAwait(False) Then Return
                entered = True
                Dim s = client.GetStream(), head As New List(Of Byte), one(0) As Byte
                Do
                    If Await s.ReadAsync(one.AsMemory(), stop1.Token).ConfigureAwait(False) = 0 OrElse head.Count > 8192 Then Return
                    head.Add(one(0))
                    If head(0) = 22 Then Return ' a browser that tries https first; without an answer it goes on with http at once
                Loop Until head.Count >= 4 AndAlso head(head.Count - 1) = 10 AndAlso head(head.Count - 2) = 13 AndAlso head(head.Count - 3) = 10
                Dim lines = Encoding.ASCII.GetString(head.ToArray()).Split(vbCrLf), size = 0
                For Each row In lines
                    If row.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase) Then Integer.TryParse(row.Substring(15).Trim(), size)
                Next
                Dim answer = 404, body = Array.Empty(Of Byte)(), extra = ""
                ' The short link for a phone: the address of this computer leads to the APK on GitHub.
                If lines(0).StartsWith("GET / ", StringComparison.Ordinal) OrElse lines(0).StartsWith("HEAD / ", StringComparison.Ordinal) Then answer = 302 : extra = "Location: " & Updater.Apk & vbCrLf
                If lines(0).StartsWith("POST /find ", StringComparison.Ordinal) AndAlso size > 0 AndAlso size <= 500 AndAlso Find IsNot Nothing Then
                    Dim b(size - 1) As Byte
                    Await s.ReadExactlyAsync(b.AsMemory(), stop1.Token).ConfigureAwait(False)
                    Dim x = Home.Nonce(Encoding.UTF8.GetString(b))
                    If x <> "" Then DebugLog.Write("home", "a phone asks who is here, from " & CType(client.Client.RemoteEndPoint, IPEndPoint).Address.ToString())
                    If x <> "" Then body = Encoding.UTF8.GetBytes(Find(x)) : answer = 200
                ElseIf lines(0).StartsWith("POST /pair", StringComparison.Ordinal) AndAlso size > 0 AndAlso size <= 4000 AndAlso Pair IsNot Nothing Then
                    Dim b(size - 1) As Byte
                    Await s.ReadExactlyAsync(b.AsMemory(), stop1.Token).ConfigureAwait(False)
                    stop1.CancelAfter(130000)
                    Dim a = Await PairAsync(lines(0).StartsWith("POST /pair2 ", StringComparison.Ordinal), Encoding.UTF8.GetString(b), CType(client.Client.LocalEndPoint, IPEndPoint).Address.ToString()).ConfigureAwait(False)
                    answer = a.Code : body = a.Body
                ElseIf lines(0).StartsWith("POST /code", StringComparison.Ordinal) AndAlso size > 0 AndAlso size <= 4000 Then
                    Dim b(size - 1) As Byte
                    Await s.ReadExactlyAsync(b.AsMemory(), stop1.Token).ConfigureAwait(False)
                    Dim a = ByCode(lines(0).StartsWith("POST /code2 ", StringComparison.Ordinal), Encoding.UTF8.GetString(b), CType(client.Client.LocalEndPoint, IPEndPoint).Address.ToString())
                    answer = a.Code : body = a.Body
                End If
                Await s.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {answer} {If(answer = 200, "OK", If(answer = 302, "Found", "No"))}{vbCrLf}{extra}Content-Type: application/octet-stream{vbCrLf}Content-Length: {body.Length}{vbCrLf}Connection: close{vbCrLf}{vbCrLf}"), stop1.Token).ConfigureAwait(False)
                Await s.WriteAsync(body, stop1.Token).ConfigureAwait(False)
            End Using
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is SocketException OrElse TypeOf ex Is OperationCanceledException OrElse TypeOf ex Is ObjectDisposedException
        Finally
            If entered Then _gate.Release()
        End Try
    End Function

    ''' <summary>410 = no digits are shown or they ended, 403 = wrong digits.</summary>
    Private Function ByCode(second As Boolean, json As String, address As String) As (Code As Integer, Body As Byte())
        Dim none = Array.Empty(Of Byte)(), t = Code
        If t Is Nothing OrElse CodeText Is Nothing OrElse Not t.Alive Then Return (410, none)
        Try
            Dim n = JsonNode.Parse(json)
            If Not second Then
                Dim m = t.Meet(If(n("n")?.ToString(), "?"), Convert.FromBase64String(n("p").ToString()))
                Return (200, Encoding.UTF8.GetBytes(New JsonObject From {{"id", m.Id}, {"p", Convert.ToBase64String(m.PublicKey)}}.ToJsonString()))
            End If
            Dim ok = t.Check(If(n("id")?.ToString(), ""), If(n("m")?.ToString(), ""))
            If Not ok.HasValue Then Return (If(t.Alive, 403, 410), none)
            Dim sealed = PhoneCrypt.Seal(ok.Value.Key, CodeText(address), TempCode.Purpose)
            RaiseEvent Joined(ok.Value.Name)
            Return (200, sealed)
        Catch ex As Exception When TypeOf ex Is JsonException OrElse TypeOf ex Is InvalidOperationException OrElse TypeOf ex Is FormatException OrElse TypeOf ex Is CryptographicException OrElse TypeOf ex Is NullReferenceException OrElse TypeOf ex Is ArgumentException
            Return (400, none)
        End Try
    End Function

    ''' <summary>403 = the person said no, 429 = another phone is being asked about.</summary>
    Private Async Function PairAsync(second As Boolean, json As String, address As String) As Task(Of (Code As Integer, Body As Byte()))
        Dim none = Array.Empty(Of Byte)()
        Try
            Dim n = JsonNode.Parse(json)
            If Not second Then
                Dim promise = If(n("c")?.ToString(), "")
                If promise.Length <> 64 Then Return (400, none)
                SyncLock _one
                    ' One phone at a time, and a pause after a "no", so that nobody can flood the screen with questions.
                    If Date.UtcNow < _notBefore OrElse (_pairing IsNot Nothing AndAlso Date.UtcNow - _pairing.Born < TimeSpan.FromSeconds(130)) Then Return (429, none)
                    _pairing?.Dispose()
                    _pairing = New PhonePairing(If(n("n")?.ToString(), "?"), promise)
                    Return (200, Encoding.UTF8.GetBytes(New JsonObject From {{"id", _pairing.Id}, {"p", Convert.ToBase64String(_pairing.PublicKey)}}.ToJsonString()))
                End SyncLock
            End If
            Dim mine As PhonePairing
            SyncLock _one
                mine = _pairing
                If mine Is Nothing OrElse mine.Used OrElse mine.Id <> If(n("id")?.ToString(), "") Then Return (404, none)
                mine.Used = True
            End SyncLock
            Dim done As (Code As String, Key As String)? = Nothing, text = ""
            Try
                done = mine.Finish(Convert.FromBase64String(n("p").ToString()), Convert.FromHexString(n("r").ToString()))
                If done.HasValue Then text = Await Pair(mine.PhoneName, done.Value.Code, address).ConfigureAwait(False)
            Finally
                SyncLock _one
                    If _pairing Is mine Then _pairing = Nothing
                    If text = "" Then _notBefore = Date.UtcNow.AddSeconds(20)
                End SyncLock
                mine.Dispose()
            End Try
            Return If(text = "", (403, none), (200, PhoneCrypt.Seal(done.Value.Key, text, PhonePairing.Purpose)))
        Catch ex As Exception When TypeOf ex Is JsonException OrElse TypeOf ex Is InvalidOperationException OrElse TypeOf ex Is FormatException OrElse TypeOf ex Is CryptographicException OrElse TypeOf ex Is NullReferenceException OrElse TypeOf ex Is ArgumentException
            Return (400, none)
        End Try
    End Function

    Public Sub Dispose() Implements IDisposable.Dispose
        _cts.Cancel() : _listener.Stop()
    End Sub
End Class
