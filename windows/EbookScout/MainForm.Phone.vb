''' <summary>This computer for the phones of the home. Nothing listens before "Connect phone" is pressed.</summary>
Partial Public Class MainForm
    Private _phones As PhoneServer
    Private _beacon As HomeBeacon

    Private Sub StartPhones()
        If _demo OrElse _closing Then Return
        If Not _set.PhonesOn Then
            _phones?.Dispose() : _phones = Nothing : _beacon?.Dispose() : _beacon = Nothing
            Return
        End If
        If _set.PhoneKey = "" Then _set.PhoneKey = PhoneCrypt.NewKey() : SaveNow()
        DebugLog.Hide(_set.PhoneKey)
        If _phones Is Nothing Then
            Try
                _phones = New PhoneServer(If(_set.PhonePort > 0, _set.PhonePort, 9997)) With {.Find = AddressOf Here, .CodeText = AddressOf PairText}
                If _set.PhonePort <> _phones.Port Then _set.PhonePort = _phones.Port : SaveNow()
                DebugLog.Write("home", "answers phones on port " & _phones.Port)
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

    ' Called on other threads.
    Private Function Here(nonce As String) As String
        Return Home.Answer(nonce, _set.PhoneKey, Environment.MachineName, If(Other OrElse Not _server.IsInstalled, 0, _server.Port), If(_phones Is Nothing, 0, _phones.Port))
    End Function

    ''' <summary>What the phone needs, for the QR code or for a phone that knows the four digits.</summary>
    Private Function PairText(ip As String) As String
        Return Pairing.Create(If(Other, _set.OtherUrl, _server.LanUrl(ip)), If(Other, _set.OtherKey, _server.ApiKey), If(_phones Is Nothing, "", ip & ":" & _phones.Port), _set.PhoneKey)
    End Function

    Private Async Sub PhoneClick(o As Object, e As EventArgs)
        If _client Is Nothing OrElse _busy Then Say(L("Prowlarr is not ready yet. Try again in a moment.", "Το Prowlarr δεν είναι έτοιμο ακόμα. Δοκίμασε σε λίγο."), True) : Return
        If Other AndAlso New Uri(_set.OtherUrl).IsLoopback Then
            MessageBox.Show(Me, L("The other Prowlarr in Settings has an address that works only on this computer. For the phone, write there its address in your home network, or use EbookScout's own Prowlarr.", "Το άλλο Prowlarr στις Ρυθμίσεις έχει διεύθυνση που δουλεύει μόνο σε αυτόν τον υπολογιστή. Για το κινητό, γράψε εκεί τη διεύθυνσή του στο δίκτυο του σπιτιού, ή χρησιμοποίησε το Prowlarr του EbookScout."), "EbookScout", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Dim ip = Home.Address()
        If ip = "" Then Say(L("This computer is not in a home network now.", "Ο υπολογιστής δεν είναι σε δίκτυο σπιτιού τώρα."), True) : Return
        bPhone.Enabled = False
        Try
            If Not _set.PhonesOn Then
                _set.PhonesOn = True : SaveNow()
                Await Firewall.OfferAsync(Me, _set)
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
            _set.PhonesOn = False : _set.PhoneKey = "" : SaveNow() : StartPhones()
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
