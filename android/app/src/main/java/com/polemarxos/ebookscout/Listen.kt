package com.polemarxos.ebookscout

import android.app.PendingIntent
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material.icons.filled.*
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.core.content.ContextCompat
import androidx.media3.common.AudioAttributes
import androidx.media3.common.C
import androidx.media3.common.MediaItem
import androidx.media3.common.MediaMetadata
import androidx.media3.common.PlaybackException
import androidx.media3.common.Player
import androidx.media3.exoplayer.ExoPlayer
import androidx.media3.session.MediaController
import androidx.media3.session.MediaSession
import androidx.media3.session.MediaSessionService
import androidx.media3.session.SessionToken
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import java.io.File
import java.io.IOException
import java.util.concurrent.ExecutionException

/** The parts of an audiobook, and where the listener stopped. */
object Audio {
    fun parts(d: Download): List<File> {
        val f = File(d.file)
        if (!d.hasList) return listOf(f).filter { it.exists() }
        return try { f.readLines().filter { it.isNotBlank() && !it.startsWith("#") && File(it).name == it }.map { File(f.parentFile, it) }.filter { it.exists() } } catch (_: IOException) { emptyList() }
    }

    /** Part and milliseconds. */
    fun place(c: Context, id: String): Pair<Int, Long> = (c.getSharedPreferences("heard", 0).getString(id, "") ?: "").split(':').let { p -> (p.getOrNull(0)?.toIntOrNull() ?: 0) to (p.getOrNull(1)?.toLongOrNull() ?: 0L) }
    fun keep(c: Context, id: String, part: Int, ms: Long) = c.getSharedPreferences("heard", 0).edit().putString(id, "$part:${ms.coerceAtLeast(0)}").apply()
    fun forget(c: Context, id: String) = c.getSharedPreferences("heard", 0).edit().remove(id).apply()

    fun items(d: Download): List<MediaItem> = parts(d).mapIndexed { i, f ->
        MediaItem.Builder().setMediaId("${d.id}/$i").setUri(android.net.Uri.fromFile(f)).setMediaMetadata(MediaMetadata.Builder().setTitle(if (d.hasList) f.nameWithoutExtension else d.book.title).setAlbumTitle(d.book.title).setArtist(d.book.author).build()).build()
    }

    fun time(ms: Long): String { val s = (ms / 1000).coerceAtLeast(0); return if (s >= 3600) "%d:%02d:%02d".format(s / 3600, s / 60 % 60, s % 60) else "%d:%02d".format(s / 60, s % 60) }
}

