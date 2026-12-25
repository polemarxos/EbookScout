package com.polemarxos.ebookscout

import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.compose.foundation.clickable
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material.icons.filled.*
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.journeyapps.barcodescanner.ScanContract
import com.journeyapps.barcodescanner.ScanOptions
import kotlinx.coroutines.launch

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun Sub(title: Int, snack: SnackbarHostState, back: () -> Unit, body: @Composable ColumnScope.() -> Unit) = Scaffold(snackbarHost = { SnackbarHost(snack) }, topBar = {
    TopAppBar({ Text(stringResource(title), maxLines = 1, overflow = androidx.compose.ui.text.style.TextOverflow.Ellipsis) }, navigationIcon = { IconButton(back) { Icon(Icons.AutoMirrored.Default.ArrowBack, stringResource(R.string.back)) } })
}) { pad -> Column(Modifier.padding(pad).imePadding().verticalScroll(rememberScrollState()).padding(20.dp, 4.dp, 20.dp, 28.dp), verticalArrangement = Arrangement.spacedBy(12.dp), content = body) }

/** The phone searches with the Prowlarr of the computer. */
@Composable
fun ConnectScreen(m: AppModel, snack: SnackbarHostState, back: () -> Unit) = Sub(R.string.computer, snack, back) {
    val scan = rememberLauncherForActivityResult(ScanContract()) { r -> r.contents?.let { if (m.take(it)) back() else m.message = m.text(R.string.bad_code) } }
    if (m.link != Link.NONE) Card(colors = CardDefaults.cardColors(Panel), modifier = Modifier.fillMaxWidth()) {
        Column(Modifier.padding(14.dp)) {
            Text(m.linkText, color = m.link.color)
            Row(Modifier.horizontalScroll(rememberScrollState())) { TextButton({ m.connect() }) { Text(stringResource(R.string.again)) }; TextButton({ m.forget() }) { Text(stringResource(R.string.forget)) } }
        }
    }
    LaunchedEffect(Unit) { if (m.link != Link.OK && m.link != Link.WARN) m.look() }
    Button({ m.look() }, Modifier.fillMaxWidth(), enabled = !m.finding) { Icon(Icons.Default.Computer, null); Spacer(Modifier.width(8.dp)); Text(stringResource(if (m.finding) R.string.fi_looking else R.string.fi_find)) }
    if (m.finding) LinearProgressIndicator(Modifier.fillMaxWidth())
    m.computers.filter { it.sync > 0 }.forEach { c ->
        Card({ m.join(c, back) }, Modifier.fillMaxWidth(), colors = CardDefaults.cardColors(Panel)) {
            Row(Modifier.padding(14.dp), verticalAlignment = Alignment.CenterVertically) {
                Icon(Icons.Default.Computer, null, tint = if (c.trusted) Good else Tan); Spacer(Modifier.width(14.dp))
                Column(Modifier.weight(1f)) { Text(c.name); Text(c.address + if (c.trusted) " · " + stringResource(R.string.fi_ours) else "", color = Dim, style = MaterialTheme.typography.bodySmall) }
                if (!c.trusted) Text(stringResource(R.string.connect), color = MaterialTheme.colorScheme.primary)
            }
        }
    }
    if (m.searched && !m.finding && m.computers.none { it.sync > 0 }) Text(stringResource(R.string.fi_none), color = Tan)
    HorizontalDivider()
    Text(stringResource(R.string.co_how), color = Dim)
    Text(stringResource(R.string.co_type), style = MaterialTheme.typography.titleMedium)
    var d by rememberSaveable { mutableStateOf("") }
    var a by rememberSaveable { mutableStateOf("") }
    OutlinedTextField(d, { v -> d = v.filter(Char::isDigit).take(4); if (d.length == 4 && !m.codeAddress) m.joinCode(d, "", back) }, Modifier.fillMaxWidth(), enabled = !m.codeBusy, singleLine = true, label = { Text(stringResource(R.string.co_digits)) },
        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number), textStyle = MaterialTheme.typography.headlineMedium.copy(textAlign = TextAlign.Center, letterSpacing = 8.sp))
    if (m.codeAddress) {
        OutlinedTextField(a, { a = it.trim() }, Modifier.fillMaxWidth(), enabled = !m.codeBusy, singleLine = true, label = { Text(stringResource(R.string.co_address)) }, placeholder = { Text("192.168.1.10:9997") }, keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Uri))
        Button({ m.joinCode(d, a, back) }, Modifier.fillMaxWidth(), enabled = d.length == 4 && !m.codeBusy) { Text(stringResource(R.string.connect)) }
    }
    if (m.codeBusy) LinearProgressIndicator(Modifier.fillMaxWidth())
    if (m.codeNote.isNotEmpty()) Text(m.codeNote, color = Tan)
    if (hasCamera()) Line(Icons.Default.QrCodeScanner, R.string.scan, true) { scan.launch(options()) }
    HorizontalDivider()
    var by by rememberSaveable { mutableStateOf(false) }
    TextButton({ by = !by }) { Text(stringResource(R.string.by_hand)) }
    if (by) {
        var url by rememberSaveable { mutableStateOf(m.server?.url ?: "") }
        var key by rememberSaveable { mutableStateOf("") }
        Text(stringResource(R.string.by_hand_how), color = Dim, style = MaterialTheme.typography.bodySmall)
        OutlinedTextField(url, { url = it }, Modifier.fillMaxWidth(), singleLine = true, label = { Text(stringResource(R.string.address)) }, placeholder = { Text("http://192.168.1.10:9896") }, keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Uri))
        OutlinedTextField(key, { key = it }, Modifier.fillMaxWidth(), singleLine = true, label = { Text(stringResource(R.string.api_key)) }, visualTransformation = PasswordVisualTransformation())
        Button({ DebugLog.hide(key.trim()); m.connect(Server(Server.clean(url), key.trim())) { if (it) back() } }, Modifier.fillMaxWidth(), enabled = url.isNotBlank() && key.isNotBlank() && m.link != Link.BUSY) { Text(stringResource(R.string.connect)) }
    }
}

