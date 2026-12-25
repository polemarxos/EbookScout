Imports System.Collections.Generic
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

    ' Open Library asks programs to say who they are, and to ask no more than once a second.
    Private Async Function GetAsync(url As String, ct As CancellationToken) As Task(Of String)
        Await Gate.WaitAsync(ct).ConfigureAwait(False)
        Try
            Dim wait = _last.AddSeconds(1) - Date.UtcNow
            If wait > TimeSpan.Zero Then Await Task.Delay(wait, ct).ConfigureAwait(False)
            Using h = Client(), r = Await h.GetAsync(url, ct).ConfigureAwait(False)
                r.EnsureSuccessStatusCode()
                Return Await r.Content.ReadAsStringAsync(ct).ConfigureAwait(False)
            End Using
        Finally
            _last = Date.UtcNow
            Gate.Release()
        End Try
    End Function

    Private Function Client() As HttpClient
        Dim c As New HttpClient(NetEngine.Handler()) With {.Timeout = TimeSpan.FromSeconds(40)}
        c.DefaultRequestHeaders.UserAgent.ParseAdd("EbookScout/1.0 (+https://github.com/polemarxos/EbookScout)")
        Return c
    End Function

    Public Function Address(query As String, language As String, page As Integer) As String
        Dim u = $"{Site}/search.json?q={Uri.EscapeDataString(query)}&fields={Fields}&limit={PageSize}&page={page}"
        ' With a language Open Library shows the edition in it, when there is one. That gives the translated title.
        Return u & If(language = "", "", "&lang=" & language)
    End Function

    Public Async Function SearchAsync(text As String, language As String, page As Integer, ct As CancellationToken) As Task(Of List(Of Book))
        ' A colon or a bracket would be read as a command.
        Dim q = Regex.Replace(text, "[^\p{L}\p{N}'\- ]+", " ").Trim()
        If q = "" Then Return New List(Of Book)
        Return Parse(Await GetAsync(Address(q, If(TextTools.HasGreek(text), "el", language), page), ct).ConfigureAwait(False))
    End Function

    Public Async Function ShelfAsync(name As String, language As String, page As Integer, ct As CancellationToken) As Task(Of List(Of Book))
        Dim query = Shelves.First(Function(s) s.Name = name).Query
        If query = "" Then Return Parse(Await GetAsync($"{Site}/trending/weekly.json?limit={PageSize}&page={page}", ct).ConfigureAwait(False))
        Return Parse(Await GetAsync(Address(query, If(name = "greek", "el", language), page) & "&sort=readinglog", ct).ConfigureAwait(False))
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

    ''' <summary>The picture of the cover, or Nothing when there is none.</summary>
    Public Async Function CoverAsync(number As Long, ct As CancellationToken) As Task(Of Byte())
        If number <= 0 Then Return Nothing
        Using h = Client(), r = Await h.GetAsync($"https://covers.openlibrary.org/b/id/{number}-M.jpg?default=false", ct).ConfigureAwait(False)
            If r.StatusCode = Net.HttpStatusCode.NotFound Then Return Nothing
            r.EnsureSuccessStatusCode()
            Dim data = Await r.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(False)
            Return If(data.Length < 300, Nothing, data)
        End Using
    End Function
End Module
