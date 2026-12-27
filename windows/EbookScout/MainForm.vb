Imports System.ComponentModel

''' <summary>The window: books on the left, the page of the chosen book on the right, and My books.</summary>
Partial Public Class MainForm
    Inherits Form

    Private ReadOnly _set As Settings
    Private ReadOnly _down As DownloadManager
    Private ReadOnly grid As New CoverGrid With {.Dock = DockStyle.Fill}
    Private ReadOnly head As New BookHead()
    Private ReadOnly gRes As DataGridView = Ui.Grid()
    Private ReadOnly tFind As TextBox = Ui.Txt(300)
    Private ReadOnly lPage As Label = Ui.Lbl("", size:=17, bold:=True), lWall As Label = Ui.Lbl("", Ui.Dim2, 11), lEmpty As Label = Ui.Lbl("", Ui.Dim2, 10.5F), lStatus As Label = Ui.Lbl("", Ui.Dim2), lNote As Label = Ui.Lbl("", Ui.Tan)
    Private ReadOnly cShelf, cLang As ComboBox
    Private ReadOnly bBooks, bMine, bGuide, bPhone, bNet, bSettings As NavButton
    Private ReadOnly bGet, bWeb, bClose, bDirect As Button
    Private ReadOnly bRead, bHear As NavButton
    Private _audio As Boolean
    Private ReadOnly pMine As ShelfPage
    Private ReadOnly body, pBook, pBooks As TableLayoutPanel
    Private ReadOnly _abouts As New Dictionary(Of String, String)
    Private ReadOnly _found As New Dictionary(Of String, List(Of Release))
    ''' <summary>What the search that runs has so far, only for the open book.</summary>
    Private _part As SearchPart
    ''' <summary>The indexers that gave only an error in the last search of a book.</summary>
    Private ReadOnly _broken As New Dictionary(Of String, List(Of String))
    Private ReadOnly lWait As Label = Ui.Lbl("", Ui.Dim2), lBroken As Label = Ui.Lbl("", Ui.Tan)
    Private _picked, _filling As Boolean
    Private ReadOnly typing As New System.Windows.Forms.Timer With {.Interval = 600}
    Private WithEvents DownTimer As New System.Windows.Forms.Timer With {.Interval = 1000}
    Private _book As Book
    Private _demo, _closing, _wallBusy, _wallEnd, _wallFailed, _getting As Boolean
    Private _run As Integer
    Private _walk As BookWalk
    Private _find As CancellationTokenSource
    Private _findError As String = ""

    Private Shared Function ShelfName(s As String) As String
        Select Case s
            Case "trending" : Return L("Trending now", "Δημοφιλή τώρα")
            Case "greek" : Return L("In Greek", "Στα ελληνικά")
            Case "classics" : Return L("Classics", "Κλασικά")
            Case "crime" : Return L("Crime", "Αστυνομικά")
            Case "thriller" : Return L("Thrillers", "Θρίλερ")
            Case "fantasy" : Return L("Fantasy", "Φαντασίας")
            Case "scifi" : Return L("Science fiction", "Επιστημονικής φαντασίας")
            Case "romance" : Return L("Romance", "Ρομαντικά")
            Case "historical" : Return L("Historical novels", "Ιστορικά μυθιστορήματα")
            Case "horror" : Return L("Horror", "Τρόμου")
            Case "biography" : Return L("Biographies", "Βιογραφίες")
            Case "history" : Return L("History", "Ιστορία")
            Case "science" : Return L("Science", "Επιστήμη")
            Case Else : Return L("For children", "Παιδικά")
        End Select
    End Function

    Public Sub New(s As Settings)
        _set = s
        _down = New DownloadManager(s.Downloads, Path.Combine(Settings.DataDir, "torrents")) With {.Wish = s.Wish()}
        Ui.Dress(Me)
        Text = "EbookScout" : KeyPreview = True
        MinimumSize = New Size(1000, 640) : ClientSize = New Size(1320, 800) : StartPosition = FormStartPosition.CenterScreen

        bBooks = New NavButton(L("Books", "Βιβλία"), ChrW(&HE82D), Sub() ShowPage(False))
        bMine = New NavButton(L("My books", "Τα βιβλία μου"), ChrW(&HE8F1), Sub() ShowPage(True))
        bGuide = New NavButton(L("Add indexers", "Προσθήκη indexers"), ChrW(&HE710), AddressOf GuideClick)
        bPhone = New NavButton(L("Connect phone", "Σύνδεση κινητού"), ChrW(&HE8EA), AddressOf PhoneClick)
        bNet = New NavButton(L("Network", "Δίκτυο"), ChrW(&HE774), AddressOf NetClick)
        bSettings = New NavButton(L("Settings", "Ρυθμίσεις"), ChrW(&HE713), AddressOf SettingsClick)
        bUpdate = Ui.Btn("", AddressOf UpdateClick, True) : bUpdate.Visible = False
        bGet = Ui.Btn(L("Download", "Λήψη"), AddressOf GetClick, True)
        bRead = New NavButton("Ebook", "", Sub() Kind(False), True) With {.Chosen = True} : bHear = New NavButton("Audiobook", "", Sub() Kind(True), True)
        bWeb = Ui.Btn(L("Its web page", "Η ιστοσελίδα του"), Sub() If Chosen IsNot Nothing Then Ui.OpenShell(Chosen.InfoUrl))
        bClose = Ui.Btn("✕", Sub() CloseBook()) : bClose.AccessibleName = L("Close", "Κλείσιμο")
        bDirect = Ui.Btn("", Sub() OpenTyped()) : bDirect.Visible = False : bDirect.Margin = New Padding(0, 0, 8, 10)
        pMine = New ShelfPage(s, _down, AddressOf OpenBook, AddressOf AskWhich) With {.Visible = False}

        cShelf = Ui.Combo(230, Catalog.Shelves.Select(Function(x) ShelfName(x.Name)).ToArray())
        cShelf.SelectedIndex = Math.Max(0, Array.FindIndex(Catalog.Shelves, Function(x) x.Name = s.Shelf)) : cShelf.AccessibleName = L("Shelf", "Ράφι")
        cLang = Ui.Combo(170, L("Any language", "Όλες οι γλώσσες"), L("Greek first", "Πρώτα ελληνικά"), L("English first", "Πρώτα αγγλικά"))
        cLang.SelectedIndex = Array.IndexOf({"", "el", "en"}, s.BookLanguage) : cLang.AccessibleName = L("Language of the books", "Γλώσσα των βιβλίων")
        tFind.PlaceholderText = L("Search by title or writer", "Αναζήτηση με τίτλο ή συγγραφέα") : tFind.AccessibleName = tFind.PlaceholderText

        ' the wall
        pBooks = New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 4, .Padding = New Padding(16, 14, 8, 0), .Margin = New Padding(0)}
        For Each r In {SizeType.AutoSize, SizeType.AutoSize, SizeType.AutoSize, SizeType.Percent}
            pBooks.RowStyles.Add(New RowStyle(r, 100))
        Next
        ' Without this a long heading makes the page wider than its place.
        pBooks.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100)) : lPage.AutoSize = False : lPage.AutoEllipsis = True : lPage.Dock = DockStyle.Fill : lPage.Height = lPage.PreferredHeight
        Dim host As New Panel With {.Dock = DockStyle.Fill, .Margin = New Padding(0)}
        lWall.AutoSize = False : lWall.Dock = DockStyle.Fill : lWall.TextAlign = ContentAlignment.MiddleCenter : lWall.Padding = New Padding(40)
        host.Controls.Add(lWall) : host.Controls.Add(grid)
        cShelf.Margin = New Padding(0, 2, 8, 10) : cLang.Margin = New Padding(0, 2, 8, 10)
        pBooks.Controls.Add(New RoundBox(tFind) With {.Dock = DockStyle.Fill, .Margin = New Padding(0, 0, 8, 10)}, 0, 0)
        pBooks.Controls.Add(Ui.Flow(cShelf, cLang, bDirect), 0, 1)
        lPage.Margin = New Padding(0, 0, 0, 8) : pBooks.Controls.Add(lPage, 0, 2) : pBooks.Controls.Add(host, 0, 3)

        ' the page of a book
        Ui.Col(gRes, L("Release", "Έκδοση"), 100) : Ui.Col(gRes, L("Format", "Μορφή"), 0) : Ui.Col(gRes, L("Language", "Γλώσσα"), 0) : Ui.Col(gRes, L("Size", "Μέγεθος"), 0, True) : Ui.Col(gRes, "Seeds", 0, True) : Ui.Col(gRes, "Indexer", 0)
        pBook = New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 7, .Padding = New Padding(8, 14, 16, 0), .Margin = New Padding(0), .Visible = False}
        For Each r In {SizeType.AutoSize, SizeType.AutoSize, SizeType.AutoSize, SizeType.Percent, SizeType.AutoSize, SizeType.AutoSize, SizeType.AutoSize}
            pBook.RowStyles.Add(New RowStyle(r, 100))
        Next
        pBook.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        head.Controls.Add(bClose)
        AddHandler head.Resize, Sub() bClose.Location = New Point(head.Width - bClose.Width - Look.Px(Me, 8), Look.Px(Me, 8))
        Dim host2 As New Panel With {.Dock = DockStyle.Fill, .Margin = New Padding(0, 0, 0, 10), .BackColor = Ui.Panel}
        lEmpty.AutoSize = False : lEmpty.Dock = DockStyle.Fill : lEmpty.TextAlign = ContentAlignment.MiddleCenter : lEmpty.BackColor = Ui.Panel : lEmpty.Padding = New Padding(30)
        host2.Controls.Add(lEmpty) : host2.Controls.Add(gRes)
        pBook.Controls.Add(head, 0, 0) : pBook.Controls.Add(Ui.Flow(bRead, bHear), 0, 1) : pBook.Controls.Add(lNote, 0, 2) : pBook.Controls.Add(host2, 0, 3)
        pBook.Controls.Add(lWait, 0, 4) : pBook.Controls.Add(lBroken, 0, 5) : pBook.Controls.Add(Ui.Flow(bGet, bWeb), 0, 6)
        lNote.Text = L("No Greek release was found on your indexers. These are most likely in another language.", "Δεν βρέθηκε ελληνική έκδοση στους indexers σου. Αυτές είναι μάλλον σε άλλη γλώσσα.")
        lNote.Visible = False : lWait.Visible = False : lBroken.Visible = False
        AddHandler pBook.Resize, Sub()
                                     For Each x In {lNote, lWait, lBroken}
                                         x.MaximumSize = New Size(Math.Max(100, pBook.Width - Look.Px(Me, 30)), 0)
                                     Next
                                 End Sub

        body = New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 2, .RowCount = 1, .Margin = New Padding(0)}
        body.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100)) : body.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 0))
        body.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        body.Controls.Add(pBooks, 0, 0) : body.Controls.Add(pBook, 1, 0)

        Dim pages As New Panel With {.Dock = DockStyle.Fill, .Margin = New Padding(0)}
        pages.Controls.Add(body) : pages.Controls.Add(pMine)
        Dim foot = Ui.Flow(lStatus) : foot.WrapContents = False : foot.Padding = New Padding(16, 0, 14, 6)
        Dim page As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 2, .Margin = New Padding(0)}
        page.RowStyles.Add(New RowStyle(SizeType.Percent, 100)) : page.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        page.Controls.Add(pages, 0, 0) : page.Controls.Add(foot, 0, 1)
        Dim root As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 2, .RowCount = 1}
        root.ColumnStyles.Add(New ColumnStyle(SizeType.Absolute, 212)) : root.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        root.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        root.Controls.Add(SideMenu(), 0, 0) : root.Controls.Add(page, 1, 0)
        Controls.Add(root)

        grid.Badge = Function(b)
                         Dim d = If(_down.Find(b), _down.Find(b, True))
                         If d Is Nothing Then Return If(b.InGreek AndAlso _set.BookLanguage = "el" AndAlso Not TextTools.HasGreek(b.Title), L("Also in Greek", "Και στα ελληνικά"), "")
                         Return If(d.State = DownloadState.Done, L("Ready", "Έτοιμο"), If(d.State = DownloadState.Paused, L("Paused", "Σε παύση"), If(d.State = DownloadState.Choosing, L("Choose", "Διάλεξε"), L("On its way", "Κατεβαίνει"))))
                     End Function
        AddHandler grid.Picked, Sub(b) ShowBook(b)
        AddHandler grid.NeedMore, Async Sub() Await LoadWallAsync(False)
        AddHandler typing.Tick, Async Sub()
                                    typing.Stop() : Await LoadWallAsync(True)
                                End Sub
        AddHandler tFind.TextChanged, Sub()
                                          typing.Stop()
                                          If Not _demo Then typing.Start()
                                      End Sub
        AddHandler tFind.KeyDown, Async Sub(o, e)
                                      If e.KeyCode <> Keys.Enter Then Return
                                      e.SuppressKeyPress = True : typing.Stop() : Await LoadWallAsync(True)
                                  End Sub
        AddHandler cShelf.SelectedIndexChanged, Async Sub()
                                                    _set.Shelf = Catalog.Shelves(cShelf.SelectedIndex).Name
                                                    If tFind.Text <> "" Then tFind.Text = "" : typing.Stop()
                                                    Await LoadWallAsync(True)
                                                End Sub
        AddHandler cLang.SelectedIndexChanged, Async Sub()
                                                   _set.BookLanguage = {"", "el", "en"}(cLang.SelectedIndex)
                                                   WishChanged()
                                                   _found.Clear() ' another language asks other questions
                                                   Await LoadWallAsync(True)
                                               End Sub
        ' In a narrow window the name of the release needs the room.
        AddHandler gRes.Resize, Sub()
                                    gRes.Columns(3).Visible = gRes.Width > Look.Px(Me, 440) : gRes.Columns(5).Visible = gRes.Width > Look.Px(Me, 520)
                                End Sub
        AddHandler gRes.SelectionChanged, Sub()
                                              If _filling Then Return
                                              _picked = True : Buttons()
                                          End Sub
        AddHandler gRes.CellMouseDown, Sub(o, e) If e.RowIndex >= 0 Then _picked = True
        AddHandler gRes.CellDoubleClick, Sub(o, e) If e.RowIndex >= 0 Then GetClick(o, e)
        AddHandler KeyDown, Sub(o, e)
                                If e.KeyCode = Keys.Escape AndAlso _book IsNot Nothing AndAlso Not pMine.Visible Then CloseBook()
                                If e.KeyCode = Keys.F5 AndAlso _book IsNot Nothing Then _found.Remove(FoundKey(_book)) : FindReleases()
                                If e.Control AndAlso e.KeyCode = Keys.F Then ShowPage(False) : tFind.Focus() : tFind.SelectAll()
                            End Sub
        AddHandler _down.Changed, Sub() If Not _closing AndAlso Not _demo Then SaveNow()
        AddHandler _down.Finished, Sub(d) Done(d)
        AddHandler _down.Asks, Sub(d) BeginInvoke(Sub() AskWhich(d))
        AddHandler lVersion.LinkClicked, AddressOf VersionClick
        ShowPage(False) : Buttons() : ActiveControl = grid
    End Sub

    Private Function SideMenu() As TableLayoutPanel
        Dim pic As New PictureBox With {.Image = Ui.Picture(), .SizeMode = PictureBoxSizeMode.Zoom, .Size = New Size(44, 44), .Margin = New Padding(2, 0, 6, 0)}
        Dim name = Ui.Lbl("EbookScout", size:=13, bold:=True) : name.Margin = New Padding(0, 9, 0, 0)
        Dim top = Ui.Flow(pic, name) : top.WrapContents = False : top.Margin = New Padding(0, 0, 0, 16)
        For Each x In {lConn, lNet}
            x.MaximumSize = New Size(184, 0) : x.Font = New Font("Segoe UI", 8.75F) : x.Margin = New Padding(6, 6, 0, 0)
        Next
        lVersion.Margin = New Padding(3, 8, 0, 0) : lVersion.Font = lConn.Font : bUpdate.Margin = New Padding(4, 8, 0, 0)
        Dim t = Ui.Stack(top, bBooks, bMine, New Panel With {.Height = 1, .Dock = DockStyle.Fill, .Margin = New Padding(0)}, bGuide, bPhone, bNet, bSettings, lConn, lNet, bUpdate, lVersion)
        t.AutoSize = False : t.BackColor = Ui.Panel : t.Padding = New Padding(10, 16, 10, 12)
        t.RowStyles(3) = New RowStyle(SizeType.Percent, 100)
        Return t
    End Function

    Private Sub ShowPage(mine As Boolean)
        body.Visible = Not mine : pMine.Visible = mine
        bBooks.Chosen = Not mine : bMine.Chosen = mine
        If mine Then pMine.Fill()
    End Sub

    Private Sub Say(t As String, Optional bad As Boolean = False)
        lStatus.ForeColor = If(bad, Ui.Bad, Ui.Dim2) : lStatus.Text = t
        DebugLog.Write(If(bad, "told, error", "told"), t)
    End Sub

    ' ---- the wall

    Private Async Function LoadWallAsync(fresh As Boolean) As Task
        If _demo OrElse _closing OrElse (Not fresh AndAlso (_wallBusy OrElse _wallEnd)) Then Return
        If fresh Then _run += 1 : _wallEnd = False : _walk = New BookWalk(tFind.Text.Trim(), _set.Shelf, _set.BookLanguage) : grid.Clear() : CloseBook()
        Dim mine = _run, text = tFind.Text.Trim(), walk = _walk
        _wallBusy = True
        NameWall(text)
        ' The shelf of last time is there at once, and changes places with the new one when that comes.
        Dim key = _set.Shelf & "-" & _set.BookLanguage, old = fresh AndAlso text = ""
        If old Then grid.Add(Catalog.OldShelf(key)) : Covers.Ahead(grid.Items) : grid.Visible = grid.Items.Count > 0 : lWall.Visible = Not grid.Visible
        If grid.Items.Count = 0 Then lWall.Text = L("Loading…", "Φόρτωση…") : lWall.Visible = True : grid.Visible = False
        Dim problem = ""
        Try
            Dim l1 = Await walk.NextAsync(CancellationToken.None)
            If mine <> _run OrElse _closing Then Return
            _wallEnd = walk.Ended
            If old Then
                Catalog.KeepShelf(key, l1)
                ' Nothing jumps when it is the same, or when somebody already opened a book.
                If _book IsNot Nothing Then
                    grid.Add(l1)
                ElseIf Not grid.Items.Select(Function(b) b.Id).SequenceEqual(l1.Take(Catalog.PageSize).Select(Function(b) b.Id)) Then
                    grid.Clear() : grid.Add(l1)
                Else
                    grid.Add(l1)
                End If
            Else
                grid.Add(l1)
            End If
            Covers.Ahead(l1)
        Catch ex As Exception When TypeOf ex Is Net.Http.HttpRequestException OrElse TypeOf ex Is OperationCanceledException OrElse TypeOf ex Is Text.Json.JsonException
            If mine <> _run OrElse _closing Then Return
            problem = L("Open Library does not answer. It is tried again by itself in half a minute.", "Το Open Library δεν απαντά. Γίνεται νέα προσπάθεια μόνη της σε μισό λεπτό.")
            DebugLog.Write("catalogue", ex.Message)
        Finally
            If mine = _run Then _wallBusy = False
        End Try
        ' The shelf of last time can stand there although nothing new came: that is tried again too.
        If fresh OrElse problem = "" Then _wallFailed = problem <> ""
        lWall.Text = If(problem <> "", problem, If(text <> "", L("The catalogue does not know this book. It may still be on your indexers: press the button above.", "Ο κατάλογος δεν ξέρει αυτό το βιβλίο. Μπορεί να το έχουν οι indexers σου: πάτησε το κουμπί από πάνω."), L("No books here.", "Κανένα βιβλίο εδώ.")))
        lWall.Visible = grid.Items.Count = 0 : grid.Visible = grid.Items.Count > 0
    End Function

    Private Sub NameWall(text As String)
        lPage.Text = If(text <> "", L("Results", "Αποτελέσματα"), ShelfName(_set.Shelf)) & If(_set.BookLanguage = "" OrElse (text = "" AndAlso _set.Shelf = "greek"), "", If(_set.BookLanguage = "el", L(" · Greek first", " · πρώτα ελληνικά"), L(" · English first", " · πρώτα αγγλικά")))
        bDirect.Visible = text <> ""
        bDirect.Text = L("Search my indexers for exactly this", "Ψάξε ακριβώς αυτό στους indexers")
    End Sub

    ''' <summary>Many books, Greek ones above all, are not in the catalogue. Then the typed words are the book.</summary>
    Private Sub OpenTyped()
        If tFind.Text.Trim() <> "" Then grid.Choose(-1) : ShowBook(New Book With {.Title = tFind.Text.Trim()})
    End Sub

    ' ---- the page of a book

    Private Async Sub ShowBook(b As Book)
        _book = b
        Dim about = ""
        _abouts.TryGetValue(b.Key(), about)
        head.SetBook(b, If(about, ""))
        If Not pBook.Visible Then
            body.SuspendLayout()
            body.ColumnStyles(0).Width = 45 : body.ColumnStyles(1).Width = 55 : pBook.Visible = True
            body.ResumeLayout() : grid.Reveal()
        End If
        FindReleases()
        If _demo OrElse b.Id = "" OrElse about IsNot Nothing Then Return
        Try
            about = Await Catalog.AboutAsync(b.Id, CancellationToken.None)
            _abouts(b.Key()) = about
            If _book Is b AndAlso Not _closing Then head.SetBook(b, about)
        Catch ex As Exception When TypeOf ex Is Net.Http.HttpRequestException OrElse TypeOf ex Is OperationCanceledException OrElse TypeOf ex Is Text.Json.JsonException
        End Try
    End Sub

    Private Sub CloseBook()
        If _book Is Nothing Then Return
        _book = Nothing : _find?.Cancel()
        pBook.Visible = False : body.ColumnStyles(0).Width = 100 : body.ColumnStyles(1).Width = 0
        grid.Choose(-1)
    End Sub

    Private Function FoundKey(b As Book) As String
        Return b.Key() & If(_audio, "+audio", "")
    End Function

    ''' <summary>To read or to listen to.</summary>
    Private Sub Kind(audio As Boolean)
        If _audio = audio Then Return
        _audio = audio : bRead.Chosen = Not audio : bHear.Chosen = audio
        FindReleases()
    End Sub

    ''' <summary>Asks the indexers for the open book. It waits a moment, so that going quickly through many covers asks only for the last one.</summary>
    Private Async Sub FindReleases()
        _find?.Cancel() : _find = Nothing : _findError = "" : _part = Nothing : _picked = False
        Dim b = _book, c = _client
        FillReleases()
        If _demo OrElse b Is Nothing OrElse c Is Nothing OrElse _found.ContainsKey(FoundKey(b)) Then Return
        Dim cts As New CancellationTokenSource(), key = FoundKey(b), audio = _audio
        _find = cts
        Try
            Await Task.Delay(400, cts.Token)
            Dim l1 = Await c.SearchAsync(b, _set.Wish(), cts.Token, audio, New Progress(Of SearchPart)(Sub(p) If _find Is cts AndAlso _book Is b AndAlso Not _closing Then ShowPart(key, p)))
            If cts.IsCancellationRequested OrElse _closing Then Return
            _found(key) = l1
        Catch ex As Exception When cts.IsCancellationRequested
        Catch ex As Exception
            If Not _closing Then _findError = Ui.Explain(ex) : DebugLog.Write("search", ex.Message)
        Finally
            ' A search that was given up must not touch the page of the next book.
            If _find Is cts Then
                _find = Nothing : _part = Nothing
                If _book Is b AndAlso Not _closing Then FillReleases()
            End If
            cts.Dispose()
        End Try
    End Sub

    ''' <summary>What has come so far, while slower indexers are still being asked.</summary>
    Private Sub ShowPart(key As String, p As SearchPart)
        Dim more = _part Is Nothing OrElse p.List.Count <> _part.List.Count OrElse Not p.List.SequenceEqual(_part.List)
        _part = p : _broken(key) = p.Broken
        If more Then FillReleases() Else Waiting()
    End Sub

    ''' <summary>Below the list, so that nothing in it moves when a line comes or goes.</summary>
    Private Sub Waiting()
        Dim bad As List(Of String) = Nothing
        If _book IsNot Nothing Then _broken.TryGetValue(FoundKey(_book), bad)
        Dim few = Function(names As List(Of String)) String.Join(", ", names.Take(3)) & If(names.Count > 3, " +" & names.Count - 3, "")
        lWait.Text = If(_part Is Nothing OrElse _part.Waiting.Count = 0, "", L("Waiting for: ", "Αναμονή για: ") & few(_part.Waiting))
        lBroken.Text = If(bad Is Nothing OrElse bad.Count = 0, "", L("Not working now: ", "Δεν λειτουργούν τώρα: ") & few(bad))
        lWait.Visible = lWait.Text <> "" : lBroken.Visible = lBroken.Text <> ""
    End Sub

    ''' <summary>Fills the list again. What the person has chosen stays chosen, and the list stays where it was scrolled to.</summary>
    Private Sub FillReleases()
        Dim mine = If(_picked, Chosen, Nothing), top As Release = Nothing, at = gRes.FirstDisplayedScrollingRowIndex
        If at > 0 Then top = TryCast(gRes.Rows(at).Tag, Release)
        _filling = True
        Try
            FillRows()
            Dim rowOf = Function(r As Release) If(r Is Nothing, Nothing, gRes.Rows.Cast(Of DataGridViewRow)().FirstOrDefault(Function(x) DirectCast(x.Tag, Release).Guid = r.Guid AndAlso DirectCast(x.Tag, Release).IndexerId = r.IndexerId AndAlso DirectCast(x.Tag, Release).Title = r.Title))
            Dim same = rowOf(mine), first1 = rowOf(top)
            If same IsNot Nothing Then gRes.CurrentCell = same.Cells(0)
            If first1 IsNot Nothing AndAlso gRes.Visible Then gRes.FirstDisplayedScrollingRowIndex = first1.Index
        Finally
            _filling = False
        End Try
        Buttons() : Waiting()
    End Sub

    Private Sub FillRows()
        gRes.Rows.Clear()
        If _book Is Nothing Then Return
        Dim all As List(Of Release) = Nothing, have = _found.TryGetValue(FoundKey(_book), all)
        If Not have Then all = _part?.List
        If all IsNot Nothing Then
            For Each r In all.Where(Function(x) x.Match > 0)
                Dim row = gRes.Rows(gRes.Rows.Add(r.Title & If(r.IsPack, L("  (collection)", "  (συλλογή)"), ""), If(r.Format = "", "–", r.Format), LanguageOf(r), TextTools.FormatSize(r.Size), r.Seeders.ToString(), r.Indexer))
                row.Tag = r
                If r.Match < 2 Then row.DefaultCellStyle.ForeColor = Ui.Dim2
                If r.Language <> "" Then row.Cells(2).Style.ForeColor = If(r.Language = "el", Ui.Good, If(WantsGreek(_book), Ui.Tan, If(r.Match < 2, Ui.Dim2, Ui.Fore)))
                row.Cells(4).Style.ForeColor = If(r.Seeders >= 3, Ui.Good, If(r.Seeders = 0, Ui.Bad, Ui.Tan))
            Next
        End If
        ' Said before anything is downloaded, but only when all have answered: a Greek one may still come.
        Dim shown = If(have, all.Where(Function(x) x.Match > 0).ToList(), New List(Of Release))
        lNote.Visible = shown.Count > 0 AndAlso WantsGreek(_book) AndAlso Not shown.Any(Function(x) x.Language = "el")
        gRes.Visible = gRes.Rows.Count > 0 : lEmpty.Visible = gRes.Rows.Count = 0
        lEmpty.Text = If(have, If(_audio, L("None of your indexers has this audiobook.", "Κανένας indexer σου δεν έχει αυτό το audiobook."), L("None of your indexers has this book.", "Κανένας indexer σου δεν έχει αυτό το βιβλίο.")) & vbCrLf & vbCrLf & L("More indexers with books find more.", "Με περισσότερους indexers βιβλίων βρίσκεις περισσότερα."),
            If(_findError <> "", _findError & vbCrLf & vbCrLf & L("Press F5 to try again.", "Πάτησε F5 για νέα προσπάθεια."),
            If(_client Is Nothing, L("Waiting for Prowlarr. The search starts by itself.", "Αναμονή για το Prowlarr. Η αναζήτηση ξεκινά μόνη της."),
            If(_noIndexers, L("Add indexers first, so that there is somewhere to search. Press Add indexers on the left.", "Πρόσθεσε πρώτα indexers, για να υπάρχει πού να ψάξει. Πάτησε «Προσθήκη indexers» αριστερά."), L("Searching your indexers…", "Αναζήτηση στους indexers σου…")))))
    End Sub

    Private Shared Function LanguageOf(r As Release) As String
        If r.Language = "" Then Return "–"
        If Not r.LanguageGuessed Then Return Ui.LanguageText(r.Language)
        Return If(r.Language = "el", L("Probably Greek", "Μάλλον ελληνικά"), L("Probably English", "Μάλλον αγγλικά"))
    End Function

    ''' <summary>The reader wants this book in Greek: chosen above the wall, or opened by its Greek title.</summary>
    Private Function WantsGreek(b As Book) As Boolean
        Return _set.BookLanguage = "el" OrElse TextTools.HasGreek(b.Title)
    End Function

    Private ReadOnly Property Chosen As Release
        Get
            Return TryCast(gRes.CurrentRow?.Tag, Release)
        End Get
    End Property

    Private Sub Buttons()
        Dim r = Chosen, d = If(_book Is Nothing, Nothing, Kept(_book))
        Dim foreign = d Is Nothing AndAlso r IsNot Nothing AndAlso WantsGreek(_book) AndAlso r.Language <> "el" AndAlso r.Language <> ""
        bGet.Text = If(foreign, If(r.Language = "en", If(r.LanguageGuessed, L("Download (probably English)", "Λήψη (μάλλον αγγλικά)"), L("Download (English)", "Λήψη (αγγλικά)")), L("Download (not Greek)", "Λήψη (όχι ελληνικά)")), If(d Is Nothing, L("Download", "Λήψη"), If(d.State = DownloadState.Done, If(_audio, L("Listen", "Ακρόαση"), L("Read", "Διάβασμα")), L("In My books", "Στα βιβλία μου"))))
        bGet.Enabled = d IsNot Nothing OrElse (r IsNot Nothing AndAlso (_demo OrElse _client IsNot Nothing) AndAlso Not _getting)
        bWeb.Enabled = r IsNot Nothing AndAlso r.InfoUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase)
    End Sub

    ''' <summary>The download of this book. One that turned out to be in another language does not stand in the way of a Greek one.</summary>
    Private Function Kept(b As Book) As DownloadItem
        Dim d = _down.Find(b, _audio)
        Return If(d IsNot Nothing AndAlso d.State = DownloadState.Done AndAlso ShelfPage.IsForeign(d), Nothing, d)
    End Function

    Private Sub WishChanged()
        _down.Wish = _set.Wish()
        For Each l1 In _found.Values
            l1.Sort(Function(a, b) BookMatcher.Rank(b, _set.Wish()).CompareTo(BookMatcher.Rank(a, _set.Wish())))
        Next
        If _book IsNot Nothing Then FillReleases()
        SaveNow()
    End Sub

    ' ---- downloads

    ''' <summary>Said once: how torrents work when no VPN is chosen.</summary>
    Private Function Agreed() As Boolean
        If _set.Net <> NetMode.Direct OrElse _set.NoticeSeen Then Return True
        Dim t = L("Torrents connect this computer straight to other people. They can see your IP address, and parts of the book are sent to them. To hide it, choose your VPN or a WireGuard configuration in Network. Take only what you have the right to.",
                  "Με τα torrent ο υπολογιστής συνδέεται απευθείας με άλλους. Βλέπουν τη διεύθυνση IP σου και τους στέλνονται κομμάτια του βιβλίου. Για να κρύβεται, διάλεξε το VPN σου ή ρύθμιση WireGuard στο «Δίκτυο». Παίρνε μόνο ό,τι έχεις δικαίωμα.")
        If MessageBox.Show(Me, t & vbCrLf & vbCrLf & L("Continue?", "Συνέχεια;"), "EbookScout", MessageBoxButtons.YesNo, MessageBoxIcon.Information) <> DialogResult.Yes Then Return False
        _set.NoticeSeen = True
        Return True
    End Function

    Private Async Sub GetClick(o As Object, e As EventArgs)
        Dim b = _book, r = Chosen, c = _client
        If b Is Nothing Then Return
        Dim have = Kept(b)
        If have IsNot Nothing Then
            If have.State = DownloadState.Done Then OpenBook(have) Else ShowPage(True)
            Return
        End If
        If r Is Nothing OrElse c Is Nothing OrElse _getting OrElse Not Agreed() Then Return
        _getting = True : Buttons() : Say(L("One moment…", "Μια στιγμή…"))
        Try
            Dim t = Await c.ResolveAsync(r, CancellationToken.None)
            If _closing Then Return
            _down.Add(b, r.Title, t, _set.Folder(), r.Audio)
            Say(L("On its way: ", "Κατεβαίνει: ") & b.Display())
        Catch ex As Exception
            If Not _closing Then Say(Ui.Explain(ex), True)
        Finally
            _getting = False
            If Not _closing Then Buttons() : grid.Invalidate()
        End Try
    End Sub

    Private Async Sub DownTimer_Tick(o As Object, e As EventArgs) Handles DownTimer.Tick
        If _closing OrElse _demo Then Return
        Await _down.TickAsync()
        If _closing Then Return
        Dim n = _down.ActiveCount, t = L("My books", "Τα βιβλία μου") & If(n = 0, "", $" ({n})")
        If bMine.Text <> t Then bMine.Text = t : Buttons() : grid.Invalidate()
        If n > 0 Then Ui.StayAwake(False)
        If pMine.Visible Then pMine.Fill()
    End Sub

    Private Sub Done(d As DownloadItem)
        If ShelfPage.IsForeign(d) Then
            Say(L("Ready, but it is not in Greek: ", "Έτοιμο, αλλά δεν είναι στα ελληνικά: ") & d.Book.Display(), True)
        Else
            Say(If(d.Audio, L("Ready to listen: ", "Έτοιμο για ακρόαση: "), L("Ready to read: ", "Έτοιμο για διάβασμα: ")) & d.Book.Display())
        End If
        Buttons() : grid.Invalidate()
    End Sub

    Private _asking As Boolean

    Private Async Sub AskWhich(d As DownloadItem)
        If _asking OrElse _closing OrElse d.State <> DownloadState.Choosing OrElse d.Books.Count = 0 Then Return
        _asking = True
        Try
            Using f As New PickForm(d.Book.Title, d.Books)
                If f.ShowDialog(Me) = DialogResult.OK AndAlso f.Chosen IsNot Nothing Then Await _down.TakeAsync(d, f.Chosen)
            End Using
        Finally
            _asking = False
        End Try
    End Sub

    ''' <summary>In the program that Windows has for this kind of book.</summary>
    Private Sub OpenBook(d As DownloadItem)
        If Not File.Exists(d.File) Then ShelfPage.Gone(Me, d.File) : Return
        If DownloadManager.IsProtected(d.File) Then
            MessageBox.Show(Me, L("This book has copy protection (DRM). It opens only in the program of the shop that sold it.", "Αυτό το βιβλίο έχει προστασία αντιγραφής (DRM). Ανοίγει μόνο στο πρόγραμμα του καταστήματος που το πούλησε."), "EbookScout", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        If d.Audio Then
            Try
                Ui.OpenShell(d.File)
            Catch ex As Win32Exception
                MessageBox.Show(Me, L("Windows has no program for this kind of sound yet. Install a player, for example VLC, and try again.", "Τα Windows δεν έχουν ακόμα πρόγραμμα για αυτό το είδος ήχου. Εγκατάστησε έναν player, π.χ. VLC, και δοκίμασε ξανά."), "EbookScout", MessageBoxButtons.OK, MessageBoxIcon.Information)
            End Try
            Return
        End If
        Try
            Ui.OpenShell(d.File)
        Catch ex As Win32Exception
            MessageBox.Show(Me, L($"Windows has no program for {d.Format} files yet. Install a reader, for example SumatraPDF or calibre, and try again.", $"Τα Windows δεν έχουν ακόμα πρόγραμμα για αρχεία {d.Format}. Εγκατάστησε έναν αναγνώστη, π.χ. SumatraPDF ή calibre, και δοκίμασε ξανά."), "EbookScout", MessageBoxButtons.OK, MessageBoxIcon.Information)
        End Try
    End Sub

    Private Sub SaveNow()
        If _demo Then Return
        Try
            _set.Save()
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            Say(L("Could not save. Put EbookScout in a folder you can write to. ", "Δεν έγινε αποθήκευση. Βάλε το EbookScout σε φάκελο όπου μπορείς να γράψεις. ") & ex.Message, True)
        End Try
    End Sub

    ' ---- pictures for the README, with old books and no network

    Friend Sub Demo(books As List(Of Book), releases As List(Of Release), about As String)
        _demo = True : Covers.Offline = True
        lWall.Visible = False : NameWall("") : grid.Visible = True : grid.Add(books)
        lConn.ForeColor = Ui.Good : lConn.Text = "Prowlarr 3.2.1.5871 · 6 indexers"
        lNet.ForeColor = Ui.Good : lNet.Text = "WireGuard" & L(": on, everything goes through it", ": ενεργό, όλα περνούν από εδώ")
        For Each b In books
            _found(b.Key()) = releases : _abouts(b.Key()) = about
        Next
        pMine.FolderText = "D:\Books"
    End Sub

    Friend Sub DemoStart()
        _demo = True
    End Sub

    Friend Sub DemoBook(i As Integer)
        grid.Choose(i)
    End Sub

    ''' <summary>A search that still runs. Also checks that a chosen release stays chosen when more of them come.</summary>
    Friend Sub DemoPart(i As Integer, waiting As String(), broken As String())
        grid.Choose(i)
        Dim key = FoundKey(_book), all = _found(key), few = all.Where(Function(r) r.Match > 0).Skip(1).Take(2).ToList()
        _found.Remove(key)
        ShowPart(key, New SearchPart(few, waiting, broken))
        If lNote.Visible Then Throw New InvalidOperationException("The note about the language came too early.")
        gRes.CurrentCell = gRes.Rows(1).Cells(0)
        Dim mine = Chosen
        ShowPart(key, New SearchPart(all.Where(Function(r) r.Match > 0).Take(4).ToList(), waiting, broken))
        If Chosen IsNot mine Then Throw New InvalidOperationException("The chosen release changed.")
    End Sub

    Friend Sub DemoMine(i As Integer)
        ShowPage(True) : pMine.Choose(i)
    End Sub
End Class
