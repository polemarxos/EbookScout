Imports System.Net.Http

''' <summary>The machinery: network engine, the own Prowlarr, and new versions.</summary>
Partial Public Class MainForm
    Private ReadOnly _server As New PortableServer(Path.Combine(AppContext.BaseDirectory, "tools"))
    Private ReadOnly lConn As Label = Ui.Lbl("", Ui.Dim2), lNet As Label = Ui.Lbl("", Ui.Dim2)
    Private ReadOnly _stop As New CancellationTokenSource()
    Private WithEvents Watch As New System.Windows.Forms.Timer With {.Interval = 5000}
    Private _client As ProwlarrClient
    Private _busy, _noIndexers, _begun, _loginSeen As Boolean
    Private _misses, _ticks As Integer
    Private _nextSetup, _nextServerUpdate As Date

    Private ReadOnly Property Other As Boolean
        Get
            Return _set.OtherUrl <> ""
        End Get
    End Property

    Protected Overrides Async Sub OnShown(e As EventArgs)
        MyBase.OnShown(e)
        If _demo OrElse _begun Then Return
        _begun = True
        _server.WantDebug = _set.DebugLog : _server.WantLan = _set.PhonesOn
        Dim wall As Task = Nothing
        If _set.Net = NetMode.Direct Then wall = LoadWallAsync(True)
        Await StartNetAsync(True)
        If _closing Then Return
        ' With a chosen network nothing is asked before it is up.
        If wall Is Nothing Then wall = LoadWallAsync(True)
        Await _down.LookAtOldAsync()
        If _closing Then Return
        DownTimer.Start()
        Await ServerAsync()
        If Not _closing Then Await OfferPhonesAsync()
        If Not _closing Then StartPhones()
        If _closing Then Return
        _nextServerUpdate = Date.Now.AddMinutes(10)
        Watch.Start()
        Await LookForUpdate(False)
    End Sub

    Private Async Function StartNetAsync(quiet As Boolean) As Task
        NetEngine.Mode = _set.Net
        lNet.ForeColor = Ui.Dim2 : lNet.Text = L("Network: connecting…", "Δίκτυο: σύνδεση…")
        If _set.NetToken = "" Then _set.NetToken = NetEngine.NewToken()
        NetEngine.Token = _set.NetToken : NetEngine.ProxyPort = _set.NetProxyPort
        Try
            Await NetEngine.StartAsync(_set.Net, _set.NetCard, _set.WireGuard, False)
            _set.NetProxyPort = NetEngine.ProxyPort
            SaveNow()
            Await ShowNetAsync()
        Catch ex As NetException
            lNet.ForeColor = Ui.Bad : lNet.Text = Ui.Explain(ex)
            If Not quiet Then Throw
        End Try
    End Function

    Private Async Function ShowNetAsync() As Task
        If Not NetEngine.Running Then Return
        If _set.Net = NetMode.Direct Then lNet.Text = "" : Return
        Dim s = Await NetEngine.StatusAsync()
        If _closing Then Return
        lNet.ForeColor = If(s.Up, Ui.Good, Ui.Bad)
        lNet.Text = If(_set.Net = NetMode.WireGuard, "WireGuard", _set.NetCard) & If(s.Up, L(": on, everything goes through it", ": ενεργό, όλα περνούν από εδώ"), L(": down, nothing is sent", ": εκτός, δεν στέλνεται τίποτα"))
    End Function

    ''' <summary>Installs the own Prowlarr if it is not there yet, starts it if it does not run, and connects.</summary>
    Private Async Function ServerAsync() As Task
        If _busy OrElse _closing Then Return
        _busy = True
        Try
            Dim url = _set.OtherUrl, key = _set.OtherKey
            If Not Other Then
                If Not _server.IsInstalled Then
                    If Date.Now < _nextSetup Then Return
                    Tell(L("Downloading Prowlarr, once: ", "Λήψη του Prowlarr, μία φορά: ") & "0%", Ui.Dim2)
                    Await _server.InstallAsync(New Progress(Of Double)(Sub(v) If Not _closing AndAlso _busy AndAlso Not _server.IsInstalled Then Tell(L("Downloading Prowlarr, once: ", "Λήψη του Prowlarr, μία φορά: ") & CInt(v * 100) & "%", Ui.Dim2)), _stop.Token)
                    If _closing Then Return
                    Tell(L("First start of Prowlarr…", "Πρώτη εκκίνηση του Prowlarr…"), Ui.Dim2)
                    Dim pass = PortableServer.NewPassword()
                    DebugLog.Hide(pass)
                    Await _server.FirstStartAsync(pass, _stop.Token)
                    _set.SrvUser = PortableServer.User : _set.SrvPass = pass : _loginSeen = True : _set.ProxySet = ServerNet.Wanted
                    SaveNow()
                ElseIf Not Await _server.IsRunningAsync() Then
                    Tell(L("Starting Prowlarr…", "Ξεκινά το Prowlarr…"), Ui.Dim2)
                    Await _server.StartAsync(_stop.Token)
                Else
                    Await _server.SettleAsync()
                End If
                Await ProxyAsync() : Await LoginAsync()
                url = _server.LocalUrl : key = _server.ApiKey
            End If
            Dim c As New ProwlarrClient(url, key)
            Using cts As New CancellationTokenSource(15000)
                Dim v = Await c.VersionAsync(cts.Token), n = Await c.CountAsync("indexer", cts.Token)
                If _closing Then c.Dispose() : Return
                ' The old one may still be asked by a search that runs, so it is not disposed here.
                _client = c : _noIndexers = n = 0 : _misses = 0
                Tell($"Prowlarr {v} · " & If(n = 0, L("no indexers yet", "χωρίς indexers ακόμα"), n & " indexers"), If(n = 0, Ui.Tan, Ui.Good))
            End Using
        Catch ex As Exception
            If _closing Then Return
            _client = Nothing
            If Not Other AndAlso Not _server.IsInstalled Then _nextSetup = Date.Now.AddMinutes(5)
            DebugLog.Write("prowlarr", ex.ToString())
            Tell(L("Prowlarr is not ready, trying again by itself. ", "Το Prowlarr δεν είναι έτοιμο, γίνεται νέα προσπάθεια μόνη της. ") & Ui.Explain(ex), Ui.Bad)
        Finally
            _busy = False
        End Try
        If Not _closing Then FindReleases()
    End Function

    Private Sub Tell(t As String, c As Color)
        lConn.Text = t : lConn.ForeColor = c
    End Sub

    ''' <summary>Prowlarr goes the same way as the app.</summary>
    Private Async Function ProxyAsync() As Task
        Dim want = ServerNet.Wanted
        If Not want AndAlso Not _set.ProxySet Then Return
        Using c As New ProwlarrClient(_server.LocalUrl, _server.ApiKey), cts As New CancellationTokenSource(15000)
            Await c.SetProxyAsync(want, ServerNet.Port, NetEngine.Token, cts.Token)
        End Using
        _set.ProxySet = want : SaveNow()
    End Function

    ''' <summary>If the first start broke off before the password was set, it is set now.</summary>
    Private Async Function LoginAsync() As Task
        If _set.SrvPass <> "" OrElse _loginSeen Then Return
        Dim pass = PortableServer.NewPassword()
        DebugLog.Hide(pass)
        Try
            Using c As New ProwlarrClient(_server.LocalUrl, _server.ApiKey), cts As New CancellationTokenSource(20000)
                Await c.SetLoginAsync(PortableServer.User, pass, cts.Token)
            End Using
        Catch ex As Exception When TypeOf ex Is HttpRequestException OrElse TypeOf ex Is OperationCanceledException OrElse TypeOf ex Is ProwlarrException
            DebugLog.Write("prowlarr", "the sign-in could not be set: " & ex.Message) ' the searches use the key and work without it
            Return
        End Try
        _set.SrvUser = PortableServer.User : _set.SrvPass = pass : _loginSeen = True : SaveNow()
    End Function

    ''' <summary>
    ''' Every five seconds. Whatever fell is started again: the engine at once, Prowlarr after two missed answers. That also covers
    ''' the updater of another Prowlarr on this computer, which ends every Prowlarr by name.
    ''' </summary>
    Private Async Sub Watch_Tick(o As Object, e As EventArgs) Handles Watch.Tick
        If _closing OrElse _busy OrElse NetEngine.Starting Then Return
        _ticks += 1
        Watch.Stop()
        Try
            If Not NetEngine.Running Then
                Await StartNetAsync(True)
                If NetEngine.Running AndAlso grid.Items.Count = 0 Then Await LoadWallAsync(True)
                If NetEngine.Running AndAlso _client IsNot Nothing AndAlso Not Other Then Await ServerAsync()
            Else
                Await ShowNetAsync()
            End If
            If _closing OrElse _server.UserStopped Then Return
            If _ticks Mod 6 = 0 AndAlso _wallFailed AndAlso _book Is Nothing AndAlso Not _wallBusy AndAlso NetEngine.Running Then Await LoadWallAsync(True)
            If _closing Then Return
            If _client Is Nothing Then
                If _ticks Mod 3 = 0 Then Await ServerAsync()
            Else
                Dim alive = False
                Try
                    Using cts As New CancellationTokenSource(8000)
                        Await _client.VersionAsync(cts.Token) : alive = True
                    End Using
                Catch ex As Exception When TypeOf ex Is HttpRequestException OrElse TypeOf ex Is OperationCanceledException OrElse TypeOf ex Is ProwlarrException
                End Try
                _misses = If(alive, 0, _misses + 1)
                If _misses >= 2 AndAlso Not _closing Then DebugLog.Write("prowlarr", "gone, starting again") : _client = Nothing : Await ServerAsync()
                If alive AndAlso Not _closing AndAlso Not Other AndAlso Date.Now >= _nextServerUpdate AndAlso _find Is Nothing AndAlso Not _getting Then Await UpdateServerAsync()
            End If
            If Not _closing Then Await NoteBlocksAsync()
            If Not _closing AndAlso Date.Now >= _updateLook Then Await LookForUpdate(False)
        Finally
            If Not _closing Then Watch.Start()
        End Try
    End Sub

    Private Async Function UpdateServerAsync() As Task
        _nextServerUpdate = Date.Now.AddHours(24)
        _busy = True
        Dim v As Version = Nothing
        Try
            v = Await _server.UpdateAsync(_stop.Token)
        Catch ex As Exception
            DebugLog.Write("prowlarr", "update: " & ex.Message)
        Finally
            _busy = False
        End Try
        If v IsNot Nothing AndAlso Not _closing Then Await ServerAsync()
    End Function

    Private Sub OpenProwlarr()
        If Other Then Ui.OpenShell(_set.OtherUrl) : Return
        If _client Is Nothing Then Say(L("Prowlarr is not ready yet. Try again in a moment.", "Το Prowlarr δεν είναι έτοιμο ακόμα. Δοκίμασε σε λίγο."), True) : Return
        Ui.OpenShell(If(_set.SrvPass = "", _server.LocalUrl, SignIn.Prepare(_server.LocalUrl, _set.SrvUser, _set.SrvPass)))
    End Sub

    Private Async Sub GuideClick(o As Object, e As EventArgs)
        Using f As New GuideForm(AddressOf OpenProwlarr)
            f.ShowDialog(Me)
        End Using
        If _closing Then Return
        _found.Clear()
        Await ServerAsync()
    End Sub

    Private Async Sub NetClick(o As Object, e As EventArgs)
        Dim before = (_set.Net, _set.NetCard, _set.WireGuard)
        Using d As New NetworkForm(_set, Async Function()
                                             Dim problem As Exception = Nothing
                                             Try
                                                 Await StartNetAsync(False)
                                             Catch ex As NetException
                                                 problem = ex ' Prowlarr still has to leave the old way at once
                                             End Try
                                             If Not Other AndAlso Await _server.IsRunningAsync() Then Await ProxyAsync()
                                             If problem IsNot Nothing Then Throw problem
                                         End Function)
            d.ShowDialog(Me)
        End Using
        SaveNow()
        If before.Equals((_set.Net, _set.NetCard, _set.WireGuard)) OrElse _closing Then Return
        Await LoadWallAsync(True)
        ' Prowlarr takes the new way also for its very first requests, so it starts again.
        If Not Other AndAlso Not _busy Then _client = Nothing : Await _server.SettleAsync()
        Await ServerAsync()
    End Sub

    Private Async Sub SettingsClick(o As Object, e As EventArgs)
        Dim phone = False, lang = _set.Language, other1 = _set.OtherUrl & "|" & _set.OtherKey, wish = _set.BookFormat
        Using f As New SettingsForm(_set, _server, AddressOf OpenProwlarr, AddressOf TakeIndexersAsync, AddressOf SaveLog)
            f.ShowDialog(Me) : phone = f.ThenPhone
        End Using
        If _closing Then Return
        DebugLog.Enabled = _set.DebugLog
        If _set.BookFormat <> wish Then WishChanged()
        SaveNow()
        If _set.Language <> lang Then Program.Restart = True : Close() : Return
        If other1 <> _set.OtherUrl & "|" & _set.OtherKey Then
            _found.Clear() : _client = Nothing
            If Other AndAlso _server.IsInstalled Then Await _server.StopAsync()
            Await ServerAsync()
        End If
        If phone AndAlso Not _closing Then PhoneClick(bPhone, EventArgs.Empty)
    End Sub

    Private Async Function TakeIndexersAsync(file As String) As Task(Of String)
        If _busy OrElse Other OrElse Not _server.IsInstalled Then Return L("Prowlarr is not ready yet. Try again in a moment.", "Το Prowlarr δεν είναι έτοιμο ακόμα. Δοκίμασε σε λίγο.")
        _busy = True
        Dim n As (Added As Integer, Replaced As Integer)
        Try
            n = Await _server.ImportIndexersAsync(file, _stop.Token)
        Finally
            _busy = False
        End Try
        _found.Clear() : Await ServerAsync()
        Return L($"{n.Added} indexers added, {n.Replaced} replaced.", $"Προστέθηκαν {n.Added} indexers, αντικαταστάθηκαν {n.Replaced}.")
    End Function

    Private Sub SaveLog()
        Using d As New SaveFileDialog With {.FileName = "EbookScout-log.zip", .Filter = "zip|*.zip"}
            If d.ShowDialog(Me) <> DialogResult.OK Then Return
            Try
                DebugLog.Save(d.FileName, $"EbookScout {Program.Current}{vbCrLf}{Runtime.InteropServices.RuntimeInformation.OSDescription}{vbCrLf}Prowlarr: {lConn.Text}{vbCrLf}Network: {_set.Net}, engine runs {NetEngine.Running}, {lNet.Text}{vbCrLf}{AboutPhones()}", _server.LogFiles())
            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
                MessageBox.Show(Me, ex.Message, "EbookScout", MessageBoxButtons.OK, MessageBoxIcon.Warning)
            End Try
        End Using
    End Sub

    ' ---- new versions of EbookScout

    Private ReadOnly lVersion As New LinkLabel With {.AutoSize = True, .LinkColor = Ui.Dim2, .ActiveLinkColor = Ui.Fore, .LinkBehavior = LinkBehavior.HoverUnderline, .Text = "EbookScout " & Program.Current.ToString(3)}
    Private ReadOnly bUpdate As Button
    Private _update As UpdateInfo
    Private _ready As String = ""
    Private _updateLook As Date = Date.MaxValue

    Private Async Function LookForUpdate(asked As Boolean) As Task
        _updateLook = Date.Now.AddMinutes(30)
        Try
            Using cts As New CancellationTokenSource(30000)
                _update = Await Updater.CheckAsync(Program.Current, cts.Token)
            End Using
            If _closing Then Return
            bUpdate.Visible = _update IsNot Nothing
            If _update IsNot Nothing Then bUpdate.Text = If(_ready <> "", L("Restart to update", "Επανεκκίνηση για ενημέρωση"), L("New version ", "Νέα έκδοση ") & _update.Version.ToString())
            If asked AndAlso _update Is Nothing Then Say(L("You have the newest version.", "Έχεις τη νεότερη έκδοση."))
            If asked AndAlso _update IsNot Nothing AndAlso _ready = "" AndAlso _set.AutoUpdate Then Say(L("Downloading the new version…", "Λήψη της νέας έκδοσης…"))
            If _update IsNot Nothing AndAlso _ready = "" AndAlso _set.AutoUpdate Then Await PrepareAsync()
        Catch ex As Exception When TypeOf ex Is HttpRequestException OrElse TypeOf ex Is OperationCanceledException OrElse TypeOf ex Is Text.Json.JsonException
            _updateLook = Date.Now.AddMinutes(10)
            DebugLog.Write("update", "check failed: " & ex.Message)
            If asked AndAlso Not _closing Then Say(L("The check for a new version did not work: ", "Ο έλεγχος για νέα έκδοση δεν έγινε: ") & ex.Message, True)
        End Try
    End Function

    ''' <summary>Downloads the new version. It goes in when EbookScout closes, or at once with the button.</summary>
    Private Function PrepareAsync() As Task
        ' The button can be pressed while it already comes down by itself.
        If _preparing Is Nothing OrElse _preparing.IsCompleted Then _preparing = GetNewAsync()
        Return _preparing
    End Function
    Private _preparing As Task

    Private Async Function GetNewAsync() As Task
        Try
            Dim fresh = Await Updater.DownloadAsync(_update, Program.UpdateDir, Nothing, _stop.Token)
            If _closing Then Return
            _ready = Path.Combine(fresh, "EbookScout.exe")
            DebugLog.Write("update", _update.Version.ToString() & " is ready")
            bUpdate.Text = L("Restart to update", "Επανεκκίνηση για ενημέρωση")
        Catch ex As Exception
            DebugLog.Write("update", "download failed: " & ex.Message)
            If Not _closing Then _updateLook = Date.Now.AddMinutes(10)
        End Try
    End Function

    Private Async Sub VersionClick(o As Object, e As EventArgs)
        Say(L("Looking for a new version…", "Έλεγχος για νέα έκδοση…"))
        Await LookForUpdate(True)
    End Sub

    Private Async Sub UpdateClick(o As Object, e As EventArgs)
        If _update Is Nothing Then Return
        bUpdate.Enabled = False
        If _ready = "" Then Say(L("Downloading the new version…", "Λήψη της νέας έκδοσης…")) : Await PrepareAsync()
        If _closing Then Return
        bUpdate.Enabled = True
        If _ready <> "" Then Program.NextExe = _ready : Close() Else Say(L("The update did not work. It is tried again later.", "Η ενημέρωση δεν έγινε. Θα δοκιμαστεί ξανά αργότερα."), True)
    End Sub

    ' ---- the end

    Protected Overrides Async Sub OnFormClosing(e As FormClosingEventArgs)
        MyBase.OnFormClosing(e)
        If _closing OrElse e.Cancel Then Return
        If _down.ActiveCount > 0 AndAlso Not _demo AndAlso e.CloseReason = CloseReason.UserClosing AndAlso Not Program.Restart AndAlso
            MessageBox.Show(Me, L("Some books are still on their way. They go on from the same point the next time you open EbookScout." & vbCrLf & vbCrLf & "Close now?", "Κάποια βιβλία κατεβαίνουν ακόμα. Θα συνεχίσουν από το ίδιο σημείο όταν ξανανοίξεις το EbookScout." & vbCrLf & vbCrLf & "Να κλείσει τώρα;"), "EbookScout", MessageBoxButtons.YesNo, MessageBoxIcon.Question) <> DialogResult.Yes Then
            e.Cancel = True : Program.NextExe = ""
            Return
        End If
        _closing = True
        Watch.Stop() : DownTimer.Stop() : typing.Stop() : _find?.Cancel() : _stop.Cancel()
        If _demo Then Return
        _phones?.Dispose() : _beacon?.Dispose()
        SaveNow()
        If _ready <> "" AndAlso Program.NextExe = "" AndAlso Not Program.Restart AndAlso e.CloseReason <> CloseReason.WindowsShutDown Then Program.NextExe = _ready : Program.Quiet = True
        If Program.Restart OrElse Not _server.IsInstalled OrElse Other OrElse e.CloseReason = CloseReason.WindowsShutDown Then Return
        ' Only its own Prowlarr is stopped, through its own address and key.
        e.Cancel = True : Enabled = False : Tell(L("Closing…", "Κλείνει…"), Ui.Dim2)
        Try
            Await _server.StopAsync()
        Catch ex As Exception
        End Try
        Close()
    End Sub
End Class
