package com.polemarxos.ebookscout

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.media.MediaScannerConnection
import android.net.wifi.WifiManager
import android.os.Build
import android.os.Environment
import android.os.IBinder
import android.os.PowerManager
import androidx.compose.runtime.mutableStateListOf
import androidx.core.app.NotificationCompat
import androidx.core.app.ServiceCompat
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject
import java.io.File
import java.io.IOException
import java.util.UUID

enum class Load { WAITING, FINDING, CHOOSING, LOADING, PAUSED, DONE, FAILED }

/** audio = to listen to; many parts lie in a folder of their own, and file is then the list of them. Android 11 allows no .m3u in Download, so it is a .txt.
 *  inside = the chosen file of the torrent. language = what is written in the finished book, "" = not looked at yet, "?" = can't be told. */
data class Download(
    val id: String, val book: Book, val release: String, val magnet: String, val folder: String, val name: String,
    val state: Load = Load.WAITING, val code: String = "", val detail: String = "", val file: String = "", val inside: String = "", val language: String = "",
    val size: Long = 0, val have: Long = 0, val speed: Long = 0, val choices: List<BookFile> = emptyList(), val audio: Boolean = false,
    /** The address under which the others of this torrent see the phone, how many of them said so, and any other address that several said. */
    val seen: String = "", val seenBy: Int = 0, val seenElse: String = "",
) {
    val active: Boolean get() = state <= Load.LOADING
    val hasList: Boolean get() = audio && file.endsWith(".txt")
    val percent: Int get() = if (state == Load.DONE) 100 else if (size > 0) (have * 100 / size).toInt().coerceAtMost(99) else 0
    val format: String get() = (if (hasList) inside else file.ifEmpty { inside }).substringAfterLast('.', "").uppercase()
}

/**
 * Books that are kept, in Download/EbookScout. The engine may end or change network at any time;
 * whatever is not finished is given to it again and goes on from the parts that are on the phone.
 */
object Downloads {
    private const val AT_ONCE = 3
    val items = mutableStateListOf<Download>()
    var finished: (Download) -> Unit = {}
    var wish = Wish()
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    private var loop: Job? = null
    private var store: File? = null
    private lateinit var app: Context
    var root = File(""); private set
    val own = Build.VERSION.SDK_INT < 29
    /** Off in pictures and tests that have no Android service. */
    var service = true

    fun setUp(c: Context) {
        if (store != null) return
        app = c.applicationContext
        store = File(c.filesDir, "downloads.json")
        wish = Choices(c).wish
        @Suppress("DEPRECATION")
        // Before Android 10 the shared folder stays closed to the engine even with the permission. The app's own folder needs none.
        root = if (own) File(c.getExternalFilesDir(null) ?: c.filesDir, "Books") else File(Environment.getExternalStoragePublicDirectory(Environment.DIRECTORY_DOWNLOADS), "EbookScout")
        try { store!!.takeIf { it.exists() }?.let { items += parse(it.readText()) } } catch (_: IOException) { } catch (_: JSONException) { }
    }

    fun parse(json: String): List<Download> {
        val a = JSONArray(json)
        return (0 until a.length()).map { a.getJSONObject(it) }.map { o ->
            Download(o.getString("id"), Catalog.fromJson(o.getJSONObject("b")), o.optString("r"), o.optString("m"), o.getString("d"), o.getString("n"),
                Load.entries.firstOrNull { it.name == o.optString("st") }.let { if (it == null || it == Load.CHOOSING) Load.WAITING else it }, o.optString("c"), o.optString("e"), o.optString("f"), o.optString("in"), o.optString("l"), o.optLong("z"), o.optLong("h"), audio = o.optBoolean("au"))
        }
    }

    fun text(l: List<Download>): String = JSONArray().apply {
        l.forEach { put(JSONObject().put("id", it.id).put("b", Catalog.toJson(it.book)).put("r", it.release).put("m", it.magnet).put("d", it.folder).put("n", it.name).put("st", it.state.name)
            .put("c", it.code).put("e", it.detail).put("f", it.file).put("in", it.inside).put("l", it.language).put("z", it.size).put("au", it.audio).put("h", it.have)) }
    }.toString()

