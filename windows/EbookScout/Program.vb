Imports System.Drawing.Imaging
Imports System.Globalization

Public Module Program
    Public Property Restart As Boolean
    ''' <summary>The downloaded new version, to be started when this one has closed.</summary>
    Public Property NextExe As String = ""
    ''' <summary>The update goes in without opening the window again.</summary>
    Public Property Quiet As Boolean

    Public ReadOnly Property Current As Version
        Get
            Return GetType(Program).Assembly.GetName().Version
        End Get
    End Property

    Public ReadOnly Property UpdateDir As String
        Get
            Return Path.Combine(Settings.DataDir, "update")
        End Get
    End Property

    ' Different for every folder, so that a copy elsewhere is another program.
    Private Function MarkOf(folder As String) As String
        Return "Global\EbookScout-" & Convert.ToHexString(Security.Cryptography.SHA256.HashData(Text.Encoding.UTF8.GetBytes(folder.ToLowerInvariant()))).Substring(0, 16)
    End Function

    <STAThread>
    Public Sub Main(args As String())
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2)
        Application.EnableVisualStyles()
        Application.SetCompatibleTextRenderingDefault(False)
        If args.Length >= 2 AndAlso args(0) = "--screenshots" Then Screenshots(args(1)) : Return
        If args.Length >= 3 AndAlso args(0) = "--finish-update" Then FinishUpdate(args(1), args(2), args.Contains("quiet")) : Return
        If args.Length >= 1 AndAlso args(0) = "--uninstall" Then Uninstall(args.Contains("silent")) : Return
        Ui.Greek = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName = "el"
        Dim mine As Boolean
        Dim m As Mutex, ask As EventWaitHandle
        Try
            m = New Mutex(True, MarkOf(AppContext.BaseDirectory), mine)
            ask = New EventWaitHandle(False, EventResetMode.AutoReset, MarkOf(AppContext.BaseDirectory) & "-show")
        Catch ex As UnauthorizedAccessException
            MessageBox.Show(L("EbookScout already runs for another user of this computer.", "Το EbookScout τρέχει ήδη από άλλον χρήστη του υπολογιστή."), "EbookScout", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End Try
        Using held = m, asked = ask
            If Not mine Then ask.Set() : Return ' already open: that window comes up
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException)
            AddHandler Application.ThreadException, Sub(o, e) Unexpected(e.Exception, True)
            AddHandler AppDomain.CurrentDomain.UnhandledException, Sub(o, e) Unexpected(TryCast(e.ExceptionObject, Exception), False)
            DebugLog.Folder = Path.Combine(Settings.DataDir, "logs")
            DebugLog.WatchErrors()
            Catalog.Store = Path.Combine(Settings.DataDir, "cache")
            Task.Run(AddressOf Catalog.Tidy)
            Do
                Restart = False
                RemoveUpdate()
                Dim s = Settings.Load()
                DebugLog.Enabled = s.DebugLog
                DebugLog.Hide(s.SrvPass) : DebugLog.Hide(s.OtherKey)
                DebugLog.Write("app", $"EbookScout {Current} starts on {Runtime.InteropServices.RuntimeInformation.OSDescription}")
                Ui.Greek = If(s.Language <> "", s.Language, CultureInfo.CurrentUICulture.TwoLetterISOLanguageName) = "el"
                If Not s.Agreed Then
                    Using f As New LegalForm()
                        If f.ShowDialog() <> DialogResult.OK Then Return
                    End Using
                    s.Agreed = True
                    Try
                        s.Save()
                    Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException ' it is asked again next time
                    End Try
                End If
                Using f As New MainForm(s)
                    Dim w = ThreadPool.RegisterWaitForSingleObject(ask, Sub(o As Object, late As Boolean)
                                                                            Try
                                                                                If f.IsHandleCreated Then f.BeginInvoke(Sub() Ui.BringUp(f.Handle))
                                                                            Catch ex As InvalidOperationException
                                                                            End Try
                                                                        End Sub, Nothing, Timeout.Infinite, False)
                    Application.Run(f)
                    w.Unregister(Nothing)
                End Using
            Loop While Restart
            NetEngine.StopAsync().Wait(8000)
        End Using
        If NextExe <> "" Then Process.Start(New ProcessStartInfo(NextExe) With {.UseShellExecute = False, .Arguments = $"--finish-update ""{AppContext.BaseDirectory.TrimEnd("\"c)}"" {Environment.ProcessId}{If(Quiet, " quiet", "")}"})?.Dispose()
    End Sub

    Private _told As Boolean

    ''' <summary>An error nobody expected is written down, and the app goes on.</summary>
    Private Sub Unexpected(ex As Exception, tell As Boolean)
        DebugLog.Write("UNEXPECTED", ex?.ToString())
        If Not tell OrElse _told Then Return
        _told = True
        MessageBox.Show(L("Something went wrong, but EbookScout goes on. The details are in the debug log (Settings).", "Κάτι δεν πήγε καλά, αλλά το EbookScout συνεχίζει. Οι λεπτομέρειες είναι στο debug log (Ρυθμίσεις).") & vbCrLf & vbCrLf & ex.Message, "EbookScout", MessageBoxButtons.OK, MessageBoxIcon.Warning)
    End Sub

    ''' <summary>Runs in the new version, from the update folder.</summary>
    Private Sub FinishUpdate(target As String, oldId As String, quiet1 As Boolean)
        Try
            Using p = Process.GetProcessById(Integer.Parse(oldId))
                p.WaitForExit(30000)
            End Using
        Catch ex As ArgumentException
        End Try
        ' While files change places, the program must not start.
        Dim mine As Boolean
        Using held As New Mutex(True, MarkOf(target.TrimEnd("\"c) & "\"), mine)
            Try
                Updater.Replace(AppContext.BaseDirectory, target)
                NoteVersion(target)
            Catch ex As Exception
                MessageBox.Show("EbookScout: " & ex.Message & vbCrLf & "https://github.com/" & Updater.Repo & "/releases", "EbookScout", MessageBoxButtons.OK, MessageBoxIcon.Error)
            End Try
        End Using
        If Not quiet1 Then Process.Start(New ProcessStartInfo(Path.Combine(target, "EbookScout.exe")) With {.UseShellExecute = False, .WorkingDirectory = target})?.Dispose()
    End Sub

    ''' <summary>An installed copy that updated itself: the list of programs in Windows shows the new number.</summary>
    Private Sub NoteVersion(target As String)
        Try
            Using k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey("Software\Microsoft\Windows\CurrentVersion\Uninstall\{B2C7F4D1-6A3E-4F58-9D0B-7E41A9C6E530}_is1", True)
                If k Is Nothing OrElse Not String.Equals(TryCast(k.GetValue("InstallLocation"), String)?.TrimEnd("\"c), target.TrimEnd("\"c), StringComparison.OrdinalIgnoreCase) Then Return
                k.SetValue("DisplayVersion", Current.ToString(3)) : k.SetValue("DisplayName", "EbookScout " & Current.ToString(3))
            End Using
        Catch ex As Exception When TypeOf ex Is UnauthorizedAccessException OrElse TypeOf ex Is Security.SecurityException OrElse TypeOf ex Is IOException
        End Try
    End Sub

    ''' <summary>Called by the uninstaller. Windows asks for administrator rights only when there is a firewall rule to take back.</summary>
    Private Sub Uninstall(silent As Boolean)
        If silent Then Return
        Task.Run(Async Function()
                     If Await Firewall.HasRuleAsync() Then Await Firewall.ElevateAsync(Firewall.RemoveCommand)
                 End Function).Wait(60000)
    End Sub

    Private Sub RemoveUpdate()
        For i = 1 To 10
            Try
                If Directory.Exists(UpdateDir) Then Directory.Delete(UpdateDir, True)
                Return
            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
                Thread.Sleep(300)
            End Try
        Next
    End Sub

    ''' <summary>Pictures with invented results of books whose rights ended long ago. Nothing is asked from the internet.</summary>
    Private Sub Screenshots(dir As String)
        Directory.CreateDirectory(dir)
        For Each el In {True, False}
            Ui.Greek = el
            Dim tag = If(el, "el", "en"), n = 0
            Dim book = Function(gt As String, ga As String, et As String, ea As String, year As Integer)
                           n += 1
                           Return New Book With {.Id = "OL" & n & "W", .Title = If(el, gt, et), .Original = If(el AndAlso gt <> et AndAlso Not TextTools.HasGreek(et), et, ""), .Authors = New List(Of String) From {If(el, ga, ea)}, .Year = year, .Rating = 4.4 - n * 0.03}
                       End Function
            Dim books As New List(Of Book) From {
                book("Δράκουλας", "Μπραμ Στόκερ", "Dracula", "Bram Stoker", 1897), book("Υπερηφάνεια και Προκατάληψη", "Τζέιν Όστεν", "Pride and Prejudice", "Jane Austen", 1813), book("Φρανκενστάιν", "Μαίρη Σέλεϊ", "Frankenstein", "Mary Shelley", 1818),
                book("Η Φόνισσα", "Αλέξανδρος Παπαδιαμάντης", "The Murderess", "Alexandros Papadiamantis", 1903), book("Έγκλημα και Τιμωρία", "Φιόντορ Ντοστογιέφσκι", "Crime and Punishment", "Fyodor Dostoevsky", 1866), book("Οι Άθλιοι", "Βίκτωρ Ουγκό", "Les Misérables", "Victor Hugo", 1862),
                book("Μόμπι Ντικ", "Χέρμαν Μέλβιλ", "Moby Dick", "Herman Melville", 1851), book("Η Μηχανή του Χρόνου", "Χ. Τζ. Γουέλς", "The Time Machine", "H. G. Wells", 1895), book("Το Νησί των Θησαυρών", "Ρ. Λ. Στίβενσον", "Treasure Island", "Robert Louis Stevenson", 1883),
                book("Άννα Καρένινα", "Λέων Τολστόι", "Anna Karenina", "Leo Tolstoy", 1878), book("Μεγάλες Προσδοκίες", "Κάρολος Ντίκενς", "Great Expectations", "Charles Dickens", 1861), book("Ο Κόμης Μοντεχρήστος", "Αλέξανδρος Δουμάς", "The Count of Monte Cristo", "Alexandre Dumas", 1846),
                book("20.000 Λεύγες υπό τη Θάλασσα", "Ιούλιος Βερν", "Twenty Thousand Leagues", "Jules Verne", 1870), book("Τζέιν Έιρ", "Σαρλότ Μπροντέ", "Jane Eyre", "Charlotte Brontë", 1847)}
            Dim first1 = books(0), wish As New BookWish With {.Language = tag}, found As New List(Of Release)
            For Each x In {("Bram Stoker - Dracula (1897) [EPUB]", 0.9, 48, "Indexer A"), ("Μπραμ Στόκερ - Δράκουλας (epub)", 1.4, 12, "Indexer B"), ("Dracula - Bram Stoker - ENG - PDF", 2.6, 31, "Indexer C"), ("Στόκερ - Δράκουλας (Ελληνικά) PDF", 6.8, 4, "Indexer B"), ("Dracula by Bram Stoker MOBI AZW3", 1.8, 2, "Indexer A"), ("Bram Stoker - Complete Works - EPUB", 24.0, 19, "Indexer C")}
                Dim r As New Release With {.Title = x.Item1, .Size = CLng(x.Item2 * 1048576), .Seeders = x.Item3, .Indexer = x.Item4, .InfoUrl = "https://example.org"}
                r.Match = BookMatcher.Score(New Book With {.Title = "Δράκουλας", .Original = "Dracula", .Authors = New List(Of String) From {"Bram Stoker", "Μπραμ Στόκερ"}}, r.Title)
                If el Then BookMatcher.ReadLanguage(New Book With {.Id = "x", .Title = "Δράκουλας", .Original = "Dracula", .Authors = New List(Of String) From {"Bram Stoker", "Μπραμ Στόκερ"}}, r)
                found.Add(r)
            Next
            found = found.OrderByDescending(Function(r) BookMatcher.Rank(r, wish)).ToList()
            Dim about = If(el, "Ο νεαρός δικηγόρος Τζόναθαν Χάρκερ ταξιδεύει στην Τρανσυλβανία για να βοηθήσει έναν παράξενο κόμη να αγοράσει σπίτι στο Λονδίνο. Σύντομα καταλαβαίνει ότι είναι φυλακισμένος στο κάστρο.", "The young solicitor Jonathan Harker travels to Transylvania to help a strange count buy a house in London. Soon he understands that he is a prisoner in the castle.")
            Dim d = Function(b As Book, s As DownloadState, size As Double, part As Double, file As String) New DownloadItem With {.Id = b.Id, .Book = b, .State = s, .Size = CLng(size * 1048576), .Have = CLng(size * part * 1048576), .Speed = If(s = DownloadState.Loading, 1300000, 0), .Peers = 14, .File = file, .Language = If(file = "a.epub", "en", If(file = "", "", If(el, "el", "en")))}
            Dim made = Function() New Settings With {.BookLanguage = tag, .Downloads = New List(Of DownloadItem) From {
                d(books(4), DownloadState.Loading, 2.1, 0.64, ""), d(books(8), DownloadState.Choosing, 0, 0, ""), d(books(2), DownloadState.Done, 0.8, 1, "a.epub"), d(books(6), DownloadState.Paused, 3.4, 0.3, ""), d(books(3), DownloadState.Done, 1.1, 1, "b.pdf")}}
            For shot = 0 To 4
                Using f As New MainForm(made())
                    f.DemoStart()
                    If shot = 3 Then f.Size = f.MinimumSize
                    f.Show() : Pump(400) : f.Demo(books, found, about)
                    If shot = 1 OrElse shot = 3 Then f.DemoBook(0)
                    If shot = 2 Then f.DemoMine(0)
                    If shot = 4 Then f.DemoPart(0, {"Indexer D", "Indexer E"}, {"Indexer F"})
                    Pump(300) : Snap(f, Path.Combine(dir, {"books-", "book-", "mine-", "small-", "search-"}(shot) & tag & ".png"))
                End Using
            Next
            Using f As New SettingsForm(New Settings With {.SrvUser = "ebookscout", .SrvPass = "example-only"}, Nothing, Sub() Return, Nothing, Sub() Return)
                f.Show() : Pump(300) : Snap(f, Path.Combine(dir, "settings-" & tag & ".png"))
            End Using
            Using f As New ConnectForm("ebookscout://pair?example", "192.168.1.10:9997", Nothing)
                f.Show() : Pump(300) : f.Demo() : Pump(200) : Snap(f, Path.Combine(dir, "connect-" & tag & ".png"))
            End Using
            Using f As New LegalForm()
                f.Show() : Pump(300) : Snap(f, Path.Combine(dir, "legal-" & tag & ".png"))
            End Using
            Using f As New GuideForm(Sub() Return)
                f.Show() : Pump(300) : Snap(f, Path.Combine(dir, "guide-" & tag & ".png"))
            End Using
            Using f As New NetworkForm(New Settings(), Function() Task.CompletedTask)
                f.Show() : Pump(300) : f.Demo() : Pump(200) : Snap(f, Path.Combine(dir, "network-" & tag & ".png"))
            End Using
            Using f As New PickForm(books(8).Title, books.Select(Function(b, i) New BookFile With {.Index = i, .Path = "a/" & b.Display() & If(i Mod 3 = 0, ".pdf", ".epub"), .Size = 700000 + i * 91000}).ToList())
                f.Show() : Pump(300) : Snap(f, Path.Combine(dir, "pick-" & tag & ".png"))
            End Using
        Next
    End Sub

    Private Sub Pump(ms As Integer)
        Dim w = Stopwatch.StartNew()
        While w.ElapsedMilliseconds < ms
            Application.DoEvents() : Thread.Sleep(15)
        End While
    End Sub

    Private Sub Snap(f As Form, file As String)
        f.TopMost = True : f.Activate() : Pump(250)
        Using b As New Bitmap(f.ClientSize.Width, f.ClientSize.Height), g = Graphics.FromImage(b)
            g.CopyFromScreen(f.PointToScreen(Point.Empty), Point.Empty, b.Size)
            b.Save(file, ImageFormat.Png)
        End Using
    End Sub
End Module
