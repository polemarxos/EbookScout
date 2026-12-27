package com.polemarxos.ebookscout

import android.Manifest
import android.content.ActivityNotFoundException
import android.content.Intent
import android.net.Uri
import android.os.Build
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.grid.*
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material.icons.automirrored.filled.MenuBook
import androidx.compose.material.icons.filled.*
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalFocusManager
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import coil.compose.AsyncImage
import coil.request.ImageRequest

/** One size for the wall and for loading ahead, so that a picture that came early is found again. */
object Covers { const val WIDTH = 360; const val HEIGHT = 540 }

private val cloth = listOf(0xFF8E2C3A, 0xFF26684E, 0xFF2C4A86, 0xFF965C22, 0xFF603C7A, 0xFF226474, 0xFF5C623E)
private val gold = Color(0xFFE8C478)

/** The real cover, or cloth with the title in gold, also while the real one is on its way. */
@Composable
fun Cover(m: AppModel, b: Book, modifier: Modifier, by: String = b.author, title: Boolean = by.isNotEmpty() || b.author.isEmpty()) {
    val ctx = LocalContext.current
    Box(modifier.aspectRatio(2f / 3).clip(RoundedCornerShape(6.dp)).background(Color(cloth[(b.key.hashCode() and 0xFFFFF) % cloth.size]))) {
        if (title) Column(Modifier.fillMaxSize().padding(8.dp).border(1.dp, gold.copy(alpha = 0.6f), RoundedCornerShape(3.dp)).padding(6.dp), Arrangement.SpaceBetween, Alignment.CenterHorizontally) {
            val longest = b.title.split(' ').maxOf { it.length } * androidx.compose.ui.platform.LocalDensity.current.fontScale
            val size = if (longest > 12) 8.5.sp else if (longest > 8.5) 10.sp else 12.sp
            Text(b.title, color = gold, fontFamily = FontFamily.Serif, fontWeight = FontWeight.Bold, fontSize = size, lineHeight = size * 1.25, textAlign = TextAlign.Center, maxLines = 6, overflow = TextOverflow.Ellipsis)
            Text(by, color = gold.copy(alpha = 0.85f), fontFamily = FontFamily.Serif, fontSize = 8.5.sp, lineHeight = 10.sp, textAlign = TextAlign.Center, maxLines = 2, overflow = TextOverflow.Ellipsis)
        }
        val u = Catalog.cover(b)
        if (u != null && !m.offline) AsyncImage(remember(u) { ImageRequest.Builder(ctx).data(u).size(Covers.WIDTH, Covers.HEIGHT).build() }, null, Modifier.fillMaxSize(), contentScale = ContentScale.Crop)
    }
}

@Composable
fun shelfName(s: String) = stringResource(when (s) {
    "trending" -> R.string.s_trending; "greek" -> R.string.s_greek; "classics" -> R.string.s_classics; "crime" -> R.string.s_crime; "thriller" -> R.string.s_thriller; "fantasy" -> R.string.s_fantasy; "scifi" -> R.string.s_scifi
    "romance" -> R.string.s_romance; "historical" -> R.string.s_historical; "horror" -> R.string.s_horror; "biography" -> R.string.s_biography; "history" -> R.string.s_history; "science" -> R.string.s_science; else -> R.string.s_children
})

