''' <summary>
''' This computer for the phones of the home. A phone finds it by itself, but learns only its name:
''' Prowlarr opens to the home and its key is given only after "Allow" or "Connect phone".
''' </summary>
Partial Public Class MainForm
    Private _phones As PhoneServer
    Private _beacon As HomeBeacon

    ''' <summary>Once, before anything listens: may phones find this computer?</summary>
    Private Async Function OfferPhonesAsync() As Task
        ' A port without phones is left when somebody pressed "Stop phone access" in version 1.0.0.
        If Not _set.FindMe.HasValue Then _set.FindMe = _set.PhonesOn OrElse _set.PhonePort = 0 : SaveNow()
        If _demo OrElse Not _set.FindMe.Value OrElse _set.FirewallAsked Then Return
        Dim yes = Await Firewall.OfferAsync(Me)
        If _closing Then Return
        _set.FirewallAsked = True
        If Not yes AndAlso Not _set.PhonesOn Then _set.FindMe = False
        SaveNow()
    End Function

    Private Sub StartPhones()
        If _demo OrElse _closing Then Return
        If Not _set.FindMe.GetValueOrDefault() Then
            _phones?.Dispose() : _phones = Nothing : _beacon?.Dispose() : _beacon = Nothing
            Return
        End If
        If _set.PhoneKey = "" Then _set.PhoneKey = PhoneCrypt.NewKey() : SaveNow()
        DebugLog.Hide(_set.PhoneKey)
        If _phones Is Nothing Then
            Try
                _phones = New PhoneServer(If(_set.PhonePort > 0, _set.PhonePort, 9997)) With {.Find = AddressOf Here, .CodeText = AddressOf PairText, .Pair = AddressOf AskPhoneAsync}
                If _set.PhonePort <> _phones.Port Then _set.PhonePort = _phones.Port : SaveNow()
                DebugLog.Write("home", "answers phones on port " & _phones.Port)
                DebugLog.Write("home", AboutPhones())
            Catch ex As IOException
                Say(L("The connection for phones did not start: ", "Η σύνδεση για κινητά δεν ξεκίνησε: ") & ex.Message, True)
            End Try
        End If
        If _beacon Is Nothing Then
            Try
                _beacon = New HomeBeacon(AddressOf Here)
            Catch ex As Net.Sockets.SocketException
                DebugLog.Write("home", "the search port is taken: " & ex.Message) ' the four digits also work with the address typed
            End Try
        End If
    End Sub

    ''' <summary>For the debug log: can a phone reach this computer?</summary>
    Private Function AboutPhones() As String
        Dim l1 = Firewall.Blocks()
        Return $"Phones: found {_set.FindMe.GetValueOrDefault()}, allowed {_set.PhonesOn}, port {If(_phones Is Nothing, 0, _phones.Port)}, search port {_beacon IsNot Nothing}, address {Home.Address()}, blocked by {If(l1.Count = 0, "nothing", String.Join(", ", l1))}"
    End Function

    Private _blocks As String = ""
    Private _blocksLook As Date

    ''' <summary>Once a minute: does a rule of the firewall keep the phones out? It is said once, when it begins.</summary>
    Private Async Function NoteBlocksAsync() As Task
        If _demo OrElse _phones Is Nothing OrElse Date.Now < _blocksLook Then Return
        _blocksLook = Date.Now.AddMinutes(1)
        Dim l1 = Await Task.Run(AddressOf Firewall.Blocks), t = String.Join(", ", l1)
        If _closing OrElse t = _blocks Then Return
        _blocks = t
        DebugLog.Write("firewall", If(t = "", "nothing blocks the phones any more", "the phones are blocked by: " & t))
        If t <> "" Then Say(Firewall.BlockText(l1), True)
    End Function

    ' Called on other threads.
    Private Function Here(nonce As String) As String
        ' Without a Prowlarr to share there is nothing that a phone could connect to yet.
        Return Home.Answer(nonce, _set.PhoneKey, Environment.MachineName, If(Other OrElse Not _server.IsInstalled, 0, _server.Port), If(_phones Is Nothing OrElse _client Is Nothing OrElse OnlyHere(), 0, _phones.Port))
    End Function

    ''' <summary>The other Prowlarr of Settings has an address that means this computer only.</summary>
    Private Function OnlyHere() As Boolean
        Return Other AndAlso New Uri(_set.OtherUrl).IsLoopback
    End Function

    ''' <summary>A phone found this computer and wants to connect. Nothing is given to it before "Allow".</summary>
    Private Function AskPhoneAsync(phone As String, code As String, ip As String) As Task(Of String)
        Dim done As New TaskCompletionSource(Of String)(TaskCreationOptions.RunContinuationsAsynchronously)
        If _closing OrElse Not IsHandleCreated OrElse OnlyHere() Then Return Task.FromResult("")
        DebugLog.Write("home", "a phone asks to connect, at " & ip)
        BeginInvoke(Async Sub()
                        Try
                            If WindowState = FormWindowState.Minimized Then WindowState = FormWindowState.Normal
                            Ui.BringUp(Handle)
                            Dim yes As New TaskDialogButton(L("Allow", "Επιτρέπεται")), no As New TaskDialogButton(L("No", "Όχι"))
                            Dim page As New TaskDialogPage With {.Caption = "EbookScout", .Heading = code.Insert(3, " "), .DefaultButton = no,
                                .Text = L($"The phone ""{phone}"" wants to connect. Allow it only if it shows the same number.{vbCrLf}{vbCrLf}It will be able to search with your Prowlarr.",
                                          $"Το κινητό «{phone}» θέλει να συνδεθεί. Επίτρεψέ το μόνο αν δείχνει τον ίδιο αριθμό.{vbCrLf}{vbCrLf}Θα μπορεί να ψάχνει με το Prowlarr σου.")}
                            page.Buttons.Add(yes) : page.Buttons.Add(no)
                            Dim ok = False
                            Using late As New System.Windows.Forms.Timer With {.Interval = 75000}
                                AddHandler late.Tick, Sub() page.BoundDialog?.Close()
                                late.Start()
                                ok = TaskDialog.ShowDialog(If(ActiveForm, Me), page) Is yes
                            End Using
                            DebugLog.Write("home", "phone allowed: " & ok)
                            If Not ok OrElse _closing Then done.TrySetResult("") : Return
                            _set.PhonesOn = True : SaveNow()
                            Say(L("Connected: ", "Συνδέθηκε: ") & phone)
                            If Not Other Then Await OpenToHomeAsync(True)
                            done.TrySetResult(PairText(ip))
                        Catch ex As Exception
                            DebugLog.Write("home", "the question for the phone failed: " & ex.Message)
                            done.TrySetResult("")
                        End Try
                    End Sub)
        Return done.Task
    End Function

    ''' <summary>What the phone needs, for the QR code or for a phone that knows the four digits.</summary>
    Private Function PairText(ip As String) As String
        Return Pairing.Create(If(Other, _set.OtherUrl, _server.LanUrl(ip)), If(Other, _set.OtherKey, _server.ApiKey), If(_phones Is Nothing, "", ip & ":" & _phones.Port), _set.PhoneKey)
    End Function

    Private Async Sub PhoneClick(o As Object, e As EventArgs)
        If _client Is Nothing OrElse _busy Then Say(L("Prowlarr is not ready yet. Try again in a moment.", "Το Prowlarr δεν είναι έτοιμο ακόμα. Δοκίμασε σε λίγο."), True) : Return
        If OnlyHere() Then
            MessageBox.Show(Me, L("The other Prowlarr in Settings has an address that works only on this computer. For the phone, write there its address in your home network, or use EbookScout's own Prowlarr.", "Το άλλο Prowlarr στις Ρυθμίσεις έχει διεύθυνση που δουλεύει μόνο σε αυτόν τον υπολογιστή. Για το κινητό, γράψε εκεί τη διεύθυνσή του στο δίκτυο του σπιτιού, ή χρησιμοποίησε το Prowlarr του EbookScout."), "EbookScout", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Dim ip = Home.Address()
        If ip = "" Then Say(L("This computer is not in a home network now.", "Ο υπολογιστής δεν είναι σε δίκτυο σπιτιού τώρα."), True) : Return
        bPhone.Enabled = False
        Try
            If Not _set.PhonesOn OrElse Not _set.FindMe.GetValueOrDefault() Then
                _set.PhonesOn = True : _set.FindMe = True : _set.FirewallAsked = True : SaveNow()
                Await Firewall.OfferAsync(Me)
                If _closing Then Return
            End If
            StartPhones()
            If Not Other Then Await OpenToHomeAsync(True)
            If _closing OrElse _phones Is Nothing Then Return
            Dim stop1 = False
            Using f As New ConnectForm(PairText(ip), ip & ":" & _phones.Port, _phones)
                f.ShowDialog(Me) : stop1 = f.StopPhones
            End Using
            If Not stop1 OrElse _closing Then Return
            ' A new key, so that no phone that was connected is known any more.
            _set.PhonesOn = False : _set.FindMe = False : _set.PhoneKey = "" : SaveNow() : StartPhones()
            If Not Other Then Await OpenToHomeAsync(False)
            Say(L("Phones can't reach this computer any more.", "Τα κινητά δεν φτάνουν πια σε αυτόν τον υπολογιστή."))
        Finally
            bPhone.Enabled = True
        End Try
    End Sub

    ''' <summary>Prowlarr starts again when it has to listen to other addresses than before.</summary>
    Private Async Function OpenToHomeAsync(open As Boolean) As Task
        _server.WantLan = open
        If _server.Settled OrElse _busy Then Return
        _client = Nothing
        Await ServerAsync()
    End Function
End Class