private fun options() = ScanOptions().setDesiredBarcodeFormats(ScanOptions.QR_CODE).setBeepEnabled(false).setOrientationLocked(false).setPrompt("")

@Composable
fun hasCamera(): Boolean = LocalContext.current.packageManager.hasSystemFeature(android.content.pm.PackageManager.FEATURE_CAMERA_ANY)

@Composable
fun Line(icon: ImageVector, text: Int, on: Boolean, go: () -> Unit) = OutlinedButton(go, Modifier.fillMaxWidth(), enabled = on) { Icon(icon, null); Spacer(Modifier.width(8.dp)); Text(stringResource(text)) }

@Composable
private fun Tick(text: Int, on: Boolean, set: (Boolean) -> Unit) = Row(Modifier.fillMaxWidth().clickable { set(!on) }, verticalAlignment = Alignment.CenterVertically) { Text(stringResource(text), Modifier.weight(1f)); Switch(on, null) }

@Composable
private fun Go(icon: ImageVector, title: Int, note: String, color: androidx.compose.ui.graphics.Color, go: () -> Unit) = Card(go, Modifier.fillMaxWidth(), colors = CardDefaults.cardColors(Panel)) {
    Row(Modifier.padding(14.dp), verticalAlignment = Alignment.CenterVertically) { Icon(icon, null, tint = Tan); Spacer(Modifier.width(14.dp)); Column(Modifier.weight(1f)) { Text(stringResource(title)); Text(note, color = color, style = MaterialTheme.typography.bodySmall) }; Icon(Icons.Default.ChevronRight, null) }
}

@Composable
fun SettingsScreen(m: AppModel, snack: SnackbarHostState, go: (Page) -> Unit, back: () -> Unit) = Sub(R.string.settings, snack, back) {
    val ctx = LocalContext.current; val scope = rememberCoroutineScope()
    Go(Icons.Default.Computer, R.string.computer, if (m.link == Link.NONE) stringResource(R.string.set_none) else m.linkText, m.link.color) { go(Page.CONNECT) }
    Go(Icons.Default.VpnLock, R.string.network, stringResource(if (m.wgOn) R.string.wg_only else R.string.set_direct), if (!m.wgOn) Dim else if (m.netUp == true) Good else Bad) { go(Page.NETWORK) }
    Text(stringResource(R.string.set_format), Modifier.padding(top = 8.dp), style = MaterialTheme.typography.titleMedium)
    Row(Modifier.horizontalScroll(rememberScrollState()), horizontalArrangement = Arrangement.spacedBy(8.dp)) { for (f in listOf("EPUB", "PDF", "MOBI", "AZW3")) FilterChip(m.format == f, { m.changeFormat(f) }, { Text(f) }) }
    Text(stringResource(R.string.set_new), Modifier.padding(top = 8.dp), style = MaterialTheme.typography.titleMedium)
    m.update?.let { u ->
        Card(colors = CardDefaults.cardColors(Panel), modifier = Modifier.fillMaxWidth()) {
            Column(Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                Text(stringResource(R.string.up_new, u.version), color = Tan, style = MaterialTheme.typography.titleSmall)
                val p = m.updating
                if (p != null) LinearProgressIndicator({ p }, Modifier.fillMaxWidth()) else Button({ m.install(u) }, Modifier.fillMaxWidth()) { Text(stringResource(R.string.up_install)) }
            }
        }
    }
    var auto by remember { mutableStateOf(m.choices.autoUpdate) }
    Tick(R.string.up_auto, auto) { auto = it; m.changeAuto(it) }
    if (auto && android.os.Build.VERSION.SDK_INT >= 31 && !ctx.packageManager.canRequestPackageInstalls()) {
        Text(stringResource(R.string.up_allow_how), color = Dim, style = MaterialTheme.typography.bodySmall)
        TextButton({ try { ctx.startActivity(android.content.Intent(android.provider.Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES, android.net.Uri.parse("package:" + ctx.packageName))) } catch (_: android.content.ActivityNotFoundException) { } }) { Text(stringResource(R.string.up_allow)) }
    }
    Line(Icons.Default.SystemUpdate, R.string.up_check, true) { m.lookForUpdate(true) }
    Text(stringResource(R.string.set_help), Modifier.padding(top = 8.dp), style = MaterialTheme.typography.titleMedium)
    var debug by remember { mutableStateOf(m.choices.debug) }
    Tick(R.string.log_on, debug) { debug = it; m.choices.debug = it; DebugLog.on = it }
    Line(Icons.Default.BugReport, R.string.log_share, true) { scope.launch { try { ctx.startActivity(DebugLog.share(ctx, m.about())) } catch (e: java.io.IOException) { m.message = e.message } } }
    Text(stringResource(R.string.log_note), color = Dim, style = MaterialTheme.typography.bodySmall)
    Text("EbookScout ${m.version}", color = Dim)
}
