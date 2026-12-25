''' <summary>A torrent with many books, and it is not clear which one is meant: the reader says it.</summary>
Public Class PickForm
    Inherits Form
    Private ReadOnly _files As List(Of BookFile)
    Private ReadOnly g As DataGridView = Ui.Grid()
    Private ReadOnly tFilter As TextBox = Ui.Txt(300)

    Public ReadOnly Property Chosen As BookFile
        Get
            Return TryCast(g.CurrentRow?.Tag, BookFile)
        End Get
    End Property

    Public Sub New(wanted As String, files As List(Of BookFile))
        _files = files
        Ui.Dress(Me)
        Text = L("Which one is it?", "Ποιο είναι;")
        MinimizeBox = False : StartPosition = FormStartPosition.CenterParent : MinimumSize = New Size(560, 400) : ClientSize = New Size(760, 520)
        Dim head = Ui.Lbl(L($"This torrent has {files.Count} books, and none is surely ""{wanted}"". Choose one. Only that one is downloaded.", $"Αυτό το torrent έχει {files.Count} βιβλία και κανένα δεν είναι σίγουρα το «{wanted}». Διάλεξε ένα. Θα κατέβει μόνο αυτό."))
        head.MaximumSize = New Size(720, 0)
        tFilter.PlaceholderText = L("Filter", "Φίλτρο") : tFilter.AccessibleName = tFilter.PlaceholderText
        Ui.Col(g, L("Book", "Βιβλίο"), 100) : Ui.Col(g, L("Format", "Μορφή"), 0) : Ui.Col(g, L("Size", "Μέγεθος"), 0, True)
        Dim ok = Ui.Btn(L("Download this", "Λήψη αυτού"), Sub() If Chosen IsNot Nothing Then DialogResult = DialogResult.OK, True), no = Ui.Btn(L("Cancel", "Άκυρο"), Sub() DialogResult = DialogResult.Cancel)
        AcceptButton = ok : CancelButton = no
        Dim t As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 4, .Padding = New Padding(16, 12, 16, 8)}
        For Each r In {SizeType.AutoSize, SizeType.AutoSize, SizeType.Percent, SizeType.AutoSize}
            t.RowStyles.Add(New RowStyle(r, 100))
        Next
        t.Controls.Add(head, 0, 0) : t.Controls.Add(tFilter, 0, 1) : t.Controls.Add(g, 0, 2) : t.Controls.Add(Ui.Flow(ok, no), 0, 3)
        Controls.Add(t)
        AddHandler tFilter.TextChanged, Sub() Fill()
        AddHandler g.CellDoubleClick, Sub(o, e) If e.RowIndex >= 0 Then DialogResult = DialogResult.OK
        Fill()
    End Sub

    Private Sub Fill()
        g.Rows.Clear()
        Dim words = TextTools.Sound(tFilter.Text).Split(" "c, StringSplitOptions.RemoveEmptyEntries)
        For Each f In _files.Where(Function(x) words.All(Function(w) TextTools.Sound(x.Path).Contains(w))).OrderBy(Function(x) x.Name, StringComparer.CurrentCultureIgnoreCase).Take(2000)
            g.Rows(g.Rows.Add(Path.GetFileNameWithoutExtension(f.Name), f.Format, TextTools.FormatSize(f.Size))).Tag = f
        Next
    End Sub
End Class