    private fun save() {
        val f = store ?: return
        try { val t = File(f.path + ".tmp"); t.writeText(text(items)); t.renameTo(f) } catch (_: IOException) { }
    }

    /** Names that every file system takes. */
    fun clean(s: String): String {
        val n = s.map { if (it in "<>:\"/\\|?*" || it.isISOControl()) ' ' else it }.joinToString("").split(' ').filter(String::isNotEmpty).joinToString(" ").take(80).trim(' ', '.')
        return n.ifEmpty { "Book" }
    }

    private fun torrent(id: String) = File(app.filesDir, "torrents/$id.torrent")
    private fun parts(d: Download) = File(d.folder, ".ebookscout-${d.id}")

    /** The reader wanted Greek, and this is not. */
    fun isForeign(d: Download) = d.state == Load.DONE && (d.language == "en" || d.language == "other") && (wish.language == "el" || TextTools.hasGreek(d.book.title))

    /** The download of this book that runs, waits or is ready. */
    fun find(b: Book, audio: Boolean = false) = items.firstOrNull { d -> d.book.key == b.key && d.audio == audio && (d.active || d.state == Load.PAUSED || (d.state == Load.DONE && File(d.file).exists())) }

    suspend fun add(b: Book, release: String, t: Target, audio: Boolean = false): Download {
        val d = Download(UUID.randomUUID().toString().replace("-", "").take(16), b, release, t.magnet, root.path, clean(b.display), audio = audio)
        if (t.magnet.isEmpty()) withContext(Dispatchers.IO) { torrent(d.id).apply { parentFile?.mkdirs(); writeBytes(t.data!!) } }
        items.add(0, d); save(); start()
        return d
    }

    /** Runs only while there is something to do. */
    fun start() {
        if (items.any { it.active && it.state != Load.CHOOSING } && service) DownloadService.start(app)
        if (loop?.isActive == true) return
        loop = scope.launch {
            lookAtOld()
            while (items.any { it.active }) {
                try { tick() } catch (e: CancellationException) { throw e } catch (_: Exception) { }
                delay(1000)
            }
        }
    }

    private fun set(id: String, f: (Download) -> Download): Download? {
        val i = items.indexOfFirst { it.id == id }
        if (i < 0) return null
        items[i] = f(items[i])
        return items[i]
    }

    fun pause(d: Download) { set(d.id) { it.copy(state = Load.PAUSED, speed = 0, seen = "", seenElse = "") }; save(); scope.launch { drop(d.id, "") } }
    fun resume(d: Download) { set(d.id) { it.copy(state = Load.WAITING, code = "", detail = "") }; save(); start() }

    /** The reader said which book of the torrent it is. */
    fun take(d: Download, f: BookFile) {
        // The name on the phone must not promise another book than the one that was picked.
        val same = BookMatcher.score(Book(title = d.book.title, original = d.book.original), f.bare) == 2
        scope.launch {
            // With its file known the job starts again.
            drop(d.id, "")
            set(d.id) { it.copy(inside = f.path, choices = emptyList(), state = Load.WAITING, name = if (same) it.name else clean(f.bare)) }
            save(); start()
        }
    }

    /** Parts are deleted; a finished book only when asked. */
    fun remove(d: Download, files: Boolean) {
        items.removeAll { it.id == d.id }; save()
        scope.launch {
            drop(d.id, if (d.state == Load.DONE) "" else d.folder)
            withContext(Dispatchers.IO) {
                torrent(d.id).delete()
                if (d.state != Load.DONE) parts(d).deleteRecursively()
                // Of an audiobook only its parts, and the folder only when nothing else is in it.
                if (files && d.state == Load.DONE) { val f = File(d.file); if (d.hasList) Audio.parts(d).forEach { it.delete() }; f.delete(); if (d.hasList) f.parentFile?.takeIf { it.list()?.isEmpty() == true }?.delete() }
                Audio.forget(app, d.id)
            }
            if (files && d.state == Load.DONE) MediaScannerConnection.scanFile(app, arrayOf(d.file), null, null)
        }
    }