/** Shows what is chosen, and opens the list of all. */
@Composable
private fun Choose(icon: ImageVector, all: List<Pair<String, String>>, now: String, modifier: Modifier, set: (String) -> Unit) {
    var open by remember { mutableStateOf(false) }
    Box(modifier) {
        Surface({ open = true }, Modifier.fillMaxWidth().heightIn(min = 48.dp), shape = RoundedCornerShape(12.dp), color = Panel) {
            Row(Modifier.padding(12.dp, 8.dp, 6.dp, 8.dp), verticalAlignment = Alignment.CenterVertically) {
                // With large letters the words need the room.
                if (androidx.compose.ui.platform.LocalDensity.current.fontScale < 1.2f) { Icon(icon, null, Modifier.size(18.dp), tint = Tan); Spacer(Modifier.width(8.dp)) }
                Text(all.firstOrNull { it.first == now }?.second ?: all[0].second, Modifier.weight(1f), maxLines = 2, overflow = TextOverflow.Ellipsis, style = MaterialTheme.typography.labelLarge)
                Icon(Icons.Default.ArrowDropDown, null, tint = Dim)
            }
        }
        DropdownMenu(open, { open = false }) {
            all.forEach { (k, t) -> DropdownMenuItem({ Text(t, color = if (k == now) MaterialTheme.colorScheme.primary else Color.Unspecified) }, { open = false; if (k != now) set(k) }, trailingIcon = if (k == now) ({ Icon(Icons.Default.Check, null, tint = MaterialTheme.colorScheme.primary) }) else null) }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun BooksScreen(m: AppModel, snack: SnackbarHostState, go: (Page) -> Unit, nav: @Composable () -> Unit) {
    val focus = LocalFocusManager.current
    Scaffold(snackbarHost = { SnackbarHost(snack) }, bottomBar = nav, topBar = {
        TopAppBar({ Text("EbookScout", fontWeight = FontWeight.Bold) }, actions = {
            IconButton({ go(Page.CONNECT) }) { Icon(Icons.Default.Computer, stringResource(R.string.computer), tint = m.link.color) }
            IconButton({ go(Page.NETWORK) }) { Icon(Icons.Default.VpnLock, stringResource(R.string.network), tint = if (!m.wgOn) Dim else when (m.netUp) { true -> Good; false -> Bad; null -> Tan }) }
            IconButton({ go(Page.SETTINGS) }) { Icon(Icons.Default.Settings, stringResource(R.string.settings)) }
        })
    }) { pad ->
        val grid = rememberLazyGridState()
        var seen by remember { mutableIntStateOf(m.wallKey) }
        LaunchedEffect(m.wallKey) { if (seen != m.wallKey) { seen = m.wallKey; grid.scrollToItem(0) } }
        val end by remember { derivedStateOf { (grid.layoutInfo.visibleItemsInfo.lastOrNull()?.index ?: 0) >= grid.layoutInfo.totalItemsCount - 12 } }
        LaunchedEffect(end, m.wall.size) { if (end && m.wall.isNotEmpty()) m.loadWall(false) }
        LazyVerticalGrid(GridCells.Adaptive(104.dp), Modifier.padding(pad).fillMaxSize(), grid, contentPadding = PaddingValues(12.dp, 0.dp, 12.dp, 16.dp), horizontalArrangement = Arrangement.spacedBy(10.dp), verticalArrangement = Arrangement.spacedBy(14.dp)) {
            item("top", { GridItemSpan(maxLineSpan) }) {
                Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    OutlinedTextField(m.find, m::typed, Modifier.fillMaxWidth(), placeholder = { Text(stringResource(R.string.find)) }, singleLine = true, shape = RoundedCornerShape(14.dp), leadingIcon = { Icon(Icons.Default.Search, null) },
                        trailingIcon = { if (m.find.isNotEmpty()) IconButton({ m.typed("") }) { Icon(Icons.Default.Close, stringResource(R.string.clear)) } },
                        keyboardOptions = KeyboardOptions(imeAction = ImeAction.Search), keyboardActions = KeyboardActions(onSearch = { focus.clearFocus(); m.findNow() }))
                    if (m.find.isNotBlank()) OutlinedButton({ focus.clearFocus(); m.openTyped() }, Modifier.fillMaxWidth()) { Icon(Icons.Default.TravelExplore, null); Spacer(Modifier.width(8.dp)); Text(stringResource(R.string.exactly)) }
                    // Everything to choose from opens as a list, so nothing hides beyond the edge of the screen.
                    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                        if (m.find.isBlank()) Choose(Icons.Default.Category, Catalog.shelves.map { it.first to shelfName(it.first) }, m.shelf, Modifier.weight(1f)) { focus.clearFocus(); m.changeShelf(it) }
                        Choose(Icons.Default.Language, listOf("" to stringResource(R.string.any), "el" to stringResource(R.string.first_el), "en" to stringResource(R.string.first_en)), m.language, Modifier.weight(1f)) { focus.clearFocus(); m.changeLanguage(it) }
                    }
                    if (m.server == null) ConnectCard { go(Page.CONNECT) }
                }
            }
            items(m.wall, { it.key }) { b ->
                Column(Modifier.clip(RoundedCornerShape(6.dp)).clickable { focus.clearFocus(); m.open(b) }) {
                    Box {
                        val d = Downloads.find(b) ?: Downloads.find(b, true)
                        val badge = if (d != null) stringResource(when (d.state) { Load.DONE -> R.string.b_ready; Load.PAUSED -> R.string.b_paused; Load.CHOOSING -> R.string.b_choose; else -> R.string.b_way }) else if (b.inGreek && m.language == "el" && !TextTools.hasGreek(b.title)) stringResource(R.string.b_greek) else ""
                        Cover(m, b, Modifier.fillMaxWidth(), if (badge.isEmpty()) b.author else "", true)
                        if (badge.isNotEmpty()) Text(badge, Modifier.align(Alignment.BottomStart).padding(5.dp).clip(RoundedCornerShape(5.dp)).background(if (d == null) Color(0xE6242E3C) else Main).padding(6.dp, 2.dp), color = Color.White, style = MaterialTheme.typography.labelSmall)
                    }
                    Text(b.title, Modifier.padding(top = 6.dp), maxLines = 2, overflow = TextOverflow.Ellipsis, style = MaterialTheme.typography.bodySmall, fontWeight = FontWeight.SemiBold)
                    Text(b.author, color = Dim, maxLines = 1, overflow = TextOverflow.Ellipsis, style = MaterialTheme.typography.labelSmall)
                }
            }
            item("end", { GridItemSpan(maxLineSpan) }) {
                Column(Modifier.fillMaxWidth().padding(24.dp), horizontalAlignment = Alignment.CenterHorizontally) {
                    if (m.wallBusy) CircularProgressIndicator()
                    else if (m.wallError) { Text(stringResource(R.string.wall_error), color = Dim, textAlign = TextAlign.Center); TextButton({ m.loadWall(true) }) { Text(stringResource(R.string.again)) } }
                    else if (m.wall.isEmpty() && !m.offline) Text(stringResource(R.string.wall_none), color = Dim, textAlign = TextAlign.Center)
                }
            }
        }
    }
}

@Composable
fun ConnectCard(go: () -> Unit) = Card(go, Modifier.fillMaxWidth(), colors = CardDefaults.cardColors(Panel)) {
    Row(Modifier.padding(14.dp), verticalAlignment = Alignment.CenterVertically) {
        Icon(Icons.Default.Computer, null, tint = Tan); Spacer(Modifier.width(12.dp))
        Column(Modifier.weight(1f)) { Text(stringResource(R.string.cc_title), style = MaterialTheme.typography.titleSmall); Text(stringResource(R.string.cc_text), color = Dim, style = MaterialTheme.typography.bodySmall) }
        Icon(Icons.Default.ChevronRight, null)
    }
}

@Composable
fun languageOf(r: Release): String = stringResource(when (r.language) { "" -> R.string.l_none; "el" -> if (r.guessed) R.string.l_el_maybe else R.string.l_el; "en" -> if (r.guessed) R.string.l_en_maybe else R.string.l_en; else -> R.string.l_other })

private fun few(names: List<String>) = names.take(3).joinToString() + if (names.size > 3) " +${names.size - 3}" else ""

/** Which indexers are still asked, and which gave only an error. */
@Composable
private fun Waiting(waits: List<String>, bad: List<String>) = Surface(color = Panel) {
    Row(Modifier.fillMaxWidth().navigationBarsPadding().padding(16.dp, 10.dp), verticalAlignment = Alignment.CenterVertically) {
        if (waits.isNotEmpty()) { CircularProgressIndicator(Modifier.size(16.dp), strokeWidth = 2.dp); Spacer(Modifier.width(12.dp)) }
        Column {
            if (waits.isNotEmpty()) Text(stringResource(R.string.waiting_for, few(waits)), color = Dim, style = MaterialTheme.typography.bodySmall)
            if (bad.isNotEmpty()) Text(stringResource(R.string.not_working, few(bad)), color = Tan, style = MaterialTheme.typography.bodySmall)
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun BookScreen(m: AppModel, b: Book, snack: SnackbarHostState, go: (Page) -> Unit, back: () -> Unit) {
    val ctx = LocalContext.current
    val key = m.resultKey(b); val part = m.part?.takeIf { it.first == key }?.second
    // While the search goes on: what has come so far.
    val done = m.results[key]; val shown = (done ?: part?.list)?.filter { it.match > 0 }
    val waits = if (done == null) part?.waiting.orEmpty() else emptyList(); val bad = m.broken[key].orEmpty()
    val greek = m.wantsGreek(b); val have = m.kept(b)
    var chosen by remember { mutableStateOf<Release?>(null) }
    var warned by remember { mutableStateOf<Release?>(null) }
    var asked by remember { mutableStateOf<Release?>(null) }
    val allow = rememberLauncherForActivityResult(ActivityResultContracts.RequestMultiplePermissions()) { got ->
        val r = asked; asked = null
        if (r != null) if (got[Manifest.permission.WRITE_EXTERNAL_STORAGE] == false) m.message = m.text(R.string.dl_allow) else m.download(b, r)
    }
    fun begin(r: Release) { asked = r; allow.launch(if (Build.VERSION.SDK_INT >= 33) arrayOf(Manifest.permission.POST_NOTIFICATIONS) else if (Build.VERSION.SDK_INT == 29) arrayOf(Manifest.permission.WRITE_EXTERNAL_STORAGE) else emptyArray()) }
    // At the bottom, so that nothing in the list moves when a line comes or goes.
    Scaffold(snackbarHost = { SnackbarHost(snack) }, bottomBar = { if (m.server != null && (waits.isNotEmpty() || bad.isNotEmpty())) Waiting(waits, bad) }, topBar = {
        TopAppBar({ Text(b.title, maxLines = 1, overflow = TextOverflow.Ellipsis) }, navigationIcon = { IconButton(back) { Icon(Icons.AutoMirrored.Default.ArrowBack, stringResource(R.string.back)) } },
            actions = { if (m.server != null) IconButton({ m.seek(b, true) }) { Icon(Icons.Default.Refresh, stringResource(R.string.again)) } })
    }) { pad ->
        LazyColumn(Modifier.padding(pad).fillMaxSize(), contentPadding = PaddingValues(16.dp, 4.dp, 16.dp, 24.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
            item("head") {
                Row {
                    Cover(m, b, Modifier.width(112.dp)); Spacer(Modifier.width(16.dp))
                    Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
                        Text(b.title, style = MaterialTheme.typography.titleLarge, fontWeight = FontWeight.Bold)
                        if (b.author.isNotEmpty()) Text(b.authors.joinToString(", "), color = Tan)
                        if (b.original.isNotEmpty()) Text(b.original, color = Dim, style = MaterialTheme.typography.bodySmall)
                        Text(listOfNotNull(b.year.takeIf { it > 0 }?.toString(), b.rating.takeIf { it > 0 }?.let { "★ " + String.format(java.util.Locale.getDefault(), "%.1f", it) }).joinToString("  ·  "), color = Dim, style = MaterialTheme.typography.bodySmall)
                    }
                }
            }
            val about = m.abouts[b.key].orEmpty()
            if (about.isNotEmpty()) item("about") { var all by remember { mutableStateOf(false) }; Text(about, Modifier.clickable { all = !all }, color = Dim, maxLines = if (all) Int.MAX_VALUE else 4, overflow = TextOverflow.Ellipsis, style = MaterialTheme.typography.bodyMedium) }
            item("kind") {
                SingleChoiceSegmentedButtonRow(Modifier.fillMaxWidth()) {
                    SegmentedButton(!m.audio, { m.changeAudio(false) }, SegmentedButtonDefaults.itemShape(0, 2), icon = { Icon(Icons.AutoMirrored.Default.MenuBook, null, Modifier.size(18.dp)) }) { Text("Ebook") }
                    SegmentedButton(m.audio, { m.changeAudio(true) }, SegmentedButtonDefaults.itemShape(1, 2), icon = { Icon(Icons.Default.Headphones, null, Modifier.size(18.dp)) }) { Text("Audiobook") }
                }
            }
            if (have != null) item("have") {
                if (have.state == Load.DONE) Button({ m.start(ctx, have) }, Modifier.fillMaxWidth()) { Text(stringResource(if (m.audio) R.string.listen else R.string.read)) }
                else OutlinedButton({ go(Page.MINE) }, Modifier.fillMaxWidth()) { Text(stringResource(R.string.in_mine)) }
            }
            if (m.server == null) item("connect") { ConnectCard { go(Page.CONNECT) } }
            else if (shown.isNullOrEmpty()) item("empty") {
                Column(Modifier.fillMaxWidth().padding(16.dp, 28.dp), horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(12.dp)) {
                    val error = m.findError?.takeIf { it.first == m.resultKey(b) }?.second
                    if (error == null && done == null) CircularProgressIndicator()
                    Text(error ?: if (done == null) stringResource(R.string.looking) else if (m.link == Link.WARN) m.linkText else stringResource(if (m.audio) R.string.none_audio else R.string.none), color = Dim, textAlign = TextAlign.Center)
                    if (error != null || done != null) TextButton({ m.seek(b, true) }) { Text(stringResource(R.string.again)) }
                }
            } else {
                // Said before anything is downloaded, but only when all have answered: a Greek one may still come.
                if (done != null && greek && shown.none { it.language == "el" }) item("note") { Text(stringResource(R.string.no_greek), color = Tan, style = MaterialTheme.typography.bodyMedium) }
                items(shown, { "${it.indexerId}|${it.guid}|${it.title}" }) { r ->
                    Card({ chosen = r }, Modifier.fillMaxWidth(), colors = CardDefaults.cardColors(Panel)) {
                        Column(Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                            Text(r.title + if (r.pack) "  (" + stringResource(R.string.pack) + ")" else "", color = if (r.match < 2) Dim else MaterialTheme.colorScheme.onSurface, style = MaterialTheme.typography.bodyMedium)
                            Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                                if (r.format.isNotEmpty()) Text(r.format, Modifier.clip(RoundedCornerShape(6.dp)).background(Main).padding(8.dp, 2.dp), color = Color.White, style = MaterialTheme.typography.labelMedium)
                                Text(languageOf(r), Modifier.weight(1f), color = if (r.language == "el") Good else if (r.language.isNotEmpty() && greek) Tan else Dim, style = MaterialTheme.typography.bodySmall, maxLines = 1, overflow = TextOverflow.Ellipsis)
                                Text(TextTools.size(r.size), style = MaterialTheme.typography.bodySmall)
                                Text("▲ ${r.seeders}", color = if (r.seeders >= 3) Good else if (r.seeders == 0) Bad else Tan, style = MaterialTheme.typography.bodySmall)
                            }
                            Text(r.indexer, color = Dim, style = MaterialTheme.typography.labelSmall)
                        }
                    }
                }
            }
        }
    }
    chosen?.let { r ->
        ModalBottomSheet({ chosen = null }) {
            Column(Modifier.padding(20.dp, 0.dp, 20.dp, 20.dp).navigationBarsPadding(), verticalArrangement = Arrangement.spacedBy(10.dp)) {
                Text(r.title, style = MaterialTheme.typography.titleSmall)
                Text(listOf(r.format, languageOf(r), TextTools.size(r.size), r.indexer).filter { it.isNotEmpty() }.joinToString(" · "), color = Dim, style = MaterialTheme.typography.bodySmall)
                val foreign = greek && r.language.isNotEmpty() && r.language != "el"
                Button({ chosen = null; if (m.metered() || (!m.wgOn && !m.choices.noticeSeen)) warned = r else begin(r) }, Modifier.fillMaxWidth(), enabled = !m.working && have == null) {
                    Icon(Icons.Default.Download, null); Spacer(Modifier.width(8.dp)); Text(stringResource(if (!foreign) R.string.dl else if (r.language != "en") R.string.dl_not_greek else if (r.guessed) R.string.dl_en_maybe else R.string.dl_en))
                }
                if (r.infoUrl.startsWith("http", true)) TextButton({ try { ctx.startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(r.infoUrl))) } catch (_: ActivityNotFoundException) { } }, Modifier.fillMaxWidth()) { Text(stringResource(R.string.page)) }
            }
        }
    }
    warned?.let { r -> AlertDialog({ warned = null }, text = { Text(listOfNotNull(if (m.metered()) stringResource(R.string.dl_metered, TextTools.size(r.size)) else null, if (!m.wgOn && !m.choices.noticeSeen) stringResource(R.string.notice) else null).joinToString("\n\n")) },
        confirmButton = { TextButton({ warned = null; m.choices.noticeSeen = true; begin(r) }) { Text(stringResource(R.string.go_on)) } }, dismissButton = { TextButton({ warned = null }) { Text(stringResource(R.string.cancel)) } }) }
}
