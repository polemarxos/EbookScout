package com.polemarxos.ebookscout

import android.content.Intent
import android.graphics.Color as AColor
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.SystemBarStyle
import androidx.activity.compose.BackHandler
import androidx.activity.compose.LocalActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.viewModels
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.MenuBook
import androidx.compose.material.icons.filled.*
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.saveable.rememberSaveableStateHolder
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp

internal val Back = Color(0xFF121820)
internal val Panel = Color(0xFF1A222D)
internal val Main = Color(0xFF1E8462)
internal val Tan = Color(0xFFE7AC60)
internal val Good = Color(0xFF5EC98C)
internal val Bad = Color(0xFFF07A70)
internal val Dim = Color(0xFF9FB0C2)
private val scheme = darkColorScheme(
    primary = Color(0xFF5CD0A2), onPrimary = Color(0xFF00291B), primaryContainer = Main, onPrimaryContainer = Color.White,
    secondaryContainer = Color(0xFF1C5846), onSecondaryContainer = Color.White, background = Back, onBackground = Color(0xFFE9EEF4),
    surface = Back, onSurface = Color(0xFFE9EEF4), surfaceVariant = Panel, onSurfaceVariant = Dim, surfaceContainer = Panel,
    surfaceContainerHigh = Panel, surfaceContainerHighest = Color(0xFF242E3C), surfaceContainerLow = Panel, outline = Color(0xFF5B6B7E), outlineVariant = Color(0xFF303D4E),
)
internal val Link.color get() = when (this) { Link.OK -> Good; Link.ERROR -> Bad; Link.BUSY -> Dim; else -> Tan }

class MainActivity : ComponentActivity() {
    private val model: AppModel by viewModels()
    private var toMine by mutableIntStateOf(0)
    private var pending by mutableStateOf<String?>(null)

    override fun onCreate(savedInstanceState: Bundle?) {
        enableEdgeToEdge(SystemBarStyle.dark(AColor.TRANSPARENT), SystemBarStyle.dark(AColor.TRANSPARENT))
        super.onCreate(savedInstanceState)
        if (savedInstanceState == null) take(intent)
        setContent { App(model, pending, toMine) { pending = it } }
    }
    override fun onResume() { super.onResume(); model.wake() }
    override fun onStop() { super.onStop(); model.sleep() }
    override fun onNewIntent(intent: Intent) { super.onNewIntent(intent); take(intent) }
    private fun take(i: Intent?) {
        if (i?.getBooleanExtra("downloads", false) == true) { model.close(); toMine++ }
        // the notice of the player: the book that was heard last
        if (i?.getBooleanExtra("listen", false) == true && model.listening == null) { val id = getSharedPreferences("ebookscout", 0).getString("listened", ""); model.listening = Downloads.items.firstOrNull { it.id == id } }
        if (i?.action == Intent.ACTION_VIEW) pending = i.dataString
    }
}

/** BOOKS and MINE have the bar below; the others lie over them and go back. */
enum class Page { BOOKS, MINE, CONNECT, NETWORK, SETTINGS }

@Composable
fun App(m: AppModel, pending: String? = null, toMine: Int = 0, first: Page = Page.BOOKS, setPending: (String?) -> Unit = {}) = MaterialTheme(colorScheme = scheme) {
    if (m.agreed) Pages(m, pending, toMine, first, setPending) else LegalScreen(m)
}

/** What the app is for. Shown once, before anything starts. */
@Composable
private fun LegalScreen(m: AppModel) {
    val activity = LocalActivity.current
    Scaffold(bottomBar = {
        Row(Modifier.fillMaxWidth().navigationBarsPadding().padding(20.dp, 12.dp), Arrangement.spacedBy(12.dp)) {
            OutlinedButton({ activity?.finish() }, Modifier.weight(1f)) { Text(stringResource(R.string.exit)) }
            Button({ m.agree() }, Modifier.weight(1f)) { Text(stringResource(R.string.agree)) }
        }
    }) { p ->
        Column(Modifier.padding(p).fillMaxSize().verticalScroll(rememberScrollState()).padding(20.dp), Arrangement.spacedBy(16.dp)) {
            Text(stringResource(R.string.legal), style = MaterialTheme.typography.headlineSmall)
            for (t in listOf(R.string.legal_1, R.string.legal_2, R.string.legal_3, R.string.legal_4)) Text(stringResource(t))
        }
    }
}

