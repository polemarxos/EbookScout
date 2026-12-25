Imports QRCoder

''' <summary>Brings the Android app to the phone and connects it: with a QR code, or with four digits.</summary>
Public Class ConnectForm
    Inherits Form

    Private ReadOnly lMsg As Label = Ui.Lbl("", Ui.Dim2), lDigits As Label = Ui.Lbl("", Ui.Tan, 34, True), lLeft As Label = Ui.Lbl("", Ui.Dim2)
    Private ReadOnly _phones As PhoneServer
    Private ReadOnly _timer As New System.Windows.Forms.Timer With {.Interval = 500}
    Private _code As TempCode
    Private _joined As Boolean
    ''' <summary>The person does not want phones to reach this computer any more.</summary>
    Friend StopPhones As Boolean

    Public Sub New(code As String, address As String, phones As PhoneServer)
        _phones = phones
        Ui.Dress(Me)
        Text = L("Connect phone", "Σύνδεση κινητού")
        FormBorderStyle = FormBorderStyle.FixedDialog : MaximizeBox = False : MinimizeBox = False : StartPosition = FormStartPosition.CenterParent
        Dim bNew = Ui.Btn(L("New code", "Νέος κωδικός"), Sub() NewCode())
        lDigits.Margin = New Padding(0) : lDigits.AccessibleName = L("Four-digit code", "Τετραψήφιος κωδικός")
        Dim install = Box(L("1. Install", "1. Εγκατάσταση"), L("Scan it with the camera of the phone. It downloads EbookScout.apk.", "Σάρωσέ το με την κάμερα του κινητού. Κατεβάζει το EbookScout.apk."), Square(Updater.Apk))
        Dim scan = Box(L("2. Connect", "2. Σύνδεση"), L("In EbookScout on the phone: the computer icon at the top, Scan QR code.", "Στο EbookScout του κινητού: το εικονίδιο του υπολογιστή πάνω, Σάρωση QR."), Square(code), Wide(L("It contains your key. Don't share a picture of it.", "Περιέχει το κλειδί σου. Μη μοιράζεσαι εικόνα του.")))
        Dim digits = Box(L("Or with 4 digits", "Ή με 4 ψηφία"), L("In EbookScout on the phone: the computer icon at the top, 4 digits.", "Στο EbookScout του κινητού: το εικονίδιο του υπολογιστή πάνω, 4 ψηφία."), lDigits, lLeft, bNew, Wide(L("If it asks for the address of this computer: ", "Αν ζητήσει τη διεύθυνση αυτού του υπολογιστή: ") & address))
        Dim row As New TableLayoutPanel With {.AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .ColumnCount = 3, .RowCount = 1, .Margin = New Padding(0)}
        row.Controls.Add(install, 0, 0) : row.Controls.Add(scan, 1, 0) : row.Controls.Add(digits, 2, 0)
        Dim how = Ui.Lbl(L("Open EbookScout on the phone: it finds this computer by itself and asks to connect. If it doesn't, use the QR code or the 4 digits. The phone must be on the same home network, and EbookScout has to stay open here.", "Άνοιξε το EbookScout στο κινητό: βρίσκει μόνο του αυτόν τον υπολογιστή και ζητά σύνδεση. Αν δεν τον βρει, χρησιμοποίησε το QR ή τα 4 ψηφία. Το κινητό πρέπει να είναι στο ίδιο δίκτυο του σπιτιού και το EbookScout να μένει ανοιχτό εδώ."), Ui.Dim2)
        For Each x In {how, lMsg}
            x.MaximumSize = New Size(760, 0)
        Next
        Dim s = Ui.Stack(how, row, lMsg, Ui.Flow(Ui.Btn(L("Close", "Κλείσιμο"), Sub() Close(), True), Ui.Btn(L("It doesn't connect", "Δεν συνδέεται"), Sub() Allow(Me, lMsg)),
            Ui.Btn(L("Stop phone access", "Διακοπή πρόσβασης κινητών"), Sub()
                                                                         StopPhones = True : Close()
                                                                     End Sub)))
        s.Padding = New Padding(18)
        Controls.Add(s)
        If _phones IsNot Nothing Then AddHandler _phones.Joined, AddressOf Joined
        Dim blocks = Firewall.Blocks()
        If blocks.Count > 0 Then lMsg.ForeColor = Ui.Tan : lMsg.Text = Firewall.BlockText(blocks)
        NewCode()
        Ui.Fit(Me, s)
        AddHandler _timer.Tick, Sub() Tell()
        _timer.Start()
    End Sub

    Private Shared Function Square(text As String) As PictureBox
        Using g As New QRCodeGenerator(), d = g.CreateQrCode(text, QRCodeGenerator.ECCLevel.M)
            Return New PictureBox With {.Image = Image.FromStream(New MemoryStream(New PngByteQRCode(d).GetGraphic(8))), .SizeMode = PictureBoxSizeMode.Zoom, .Size = New Size(200, 200), .BackColor = Color.White, .Margin = New Padding(0, 6, 0, 6)}
        End Using
    End Function

    Private Shared Function Box(title As String, text As String, ParamArray rest As Control()) As TableLayoutPanel
        Dim x = Ui.Stack(New Control() {Ui.Lbl(title, size:=12, bold:=True), Wide(text)}.Concat(rest).ToArray())
        x.BackColor = Ui.Panel : x.Padding = New Padding(14, 12, 14, 12) : x.Dock = DockStyle.Fill : x.Margin = New Padding(0, 0, 12, 12)
        Return x
    End Function

    Private Shared Function Wide(t As String) As Label
        Dim x = Ui.Lbl(t, Ui.Dim2) : x.MaximumSize = New Size(214, 0)
        Return x
    End Function

    Private Sub NewCode()
        _code = New TempCode() : _joined = False
        If _phones IsNot Nothing Then _phones.Code = _code
        lDigits.Text = String.Join(" ", _code.Digits.ToCharArray())
        Tell()
    End Sub

    Private Sub Tell()
        If _joined Then Return
        ' Time that ran out brings new digits; wrong tries do not, so that nobody can go on guessing.
        If Date.UtcNow >= _code.Until Then NewCode() : Return
        Dim t = _code.Until - Date.UtcNow
        lLeft.ForeColor = If(_code.Alive, Ui.Dim2, Ui.Tan) : lLeft.MaximumSize = New Size(214, 0)
        lLeft.Text = If(_code.Alive, L($"Works for {t.Minutes}:{t.Seconds:00} more", $"Ισχύει για {t.Minutes}:{t.Seconds:00} ακόμα"), L("Too many wrong tries. Press New code.", "Πολλές λάθος προσπάθειες. Πάτησε «Νέος κωδικός»."))
        If Not _code.Alive Then lDigits.Text = "– – – –"
    End Sub

    Private Sub Joined(name As String)
        If IsDisposed OrElse Not IsHandleCreated Then Return
        BeginInvoke(Sub()
                        _joined = True
                        lDigits.Text = "✓" : lLeft.ForeColor = Ui.Good : lLeft.Text = L("Connected: ", "Συνδέθηκε: ") & name
                    End Sub)
    End Sub

    Friend Sub Demo()
        _timer.Stop() : lDigits.Text = "4 0 7 2" : lLeft.Text = L("Works for 4:31 more", "Ισχύει για 4:31 ακόμα")
    End Sub

    Protected Overrides Sub OnFormClosed(e As FormClosedEventArgs)
        MyBase.OnFormClosed(e)
        _timer.Dispose()
        If _phones IsNot Nothing Then RemoveHandler _phones.Joined, AddressOf Joined : _phones.Code = Nothing
    End Sub

    Friend Shared Async Sub Allow(owner As Form, lMsg As Label)
        If MessageBox.Show(owner, L("Let devices of your home network reach EbookScout and Prowlarr through the Windows firewall? Windows will ask for your permission.", "Να επιτρέπεται στις συσκευές του σπιτιού να βρίσκουν το EbookScout και το Prowlarr μέσα από το τείχος προστασίας; Τα Windows θα ζητήσουν την άδειά σου."), "EbookScout", MessageBoxButtons.YesNo, MessageBoxIcon.Question) <> DialogResult.Yes Then Return
        Dim ok = Await Firewall.OpenAsync(), cafe = Await Firewall.IsPublicAsync()
        ' Some firewall programs put their rule back at once.
        If ok Then Await Task.Delay(2500)
        If owner.IsDisposed Then Return
        Dim blocks = Firewall.Blocks()
        If blocks.Count > 0 Then lMsg.ForeColor = Ui.Tan : lMsg.Text = Firewall.BlockText(blocks) : Return
        lMsg.ForeColor = If(ok AndAlso Not cafe, Ui.Good, Ui.Tan)
        lMsg.Text = If(Not ok, L("The firewall was not changed.", "Το τείχος προστασίας δεν άλλαξε."), If(cafe, L("Allowed, but Windows treats this network as Public. If it is your home, set it to Private in the network settings of Windows.", "Επιτράπηκε, αλλά τα Windows θεωρούν αυτό το δίκτυο Δημόσιο. Αν είναι του σπιτιού σου, κάνε το Ιδιωτικό στις ρυθμίσεις δικτύου των Windows."),
            L("Allowed. Try again on the device.", "Επιτράπηκε. Δοκίμασε ξανά στη συσκευή.")))
    End Sub
End Class
