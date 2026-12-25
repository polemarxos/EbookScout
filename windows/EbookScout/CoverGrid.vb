Imports System.ComponentModel

''' <summary>Pictures of covers, loaded once for the whole app. A book without one gets a drawn cover.</summary>
Public Module Covers
    Private ReadOnly Known As New Dictionary(Of String, Image)
    Private ReadOnly Asked As New HashSet(Of String)
    Private ReadOnly Gate As New SemaphoreSlim(14, 14)
    Public Property Offline As Boolean
    Public Event Came()

    ''' <summary>The real cover, or Nothing while it is on its way or when there is none.</summary>
    Public Function Find(b As Book) As Image
        Dim img As Image = Nothing
        If Known.TryGetValue(b.Key(), img) Then Return img
        If b.Cover > 0 AndAlso Not Offline AndAlso Asked.Add(b.Key()) Then Fetch(b)
        Return Nothing
    End Function

    Friend Sub Give(b As Book, img As Image)
        Known(b.Key()) = img
    End Sub

    ''' <summary>Brings covers before anybody scrolls to them.</summary>
    Public Sub Ahead(l As IEnumerable(Of Book))
        If Offline Then Return
        For Each b In l
            If b.Cover > 0 AndAlso Not Known.ContainsKey(b.Key()) AndAlso Asked.Add(b.Key()) Then Fetch(b)
        Next
    End Sub

    Private Async Sub Fetch(b As Book)
        Await Gate.WaitAsync()
        Dim again = False
        Try
            Dim data = Await Catalog.CoverAsync(b.Cover, CancellationToken.None)
            If data Is Nothing Then Return
            Known(b.Key()) = Await Task.Run(Function()
                                                Using ms As New MemoryStream(data), t = Image.FromStream(ms)
                                                    Return New Bitmap(t)
                                                End Using
                                            End Function)
            RaiseEvent Came()
        Catch ex As ArgumentException ' not a picture
        Catch ex As Exception When TypeOf ex Is Net.Http.HttpRequestException OrElse TypeOf ex Is OperationCanceledException
            again = True
        Finally
            Gate.Release()
        End Try
        If Not again Then Return
        Await Task.Delay(3000)
        Asked.Remove(b.Key()) : RaiseEvent Came()
    End Sub

    Private ReadOnly Cloth As Color() = {Color.FromArgb(142, 44, 58), Color.FromArgb(38, 104, 78), Color.FromArgb(44, 74, 134), Color.FromArgb(150, 92, 34), Color.FromArgb(96, 60, 122), Color.FromArgb(34, 100, 116), Color.FromArgb(92, 98, 62)}

    ''' <summary>The cover of a book in this place: the real one, or cloth with the title in gold.</summary>
    Public Sub Draw(g As Graphics, c As Control, b As Book, r As Rectangle)
        Dim img = Find(b), round = Look.Px(c, 5)
        If img IsNot Nothing Then Look.Picture(g, img, r, round) : Return
        Dim n = 0
        For Each x In b.Key()
            n = (n * 31 + AscW(x)) And &HFFFFF
        Next
        Dim cloth1 = Cloth(n Mod Cloth.Length), gold = Color.FromArgb(232, 196, 120)
        Look.Fill(g, r, round, cloth1)
        Look.Fill(g, New Rectangle(r.X, r.Y, Math.Max(2, r.Width \ 14), r.Height), round \ 2, Look.Mix(cloth1, Color.Black, 0.25))
        If r.Width < Look.Px(c, 70) Then Return
        Dim in1 = Rectangle.Inflate(r, -r.Width \ 9, -r.Width \ 10)
        in1.X += r.Width \ 28
        Look.Outline(g, in1, 2, Color.FromArgb(150, gold), 1)
        Dim f = TextFormatFlags.HorizontalCenter Or TextFormatFlags.WordBreak Or TextFormatFlags.NoPrefix Or TextFormatFlags.EndEllipsis Or TextFormatFlags.TextBoxControl
        ' A long word makes the letters smaller, so that it is not cut in two.
        Dim size = 10.5F, longest = b.Title.Split(" "c).OrderByDescending(Function(w) w.Length).First()
        While size > 6.5F
            Using t As New Font("Georgia", size, FontStyle.Bold)
                If TextRenderer.MeasureText(longest, t).Width <= in1.Width - 8 Then Exit While
            End Using
            size -= 0.5F
        End While
        Using big As New Font("Georgia", size, FontStyle.Bold), small As New Font("Segoe UI", 8.0F)
            TextRenderer.DrawText(g, b.Title, big, New Rectangle(in1.X + 4, in1.Y + in1.Height \ 7, in1.Width - 8, in1.Height \ 2), gold, f)
            TextRenderer.DrawText(g, b.Author, small, New Rectangle(in1.X + 4, in1.Bottom - in1.Height \ 4, in1.Width - 8, in1.Height \ 4 - 4), Look.Mix(gold, Color.White, 0.3), f)
        End Using
    End Sub
