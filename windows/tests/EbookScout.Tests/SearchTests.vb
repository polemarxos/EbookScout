Imports System.Collections.Concurrent
Imports System.Net
Imports System.Net.Http
Imports System.Text
Imports System.Threading
Imports System.Threading.Tasks
Imports Xunit

''' <summary>A made-up Prowlarr with one quick, one slow and one broken indexer. The same checks as in the Android tests.</summary>
Public Class SearchTests
    Private NotInheritable Class Fake
        Implements IDisposable
        Private ReadOnly _l As New HttpListener()
        Public ReadOnly Property Port As Integer = PortableServer.FreePort(21000 + Random.Shared.Next(3000))
        Public ReadOnly Property Asked As New ConcurrentQueue(Of String)
        Public ReadOnly Property Slow As New ManualResetEventSlim()
        Public Property Indexers As String = "[{""id"":1,""name"":""Quick"",""enable"":true},{""id"":2,""name"":""Slow""},{""id"":3,""name"":""Broken""},{""id"":4,""name"":""Off"",""enable"":false}]"
        ''' <summary>indexer, words of the question, category -> title|seeders|guid; …</summary>
        Public Property Has As Func(Of String, String, String, String) = Function(id, q, cat) ""

        Public Sub New()
            _l.Prefixes.Add($"http://127.0.0.1:{Port}/") : _l.Start()
            Task.Run(Sub()
                         Try
                             While _l.IsListening
                                 Dim x = _l.GetContext()
                                 Task.Run(Sub() Serve(x))
                             End While
                         Catch ex As Exception When TypeOf ex Is HttpListenerException OrElse TypeOf ex Is ObjectDisposedException
                         End Try
                     End Sub)
        End Sub

        Private Sub Serve(x As HttpListenerContext)
            Dim url = Web.HttpUtility.ParseQueryString(x.Request.Url.Query), id = If(url("indexerIds"), "all"), body = Indexers
            If x.Request.Url.AbsolutePath <> "/api/v1/indexer" Then
                Asked.Enqueue(id & " " & url("query"))
                If id = "2" Then Slow.Wait(20000)
                If id = "3" Then
                    x.Response.StatusCode = 400 : body = "{""message"":""unavailable""}"
                Else
                    body = "[" & String.Join(",", Has(id, url("query"), If(url("categories"), "")).Split(";"c, StringSplitOptions.RemoveEmptyEntries).Select(
                        Function(t) $"{{""guid"":""{t.Split("|"c)(2)}"",""indexerId"":{If(id = "all", "9", id)},""indexer"":""i"",""title"":""{t.Split("|"c)(0)}"",""size"":1000000,""seeders"":{t.Split("|"c)(1)},""protocol"":""torrent""}}")) & "]"
                End If
            End If
            Dim b = Encoding.UTF8.GetBytes(body)
            Try
                x.Response.OutputStream.Write(b, 0, b.Length) : x.Response.Close()
            Catch ex As Exception When TypeOf ex Is HttpListenerException OrElse TypeOf ex Is InvalidOperationException ' the app hung up
            End Try
        End Sub

        Public Sub Dispose() Implements IDisposable.Dispose
            Slow.Set() : _l.Stop()
        End Sub
    End Class

    Private Class Direct
        Implements IProgress(Of SearchPart)
        Private ReadOnly _do As Action(Of SearchPart)
        Public Sub New(a As Action(Of SearchPart))
            _do = a
        End Sub
        Public Sub Report(value As SearchPart) Implements IProgress(Of SearchPart).Report
            _do(value)
        End Sub
    End Class

    Private Shared Function Dracula() As Book
        Return New Book With {.Id = "OL1W", .Title = "Dracula", .Authors = New List(Of String) From {"Bram Stoker"}}
    End Function

    <Theory>
    <InlineData(False)>
    <InlineData(True)>
    Public Async Function SlowIndexersHoldNobodyUp(audio As Boolean) As Task
        Using f As New Fake(), c As New ProwlarrClient("127.0.0.1:" & f.Port, "k")
            Dim kind = If(audio, " Audiobook MP3", " EPUB")
            f.Has = Function(id, q, cat) If(cat = If(audio, "3030", "7000"), $"Bram Stoker - Dracula{kind}|{If(id = "2", 90, 7)}|g{id}", "")
            Dim early As New TaskCompletionSource(Of SearchPart)
            Dim search = c.SearchAsync(Dracula(), New BookWish(), CancellationToken.None, audio, New Direct(Sub(p) If p.List.Count = 1 AndAlso p.Waiting.Count = 1 AndAlso p.Broken.Count = 1 Then early.TrySetResult(p)))
            Dim first = Await early.Task.WaitAsync(TimeSpan.FromSeconds(15))
            Assert.False(search.IsCompleted)
            Assert.Equal("g1", first.List.Single().Guid) : Assert.Equal({"Slow"}, first.Waiting) : Assert.Equal({"Broken"}, first.Broken)
            f.Slow.Set()
            Dim all = Await search
            Assert.Equal({"g2", "g1"}, all.Select(Function(r) r.Guid)) : Assert.All(all, Sub(r) Assert.Equal(audio, r.Audio))
            Assert.DoesNotContain(f.Asked, Function(a) a.StartsWith("4", StringComparison.Ordinal))
            Assert.Single(f.Asked, Function(a) a.StartsWith("1 ", StringComparison.Ordinal)) ' it was sure at once
        End Using
    End Function

    <Fact>
    Public Async Function EachIndexerGoesAtItsOwnSpeed() As Task
        Using f As New Fake(), c As New ProwlarrClient("127.0.0.1:" & f.Port, "k")
            Dim search = c.SearchAsync(Dracula(), New BookWish(), CancellationToken.None)
            Assert.True(SpinWait.SpinUntil(Function() f.Asked.Contains("1 Dracula"), 15000)) ' its second question
            Assert.Single(f.Asked, Function(a) a.StartsWith("2", StringComparison.Ordinal))
            f.Slow.Set() : Assert.Empty(Await search)
            Assert.Contains("2 Dracula", f.Asked) : Assert.Single(f.Asked, Function(a) a.StartsWith("3", StringComparison.Ordinal))
            f.Indexers = "[{""id"":3,""name"":""Broken""}]"
            Assert.Equal(400, (Await Assert.ThrowsAsync(Of ProwlarrException)(Function() c.SearchAsync(Dracula(), New BookWish(), CancellationToken.None))).Code)
            f.Indexers = "[]" : f.Has = Function(id, q, cat) If(id = "all", "Bram Stoker - Dracula EPUB|7|g", "")
            Assert.Single(Await c.SearchAsync(Dracula(), New BookWish(), CancellationToken.None))
        End Using
    End Function

    <Fact>
    Public Async Function TheFirstEnglishOneDoesNotEndAGreekSearch() As Task
        Using f As New Fake(), c As New ProwlarrClient("127.0.0.1:" & f.Port, "k")
            Dim b As New Book With {.Id = "OL1W", .Title = "Δράκουλας", .Original = "Dracula", .Authors = New List(Of String) From {"Bram Stoker"}}, wish As New BookWish With {.Language = "el"}
            f.Has = Function(id, q, cat) If(id = "1", "Bram Stoker - Dracula EPUB|90|en", If(q.StartsWith("Dracula", StringComparison.Ordinal), "", "Stoker - Drakoulas epub|3|el"))
            Dim parts As New ConcurrentQueue(Of SearchPart)
            Dim search = c.SearchAsync(b, wish, CancellationToken.None, part:=New Direct(Sub(p) parts.Enqueue(p)))
            Dim greek = BookMatcher.Queries(b, True).Where(Function(q) Not BookMatcher.Enough(b, True, q.Text)).ToList()
            Assert.True(greek.Count >= 2)
            Assert.True(SpinWait.SpinUntil(Function() greek.All(Function(q) f.Asked.Contains("1 " & q.Text)), 15000)) ' it was sure of the English one after the first
            Assert.True(SpinWait.SpinUntil(Function() parts.Any(Function(p) p.List.Count = 1 AndAlso p.Waiting.Count = 1), 15000))
            Assert.All(parts, Sub(p) Assert.DoesNotContain(p.List, Function(r) r.Language = "el"))
            f.Slow.Set()
            Assert.Equal({"el", "en"}, (Await search).Select(Function(r) r.Language))
            Assert.Single(f.Asked, Function(a) a.StartsWith("2", StringComparison.Ordinal)) ' a sure Greek one ends it
        End Using
    End Function

    <Fact>
    Public Async Function TheBetterMatchOfTheSameReleaseStays() As Task
        Using f As New Fake With {.Indexers = "[{""id"":1,""name"":""Quick""}]"}, c As New ProwlarrClient("127.0.0.1:" & f.Port, "k")
            f.Has = Function(id, q, cat) If(q <> "Dracula" AndAlso cat <> "", "Bram Stoker - Dracula EPUB|0|same", "Something else|0|same")
            Dim r = Assert.Single(Await c.SearchAsync(Dracula(), New BookWish(), CancellationToken.None))
            Assert.Equal((2, "Bram Stoker - Dracula EPUB"), (r.Match, r.Title))
        End Using
    End Function

    <Fact>
    Public Async Function AnotherBookEndsTheSearch() As Task
        Using f As New Fake(), c As New ProwlarrClient("127.0.0.1:" & f.Port, "k"), cts As New CancellationTokenSource()
            f.Has = Function(id, q, cat) "Bram Stoker - Dracula EPUB|7|g" & id
            Dim n = 0, search = c.SearchAsync(Dracula(), New BookWish(), cts.Token, part:=New Direct(Sub(p) If p.List.Count > 0 Then Interlocked.Increment(n)))
            Assert.True(SpinWait.SpinUntil(Function() Volatile.Read(n) > 0, 15000))
            cts.Cancel()
            Await Assert.ThrowsAnyAsync(Of OperationCanceledException)(Function() search)
            Dim before = Volatile.Read(n)
            f.Slow.Set() : Await Task.Delay(300)
            Assert.Equal(before, Volatile.Read(n))
        End Using
    End Function
End Class
