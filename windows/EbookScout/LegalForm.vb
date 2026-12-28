''' <summary>What the program is for. Shown once, before anything starts.</summary>
Public Class LegalForm
    Inherits Form

    Public Sub New()
        Ui.Dress(Me)
        Text = "EbookScout"
        FormBorderStyle = FormBorderStyle.FixedDialog : MaximizeBox = False : MinimizeBox = False : StartPosition = FormStartPosition.CenterScreen
        Dim agree = Ui.Btn(L("I agree", "Συμφωνώ"), Sub() DialogResult = DialogResult.OK, True), leave = Ui.Btn(L("Exit", "Έξοδος"), Sub() DialogResult = DialogResult.Cancel)
        Dim t = Ui.Stack(Ui.Lbl(L("Lawful use", "Νόμιμη χρήση"), size:=15, bold:=True),
            Para(L("EbookScout is only a program. It does not contain, host or distribute books, audiobooks, links or indexers.",
                   "Το EbookScout είναι μόνο πρόγραμμα. Δεν περιέχει, δεν φιλοξενεί και δεν διανέμει βιβλία, audiobooks, συνδέσμους ή indexers.")),
            Para(L("It is meant for lawful use only: for works in the public domain, works with an open licence, or works that you have the right to download.",
                   "Προορίζεται μόνο για νόμιμη χρήση, δηλαδή για έργα ελεύθερα από δικαιώματα, με ανοιχτή άδεια ή που έχεις δικαίωμα να κατεβάσεις.")),
            Para(L("The user is responsible for what they search for, what they download and which indexers they add, and for following the laws of their country.",
                   "Ο χρήστης έχει την ευθύνη για το τι αναζητά, τι κατεβάζει και ποιους indexers προσθέτει, και για την τήρηση των νόμων της χώρας του.")),
            Para(L("The program is provided as it is, without any warranty.",
                   "Το πρόγραμμα δίνεται όπως είναι, χωρίς καμία εγγύηση.")),
            Ui.Flow(agree, leave))
        t.Padding = New Padding(20, 16, 20, 10)
        Controls.Add(t)
        CancelButton = leave
        Ui.Fit(Me, t)
    End Sub

    Private Shared Function Para(text As String) As Label
        Dim x = Ui.Lbl(text)
        x.MaximumSize = New Size(560, 0) : x.Margin = New Padding(3, 4, 3, 8)
        Return x
    End Function
End Class
