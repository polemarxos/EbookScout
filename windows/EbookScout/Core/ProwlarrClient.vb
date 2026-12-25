Imports System.Collections.Generic
Imports System.Globalization
Imports System.Linq
Imports System.Net
Imports System.Net.Http
Imports System.Text
Imports System.Text.Json.Nodes
Imports System.Threading
Imports System.Threading.Tasks

Public Class ProwlarrException
    Inherits Exception
    Public ReadOnly Property Code As Integer
    Public Sub New(code As Integer, message As String)
        MyBase.New(message)
        Me.Code = code
    End Sub
End Class

''' <summary>What a result opens as: a magnet link or the bytes of a .torrent file.</summary>
Public Class DownloadTarget
    Public Property Magnet As String = ""
    Public Property Data As Byte() = Nothing
End Class

Public Class ProwlarrClient
    Implements IDisposable

    Private ReadOnly _http As HttpClient
    Private ReadOnly _base As String
    Private ReadOnly _key As String

    Public Sub New(baseUrl As String, apiKey As String)
        _base = CleanUrl(baseUrl)
        _key = If(apiKey, "").Trim()
        _http = New HttpClient(NetEngine.Handler(redirects:=False)) With {.Timeout = TimeSpan.FromSeconds(150)}
    End Sub

    Public Shared Function CleanUrl(u As String) As String
        Dim s = If(u, "").Trim().TrimEnd("/"c)
        If s <> "" AndAlso Not s.Contains("://") Then s = "http://" & s
        Return s
    End Function

    Private Async Function SendAsync(method As HttpMethod, path As String, body As JsonNode, ct As CancellationToken) As Task(Of String)
        Using req As New HttpRequestMessage(method, _base & path)
            req.Headers.Add("X-Api-Key", _key)
            If body IsNot Nothing Then req.Content = New StringContent(body.ToJsonString(), Encoding.UTF8, "application/json")
            Using resp = Await _http.SendAsync(req, ct).ConfigureAwait(False)
                Dim text = Await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(False)
                If Not resp.IsSuccessStatusCode Then Throw New ProwlarrException(CInt(resp.StatusCode), ErrorText(text))
                Return text
            End Using
        End Using
    End Function

    Private Shared Function ErrorText(body As String) As String
        Try
            Dim n = JsonNode.Parse(body)
            If TypeOf n Is JsonArray AndAlso n.AsArray().Count > 0 Then n = n(0)
            If TypeOf n Is JsonObject Then Return If(n("message"), If(n("errorMessage"), JsonValue.Create("")))?.ToString()
        Catch ex As System.Text.Json.JsonException
        End Try
        Return ""
    End Function

    Public Async Function VersionAsync(ct As CancellationToken) As Task(Of String)
        Dim text = Await SendAsync(HttpMethod.Get, "/api/v1/system/status", Nothing, ct).ConfigureAwait(False)
        Try
            Return If(JsonNode.Parse(text)?("version")?.ToString(), "?")
        Catch ex As System.Text.Json.JsonException
            Throw New ProwlarrException(404, "")
        End Try
    End Function

    Public Async Function CountAsync(what As String, ct As CancellationToken) As Task(Of Integer)
        Dim a = JsonNode.Parse(Await SendAsync(HttpMethod.Get, "/api/v1/" & what, Nothing, ct).ConfigureAwait(False)).AsArray()
        Return a.Where(Function(x) x("enable") Is Nothing OrElse x("enable").GetValue(Of Boolean)()).Count()
    End Function

    ''' <summary>Everything that Prowlarr's indexers have for this book, the best first. It stops at the first question that brings a sure answer.</summary>
    Public Async Function SearchAsync(b As Book, wish As BookWish, ct As CancellationToken, Optional audio As Boolean = False) As Task(Of List(Of Release))
        Dim all As New Dictionary(Of String, Release)
        Dim greek = wish.Language = "el" OrElse TextTools.HasGreek(b.Title), foreign = If(b.Original = "", "", TextTools.Normalize(BookMatcher.Main(b.Original)))
        For Each q In BookMatcher.Queries(b, wish.Language = "el")
            ' 3030 is audiobooks, and 7000 is every kind of book. Many indexers put books somewhere else, so the last question is about all kinds.
            Dim path = $"/api/v1/search?query={Uri.EscapeDataString(q.Text & If(audio AndAlso q.AnyKind, " audiobook", ""))}&type=search{If(q.AnyKind, "", "&categories=" & If(audio, 3030, 7000))}&limit=100&offset=0"
            For Each r In ParseReleases(Await SendAsync(HttpMethod.Get, path, Nothing, ct).ConfigureAwait(False))
                If r.Protocol <> "torrent" OrElse If(audio, BookMatcher.IsNotAudio(r.Title, q.AnyKind), BookMatcher.IsOther(r.Title, r.Size, q.AnyKind)) Then Continue For
                r.Audio = audio
                r.Match = BookMatcher.Score(b, r.Title)
                BookMatcher.ReadLanguage(b, r)
                all(r.IndexerId & "|" & r.Guid) = r
            Next
            ' Who wants it in Greek is not served by the first English one: the questions with the Greek title are all asked.
            Dim enough = Not greek OrElse (foreign <> "" AndAlso TextTools.Normalize(q.Text).StartsWith(foreign, StringComparison.Ordinal)) OrElse (foreign = "" AndAlso Not TextTools.HasGreek(b.Title) AndAlso Not q.Text.EndsWith(" greek", StringComparison.Ordinal))
            If all.Values.Any(Function(r) r.Match = 2 AndAlso r.Seeders > 0 AndAlso (enough OrElse r.Language = "el")) Then Exit For
        Next
        Return all.Values.OrderByDescending(Function(r) BookMatcher.Rank(r, wish)).ToList()
    End Function

    Public Shared Function ParseReleases(json As String) As List(Of Release)
        Dim res As New List(Of Release)
        Dim arr = TryCast(JsonNode.Parse(json), JsonArray)
        If arr Is Nothing Then Return res
        For Each n In arr
            Dim s = Function(k As String) If(n(k)?.ToString(), "")
            Dim num = Function(k As String) As Long
                          Dim d = 0.0
                          Double.TryParse(s(k), NumberStyles.Float, CultureInfo.InvariantCulture, d)
                          Return CLng(d)
                      End Function
            Dim magnet = s("magnetUrl"), dl = s("downloadUrl"), guid = s("guid")
            If magnet = "" AndAlso guid.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase) Then magnet = guid
            res.Add(New Release With {
                .Guid = guid, .IndexerId = CInt(num("indexerId")), .Indexer = s("indexer"), .Title = s("title"),
                .Size = num("size"), .Seeders = CInt(num("seeders")), .Leechers = CInt(num("leechers")), .AgeDays = CInt(num("age")),
                .Protocol = If(s("protocol") = "", "torrent", s("protocol")), .DownloadUrl = dl, .MagnetUrl = magnet, .InfoUrl = s("infoUrl")})
        Next
        Return res
    End Function

    ''' <summary>Follows Prowlarr's link by hand, because it often ends in a magnet: address.</summary>
    Public Async Function ResolveAsync(r As Release, ct As CancellationToken) As Task(Of DownloadTarget)
        Dim u = If(r.MagnetUrl <> "", r.MagnetUrl, r.DownloadUrl)
        For hop = 0 To 6
            If u.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase) Then Return New DownloadTarget With {.Magnet = u}
            Dim target As Uri = Nothing
            If Not Uri.TryCreate(u, UriKind.Absolute, target) OrElse (target.Scheme <> "http" AndAlso target.Scheme <> "https") Then Exit For
            Using req As New HttpRequestMessage(HttpMethod.Get, target)
                If u.StartsWith(_base & "/", StringComparison.OrdinalIgnoreCase) Then req.Headers.Add("X-Api-Key", _key)
                Using resp = Await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(False)
                    Dim code = CInt(resp.StatusCode)
                    If code >= 300 AndAlso code < 400 AndAlso resp.Headers.Location IsNot Nothing Then
                        u = If(resp.Headers.Location.IsAbsoluteUri, resp.Headers.Location.OriginalString, New Uri(target, resp.Headers.Location).ToString())
                        Continue For
                    End If
                    If Not resp.IsSuccessStatusCode Then Throw New ProwlarrException(code, "")
                    If If(resp.Content.Headers.ContentLength, 0) > 50_000_000 Then Exit For
                    Return New DownloadTarget With {.Data = Await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(False)}
                End Using
            End Using
        Next
        Throw New ProwlarrException(0, "")
    End Function

    ''' <summary>Sets the login of the web page. Until this is done nobody can sign in to it.</summary>
    Public Async Function SetLoginAsync(user As String, password As String, ct As CancellationToken) As Task
        Dim cfg = JsonNode.Parse(Await SendAsync(HttpMethod.Get, "/api/v1/config/host", Nothing, ct).ConfigureAwait(False)).AsObject()
        cfg("authenticationMethod") = "forms"
        cfg("authenticationRequired") = "enabled"
        cfg("username") = user
        cfg("password") = password
        cfg("passwordConfirmation") = password
        Await SendAsync(HttpMethod.Put, "/api/v1/config/host/" & cfg("id").ToString(), cfg, ct).ConfigureAwait(False)
    End Function

    ''' <summary>Sends Prowlarr's own traffic through the network engine. It keeps the setting, so with the engine off it can't get out.</summary>
    Public Async Function SetProxyAsync(on_ As Boolean, port As Integer, password As String, ct As CancellationToken) As Task
        Dim cfg = JsonNode.Parse(Await SendAsync(HttpMethod.Get, "/api/v1/config/host", Nothing, ct).ConfigureAwait(False)).AsObject()
        If Not on_ AndAlso Not cfg("proxyEnabled").GetValue(Of Boolean)() Then Return
        cfg("proxyEnabled") = on_
        If on_ Then
            cfg("proxyType") = "http" : cfg("proxyHostname") = "127.0.0.1" : cfg("proxyPort") = port
            cfg("proxyUsername") = "ebookscout" : cfg("proxyPassword") = password
            cfg("proxyBypassFilter") = "" : cfg("proxyBypassLocalAddresses") = True
        End If
        cfg("passwordConfirmation") = cfg("password")?.DeepClone()
        Await SendAsync(HttpMethod.Put, "/api/v1/config/host/" & cfg("id").ToString(), cfg, ct).ConfigureAwait(False)
    End Function

    Public Async Function ShutdownAsync(ct As CancellationToken) As Task
        Await SendAsync(HttpMethod.Post, "/api/v1/system/shutdown", Nothing, ct).ConfigureAwait(False)
    End Function

    Public Sub Dispose() Implements IDisposable.Dispose
        _http.Dispose()
    End Sub
End Class