    private suspend fun drop(id: String, folder: String) = try { NetEngine.drop(id, folder) } catch (_: IOException) { }

    private suspend fun lookAtOld() {
        for (d in items.filter { it.state == Load.DONE && it.language.isEmpty() }) { val l = if (d.audio) "?" else withContext(Dispatchers.IO) { BookLanguage.ofFile(File(d.file)) }; set(d.id) { it.copy(language = l) } }
    }

    /** Also used by the test on a real phone system. */
    suspend fun tick() {
        val active = items.filter { it.active }.reversed() // the oldest first
        if (active.isEmpty()) return
        val jobs = NetEngine.jobs()
        var room = AT_ONCE
        for (d in active) {
            // One that waits for an answer of the reader takes nobody's place.
            if (room == 0 && d.state != Load.CHOOSING) { set(d.id) { it.copy(state = Load.WAITING, speed = 0) }; continue }
            val j = jobs[d.id]
            if (j == null) {
                try {
                    withContext(Dispatchers.IO) { File(d.folder).mkdirs() }
                    val t = if (d.magnet.isNotEmpty()) Target(magnet = d.magnet) else Target(data = withContext(Dispatchers.IO) { torrent(d.id).readBytes() })
                    val free = withContext(Dispatchers.IO) { if (parts(d).exists()) 0 else File(d.folder).usableSpace }
                    if (items.none { it.id == d.id && it.active }) continue // paused or removed meanwhile
                    NetEngine.add(d, t, free)
                    set(d.id) { it.copy(state = Load.FINDING) }
                    room--
                } catch (e: NetException) { throw e } catch (e: java.net.ConnectException) { throw e } catch (e: java.net.SocketTimeoutException) { throw e } catch (e: IOException) {
                    set(d.id) { it.copy(state = Load.FAILED, code = "disk", detail = e.message ?: "") }; save()
                }
                continue
            }
            val state = j.getString("state")
            val before = d.state
            if (state == "choosing") {
                if (before == Load.CHOOSING) continue
                val a = j.getJSONArray("books")
                val books = (0 until a.length()).map { a.getJSONObject(it) }.map { BookFile(it.getInt("index"), it.getString("path"), it.getLong("size")) }
                val f = withContext(Dispatchers.Default) { BookMatcher.choose(d.book, books, wish) }
                if (f != null) { set(d.id) { it.copy(inside = f.path) }; NetEngine.choose(d.id, f.index); room-- }
                else set(d.id) { if (it.active) it.copy(state = Load.CHOOSING, choices = books, speed = 0) else it }
                save()
                continue
            }
            val now = set(d.id) {
                val n = it.copy(size = j.getLong("size").takeIf { x -> x > 0 } ?: it.size, have = if (state == "finding") it.have else j.getLong("have"), speed = j.getLong("speed"), seen = j.optString("seen"), seenBy = j.optInt("seenBy"), seenElse = j.optString("others"))
                if (!it.active) it else when (state) {
                    "done" -> n.copy(state = Load.DONE, file = j.getString("file"), speed = 0)
                    "error" -> n.copy(state = Load.FAILED, code = j.getString("error"), detail = j.getString("detail"), speed = 0)
                    "loading" -> n.copy(state = Load.LOADING)
                    else -> n.copy(state = Load.FINDING)
                }
            } ?: continue
            if (now.state == Load.DONE || now.state == Load.FAILED) {
                drop(d.id, "")
                if (now.state == Load.DONE) {
                    val l = withContext(Dispatchers.IO) { torrent(d.id).delete(); if (d.audio) "?" else BookLanguage.ofFile(File(now.file)) }
                    set(d.id) { it.copy(language = l) }?.let { finished(it) }
                    MediaScannerConnection.scanFile(app, arrayOf(now.file), null, null)
                }
            } else room--
            if (now.state != before) { DebugLog.write("download", "${now.id}: ${now.state} ${now.code} ${now.detail}, ${TextTools.size(now.have)} of ${TextTools.size(now.size)}"); save() }
        }
    }

