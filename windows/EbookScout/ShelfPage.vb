Imports System.ComponentModel

''' <summary>My books: what is ready to read, and what comes down.</summary>
Public Class ShelfPage
    Inherits TableLayoutPanel

    Private ReadOnly _set As Settings
    Private ReadOnly _man As DownloadManager
    Private ReadOnly _open As Action(Of DownloadItem), _choose As Action(Of DownloadItem)
    Private ReadOnly rows As New ShelfList With {.Dock = DockStyle.Fill}
    Private ReadOnly bOpen, bFolder, bPause, bRemove, bWhere As Button
    Private ReadOnly lWhere As Label = Ui.Lbl("", Ui.Dim2), lNone As Label = Ui.Lbl("", Ui.Dim2, 11)

    <Browsable(False), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)>
    Public Property FolderText As String = ""

    Public Sub New(s As Settings, man As DownloadManager, open As Action(Of DownloadItem), choose As Action(Of DownloadItem))
        _set = s : _man = man : _open = open : _choose = choose
        bOpen = Ui.Btn("", Sub() Go(), True)
        bPause = Ui.Btn("", AddressOf PauseClick)
        bFolder = Ui.Btn(L("Show in folder", "Εμφάνιση στον φάκελο"), AddressOf FolderClick)
        bRemove = Ui.Btn(L("Remove…", "Αφαίρεση…"), AddressOf RemoveClick)
        bWhere = Ui.Btn(L("Change folder…", "Αλλαγή φακέλου…"), AddressOf WhereClick)
        AddHandler rows.Changed, Sub() Buttons()
        AddHandler rows.DoubleClick, Sub() Go()
        lNone.Text = L("No books yet. Find one in Books and press Download.", "Κανένα βιβλίο ακόμα. Βρες ένα στα «Βιβλία» και πάτησε «Λήψη».")
        lNone.AutoSize = False : lNone.Dock = DockStyle.Fill : lNone.TextAlign = ContentAlignment.MiddleCenter
        Dim host As New Panel With {.Dock = DockStyle.Fill, .Margin = New Padding(0, 0, 0, 10)}
        host.Controls.Add(lNone) : host.Controls.Add(rows)
        Dock = DockStyle.Fill : ColumnCount = 1 : RowCount = 4 : Padding = New Padding(16, 14, 16, 0) : Margin = New Padding(0)
        For Each r In {SizeType.AutoSize, SizeType.Percent, SizeType.AutoSize, SizeType.AutoSize}
            RowStyles.Add(New RowStyle(r, 100))
        Next
        Dim head = Ui.Lbl(L("My books", "Τα βιβλία μου"), size:=17, bold:=True) : head.Margin = New Padding(0, 0, 0, 10)
        lWhere.Margin = New Padding(0, 9, 0, 0)
        Controls.Add(head, 0, 0) : Controls.Add(host, 0, 1)
        Controls.Add(Ui.Flow(bOpen, bPause, bFolder, bRemove), 0, 2) : Controls.Add(Ui.Flow(bWhere, lWhere), 0, 3)
        Fill()
    End Sub

    Public Shared Function StateText(d As DownloadItem) As String
        Select Case d.State
            Case DownloadState.Waiting : Return L("Waiting its turn", "Περιμένει τη σειρά του")
            Case DownloadState.Finding : Return L("Looking for sources…", "Αναζήτηση πηγών…")
            Case DownloadState.Choosing : Return L("Many books in this torrent. Choose which one.", "Πολλά βιβλία σε αυτό το torrent. Διάλεξε ποιο.")
            Case DownloadState.Paused : Return L("Paused", "Σε παύση") & If(d.Percent > 0, $" · {d.Percent}%", "")
            Case DownloadState.Failed : Return Ui.Explain(New NetException(d.ErrorCode, d.ErrorText))
            Case DownloadState.Done : Return If(d.Audio, L("Audiobook, ready", "Audiobook, έτοιμο"), L("Ready", "Έτοιμο")) & If(d.Format = "", "", " · " & d.Format) & If(Ui.LanguageText(d.Language) = "", "", " · " & Ui.LanguageText(d.Language))
        End Select
        Return If(d.Audio, "Audiobook · ", "") & $"{d.Percent}% · " & If(d.Speed > 0, TextTools.FormatSize(d.Speed) & "/s", L("no data right now", "χωρίς δεδομένα τώρα")) & " · " & d.Peers & L(" peers", " συνδέσεις")
    End Function

    ''' <summary>It was opened by its Greek title, and what came is in another language.</summary>
    Public Shared Function IsForeign(d As DownloadItem) As Boolean
        Return TextTools.HasGreek(d.Book.Title) AndAlso (d.Language = "en" OrElse d.Language = "other")
    End Function

    Public Sub Fill()
        If IsDisposed Then Return
        rows.SetAll(_man.Items)
        rows.Visible = _man.Items.Count > 0 : lNone.Visible = _man.Items.Count = 0
        lWhere.Text = If(FolderText <> "", FolderText, _set.Folder())
        Buttons()
    End Sub

    Private Sub Buttons()
        Dim d = rows.Chosen
        bOpen.Text = If(d IsNot Nothing AndAlso d.State = DownloadState.Choosing, L("Choose the book…", "Επιλογή βιβλίου…"), If(d IsNot Nothing AndAlso d.Audio, L("Listen", "Ακρόαση"), L("Read", "Διάβασμα")))
        bOpen.Enabled = d IsNot Nothing AndAlso (d.State = DownloadState.Done OrElse d.State = DownloadState.Choosing)
        bFolder.Enabled = d IsNot Nothing AndAlso d.State = DownloadState.Done
        bRemove.Enabled = d IsNot Nothing
        bPause.Visible = d IsNot Nothing AndAlso d.State <> DownloadState.Done
        bPause.Text = If(d Is Nothing, "", If(d.State = DownloadState.Failed, L("Try again", "Νέα προσπάθεια"), If(d.State = DownloadState.Paused, L("Continue", "Συνέχεια"), L("Pause", "Παύση"))))
    End Sub

    Private Sub Go()
        Dim d = rows.Chosen
        If d Is Nothing Then Return
        If d.State = DownloadState.Choosing Then _choose(d) Else If d.State = DownloadState.Done Then _open(d)
        Fill()
    End Sub

    Private Sub FolderClick(o As Object, e As EventArgs)
        Dim f = rows.Chosen.File
        If File.Exists(f) Then Process.Start(New ProcessStartInfo("explorer.exe", "/select,""" & f & """") With {.UseShellExecute = False})?.Dispose() Else Gone(FindForm(), f)
    End Sub

    Public Shared Sub Gone(owner As Form, f As String)
        MessageBox.Show(owner, L("The book is no longer there:", "Το βιβλίο δεν υπάρχει πια εκεί:") & vbCrLf & f, "EbookScout", MessageBoxButtons.OK, MessageBoxIcon.Information)
    End Sub

    Private Async Sub PauseClick(o As Object, e As EventArgs)
        Dim d = rows.Chosen
        If d Is Nothing Then Return
        If d.Active Then Await _man.PauseAsync(d) Else _man.Resume(d)
        Fill()
    End Sub

    Private Async Sub RemoveClick(o As Object, e As EventArgs)
        Dim d = rows.Chosen, files = False
        If d Is Nothing Then Return
        If d.State = DownloadState.Done Then
            Dim both As New TaskDialogButton(L("Delete the file too", "Διαγραφή και του αρχείου")), only As New TaskDialogButton(L("Only from this list", "Μόνο από τη λίστα"))
            Dim page As New TaskDialogPage With {.Caption = "EbookScout", .Heading = d.Book.Display(), .Text = L("The book is in your folder. What should go?", "Το βιβλίο είναι στον φάκελό σου. Τι να αφαιρεθεί;"), .DefaultButton = only}
            page.Buttons.Add(only) : page.Buttons.Add(both) : page.Buttons.Add(TaskDialogButton.Cancel)
            Dim a = TaskDialog.ShowDialog(FindForm(), page)
            If a IsNot both AndAlso a IsNot only Then Return
            files = a Is both
        ElseIf MessageBox.Show(FindForm(), L("Stop this download?", "Να σταματήσει αυτή η λήψη;") & vbCrLf & vbCrLf & d.Book.Display(), "EbookScout", MessageBoxButtons.YesNo, MessageBoxIcon.Question) <> DialogResult.Yes Then
            Return
        End If
        Await _man.RemoveAsync(d, files)
        Fill()
    End Sub

    Private Sub WhereClick(o As Object, e As EventArgs)
        Using f As New FolderBrowserDialog With {.Description = L("Folder for new books", "Φάκελος για νέα βιβλία"), .UseDescriptionForTitle = True, .SelectedPath = _set.Folder()}
            If f.ShowDialog(FindForm()) = DialogResult.OK Then _set.BookFolder = f.SelectedPath
        End Using
        Fill()
    End Sub

    Friend Sub Choose(i As Integer)
        rows.Choose(i)
    End Sub
End Class

''' <summary>The books as cards: cover, title, writer, state.</summary>
Public Class ShelfList
    Inherits ScrollableControl
    Private _items As New List(Of DownloadItem), _hover As Integer = -1
    Private ReadOnly _bold As New Font("Segoe UI", 11.0F, FontStyle.Bold)
    Public Event Changed()
    <Browsable(False), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)>
    Public Property Chosen As DownloadItem

    Public Sub New()
        SetStyle(ControlStyles.Selectable Or ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw, True)
        TabStop = True : AutoScroll = True : BackColor = Ui.Back : AccessibleRole = AccessibleRole.List
        Ui.DarkBars(Me)
    End Sub

    Public Sub SetAll(items As List(Of DownloadItem))
        _items = items
        If Chosen Is Nothing OrElse Not items.Contains(Chosen) Then Chosen = items.FirstOrDefault()
        Dim h = items.Count * Look.Px(Me, 104)
        If AutoScrollMinSize.Height <> h Then AutoScrollMinSize = New Size(0, h)
        Invalidate()
    End Sub

    Private Function Row(i As Integer) As Rectangle
        Return New Rectangle(0, i * Look.Px(Me, 104) + AutoScrollPosition.Y, ClientSize.Width - Look.Px(Me, 4), Look.Px(Me, 96))
    End Function

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g = e.Graphics, one = TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPrefix
        g.Clear(BackColor)
        g.InterpolationMode = Drawing2D.InterpolationMode.HighQualityBicubic
        For i = 0 To _items.Count - 1
            Dim r = Row(i), d = _items(i)
            If r.Bottom < 0 Then Continue For
            If r.Top > ClientSize.Height Then Exit For
            Look.Fill(g, r, Look.Px(Me, 9), If(i = _hover AndAlso d IsNot Chosen, Look.Mix(Ui.Panel, Color.White, 0.04), Ui.Panel))
            If d Is Chosen Then Look.Outline(g, Rectangle.Inflate(r, -1, -1), Look.Px(Me, 9), Ui.Main, Look.Px(Me, 2))
            Dim p As New Rectangle(r.X + Look.Px(Me, 10), r.Y + Look.Px(Me, 9), Look.Px(Me, 52), Look.Px(Me, 78))
            Covers.Draw(g, Me, d.Book, p)
            Dim x = p.Right + Look.Px(Me, 14), side = Look.Px(Me, 170), w = r.Right - x - Look.Px(Me, 16)
            Dim z = If(d.Size <= 0, "", If(d.State = DownloadState.Done, TextTools.FormatSize(d.Size), TextTools.FormatSize(d.Have) & " / " & TextTools.FormatSize(d.Size)))
            TextRenderer.DrawText(g, d.Book.Title, _bold, New Rectangle(x, r.Y + Look.Px(Me, 9), w - side, Look.Px(Me, 25)), Ui.Fore, one)
            TextRenderer.DrawText(g, z, Font, New Rectangle(x + w - side, r.Y + Look.Px(Me, 12), side, Look.Px(Me, 22)), Ui.Dim2, one Or TextFormatFlags.Right)
            TextRenderer.DrawText(g, d.Book.Author, Font, New Rectangle(x, r.Y + Look.Px(Me, 33), w, Look.Px(Me, 21)), Ui.Dim2, one)
            If d.State = DownloadState.Loading OrElse (d.State = DownloadState.Paused AndAlso d.Percent > 0) Then
                Dim b As New Rectangle(x, r.Y + Look.Px(Me, 58), w, Look.Px(Me, 6))
                Look.Fill(g, b, b.Height \ 2, Ui.Field)
                b.Width = Math.Max(b.Height, CInt(b.Width * If(d.Size > 0, d.Have / d.Size, 0)))
                Look.Fill(g, b, b.Height \ 2, If(d.State = DownloadState.Paused, Ui.Dim2, Ui.Main))
            End If
            TextRenderer.DrawText(g, ShelfPage.StateText(d), Font, New Rectangle(x, r.Y + Look.Px(Me, 68), w, Look.Px(Me, 22)),
                If(d.State = DownloadState.Done, If(ShelfPage.IsForeign(d), Ui.Tan, Ui.Good), If(d.State = DownloadState.Failed, Ui.Bad, If(d.State = DownloadState.Choosing, Ui.Tan, If(d.State = DownloadState.Loading, Ui.Fore, Ui.Dim2)))), one)
        Next
    End Sub

    Public Sub Choose(i As Integer)
        If i < 0 OrElse i >= _items.Count Then Return
        Chosen = _items(i)
        Dim r = Row(i)
        If r.Top < 0 Then AutoScrollPosition = New Point(0, -AutoScrollPosition.Y + r.Top)
        If r.Bottom > ClientSize.Height Then AutoScrollPosition = New Point(0, -AutoScrollPosition.Y + r.Bottom - ClientSize.Height)
        Invalidate() : RaiseEvent Changed()
    End Sub

    Private Function At(y As Integer) As Integer
        For i = 0 To _items.Count - 1
            If y >= Row(i).Top AndAlso y < Row(i).Bottom Then Return i
        Next
        Return -1
    End Function

    Protected Overrides Sub OnMouseDown(e As MouseEventArgs)
        MyBase.OnMouseDown(e)
        Focus() : Choose(At(e.Y))
    End Sub

    Protected Overrides Sub OnMouseMove(e As MouseEventArgs)
        MyBase.OnMouseMove(e)
        If At(e.Y) <> _hover Then _hover = At(e.Y) : Invalidate()
    End Sub

    Protected Overrides Sub OnMouseLeave(e As EventArgs)
        MyBase.OnMouseLeave(e)
        _hover = -1 : Invalidate()
    End Sub

    Protected Overrides Sub OnScroll(se As ScrollEventArgs)
        MyBase.OnScroll(se)
        Invalidate()
    End Sub

    Protected Overrides Function IsInputKey(k As Keys) As Boolean
        Return k = Keys.Up OrElse k = Keys.Down OrElse MyBase.IsInputKey(k)
    End Function

    Protected Overrides Sub OnKeyDown(e As KeyEventArgs)
        MyBase.OnKeyDown(e)
        If e.KeyCode = Keys.Up OrElse e.KeyCode = Keys.Down Then Choose(_items.IndexOf(Chosen) + If(e.KeyCode = Keys.Up, -1, 1)) : e.Handled = True
    End Sub
End Class