@Composable
private fun Pages(m: AppModel, pending: String?, toMine: Int, first: Page, setPending: (String?) -> Unit) {
    var tab by rememberSaveable { mutableStateOf(if (first == Page.MINE) first else Page.BOOKS) }
    var over by rememberSaveable { mutableStateOf(listOf(first).filter { it > Page.MINE }) }
    val go: (Page) -> Unit = { if (it > Page.MINE) over = over + it else { over = emptyList(); m.listening = null; m.close(); tab = it } }
    LaunchedEffect(toMine) { if (toMine > 0) go(Page.MINE) }
    val snack = remember { SnackbarHostState() }
    val msg = m.message
    LaunchedEffect(msg) { if (msg != null) { snack.showSnackbar(msg, duration = SnackbarDuration.Long); if (m.message == msg) m.message = null } }
    val back: () -> Unit = { if (m.listening != null) m.listening = null else if (over.isNotEmpty()) over = over.dropLast(1) else if (m.opened != null) m.close() else tab = Page.BOOKS }
    BackHandler(m.listening != null || over.isNotEmpty() || m.opened != null || tab != Page.BOOKS, back)
    val places = rememberSaveableStateHolder()
    val nav: @Composable () -> Unit = {
        NavigationBar(containerColor = Panel) {
            NavigationBarItem(tab == Page.BOOKS, { go(Page.BOOKS) }, { Icon(Icons.AutoMirrored.Default.MenuBook, null) }, label = { Text(stringResource(R.string.books)) })
            val busy = Downloads.items.count { it.active }
            NavigationBarItem(tab == Page.MINE, { go(Page.MINE) }, { BadgedBox({ if (busy > 0) Badge { Text("$busy") } }) { Icon(Icons.Default.LibraryBooks, null) } }, label = { Text(stringResource(R.string.my_books)) })
        }
    }
    val book = m.opened; val heard = m.listening
    if (heard != null) ListenScreen(m, heard, snack, back) else when (over.lastOrNull()) {
        Page.CONNECT -> ConnectScreen(m, snack, back)
        Page.NETWORK -> NetworkScreen(m, snack, back)
        Page.SETTINGS -> SettingsScreen(m, snack, go, back)
        // Each page keeps its place while a book is open.
        else -> if (book != null) places.SaveableStateProvider("book" + book.key) { BookScreen(m, book, snack, go, back) }
        else places.SaveableStateProvider(tab.name) { if (tab == Page.MINE) MineScreen(m, snack, go, nav) else BooksScreen(m, snack, go, nav) }
    }
    if (pending != null) AlertDialog({ setPending(null) }, text = { Text(Server.fromCode(pending)?.let { stringResource(R.string.pair_ask, it.url) } ?: stringResource(R.string.bad_code)) },
        confirmButton = { TextButton({ if (Server.fromCode(pending) != null) { m.take(pending); if (over.lastOrNull() == Page.CONNECT) over = over.dropLast(1) }; setPending(null) }) { Text(stringResource(if (Server.fromCode(pending) == null) R.string.close else R.string.connect)) } },
        dismissButton = { if (Server.fromCode(pending) != null) TextButton({ setPending(null) }) { Text(stringResource(R.string.cancel)) } })
    m.offer?.let { c -> if (pending == null) AlertDialog({ m.offer = null }, title = { Text(stringResource(R.string.fi_offer)) }, text = { Text(stringResource(R.string.fi_offer_text, c.name, c.address)) },
        confirmButton = { TextButton({ m.join(c) { if (over.lastOrNull() == Page.CONNECT) over = over.dropLast(1) } }) { Text(stringResource(R.string.connect)) } }, dismissButton = { TextButton({ m.offer = null }) { Text(stringResource(R.string.not_now)) } }) }
    m.digits?.let { d -> AlertDialog({ }, title = { Text(if (d.isEmpty()) stringResource(R.string.connecting) else d.take(3) + " " + d.drop(3), Modifier.fillMaxWidth(), textAlign = TextAlign.Center, style = if (d.isEmpty()) MaterialTheme.typography.headlineSmall else MaterialTheme.typography.displaySmall) },
        text = { Column { if (d.isNotEmpty()) Text(stringResource(R.string.fi_digits)); LinearProgressIndicator(Modifier.fillMaxWidth().padding(top = 16.dp)) } }, confirmButton = { }, dismissButton = { TextButton({ m.stopJoin() }) { Text(stringResource(R.string.cancel)) } }) }
    Downloads.items.firstOrNull { it.state == Load.CHOOSING && it.id !in m.later }?.let { d -> PickDialog(d) { m.later += d.id } }
}
