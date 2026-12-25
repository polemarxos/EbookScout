package com.polemarxos.ebookscout

import android.content.ActivityNotFoundException
import android.content.Context
import android.content.Intent
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.*
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.core.content.FileProvider
import kotlinx.coroutines.delay
import java.io.File
import java.io.IOException

private val kinds = mapOf("EPUB" to "application/epub+zip", "PDF" to "application/pdf", "MOBI" to "application/x-mobipocket-ebook", "AZW3" to "application/vnd.amazon.ebook", "AZW" to "application/vnd.amazon.ebook",
    "FB2" to "application/x-fictionbook+xml", "TXT" to "text/plain", "RTF" to "application/rtf", "DJVU" to "image/vnd.djvu", "CBZ" to "application/vnd.comicbook+zip", "CBR" to "application/vnd.comicbook-rar",
    "MP3" to "audio/mpeg", "M4B" to "audio/mp4", "M4A" to "audio/mp4", "OGG" to "audio/ogg", "OPUS" to "audio/ogg", "FLAC" to "audio/flac", "WAV" to "audio/wav", "AAC" to "audio/aac", "WMA" to "audio/x-ms-wma")

/** In the app that the phone has for this kind of book. */
fun openBook(c: Context, d: Download, send: Boolean = false, say: (String) -> Unit) {
    val f = File(d.file)
    if (!f.exists()) return say(c.getString(R.string.dl_gone))
    if (!send && BookLanguage.isProtected(f)) return say(c.getString(R.string.dl_drm))
    val kind = kinds[d.format] ?: "application/octet-stream"
    try {
        val u = FileProvider.getUriForFile(c, c.packageName + ".files", f)
        val i = if (send) Intent.createChooser(Intent(Intent.ACTION_SEND).setType(kind).putExtra(Intent.EXTRA_STREAM, u).addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION), null)
        else Intent(Intent.ACTION_VIEW).setDataAndType(u, kind).addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
        c.startActivity(i.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
    } catch (_: ActivityNotFoundException) { say(c.getString(R.string.no_reader, d.format)) } catch (_: IllegalArgumentException) { say(c.getString(R.string.dl_gone)) }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun MineScreen(m: AppModel, snack: SnackbarHostState, go: (Page) -> Unit, nav: @Composable () -> Unit) {
    val ctx = LocalContext.current
    /** "" = not asked yet, null = no answer. Asked through the very same way that the torrents take. */
    var address by remember { mutableStateOf<String?>("") }
    val some = Downloads.items.any { it.active }
    LaunchedEffect(some, m.wgOn) { if (!m.offline) while (some) { address = try { NetEngine.check() } catch (_: IOException) { null }; delay(if (address == null) 8000 else 30_000) } }
    var gone by remember { mutableStateOf<Download?>(null) }
    Scaffold(snackbarHost = { SnackbarHost(snack) }, topBar = { TopAppBar({ Text(stringResource(R.string.my_books)) }) }, bottomBar = nav) { pad ->
        if (Downloads.items.isEmpty()) Column(Modifier.padding(pad).fillMaxSize().padding(40.dp), Arrangement.Center, Alignment.CenterHorizontally) {
            Icon(Icons.Default.LibraryBooks, null, Modifier.size(64.dp), tint = Dim)
            Text(stringResource(R.string.dl_none), Modifier.padding(top = 16.dp), color = Dim, textAlign = TextAlign.Center)
        } else LazyColumn(Modifier.padding(pad).fillMaxSize(), contentPadding = PaddingValues(12.dp, 0.dp, 12.dp, 16.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
            if (some && address != "") item("ip") {
                val a = address
                Row(Modifier.fillMaxWidth().clip(RoundedCornerShape(12.dp)).background(Panel).clickable { go(Page.NETWORK) }.padding(14.dp, 10.dp), verticalAlignment = Alignment.CenterVertically) {
                    Icon(if (m.wgOn) Icons.Default.VpnLock else Icons.Default.Public, null, tint = if (a == null) Bad else if (m.wgOn) Good else Tan); Spacer(Modifier.width(12.dp))
                    Column {
                        Text(if (a == null) stringResource(R.string.ip_silent) else stringResource(R.string.ip_torrents, a), style = MaterialTheme.typography.titleSmall)
                        Text(stringResource(if (!m.wgOn) R.string.ip_normal else if (a == null) R.string.ip_waits else R.string.ip_only_wg), color = Dim, style = MaterialTheme.typography.bodySmall)
                    }
                }
            }
            items(Downloads.items, { it.id }) { d ->
                val ready = d.state == Load.DONE; val foreign = Downloads.isForeign(d)
                fun act() { when (d.state) { Load.DONE -> m.start(ctx, d); Load.CHOOSING -> m.later -= d.id; Load.PAUSED, Load.FAILED -> Downloads.resume(d); else -> Downloads.pause(d) } }
                Card({ if (ready || d.state == Load.CHOOSING) act() else m.open(d.book) }, Modifier.fillMaxWidth(), colors = CardDefaults.cardColors(Panel)) {
                    Row(Modifier.padding(10.dp), verticalAlignment = Alignment.CenterVertically) {
                        Cover(m, d.book, Modifier.width(56.dp), ""); Spacer(Modifier.width(12.dp))
                        Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(2.dp)) {
                            Text(d.book.title, maxLines = 2, overflow = TextOverflow.Ellipsis, style = MaterialTheme.typography.titleSmall)
                            if (d.book.author.isNotEmpty()) Text(d.book.author, color = Dim, maxLines = 1, overflow = TextOverflow.Ellipsis, style = MaterialTheme.typography.bodySmall)
                            Text(Downloads.status(ctx, d), color = if (foreign || d.state == Load.CHOOSING) Tan else if (ready) Good else if (d.state == Load.FAILED) Bad else Dim, style = MaterialTheme.typography.bodySmall)
                            if (foreign) Text(stringResource(R.string.dl_try), color = Dim, style = MaterialTheme.typography.bodySmall)
                            if (d.state == Load.LOADING || (d.state == Load.PAUSED && d.percent > 0)) LinearProgressIndicator({ d.percent / 100f }, Modifier.fillMaxWidth().padding(top = 6.dp))
                        }
                        if (ready && d.audio) IconButton(::act) { Icon(Icons.Default.Headphones, stringResource(R.string.listen), tint = Tan) }
                        if (!ready) IconButton(::act) { Icon(when (d.state) { Load.CHOOSING -> Icons.Default.Checklist; Load.PAUSED -> Icons.Default.PlayArrow; Load.FAILED -> Icons.Default.Refresh; else -> Icons.Default.Pause }, stringResource(when (d.state) { Load.CHOOSING -> R.string.b_choose; Load.PAUSED, Load.FAILED -> R.string.go_on; else -> R.string.pause }), tint = Tan) }
                        var menu by remember { mutableStateOf(false) }
                        Box {
                            IconButton({ menu = true }) { Icon(Icons.Default.MoreVert, stringResource(R.string.more)) }
                            DropdownMenu(menu, { menu = false }) {
                                DropdownMenuItem({ Text(stringResource(R.string.its_page)) }, { menu = false; m.open(d.book) })
                                if (ready && !d.hasList) DropdownMenuItem({ Text(stringResource(R.string.share)) }, { menu = false; openBook(ctx, d, true) { m.message = it } })
                                DropdownMenuItem({ Text(stringResource(R.string.remove)) }, { menu = false; gone = d })
                            }
                        }
                    }
                }
            }
            item("where") { Text(stringResource(if (Downloads.own) R.string.dl_where_own else R.string.dl_where), Modifier.padding(4.dp), color = Dim, style = MaterialTheme.typography.bodySmall) }
        }
    }
    gone?.let { d ->
        AlertDialog({ gone = null }, title = { Text(d.book.title) }, text = { Text(stringResource(if (d.state == Load.DONE) R.string.dl_del_done else R.string.dl_del_part)) },
            confirmButton = { TextButton({ gone = null; Downloads.remove(d, true) }) { Text(stringResource(R.string.dl_delete)) } },
            dismissButton = { Row { if (d.state == Load.DONE) TextButton({ gone = null; Downloads.remove(d, false) }) { Text(stringResource(R.string.dl_only_list)) }; TextButton({ gone = null }) { Text(stringResource(R.string.cancel)) } } })
    }
}

/** The torrent has many books and it is not clear which one is meant. */
@Composable
fun PickDialog(d: Download, later: () -> Unit) {
    var find by remember { mutableStateOf("") }
    val shown = remember(find, d.choices) { val w = TextTools.sound(find).split(' ').filter { it.isNotEmpty() }; d.choices.filter { f -> TextTools.sound(f.path).let { p -> w.all { it in p } } }.sortedBy { it.name.lowercase() } }
    AlertDialog(later, title = { Text(stringResource(R.string.pick)) }, text = {
        Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
            Text(stringResource(R.string.pick_text, d.choices.size, d.book.title), color = Dim)
            OutlinedTextField(find, { find = it }, Modifier.fillMaxWidth(), singleLine = true, placeholder = { Text(stringResource(R.string.pick_find)) })
            LazyColumn(Modifier.heightIn(max = 340.dp)) {
                items(shown, { it.index }) { f ->
                    Column(Modifier.fillMaxWidth().clickable { Downloads.take(d, f) }.padding(vertical = 8.dp)) { Text(f.bare, style = MaterialTheme.typography.bodyMedium); Text(f.format + " · " + TextTools.size(f.size), color = Dim, style = MaterialTheme.typography.bodySmall) }
                }
            }
        }
    }, confirmButton = { }, dismissButton = { TextButton(later) { Text(stringResource(R.string.not_now)) } })
}