End Module

''' <summary>A scrolling wall of covers.</summary>
Public Class CoverGrid
    Inherits ScrollableControl

    Public ReadOnly Items As New List(Of Book)
    Private _index As Integer = -1, _hover As Integer = -1
    Public Event Picked(b As Book)
    Public Event NeedMore()
    ''' <summary>A word on the cover, such as "Ready".</summary>
    <Browsable(False), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)>
    Public Property Badge As Func(Of Book, String) = Function(b) ""

    Public Sub New()
        SetStyle(ControlStyles.Selectable Or ControlStyles.ResizeRedraw Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.UserPaint Or ControlStyles.OptimizedDoubleBuffer, True)
        TabStop = True : BackColor = Ui.Back : AutoScroll = True : AccessibleRole = AccessibleRole.List
        Ui.DarkBars(Me)
        AddHandler Covers.Came, AddressOf Redraw
    End Sub

    Private Sub Redraw()
        If Not IsDisposed Then Invalidate()
    End Sub

    Protected Overrides Sub Dispose(disposing As Boolean)
        RemoveHandler Covers.Came, AddressOf Redraw
        MyBase.Dispose(disposing)
    End Sub

    Private Function Px(v As Integer) As Integer
        Return Look.Px(Me, v)
    End Function

    Private Function Cols() As Integer
        Return Math.Max(1, (ClientSize.Width - Px(8)) \ Px(150))
    End Function

    Private Function Cell(i As Integer) As Rectangle
        Dim c = Cols(), w = (ClientSize.Width - Px(8)) \ c
        Return New Rectangle(Px(4) + (i Mod c) * w, Px(6) + (i \ c) * Px(256) + AutoScrollPosition.Y, w, Px(256))
    End Function

    Public Sub Clear()
        Items.Clear() : _index = -1 : _hover = -1
        AutoScrollPosition = Point.Empty
        Measure()
    End Sub

    Public Sub Add(more As IEnumerable(Of Book))
        Dim have = Items.Select(Function(x) x.Key()).ToHashSet()
        Items.AddRange(more.Where(Function(x) have.Add(x.Key())))
        Measure()
    End Sub

    Private Sub Measure()
        Dim c = Cols()
        AutoScrollMinSize = New Size(0, If(Items.Count = 0, 0, ((Items.Count + c - 1) \ c) * Px(256) + Px(12)))
        Invalidate()
    End Sub

    Protected Overrides Sub OnResize(e As EventArgs)
        MyBase.OnResize(e)
        Measure()
    End Sub

    Protected Overrides Sub OnScroll(se As ScrollEventArgs)
        MyBase.OnScroll(se)
        Invalidate() : Nearly()
    End Sub

    Protected Overrides Sub OnMouseWheel(e As MouseEventArgs)
        MyBase.OnMouseWheel(e)
        Invalidate() : Nearly()
    End Sub

    Private Sub Nearly()
        If Items.Count > 0 AndAlso -AutoScrollPosition.Y + ClientSize.Height * 2 > AutoScrollMinSize.Height Then RaiseEvent NeedMore()
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g = e.Graphics
        g.Clear(BackColor)
        g.InterpolationMode = Drawing2D.InterpolationMode.HighQualityBicubic
        Dim mid = TextFormatFlags.HorizontalCenter Or TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPrefix
        For i = 0 To Items.Count - 1
            Dim r = Cell(i), b = Items(i)
            If r.Bottom < 0 Then Continue For
            If r.Top > ClientSize.Height Then Exit For
            Dim p As New Rectangle(r.X + (r.Width - Px(130)) \ 2, r.Y + Px(4), Px(130), Px(196))
            Covers.Draw(g, Me, b, p)
            If i = _index OrElse i = _hover Then Look.Outline(g, Rectangle.Inflate(p, Px(3), Px(3)), Px(8), If(i = _index, Ui.Tan, Ui.Main), Px(3))
            Dim t = Badge(b)
            If t <> "" Then
                Dim sz = TextRenderer.MeasureText(t, Font), q As New Rectangle(p.X + Px(6), p.Y + Px(6), Math.Min(sz.Width, p.Width - Px(12)), sz.Height)
                Look.Fill(g, q, Px(5), Color.FromArgb(230, 12, 17, 24))
                TextRenderer.DrawText(g, t, Font, q, Ui.Good, mid)
            End If
            TextRenderer.DrawText(g, b.Title, Font, New Rectangle(r.X + Px(4), p.Bottom + Px(5), r.Width - Px(8), Px(22)), Ui.Fore, mid)
            TextRenderer.DrawText(g, b.Author, Font, New Rectangle(r.X + Px(4), p.Bottom + Px(25), r.Width - Px(8), Px(20)), Ui.Dim2, mid)
        Next
    End Sub

    Private Function HitTest(p As Point) As Integer
        For i = 0 To Items.Count - 1
            If Cell(i).Contains(p) Then Return i
        Next
        Return -1
    End Function

    ''' <summary>-1 takes the choice away.</summary>
    Public Sub Choose(i As Integer, Optional tell As Boolean = True)
        If i >= Items.Count Then Return
        _index = Math.Max(-1, i)
        If _index >= 0 Then Reveal()
        Invalidate()
        If _index >= 0 AndAlso tell Then RaiseEvent Picked(Items(_index))
    End Sub

    ''' <summary>Keeps the chosen cover in view, also after the wall got another width.</summary>
    Public Sub Reveal()
        If _index < 0 Then Return
        Dim r = Cell(_index)
        If r.Top < 0 Then AutoScrollPosition = New Point(0, -AutoScrollPosition.Y + r.Top)
        If r.Bottom > ClientSize.Height Then AutoScrollPosition = New Point(0, -AutoScrollPosition.Y + r.Bottom - ClientSize.Height)
        Invalidate()
    End Sub

    Protected Overrides Sub OnMouseMove(e As MouseEventArgs)
        MyBase.OnMouseMove(e)
        Dim h = HitTest(e.Location)
        If h <> _hover Then _hover = h : Cursor = If(h >= 0, Cursors.Hand, Cursors.Default) : Invalidate()
    End Sub

    Protected Overrides Sub OnMouseLeave(e As EventArgs)
        MyBase.OnMouseLeave(e)
        _hover = -1 : Invalidate()
    End Sub

    Protected Overrides Sub OnMouseDown(e As MouseEventArgs)
        MyBase.OnMouseDown(e)
        Focus()
        If HitTest(e.Location) >= 0 Then Choose(HitTest(e.Location))
    End Sub

    Protected Overrides Function IsInputKey(k As Keys) As Boolean
        Return k = Keys.Up OrElse k = Keys.Down OrElse k = Keys.Left OrElse k = Keys.Right OrElse MyBase.IsInputKey(k)
    End Function

    Protected Overrides Sub OnKeyDown(e As KeyEventArgs)
        MyBase.OnKeyDown(e)
        Dim s = If(e.KeyCode = Keys.Left, -1, If(e.KeyCode = Keys.Right, 1, If(e.KeyCode = Keys.Up, -Cols(), If(e.KeyCode = Keys.Down, Cols(), 0))))
        If s = 0 OrElse Items.Count = 0 Then Return
        Choose(Math.Clamp(_index + s, 0, Items.Count - 1)) : e.Handled = True : Nearly()
    End Sub
End Class
