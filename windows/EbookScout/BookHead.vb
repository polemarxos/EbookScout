''' <summary>The head of the page of a book: cover, title, writer and what it is about.</summary>
Public Class BookHead
    Inherits Control
    Private _book As Book, _about As String = ""
    Private ReadOnly _big As New Font("Segoe UI", 15.0F, FontStyle.Bold), _mid As New Font("Segoe UI", 10.5F)

    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw, True)
        Height = 236 : Dock = DockStyle.Fill : Margin = New Padding(0, 0, 0, 10)
        AddHandler Covers.Came, AddressOf Redraw
    End Sub

    Private Sub Redraw()
        If Not IsDisposed Then Invalidate()
    End Sub

    Protected Overrides Sub Dispose(disposing As Boolean)
        RemoveHandler Covers.Came, AddressOf Redraw
        MyBase.Dispose(disposing)
    End Sub

    Public Sub SetBook(b As Book, about As String)
        _book = b : _about = about
        AccessibleName = b?.Display() : AccessibleDescription = about
        Invalidate()
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g = e.Graphics
        g.Clear(SoftButton.Ground(Me))
        g.InterpolationMode = Drawing2D.InterpolationMode.HighQualityBicubic
        Look.Fill(g, New Rectangle(0, 0, Width - 1, Height - 1), Look.Px(Me, 10), Ui.Panel)
        If _book Is Nothing Then Return
        Dim m = Look.Px(Me, 14), p As New Rectangle(m, m, (Height - 2 * m) * 2 \ 3, Height - 2 * m)
        Covers.Draw(g, Me, _book, p)
        ' room for the button that closes the page
        Dim x = p.Right + m, w = Width - x - Look.Px(Me, 50), y = m
        Dim wrap = TextFormatFlags.WordBreak Or TextFormatFlags.EndEllipsis Or TextFormatFlags.TextBoxControl Or TextFormatFlags.NoPrefix, one = TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPrefix
        Dim h = Math.Min(TextRenderer.MeasureText(_book.Title, _big, New Size(w, 0), TextFormatFlags.WordBreak Or TextFormatFlags.NoPrefix).Height, _big.Height * 2 + 2)
        TextRenderer.DrawText(g, _book.Title, _big, New Rectangle(x, y, w, h), Ui.Fore, wrap) : y += h + Look.Px(Me, 2)
        w = Width - x - m
        If _book.Authors.Count > 0 Then TextRenderer.DrawText(g, String.Join(", ", _book.Authors), _mid, New Rectangle(x, y, w, _mid.Height + 2), Ui.Tan, one) : y += _mid.Height + Look.Px(Me, 3)
        Dim meta = String.Join("  ·  ", {If(_book.Year > 0, _book.Year.ToString(), ""), If(_book.Rating > 0, "★ " & _book.Rating.ToString("0.0", Globalization.CultureInfo.InvariantCulture), ""), If(_book.Original <> "", L("original: ", "πρωτότυπο: ") & _book.Original, "")}.Where(Function(s) s <> ""))
        If meta <> "" Then TextRenderer.DrawText(g, meta, Font, New Rectangle(x, y, w, Font.Height + 2), Ui.Dim2, one) : y += Font.Height + Look.Px(Me, 8)
        Dim lines = Math.Max(0, (Height - m - y) \ Font.Height)
        If lines > 0 Then TextRenderer.DrawText(g, _about, Font, New Rectangle(x, y, w, lines * Font.Height), Color.FromArgb(205, 214, 224), wrap)
    End Sub
End Class