/** Plays on while the screen is off, with the controls of Android on the lock screen. */
@androidx.annotation.OptIn(androidx.media3.common.util.UnstableApi::class)
class ListenService : MediaSessionService() {
    private var session: MediaSession? = null
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)

    override fun onCreate() {
        super.onCreate()
        val p = ExoPlayer.Builder(this).setAudioAttributes(AudioAttributes.Builder().setUsage(C.USAGE_MEDIA).setContentType(C.AUDIO_CONTENT_TYPE_SPEECH).build(), true)
            .setHandleAudioBecomingNoisy(true).setWakeMode(C.WAKE_MODE_LOCAL).setSeekBackIncrementMs(30_000).setSeekForwardIncrementMs(30_000).build()
        val open = PendingIntent.getActivity(this, 5, Intent(this, MainActivity::class.java).putExtra("listen", true).addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP), PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT)
        session = MediaSession.Builder(this, p).setSessionActivity(open).build()
        p.addListener(object : Player.Listener { override fun onEvents(player: Player, e: Player.Events) { if (e.containsAny(Player.EVENT_IS_PLAYING_CHANGED, Player.EVENT_MEDIA_ITEM_TRANSITION, Player.EVENT_POSITION_DISCONTINUITY)) note(player) } })
        scope.launch { while (true) { delay(5000); if (p.isPlaying) note(p) } }
    }

    private fun note(p: Player) {
        val id = p.currentMediaItem?.mediaId ?: return
        // At its very end the book begins again the next time.
        if (p.playbackState == Player.STATE_ENDED) Audio.keep(this, id.substringBefore('/'), 0, 0) else Audio.keep(this, id.substringBefore('/'), p.currentMediaItemIndex, p.currentPosition)
    }

    override fun onGetSession(c: MediaSession.ControllerInfo) = session
    override fun onTaskRemoved(i: Intent?) { if (session?.player?.isPlaying != true) stopSelf() }
    override fun onDestroy() { scope.cancel(); session?.run { note(player); player.release(); release() }; session = null; super.onDestroy() }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun ListenScreen(m: AppModel, d: Download, snack: SnackbarHostState, back: () -> Unit) {
    val ctx = LocalContext.current
    var p by remember { mutableStateOf<MediaController?>(null) }
    var on by remember { mutableStateOf(false) }
    var part by remember { mutableIntStateOf(Audio.place(ctx, d.id).first) }
    var at by remember { mutableLongStateOf(Audio.place(ctx, d.id).second) }
    var length by remember { mutableLongStateOf(0L) }
    var speed by remember { mutableFloatStateOf(1f) }
    var drag by remember { mutableStateOf<Float?>(null) }
    val names = remember(d.id) { Audio.parts(d).map { it.nameWithoutExtension } }
    if (!m.offline) DisposableEffect(d.id) {
        val f = MediaController.Builder(ctx, SessionToken(ctx, ComponentName(ctx, ListenService::class.java))).buildAsync()
        f.addListener({
            try {
                val c = f.get()
                c.addListener(object : Player.Listener { override fun onPlayerError(e: PlaybackException) { DebugLog.error("listen", "part ${c.currentMediaItemIndex}", e); m.message = m.text(R.string.li_bad) } })
                // Coming back to the book that plays must not begin it again.
                if (c.currentMediaItem?.mediaId?.substringBefore('/') != d.id) { val l = Audio.items(d); val (i, ms) = Audio.place(ctx, d.id); if (l.isNotEmpty()) { c.setMediaItems(l, i.coerceIn(l.indices), ms); c.prepare(); c.play() } }
                p = c
            } catch (e: ExecutionException) { DebugLog.error("listen", "no player", e) } catch (_: java.util.concurrent.CancellationException) { }
        }, ContextCompat.getMainExecutor(ctx))
        onDispose { p = null; MediaController.releaseFuture(f) }
    }
    LaunchedEffect(p) { while (true) { p?.let { on = it.isPlaying; part = it.currentMediaItemIndex; at = it.currentPosition; length = it.duration.coerceAtLeast(0); speed = it.playbackParameters.speed }; delay(400) } }
    Scaffold(snackbarHost = { SnackbarHost(snack) }, topBar = { TopAppBar({ Text(d.book.title, maxLines = 1, overflow = TextOverflow.Ellipsis) }, navigationIcon = { IconButton(back) { Icon(Icons.AutoMirrored.Default.ArrowBack, stringResource(R.string.back)) } }) }) { pad ->
        LazyColumn(Modifier.padding(pad).fillMaxSize(), contentPadding = PaddingValues(20.dp, 8.dp, 20.dp, 24.dp), horizontalAlignment = Alignment.CenterHorizontally) {
            item("play") {
                Column(horizontalAlignment = Alignment.CenterHorizontally) {
                    Cover(m, d.book, Modifier.width(170.dp))
                    Text(d.book.author, Modifier.padding(top = 14.dp), color = Tan)
                    if (names.size > 1) Text((names.getOrNull(part) ?: "") + "  ·  ${part + 1}/${names.size}", color = Dim, textAlign = TextAlign.Center, style = MaterialTheme.typography.bodySmall)
                    Slider(drag ?: if (length > 0) (at.toFloat() / length).coerceIn(0f, 1f) else 0f, { drag = it }, Modifier.fillMaxWidth().padding(top = 8.dp), onValueChangeFinished = { drag?.let { p?.seekTo((it * length).toLong()) }; drag = null })
                    Row(Modifier.fillMaxWidth(), Arrangement.SpaceBetween) { Text(Audio.time(drag?.let { (it * length).toLong() } ?: at), color = Dim, style = MaterialTheme.typography.bodySmall); Text(Audio.time(length), color = Dim, style = MaterialTheme.typography.bodySmall) }
                    Row(Modifier.padding(vertical = 8.dp), Arrangement.spacedBy(8.dp), Alignment.CenterVertically) {
                        if (names.size > 1) IconButton({ p?.seekToPreviousMediaItem() }) { Icon(Icons.Default.SkipPrevious, stringResource(R.string.li_before)) }
                        IconButton({ p?.seekBack() }) { Icon(Icons.Default.Replay30, stringResource(R.string.li_back), Modifier.size(30.dp)) }
                        FilledIconButton({ p?.let { if (it.isPlaying) it.pause() else { if (it.playbackState == Player.STATE_ENDED) it.seekTo(0, 0); it.prepare(); it.play() } } }, Modifier.size(64.dp)) { Icon(if (on) Icons.Default.Pause else Icons.Default.PlayArrow, stringResource(if (on) R.string.pause else R.string.listen), Modifier.size(34.dp)) }
                        IconButton({ p?.seekForward() }) { Icon(Icons.Default.Forward30, stringResource(R.string.li_ahead), Modifier.size(30.dp)) }
                        if (names.size > 1) IconButton({ p?.seekToNextMediaItem() }) { Icon(Icons.Default.SkipNext, stringResource(R.string.li_next)) }
                    }
                    val steps = listOf(0.8f, 1f, 1.25f, 1.5f, 1.75f, 2f)
                    TextButton({ p?.setPlaybackSpeed(steps[(steps.indexOfFirst { it >= speed - 0.01f }.coerceAtLeast(0) + 1) % steps.size]) }) { Text(stringResource(R.string.li_speed, if (speed == 1f) "1" else "$speed")) }
                }
            }
            if (names.size > 1) itemsIndexed(names) { i, n -> Text(n, Modifier.fillMaxWidth().clickable { p?.let { it.seekTo(i, 0); it.play() } }.padding(vertical = 11.dp), color = if (i == part) Good else MaterialTheme.colorScheme.onSurface, style = MaterialTheme.typography.bodyMedium) }
        }
    }
}