    fun status(c: Context, d: Download): String = when (d.state) {
        Load.WAITING -> c.getString(R.string.dl_waiting)
        Load.FINDING -> c.getString(R.string.dl_finding)
        Load.CHOOSING -> c.getString(R.string.dl_choose)
        Load.PAUSED -> c.getString(R.string.dl_paused, d.percent)
        Load.FAILED -> when (d.code) { "disk", "folder" -> c.getString(R.string.dl_disk); else -> netText(c, NetException(d.code, d.detail)) }
        Load.DONE -> listOfNotNull(if (d.audio) "Audiobook" else null, c.getString(R.string.dl_done), d.format.ifEmpty { null }, when (d.language) { "el" -> c.getString(R.string.l_el); "en" -> c.getString(R.string.l_en); "other" -> c.getString(R.string.l_other); else -> null }).joinToString(" · ")
        Load.LOADING -> "${d.percent}% · " + if (d.speed > 0) TextTools.size(d.speed) + "/s" else c.getString(R.string.dl_slow)
    }
}

/** Keeps the app running while something downloads, and shows how far it is. */
class DownloadService : Service() {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    private var wake: PowerManager.WakeLock? = null
    private var wifi: WifiManager.WifiLock? = null
    private var running = false

    companion object {
        fun start(c: Context) {
            try { c.startForegroundService(Intent(c, DownloadService::class.java)) } catch (_: IllegalStateException) { } // only allowed while the app is open; then it goes on without the notice
        }
    }

    override fun onBind(i: Intent?): IBinder? = null

    @Suppress("DEPRECATION")
    override fun onStartCommand(i: Intent?, flags: Int, id: Int): Int {
        getSystemService(NotificationManager::class.java).createNotificationChannel(NotificationChannel("downloads", getString(R.string.downloads), NotificationManager.IMPORTANCE_LOW))
        try {
            ServiceCompat.startForeground(this, 1, notice(), ServiceInfo.FOREGROUND_SERVICE_TYPE_DATA_SYNC)
        } catch (_: IllegalStateException) { stopSelf(); return START_NOT_STICKY }
        if (running) return START_NOT_STICKY
        running = true
        wake = getSystemService(PowerManager::class.java).newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "EbookScout:download").apply { acquire(12 * 3_600_000L) }
        wifi = (applicationContext.getSystemService(Context.WIFI_SERVICE) as WifiManager).createWifiLock(WifiManager.WIFI_MODE_FULL_HIGH_PERF, "EbookScout:download").apply { acquire() }
        scope.launch {
            while (Downloads.items.any { it.active && it.state != Load.CHOOSING }) {
                delay(2000)
                getSystemService(NotificationManager::class.java).notify(1, notice())
            }
            stopSelf()
        }
        return START_NOT_STICKY
    }

    private fun notice(): Notification {
        val a = Downloads.items.filter { it.active }
        val d = a.firstOrNull { it.state == Load.LOADING } ?: a.firstOrNull()
        val open = PendingIntent.getActivity(this, 0, Intent(this, MainActivity::class.java).putExtra("downloads", true).addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP), PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT)
        return NotificationCompat.Builder(this, "downloads").setSmallIcon(android.R.drawable.stat_sys_download).setOngoing(true).setOnlyAlertOnce(true).setContentIntent(open)
            .setContentTitle(d?.book?.title ?: getString(R.string.downloads)).setContentText(d?.let { Downloads.status(this, it) } ?: "")
            .setProgress(100, d?.percent ?: 0, d == null || d.size == 0L).setSubText(if (a.size > 1) "+${a.size - 1}" else null).build()
    }

    /** Android ends long work after some hours. The rest goes on when the app is opened again. */
    override fun onTimeout(startId: Int, type: Int) { stopSelf() }

    override fun onDestroy() {
        scope.coroutineContext[Job]?.cancel()
        wake?.takeIf { it.isHeld }?.release(); wifi?.takeIf { it.isHeld }?.release()
        super.onDestroy()
    }
}
