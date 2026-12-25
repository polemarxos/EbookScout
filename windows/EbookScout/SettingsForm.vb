Imports System.ComponentModel

''' <summary>Everything that is chosen once.</summary>
Public Class SettingsForm
    Inherits Form

    Private ReadOnly _set As Settings
    Private ReadOnly cLang, cFormat As ComboBox
    Private ReadOnly cUpdate, cLog, cOther As CheckBox
    Private ReadOnly tUrl As TextBox = Ui.Txt(300), tKey As TextBox = Ui.Txt(300)
    Private ReadOnly lMsg As Label = Ui.Lbl("", Ui.Dim2)
    Private _busy As Boolean

    Public Sub New(s As Settings, server As PortableServer, openProwlarr As Action, takeIndexers As Func(Of String, Task(Of String)), saveLog As Action)
        _set = s
        Ui.Dress(Me)
        Text = L("Settings", "Ρυθμίσεις")
        FormBorderStyle = FormBorderStyle.FixedDialog : MaximizeBox = False : MinimizeBox = False : StartPosition = FormStartPosition.CenterParent
        cLang = Ui.Combo(200, "Ελληνικά", "English") : cLang.SelectedIndex = If(Ui.Greek, 0, 1)
        cFormat = Ui.Combo(200, "EPUB", "PDF", "MOBI", "AZW3") : cFormat.SelectedIndex = Math.Max(0, cFormat.Items.IndexOf(s.BookFormat))
        cUpdate = Ui.Chk(L("Install new versions by themselves, when EbookScout closes", "Οι νέες εκδόσεις να μπαίνουν μόνες τους, όταν κλείνει το EbookScout"), s.AutoUpdate)
        cLog = Ui.Chk(L("Keep a debug log, also in Prowlarr", "Να κρατιέται αρχείο σφαλμάτων (debug log), και στο Prowlarr"), s.DebugLog)
        cOther = Ui.Chk(L("Use another Prowlarr", "Χρήση άλλου Prowlarr"), s.OtherUrl <> "")
        tUrl.Text = s.OtherUrl : tUrl.PlaceholderText = "http://127.0.0.1:9696" : tUrl.AccessibleName = L("Address", "Διεύθυνση")
        tKey.Text = s.OtherKey : tKey.PlaceholderText = L("API key", "Κλειδί API") : tKey.AccessibleName = tKey.PlaceholderText : tKey.UseSystemPasswordChar = True
        Dim lOther = Note(L("For example the one of CineScout. EbookScout then only asks it. It never starts, stops, updates or changes it, and it works only while that one runs.",
            "Για παράδειγμα του CineScout. Τότε το EbookScout μόνο το ρωτά. Δεν το ξεκινά, δεν το σταματά, δεν το ενημερώνει και δεν το αλλάζει. Δουλεύει μόνο όσο τρέχει εκείνο."))
        Dim pOther = Ui.Stack(lOther, Ui.Flow(tUrl, tKey)) : pOther.Visible = cOther.Checked : pOther.Padding = New Padding(20, 0, 0, 0)
        Dim lIn = Ui.Lbl(If(s.SrvUser = "", L("User and password appear here after its first start.", "Όνομα και κωδικός φαίνονται εδώ μετά την πρώτη εκκίνησή του."), L("User: ", "Όνομα: ") & s.SrvUser & L("    Password: ", "    Κωδικός: ") & s.SrvPass), Ui.Dim2)
        lIn.Margin = New Padding(0, 9, 10, 0)
        Dim copy = Ui.Btn(L("Copy password", "Αντιγραφή κωδικού"), Sub() Clipboard.SetText(s.SrvPass)) : copy.Visible = s.SrvPass <> ""
        Dim import1 = Ui.Btn(L("Import indexers…", "Εισαγωγή indexers…"), Async Sub()
                                                                              If _busy Then Return
                                                                              Using d As New OpenFileDialog With {.Filter = L("Indexers or a Prowlarr backup", "Indexers ή αντίγραφο του Prowlarr") & "|*.json;*.zip|*.*|*.*"}
                                                                                  If d.ShowDialog(Me) <> DialogResult.OK Then Return
                                                                                  _busy = True : Say(L("One moment, Prowlarr starts again…", "Μια στιγμή, το Prowlarr ξεκινά πάλι…"), Ui.Dim2)
                                                                                  Try
                                                                                      Say(Await takeIndexers(d.FileName), Ui.Good)
                                                                                  Catch ex As Exception
                                                                                      Say(Ui.Explain(ex), Ui.Bad)
                                                                                  Finally
                                                                                      _busy = False
                                                                                  End Try
                                                                              End Using
                                                                          End Sub)
        Dim pOwn = Ui.Stack(Ui.Flow(Ui.Btn(L("Open Prowlarr", "Άνοιγμα Prowlarr"), Sub() openProwlarr()), import1), Note(L("Indexers can come from CineScout (Server, Save Indexers) or from a backup of any Prowlarr.", "Οι indexers μπορούν να έρθουν από το CineScout (Διακομιστής, Αποθήκευση Indexers) ή από αντίγραφο οποιουδήποτε Prowlarr.")), Ui.Flow(lIn, copy))
        pOwn.Visible = Not cOther.Checked
        AddHandler cOther.CheckedChanged, Sub()
                                              pOther.Visible = cOther.Checked : pOwn.Visible = Not cOther.Checked
                                          End Sub
        lMsg.MaximumSize = New Size(600, 0)
        Dim t = Ui.Stack(Row(L("Language of the app", "Γλώσσα εφαρμογής"), cLang), Row(L("Format I prefer", "Μορφή που προτιμώ"), cFormat),
            Head("Prowlarr"), pOwn, cOther, pOther,
            Head(L("General", "Γενικά")), cUpdate, cLog,
            Ui.Flow(Ui.Btn(L("Close", "Κλείσιμο"), Sub() Close(), True), Ui.Btn(L("Save debug log…", "Αποθήκευση debug log…"), Sub() saveLog())), lMsg)
        t.Padding = New Padding(18, 14, 18, 10)
        Controls.Add(t)
        Ui.Fit(Me, t)
    End Sub

    Private Shared Function Note(text As String) As Label
        Dim x = Ui.Lbl(text, Ui.Dim2)
        x.MaximumSize = New Size(600, 0)
        Return x
    End Function

    Private Shared Function Head(text As String) As Label
        Dim x = Ui.Lbl(text, size:=12, bold:=True)
        x.Margin = New Padding(0, 12, 0, 6)
        Return x
    End Function

    Private Shared Function Row(text As String, c As ComboBox) As FlowLayoutPanel
        Dim x = Ui.Lbl(text)
        x.AutoSize = False : x.Size = New Size(180, 26) : x.Margin = New Padding(0, 6, 8, 0) : c.AccessibleName = text
        Dim f = Ui.Flow(x, c)
        f.WrapContents = False
        Return f
    End Function

    Private Sub Say(t As String, c As Color)
        lMsg.Text = t : lMsg.ForeColor = c
    End Sub

    Protected Overrides Sub OnFormClosing(e As FormClosingEventArgs)
        MyBase.OnFormClosing(e)
        If _busy Then e.Cancel = True : Return
        If cOther.Checked AndAlso (tUrl.Text.Trim() = "" OrElse tKey.Text.Trim() = "") Then
            Say(L("Write the address and the API key of the other Prowlarr, or switch it off.", "Γράψε τη διεύθυνση και το κλειδί API του άλλου Prowlarr, ή βγάλε την επιλογή."), Ui.Bad)
            e.Cancel = True : Return
        End If
        ' The language is written only when it was changed, so that otherwise it keeps following Windows.
        Dim lang = If(cLang.SelectedIndex = 0, "el", "en")
        If (lang = "el") <> Ui.Greek Then _set.Language = lang
        _set.BookFormat = cFormat.Text : _set.AutoUpdate = cUpdate.Checked : _set.DebugLog = cLog.Checked
        _set.OtherUrl = If(cOther.Checked, ProwlarrClient.CleanUrl(tUrl.Text), "") : _set.OtherKey = If(cOther.Checked, tKey.Text.Trim(), "")
    End Sub
End Class
