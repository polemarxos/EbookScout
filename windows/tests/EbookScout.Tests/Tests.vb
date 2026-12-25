Imports System.Diagnostics
Imports System.IO
Imports System.IO.Compression
Imports System.Linq
Imports System.Net.Http
Imports System.Threading
Imports System.Threading.Tasks
Imports System.Xml.Linq
Imports Xunit

' All titles of releases below are made up from books whose rights ended long ago.
Public Class BookTests
    Private Shared Function B(title As String, author As String, Optional original As String = "") As Book
        Dim x As New Book With {.Id = "OL1W", .Title = title, .Original = original}
        If author <> "" Then x.Authors.Add(author)
        Return x
    End Function

    <Theory>
    <InlineData("Dracula", "Bram Stoker", "Bram Stoker - Dracula (1897) [EPUB]", 2)>
    <InlineData("Dracula", "Bram Stoker", "Dracula by Bram Stoker epub mobi", 2)>
    <InlineData("Dracula", "Bram Stoker", "Stoker, Bram - Dracula.pdf", 2)>
    <InlineData("Dracula", "Bram Stoker", "Dracula's Guest - Bram Stoker epub", 0)>
    <InlineData("Dracula", "Bram Stoker", "Dracula epub", 1)>
    <InlineData("Dracula", "Bram Stoker", "Bram Stoker Complete Works epub", 1)>
    <InlineData("Dracula", "Bram Stoker", "Frankenstein - Mary Shelley epub", 0)>
    <InlineData("Dracula", "Bram Stoker", "Count Dracula Returns", 0)>
    <InlineData("Emma", "Jane Austen", "Emma and the Vampires - Jane Austen epub", 1)>
    <InlineData("The Return of Tarzan", "Edgar Rice Burroughs", "Edgar Rice Burroughs - Tarzan 02 - The Return of Tarzan (epub)", 2)>
    <InlineData("Tarzan", "Edgar Rice Burroughs", "The Return of Tarzan - Edgar Rice Burroughs", 1)>
    <InlineData("Frankenstein: or, The Modern Prometheus", "Mary Shelley", "Mary Shelley - Frankenstein [epub]", 2)>
    <InlineData("Les Misérables", "Victor Hugo", "Victor Hugo - Les Miserables EPUB", 2)>
    <InlineData("Η Φόνισσα", "Αλέξανδρος Παπαδιαμάντης", "Παπαδιαμάντης Αλέξανδρος - Η φόνισσα.epub", 2)>
    <InlineData("Η Φόνισσα", "Αλέξανδρος Παπαδιαμάντης", "Papadiamantis - I Fonissa (greek) pdf", 2)>
    <InlineData("Η Φόνισσα", "Alexandros Papadiamantis", "Η ΦΟΝΙΣΣΑ - ΠΑΠΑΔΙΑΜΑΝΤΗΣ", 2)>
    <InlineData("Δράκουλας", "Bram Stoker", "Μπραμ Στόκερ - Δράκουλας", 2)>
    Public Sub Scores(title As String, author As String, release As String, expected As Integer)
        Assert.Equal(expected, BookMatcher.Score(B(title, author), release))
    End Sub

    <Fact>
    Public Sub TheTranslatedAndTheOriginalTitleBothCount()
        Dim x = B("Ο Δράκουλας", "Bram Stoker", "Dracula")
        Assert.Equal(2, BookMatcher.Score(x, "Bram Stoker - Dracula epub"))
        Assert.Equal(2, BookMatcher.Score(x, "Bram Stoker - Ο Δράκουλας"))
        Dim q = BookMatcher.Queries(x)
        Assert.Equal("Ο Δράκουλας stoker", q(0).Text)
        Assert.Contains(q, Function(y) y.Text = "Dracula stoker")
        Assert.True(q.Last().AnyKind)
        Assert.Single(q.Where(Function(y) y.AnyKind))
    End Sub

    <Fact>
    Public Sub TypedWordsAreEnough()
        Assert.Equal(2, BookMatcher.Score(B("Dracula", ""), "Dracula epub"))
        Assert.Equal(1, BookMatcher.Score(B("Dracula", ""), "Dracula Unbound Something epub"))
    End Sub

    <Theory>
    <InlineData("Dracula [EPUB]", "EPUB", "")>
    <InlineData("Dracula.pdf Greek", "PDF", "el")>
    <InlineData("Ο Δράκουλας", "", "el")>
    <InlineData("Dracula (German) azw3", "AZW3", "other")>
    <InlineData("Dracula ENG mobi", "MOBI", "en")>
    Public Sub ReadsTheName(title As String, format As String, language As String)
        Assert.Equal(format, BookMatcher.FormatOf(title))
        Assert.Equal(language, BookMatcher.LanguageOf(title))
    End Sub

    <Theory>
    <InlineData("Bram Stoker - Dracula epub", "en", True)>
    <InlineData("Bram Stoker - Dracula [ENG] epub", "en", False)>
    <InlineData("Bram Stoker - Δράκουλας", "el", False)>
    <InlineData("Stoker - Drakoulas epub", "el", True)>
    <InlineData("Bram Stoker - Dracula (Greek)", "el", False)>
    <InlineData("Bram Stoker - Dracula (German)", "other", False)>
    <InlineData("Bram Stoker Complete Works epub", "", False)>
    Public Sub TellsTheLanguageOfARelease(name As String, language As String, guessed As Boolean)
        Dim x = B("Δράκουλας", "Bram Stoker", "Dracula"), r As New Release With {.Title = name}
        r.Match = BookMatcher.Score(x, name)
        BookMatcher.ReadLanguage(x, r)
        Assert.Equal((language, guessed), (r.Language, r.LanguageGuessed))
    End Sub

    <Fact>
    Public Sub AsksForGreekReleasesToo()
        Dim q = BookMatcher.Queries(B("Dracula", "Bram Stoker"), True)
        Assert.Equal("Dracula greek", q(0).Text)
        Assert.Equal(("Dracula stoker", True), q.Last())
        Assert.DoesNotContain(BookMatcher.Queries(B("Dracula", "Bram Stoker")), Function(y) y.Text.EndsWith("greek"))
    End Sub

    <Fact>
    Public Sub ReadsTheLanguageInsideTheBook()
        Dim en = String.Join(" ", Enumerable.Repeat("The count was at the door of the castle and his guest looked at the snow.", 40))
        Dim el = String.Join(" ", Enumerable.Repeat("Ο κόμης στεκόταν στην πόρτα του κάστρου και κοιτούσε το χιόνι που έπεφτε.", 40))
        Dim fr = String.Join(" ", Enumerable.Repeat("Le comte se tenait devant la porte du château et regardait la neige.", 40))
        Assert.Equal({"en", "el", "other", "?"}, {en, "<p lang='en'>" & el & "</p>", fr, "abc"}.Select(AddressOf BookLanguage.OfText))
        Dim root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(root)
        Dim epub = Path.Combine(root, "a.epub")
        Using z = ZipFile.Open(epub, ZipArchiveMode.Create)
            For Each x In {("title.xhtml", "Published in English by the example press"), ("one.xhtml", "<html><body><p>" & el & "</p></body></html>")}
                Using w As New StreamWriter(z.CreateEntry("OEBPS/" & x.Item1).Open())
                    w.Write(x.Item2)
                End Using
            Next
        End Using
        Assert.Equal("el", BookLanguage.OfFile(epub))
        Dim mobi(400) As Byte
        mobi(81) = 100 : mobi(100 + &H5C + 3) = 8
        File.WriteAllBytes(Path.Combine(root, "a.mobi"), mobi)
        Assert.Equal("el", BookLanguage.OfFile(Path.Combine(root, "a.mobi")))
        File.WriteAllText(Path.Combine(root, "a.pdf"), "%PDF-1.7 /Lang (en-GB)")
        File.WriteAllText(Path.Combine(root, "b.pdf"), "%PDF-1.7")
        Assert.Equal({"en", "?"}, {"a.pdf", "b.pdf"}.Select(Function(x) BookLanguage.OfFile(Path.Combine(root, x))))
        File.WriteAllText(Path.Combine(root, "broken.epub"), "PK")
        Assert.Equal("?", BookLanguage.OfFile(Path.Combine(root, "broken.epub")))
        Directory.Delete(root, True)
    End Sub

    <Fact>
    Public Sub FilmsAndAudiobooksAreLeftOut()
        Assert.True(BookMatcher.IsOther("Dracula 1931 1080p BluRay x264", 8000000000, True))
        Assert.True(BookMatcher.IsOther("Bram Stoker - Dracula (Audiobook) mp3", 400000000, False))
        Assert.True(BookMatcher.IsOther("Dracula", 1400000000, True))
        Assert.False(BookMatcher.IsOther("Bram Stoker - Dracula epub", 900000, True))
        Assert.False(BookMatcher.IsOther("Dracula", 1400000000, False))
        Assert.False(BookMatcher.IsOther("Dracula epub + audiobook", 400000000, False))
    End Sub

    <Fact>
    Public Sub TheWishedLanguageAndFormatComeFirst()
        Dim r = Function(t As String, s As Integer) New Release With {.Title = t, .Seeders = s, .Match = 2}
        Dim l = {r("Dracula Stoker epub", 90), r("Δράκουλας Stoker pdf", 2), r("Dracula Stoker pdf", 300), r("Δράκουλας Stoker epub", 1), r("Dracula Stoker german epub", 500)}
        Dim el = l.OrderByDescending(Function(x) BookMatcher.Rank(x, New BookWish With {.Language = "el"})).Select(Function(x) x.Title).ToArray()
        Assert.Equal("Δράκουλας Stoker epub", el(0))
        Assert.Equal("Δράκουλας Stoker pdf", el(1))
        Assert.Equal("Dracula Stoker epub", l.OrderByDescending(Function(x) BookMatcher.Rank(x, New BookWish())).First().Title)
    End Sub

    Private Shared Function F(ParamArray names As String()) As List(Of BookFile)
        Return names.Select(Function(n, i) New BookFile With {.Index = i, .Path = n, .Size = 500000 + i}).ToList()
    End Function

    <Fact>
    Public Sub ChoosesTheFileOfAPack()
        Dim w As New BookWish(), x = B("Dracula", "Bram Stoker")
        Assert.Equal(1, BookMatcher.Choose(x, F("Pack/Frankenstein - Mary Shelley.epub", "Pack/Dracula - Bram Stoker.epub", "Pack/Dracula - Bram Stoker.pdf"), w).Index)
        ' the author only in the folder
        Assert.Equal(1, BookMatcher.Choose(x, F("Bram Stoker/Dracula's Guest.epub", "Bram Stoker/Dracula.epub"), w).Index)
        ' one book in many formats, whatever its name is
        Assert.Equal("EPUB", BookMatcher.Choose(x, F("a/dr.mobi", "a/dr.epub", "a/dr.pdf"), w).Format)
        Assert.Equal("PDF", BookMatcher.Choose(x, F("a/dr.mobi", "a/dr.epub", "a/dr.pdf"), New BookWish With {.Format = "PDF"}).Format)
        Assert.Null(BookMatcher.Choose(x, F("a/Emma.epub", "a/Persuasion.epub"), w))
        ' a small text file is a note of whoever made the torrent
        Dim l = F("a/some name.epub", "a/read me.txt") : l(1).Size = 300
        Assert.Equal(0, BookMatcher.Choose(x, l, w).Index)
    End Sub

    <Fact>
    Public Sub ReadsTheCatalogue()
        Dim l = Catalog.Parse("{""numFound"":2,""docs"":[{""key"":""/works/OL85892W"",""title"":""Dracula"",""author_name"":[""Bram Stoker""],""first_publish_year"":1897,""cover_i"":12216503,""ratings_average"":4.02," &
            """editions"":{""numFound"":1,""start"":0,""docs"":[{""key"":""/books/OL1M"",""title"":""Δράκουλας"",""language"":[""gre""],""cover_i"":77}]}},{""key"":""/works/OL85892W"",""title"":""Dracula""},{""key"":""/works/OL2W"",""title"":""Emma""}]}")
        Assert.Equal(2, l.Count)
        Assert.Equal(("OL85892W", "Δράκουλας", "Dracula", "Bram Stoker", 1897, 77L), (l(0).Id, l(0).Title, l(0).Original, l(0).Author, l(0).Year, l(0).Cover))
        Assert.Equal(("", 0, 0L), (l(1).Author, l(1).Year, l(1).Cover))
        Assert.Equal("Emma", Catalog.Parse("{""works"":[{""key"":""/works/OL2W"",""title"":""Emma"",""cover_i"":null}]}")(0).Title)
        Assert.Empty(Catalog.Parse("{}"))
        Assert.Equal("A count travels.", Catalog.ParseAbout("{""description"":{""type"":""/type/text"",""value"":""A [count][1] travels.\r\n\r\n----------\r\nAlso in: x""}}"))
        Assert.Equal("Short", Catalog.ParseAbout("{""description"":""Short""}"))
        Assert.Equal("", Catalog.ParseAbout("{}"))
        Assert.Contains("&lang=el", Catalog.Address("Δράκουλας", "el", 1))
    End Sub

    <Fact>
    Public Sub TheWishedLanguageComesFirstOnTheWall()
        Dim book = Function(id As Integer, t As String) New Book With {.Id = "OL" & id & "W", .Title = t}
        For Each shelf In Catalog.Shelves.Select(Function(x) x.Name)
            Dim w As New BookWalk("", shelf, "el")
            Assert.Contains("language%3Agre", w.NextAddress()) : Assert.Contains("lang=el", w.NextAddress())
        Next
        Dim t1 As New BookWalk("", "trending", "el")
        ' few Greek ones: after them the usual list, without those that were already there
        Assert.Equal({"Έμμα", "Emma"}, t1.Take(New List(Of Book) From {book(1, "Emma"), book(2, "Έμμα")}).Select(Function(x) x.Title))
        Assert.Contains("/trending/weekly.json", t1.NextAddress()) : Assert.Contains("page=1", t1.NextAddress()) : Assert.False(t1.Ended)
        Assert.Equal({"Dracula"}, t1.Take(New List(Of Book) From {book(1, "Emma"), book(3, "Dracula")}).Select(Function(x) x.Title))
        Assert.True(t1.Ended)
        ' many: the next part is Greek too
        Dim t2 As New BookWalk("", "crime", "el")
        t2.Take(Enumerable.Range(1, 100).Select(Function(i) book(i, "Τίτλος")).ToList())
        Assert.Contains("language%3Agre", t2.NextAddress()) : Assert.Contains("page=2", t2.NextAddress())
        Assert.Contains("language%3Aeng", New BookWalk("Emma", "", "en").NextAddress())
        Assert.DoesNotContain("language%3A", New BookWalk("Emma", "", "").NextAddress())
        Assert.Contains("lang=el", New BookWalk("Έμμα", "", "").NextAddress())
        Assert.True(New BookWalk(":", "", "").Ended)
    End Sub

    ''' <summary>The real catalogue. Only with CATALOGUE_LIVE=1.</summary>
    <Fact>
    Public Async Function AsksTheRealCatalogue() As Task
        If Environment.GetEnvironmentVariable("CATALOGUE_LIVE") <> "1" Then Return
        Try
            Await RealCatalogueAsync()
        Catch ex As HttpRequestException When ex.StatusCode.HasValue AndAlso CInt(ex.StatusCode.Value) >= 500
            Console.WriteLine("Open Library is down now: " & ex.Message) ' that says nothing about this app
        End Try
    End Function

    Private Shared Async Function RealCatalogueAsync() As Task
        Dim ct = CancellationToken.None
        Dim l = Await New BookWalk("Dracula Stoker", "", "").NextAsync(ct)
        Dim d = l.First(Function(x) x.Title = "Dracula")
        Assert.Contains("Stoker", d.Author)
        Assert.True(d.Cover > 0 AndAlso d.Year = 1897, $"{d.Cover} {d.Year}")
        Assert.NotEqual("", Await Catalog.AboutAsync(d.Id, ct))
        Assert.True((Await Catalog.CoverAsync(d.Cover, ct)).Length > 1000)
        For Each s In {"trending", "greek", "crime", "fantasy", "children"}
            Dim any1 = Await New BookWalk("", s, "").NextAsync(ct), el = Await New BookWalk("", s, "el").NextAsync(ct)
            Dim greek = el.Take(20).Where(Function(x) TextTools.HasGreek(x.Title)).Count()
            Console.WriteLine($"{s}: any {any1.Count}, Greek first {el.Count}, Greek titles in the first 20: {greek}, in all {el.Where(Function(x) TextTools.HasGreek(x.Title)).Count()}: {String.Join(" | ", el.Take(6).Select(Function(x) x.Title))}")
            Assert.True(any1.Count > 10 AndAlso el.Count > 10, s)
            ' How many titles are known in Greek is up to the catalogue. Those that are must stand first.
            Dim last = el.FindLastIndex(Function(x) TextTools.HasGreek(x.Title)), known = el.Where(Function(x) TextTools.HasGreek(x.Title)).Count()
            Assert.True(known > 0 AndAlso last = known - 1, $"{s}: {known} Greek titles, the last one at {last}")
            Assert.True(el.Take(10).All(Function(x) x.InGreek), s)
            If s = "trending" Then Assert.True(greek >= 10, $"only {greek} Greek titles")
            If s <> "greek" Then Assert.NotEqual(any1.Take(10).Select(Function(x) x.Id), el.Take(10).Select(Function(x) x.Id))
        Next
        ' The covers of a whole wall, as the app asks for them, and once more from the disk.
        Catalog.Store = Path.Combine(Path.GetTempPath(), "covers-" & Guid.NewGuid().ToString("N"))
        Dim wall1 = (Await New BookWalk("", "trending", "").NextAsync(ct)).Where(Function(x) x.Cover > 0).Take(40).ToList()
        For round = 1 To 2
            Dim clock = Stopwatch.StartNew(), gate As New SemaphoreSlim(14, 14), times As New Collections.Concurrent.ConcurrentBag(Of Long)
            Dim got = Await Task.WhenAll(wall1.Select(Async Function(x)
                                                          Await gate.WaitAsync()
                                                          Try
                                                              Dim data = Await Catalog.CoverAsync(x.Cover, ct)
                                                              times.Add(clock.ElapsedMilliseconds)
                                                              Return data
                                                          Finally
                                                              gate.Release()
                                                          End Try
                                                      End Function))
            Dim t = times.OrderBy(Function(x) x).ToArray()
            Console.WriteLine($"covers, round {round}: {got.Where(Function(x) x IsNot Nothing).Count()} of {wall1.Count}, first {t(0)} ms, half {t(t.Length \ 2)} ms, all {t.Last()} ms")
            If round = 2 Then Assert.True(t.Last() < 1500, "slow from the disk")
        Next
        Directory.Delete(Catalog.Store, True) : Catalog.Store = ""
        Dim found = Await New BookWalk("Dostoevsky", "", "el").NextAsync(ct)
        Console.WriteLine("search: " & String.Join(" | ", found.Take(6).Select(Function(x) x.Title)))
        Assert.True(TextTools.HasGreek(found(0).Title))
    End Function

    <Fact>
    Public Sub SaysWhenABookIsProtected()
        Dim n = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") & ".epub")
        Using z = ZipFile.Open(n, ZipArchiveMode.Create)
            z.CreateEntry("META-INF/container.xml")
        End Using
        Assert.False(DownloadManager.IsProtected(n))
        Using z = ZipFile.Open(n, ZipArchiveMode.Update)
            z.CreateEntry("META-INF/rights.xml")
        End Using
        Assert.True(DownloadManager.IsProtected(n))
        File.Delete(n)
        Assert.Equal("A B C", DownloadManager.CleanName("A: B/C."))
        Assert.Equal("Book con", DownloadManager.CleanName("con"))
    End Sub
End Class

''' <summary>With the real Prowlarr, next to a second one that belongs to somebody else. Only with PROWLARR_LIVE=1.</summary>
Public Class TwoServersTests
    <Fact>
    Public Async Function NeverTouchesTheOther() As Task
        If Environment.GetEnvironmentVariable("PROWLARR_LIVE") <> "1" Then Return
        Dim root = Path.Combine(Path.GetTempPath(), "two-" & Guid.NewGuid().ToString("N").Substring(0, 8)), ct = CancellationToken.None
        Dim mine As New PortableServer(Path.Combine(root, "mine", "tools"))
        Await mine.InstallAsync(Nothing, ct)
        ' The other one: same program, its own data, on the port that CineScout uses.
        Dim other = Path.Combine(root, "other"), key = "0123456789abcdef0123456789abcdef"
        Directory.CreateDirectory(other)
        File.WriteAllText(Path.Combine(other, "config.xml"), $"<Config><BindAddress>127.0.0.1</BindAddress><Port>9696</Port><ApiKey>{key}</ApiKey><AuthenticationMethod>Forms</AuthenticationMethod><LaunchBrowser>False</LaunchBrowser><InstanceName>Prowlarr</InstanceName></Config>")
        Dim program = Path.Combine(root, "otherprogram")
        CopyAll(mine.ProgramDir, program)
        Dim psi As New ProcessStartInfo(Path.Combine(program, PortableServer.ExeName)) With {.UseShellExecute = False, .CreateNoWindow = True}
        psi.ArgumentList.Add("-nobrowser") : psi.ArgumentList.Add("-data=" & other)
        Using p = Process.Start(psi), c As New ProwlarrClient("http://127.0.0.1:9696", key), strange As New ProwlarrClient("http://127.0.0.1:9696", mine.ApiKey)
            Try
                For i = 1 To 120
                    Try
                        Await c.VersionAsync(ct) : Exit For
                    Catch ex As HttpRequestException When i < 120
                    End Try
                    Await Task.Delay(500)
                Next
                Assert.InRange(mine.Port, 9896, 9946)
                Await mine.FirstStartAsync("a-password-12", ct)
                Assert.True(Await mine.IsRunningAsync())
                ' Indexers of CineScout come in, are saved, and the saved file brings them in again without doubles.
                Dim sister = Path.Combine(root, "sister.json"), saved = Path.Combine(root, "saved.json"), mineNow As New ProwlarrClient(mine.LocalUrl, mine.ApiKey)
                Assert.Equal(0, mine.SaveIndexers(saved)) : Assert.False(File.Exists(saved))
                File.WriteAllText(sister, "{""file"":""cinescout-indexers"",""version"":1,""Tags"":[{""Id"":7,""Label"":""books""}],""Indexers"":[{""Id"":3,""Name"":""Example Books"",""Implementation"":""Torznab"",""ConfigContract"":""TorznabSettings"",""Settings"":""{\""baseUrl\"":\""https://books.example.org\"",\""apiPath\"":\""/api\"",\""apiKey\"":\""example-key\""}"",""Enable"":1,""Priority"":25,""AppProfileId"":1,""Tags"":""[7]""}]}")
                Assert.Equal((1, 0), Await mine.ImportIndexersAsync(sister, ct))
                Assert.Equal(1, Await mineNow.CountAsync("indexer", ct))
                Assert.Equal(1, mine.SaveIndexers(saved))
                Assert.Contains("ebookscout-indexers", File.ReadAllText(saved)) : Assert.Contains("example-key", File.ReadAllText(saved)) : Assert.Contains("books", File.ReadAllText(saved))
                Assert.Equal((0, 1), Await mine.ImportIndexersAsync(saved, ct))
                Assert.Equal(1, Await mineNow.CountAsync("indexer", ct))
                Await c.VersionAsync(ct)
                Dim x = XDocument.Load(Path.Combine(mine.DataDir, "config.xml")).Root
                Assert.Equal("False", x.Element("UpdateAutomatically").Value)
                Assert.Equal("Prowlarr EbookScout", x.Element("InstanceName").Value)
                Assert.Equal(401, (Await Assert.ThrowsAsync(Of ProwlarrException)(Function() strange.VersionAsync(ct))).Code)
                ' an update with a program that works
                CopyAll(mine.ProgramDir, mine.NewDir)
                Await mine.SwapProgramAsync(ct)
                Assert.True(Await mine.IsRunningAsync())
                Assert.False(Directory.Exists(mine.OldDir) OrElse Directory.Exists(mine.NewDir))
                ' and with one that does not: the old one comes back
                Directory.CreateDirectory(mine.NewDir)
                Await Assert.ThrowsAsync(Of InvalidOperationException)(Function() mine.SwapProgramAsync(ct))
                Assert.True(Await mine.IsRunningAsync())
                Assert.Null(Await mine.UpdateAsync(ct))
                ' its port is taken while it is off: it finds another one
                Await mine.StopAsync()
                Dim old = mine.Port, l As New Net.Sockets.TcpListener(Net.IPAddress.Any, old)
                l.Start()
                Await mine.StartAsync(ct)
                l.Stop()
                Assert.NotEqual(old, mine.Port)
                Assert.InRange(mine.Port, 9896, 9946)
                Await mine.StopAsync()
                Assert.False(Await mine.IsRunningAsync())
                Assert.False(p.HasExited, "the other Prowlarr was ended")
                Await c.VersionAsync(ct)
            Finally
                p.Kill(True) : p.WaitForExit()
                mine.StopAsync().Wait()
            End Try
        End Using
        Directory.Delete(root, True)
    End Function

    Private Shared Sub CopyAll(from As String, target As String)
        For Each f In Directory.GetFiles(from, "*", SearchOption.AllDirectories)
            Dim t = Path.Combine(target, Path.GetRelativePath(from, f))
            Directory.CreateDirectory(Path.GetDirectoryName(t))
            File.Copy(f, t)
        Next
    End Sub
End Class

''' <summary>The way out changes while the app runs. Only with EBOOKSCOUT_ENGINE.</summary>
<Collection("network")>
Public Class NetworkTests
    <Fact>
    Public Async Function AnOldClientFollowsAnotherNetwork() As Task
        Dim engine = Environment.GetEnvironmentVariable("EBOOKSCOUT_ENGINE")
        If engine = "" Then Return
        NetEngine.ExePath = engine
        Using c As New HttpClient(NetEngine.Handler()) With {.Timeout = TimeSpan.FromSeconds(40)}
            Try
                NetEngine.Mode = NetMode.Direct
                Await Try1(c)
                Dim card = NetEngine.Cards().First().Name
                ' Two at once, as when the person applies a network while the app starts a fallen engine again.
                Await Task.WhenAll(NetEngine.StartAsync(NetMode.NetworkCard, card, "", False), NetEngine.StartAsync(NetMode.NetworkCard, card, "", False))
                Assert.True((Await NetEngine.StatusAsync()).Up)
                Dim t = Await Try1(c)
                Assert.DoesNotContain("407", t)
                If Environment.GetEnvironmentVariable("CATALOGUE_LIVE") = "1" Then Assert.Equal("200", t)
                Assert.Single(Process.GetProcessesByName(IO.Path.GetFileNameWithoutExtension(engine)))
            Finally
                Await2()
            End Try
        End Using
    End Function

    Private Shared Sub Await2()
        NetEngine.StopAsync().GetAwaiter().GetResult() : NetEngine.Mode = NetMode.Direct
    End Sub

    Private Shared Async Function Try1(c As HttpClient) As Task(Of String)
        Try
            Using r = Await c.GetAsync("https://openlibrary.org/robots.txt")
                Return CInt(r.StatusCode).ToString()
            End Using
        Catch ex As HttpRequestException
            Return ex.Message
        End Try
    End Function
End Class

''' <summary>The real engine with an example torrent of net/seed_test.go. Only with EBOOKSCOUT_SEED and EBOOKSCOUT_ENGINE.</summary>
<Collection("network")>
Public Class DownloadTests
    <Fact>
    Public Async Function FromTorrentToBook() As Task
        Dim dir = Environment.GetEnvironmentVariable("EBOOKSCOUT_SEED"), engine = Environment.GetEnvironmentVariable("EBOOKSCOUT_ENGINE")
        If String.IsNullOrEmpty(dir) OrElse String.IsNullOrEmpty(engine) Then Return
        For i = 1 To 600
            If File.Exists(Path.Combine(dir, "peer")) Then Exit For
            Await Task.Delay(200)
        Next
        Dim target As New DownloadTarget With {.Data = File.ReadAllBytes(Path.Combine(dir, "pack.torrent"))}, folder = Path.Combine(dir, "books")
        NetEngine.ExePath = engine
        Await NetEngine.StartAsync(NetMode.Direct, "", "", False)
        Try
            Dim man As New DownloadManager(New List(Of DownloadItem), Path.Combine(dir, "torrents")) With {.Peers = {File.ReadAllText(Path.Combine(dir, "peer"))}}
            Dim asked = 0
            AddHandler man.Asks, Sub(d) asked += 1
            Dim sure = man.Add(New Book With {.Title = "Dracula", .Authors = New List(Of String) From {"Bram Stoker"}}, "Example Pack", target, folder)
            Await Until(man, Function() Not sure.Active)
            Assert.Equal(("", DownloadState.Done, "Bram Stoker - Dracula.epub"), (sure.ErrorCode, sure.State, Path.GetFileName(sure.File)))
            Assert.Equal(0, asked)
            ' a book that is not surely in it: the reader is asked once
            Dim unsure = man.Add(New Book With {.Title = "Emma", .Authors = New List(Of String) From {"Jane Austen"}}, "Example Pack", target, folder)
            Await Until(man, Function() unsure.State = DownloadState.Choosing)
            Assert.Equal(3, unsure.Books.Count)
            Await Until(man, Nothing)
            Assert.Equal(1, asked)
            Await man.TakeAsync(unsure, unsure.Books.First(Function(f) f.Name = "Frankenstein.epub"))
            Await Until(man, Function() Not unsure.Active)
            Assert.Equal(("", "Frankenstein.epub"), (unsure.ErrorCode, Path.GetFileName(unsure.File)))
            Assert.Equal(2, Directory.GetFileSystemEntries(folder).Length)
            Assert.Empty(Directory.GetFiles(Path.Combine(dir, "torrents")))
        Finally
            NetEngine.StopAsync().Wait()
            File.WriteAllText(Path.Combine(dir, "stop"), "")
        End Try
    End Function

    Private Shared Async Function Until(man As DownloadManager, ready As Func(Of Boolean)) As Task
        For i = 1 To If(ready Is Nothing, 5, 300)
            Await man.TickAsync()
            If ready IsNot Nothing AndAlso ready() Then Return
            Await Task.Delay(100)
        Next
    End Function
End Class
