Imports System.Net
Imports System.Net.Http
Imports System.Security.Cryptography
Imports System.Text
Imports System.Text.Json.Nodes
Imports System.Threading
Imports System.Threading.Tasks
Imports Xunit

Public Class PhoneTests
    ''' <summary>The same numbers are in the tests of the Android app.</summary>
    <Fact>
    Public Sub SameTextsAsThePhone()
        Dim key = String.Concat(Enumerable.Repeat("0123456789abcdef", 4))
        Assert.Equal("ebookscout://pair?u=http%3A%2F%2F192.168.1.10%3A9896&k=a%2Bb&s=192.168.1.10%3A9997&sk=" & key, Pairing.Create("http://192.168.1.10:9896", "a+b", "192.168.1.10:9997", key))
        Assert.Equal(Convert.ToHexString(HMACSHA256.HashData(Convert.FromHexString(key), Encoding.UTF8.GetBytes("abcdefgh|9896|9997"))).ToLowerInvariant(), JsonNode.Parse(Home.Answer("abcdefgh", key, "PC", 9896, 9997))("proof").ToString())
        Assert.Equal("abcdefgh", Home.Nonce("{""ebookscout"":""find"",""x"":""abcdefgh""}"))
        Assert.Equal("", Home.Nonce("{""cinescout"":""find"",""x"":""abcdefgh""}"))
    End Sub

    Private Shared Async Function Phone(port As Integer, digits As String) As Task(Of (Code As Integer, Text As String))
        Using c As New HttpClient(), own = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256), p = ECDiffieHellman.Create()
            Dim a = Await c.PostAsync($"http://127.0.0.1:{port}/code1", New StringContent(New JsonObject From {{"n", "Phone"}, {"p", Convert.ToBase64String(own.ExportSubjectPublicKeyInfo())}}.ToJsonString()))
            If Not a.IsSuccessStatusCode Then Return (CInt(a.StatusCode), "")
            Dim o = JsonNode.Parse(Await a.Content.ReadAsStringAsync()), n = 0
            p.ImportSubjectPublicKeyInfo(Convert.FromBase64String(o("p").ToString()), n)
            Dim key = Convert.ToHexString(SHA256.HashData(own.DeriveRawSecretAgreement(p.PublicKey).Concat(Encoding.ASCII.GetBytes("ebookscout-code")).ToArray())).ToLowerInvariant()
            Dim b = Await c.PostAsync($"http://127.0.0.1:{port}/code2", New StringContent(New JsonObject From {{"id", o("id").ToString()}, {"m", TempCode.Proof(key, digits)}}.ToJsonString()))
            Return (CInt(b.StatusCode), If(b.IsSuccessStatusCode, PhoneCrypt.Open(key, Await b.Content.ReadAsByteArrayAsync(), "ebookscout-code"), ""))
        End Using
    End Function

    <Fact>
    Public Async Function FourDigitsConnectOnePhone() As Task
        Using s As New PhoneServer(10400) With {.CodeText = Function(ip) "secret for " & ip}
            Assert.Equal(410, (Await Phone(s.Port, "0000")).Code)
            s.Code = New TempCode()
            Dim wrong = If(s.Code.Digits = "0000", "1111", "0000")
            Assert.Equal(403, (Await Phone(s.Port, wrong)).Code)
            Assert.Equal("secret for 127.0.0.1", (Await Phone(s.Port, s.Code.Digits)).Text)
            Assert.Equal(410, (Await Phone(s.Port, s.Code.Digits)).Code)
            s.Code = New TempCode()
            For i = 1 To TempCode.Most
                Await Phone(s.Port, If(s.Code.Digits = "0000", "1111", "0000"))
            Next
            Assert.Equal(410, (Await Phone(s.Port, s.Code.Digits)).Code)
            Using h As New HttpClientHandler With {.AllowAutoRedirect = False}, c As New HttpClient(h)
                Assert.Equal(Updater.Apk, (Await c.GetAsync($"http://127.0.0.1:{s.Port}/")).Headers.Location.ToString())
            End Using
        End Using
    End Function

    ''' <summary>What the phone does after it found this computer: a promise, both keys, and the answer of the person.</summary>
    Private Shared Async Function Ask(port As Integer, Optional honest As Boolean = True) As Task(Of (Code As Integer, Digits As String, Text As String))
        Using c As New HttpClient(), own = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256), p = ECDiffieHellman.Create()
            Dim my = own.ExportSubjectPublicKeyInfo(), salt = RandomNumberGenerator.GetBytes(16)
            Dim promise = Convert.ToHexString(SHA256.HashData(If(honest, my, New Byte() {1}).Concat(salt).ToArray())).ToLowerInvariant()
            Dim a = Await c.PostAsync($"http://127.0.0.1:{port}/pair1", New StringContent(New JsonObject From {{"n", "Phone"}, {"c", promise}}.ToJsonString()))
            If Not a.IsSuccessStatusCode Then Return (CInt(a.StatusCode), "", "")
            Dim o = JsonNode.Parse(Await a.Content.ReadAsStringAsync()), their = Convert.FromBase64String(o("p").ToString()), n = 0
            p.ImportSubjectPublicKeyInfo(their, n)
            Dim key = Convert.ToHexString(SHA256.HashData(own.DeriveRawSecretAgreement(p.PublicKey).Concat(Encoding.ASCII.GetBytes("ebookscout-pair")).ToArray())).ToLowerInvariant()
            Dim b = Await c.PostAsync($"http://127.0.0.1:{port}/pair2", New StringContent(New JsonObject From {{"id", o("id").ToString()}, {"p", Convert.ToBase64String(my)}, {"r", Convert.ToHexString(salt)}}.ToJsonString()))
            Return (CInt(b.StatusCode), PhonePairing.Digits(my, their), If(b.IsSuccessStatusCode, PhoneCrypt.Open(key, Await b.Content.ReadAsByteArrayAsync(), "ebookscout-pair"), ""))
        End Using
    End Function

    <Fact>
    Public Async Function PhoneConnectsOnlyAfterYes() As Task
        Dim seen = "", asked = 0
        Using s As New PhoneServer(10500)
            Assert.Equal(404, (Await Ask(s.Port)).Code)
            s.Pair = Function(name, digits, ip)
                         asked += 1 : seen = name & digits
                         Return Task.FromResult("secret for " & ip)
                     End Function
            Dim r = Await Ask(s.Port)
            Assert.Equal((200, "secret for 127.0.0.1", "Phone" & r.Digits), (r.Code, r.Text, seen))
            ' A key that is not the promised one is never asked about, and then there is a pause.
            Assert.Equal((403, 1), ((Await Ask(s.Port, False)).Code, asked))
            Assert.Equal((429, 1), ((Await Ask(s.Port)).Code, asked))
        End Using
        Using s As New PhoneServer(10520) With {.Pair = Function(name, digits, ip) Task.FromResult("")}
            Assert.Equal(403, (Await Ask(s.Port)).Code)
        End Using
    End Function

    ''' <summary>In the workflow: the running app is asked, somebody presses Allow there, and its Prowlarr answers with what came.</summary>
    <Fact>
    Public Async Function TheRunningAppAllowsAPhone() As Task
        Dim port = 0
        If Not Integer.TryParse(Environment.GetEnvironmentVariable("EBOOKSCOUT_ASK"), port) Then Return
        Dim r = Await Ask(port)
        Assert.Equal(200, r.Code)
        Dim q = Web.HttpUtility.ParseQueryString(New Uri(r.Text).Query), home1 = Environment.GetEnvironmentVariable("EBOOKSCOUT_HOME")
        Using c As New HttpClient()
            c.DefaultRequestHeaders.Add("X-Api-Key", q("k"))
            Assert.Contains("version", Await c.GetStringAsync($"http://{home1}:{New Uri(q("u")).Port}/api/v1/system/status"))
        End Using
    End Function

    <Fact>
    Public Sub BlockingRuleIsNamed()
        Assert.Equal({"Keeps out"}, FirewallRules.Blocking({"v2.33|Action=Block|Active=TRUE|Dir=In|App=C:\a\EbookScout.exe|Name=Keeps out|", "v2.33|Action=Allow|Active=TRUE|Dir=In|App=C:\a\EbookScout.exe|Name=Fine|"}, {"C:\a\EbookScout.exe"}))
    End Sub

    ''' <summary>By hand: waits for the Android test, see EBOOKSCOUT_PAIR there.</summary>
    <Fact>
    Public Async Function WaitsForTheAndroidTest() As Task
        Dim f = Environment.GetEnvironmentVariable("EBOOKSCOUT_PAIR")
        If f = "" Then Return
        Dim key = String.Concat(Enumerable.Repeat("0123456789abcdef", 4)), done As New TaskCompletionSource(Of String)
        Using s As New PhoneServer(10450) With {.Code = New TempCode()}
            s.Find = Function(x) Home.Answer(x, key, "PC", 9896, s.Port)
            s.CodeText = Function(ip) Pairing.Create($"http://{ip}:9896", "a+b", $"{ip}:{s.Port}", key)
            s.Pair = Function(name, digits, ip) Task.FromResult(If(digits.Length = 6, s.CodeText(ip), ""))
            AddHandler s.Joined, Sub(n) done.TrySetResult(n)
            IO.File.WriteAllText(f, s.Port & " " & s.Code.Digits)
            Assert.NotEqual("", Await done.Task.WaitAsync(TimeSpan.FromMinutes(5)))
            Await Task.Delay(1500)
        End Using
    End Function
End Class
