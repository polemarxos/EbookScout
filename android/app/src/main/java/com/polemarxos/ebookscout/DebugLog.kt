package com.polemarxos.ebookscout

import android.app.Application
import android.content.Context
import android.content.Intent
import android.os.Build
import android.util.Log
import androidx.core.content.FileProvider
import coil.ImageLoader
import coil.ImageLoaderFactory
import coil.disk.DiskCache
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withContext
import okhttp3.Dispatcher
import okhttp3.OkHttpClient
import java.io.File
import java.io.IOException
import java.time.LocalDateTime
import java.time.format.DateTimeFormatter
import java.util.concurrent.TimeUnit
import java.util.zip.ZipEntry
import java.util.zip.ZipOutputStream

/** Starts the diary before anything else, so that even a crash at the start is noted. */
class EbookScoutApp : Application(), ImageLoaderFactory {
    override fun onCreate() { super.onCreate(); NetEngine.setUp(this) }

    /** Covers: many at once, kept on the phone, and always the same way out as everything else. */
    override fun newImageLoader(): ImageLoader = ImageLoader.Builder(this).okHttpClient {
        OkHttpClient.Builder().dispatcher(Dispatcher().apply { maxRequests = 40; maxRequestsPerHost = 20 }).connectTimeout(15, TimeUnit.SECONDS).readTimeout(40, TimeUnit.SECONDS).addInterceptor { x ->
            val q = x.request()
            val way = runBlocking { NetEngine.route(q.url.toString()) }
            x.proceed(q.newBuilder().url(way).header("User-Agent", Catalog.AGENT).build())
        }.build()
    }.diskCache { DiskCache.Builder().directory(File(cacheDir, "covers")).maxSizeBytes(300_000_000).build() }.respectCacheHeaders(false).crossfade(120).build()
}

/**
 * A diary for finding faults. Keys, passwords, tokens and links are blanked before anything is written.
 * It stays on the phone until the person shares it.
 */
object DebugLog {
    private const val MOST = 1_500_000L
    @Volatile private var dir: File? = null
    @Volatile var on = true
    private val secrets = HashSet<String>()
    private val stamp = DateTimeFormatter.ofPattern("yyyy-MM-dd HH:mm:ss.SSS")

    private val named = Regex("(?i)\\b(x-api-key|api[-_ ]?key|passkey|password|passwd|torrent_pass|rsskey|authkey|token|secret|privatekey|presharedkey|sk|k|auth|pid|uid)(\"?\\s*[=:]\\s*\"?)([^&\\s\"'<>,;]+)")
    private val magnet = Regex("(?i)magnet:\\?[^\\s\"']+")
    private val hash = Regex("(?i)btih:([0-9a-z]{6})")
    private val long = Regex("\\b[0-9a-fA-F]{32,}\\b")

    fun setUp(c: Context) {
        val d = File(c.filesDir, "logs")
        if (dir == d) return
        dir = d; on = Choices(c).debug
        val before = Thread.getDefaultUncaughtExceptionHandler()
        Thread.setDefaultUncaughtExceptionHandler { t, e -> write("CRASH", "${t.name}\n" + Log.getStackTraceString(e)); before?.uncaughtException(t, e) }
        write("app", "EbookScout ${version(c)} starts, Android ${Build.VERSION.RELEASE}, ${Build.MANUFACTURER} ${Build.MODEL}")
    }

    private fun version(c: Context) = try { c.packageManager.getPackageInfo(c.packageName, 0).versionName } catch (_: Exception) { "?" }

    /** Where the engine writes its own, "" when the log is off. */
    fun engineFile(): String = dir?.takeIf { on }?.let { it.mkdirs(); File(it, "engine.log").path } ?: ""

    fun hide(s: String) { if (s.length >= 6) synchronized(this) { secrets += s } }

    fun clean(text: String): String {
        var t = text
        synchronized(this) { secrets.toList() }.forEach { t = t.replace(it, "***") }
        t = magnet.replace(t) { m -> "magnet:***" + (hash.find(m.value)?.groupValues?.get(1) ?: "") }
        t = named.replace(t) { m -> m.groupValues[1] + m.groupValues[2] + "***" }
        return long.replace(t) { m -> m.value.take(4) + "***" }
    }

    fun write(area: String, text: String) {
        val d = dir ?: return
        if (!on) return
        val line = "${LocalDateTime.now().format(stamp)} [$area] ${clean(text).trimEnd().replace("\n", "\n    ")}\n"
        synchronized(this) {
            try {
                d.mkdirs()
                val f = File(d, "ebookscout.log")
                if (f.length() > MOST) { File(d, "ebookscout.log.1").renameTo(File(d, "ebookscout.log.2")); f.renameTo(File(d, "ebookscout.log.1")) }
                f.appendText(line)
            } catch (_: IOException) { }
        }
    }

    fun error(area: String, what: String, e: Throwable) =
        write(area, "$what: " + generateSequence(e) { it.cause }.take(4).joinToString(" <- ") { "${it.javaClass.simpleName}: ${it.message}" })

    /** One zip with this diary, the engine's and what Android noted about the app. Opens the share menu. */
    suspend fun share(c: Context, about: String): Intent = withContext(Dispatchers.IO) {
        val out = File(File(c.cacheDir, "downloads").apply { mkdirs() }, "EbookScout-phone-log.zip")
        ZipOutputStream(out.outputStream()).use { z ->
            fun put(name: String, text: String) { z.putNextEntry(ZipEntry(name)); text.lineSequence().forEach { z.write((clean(it) + "\n").toByteArray()) }; z.closeEntry() }
            put("about.txt", "EbookScout ${version(c)}\nAndroid ${Build.VERSION.RELEASE} (${Build.VERSION.SDK_INT}), ${Build.MANUFACTURER} ${Build.MODEL}, ${Build.SUPPORTED_ABIS.joinToString()}\n$about\n")
            dir?.listFiles()?.sorted()?.forEach { f -> try { put(f.name, f.readText().takeLast(4_000_000)) } catch (_: IOException) { } }
            try {
                val p = ProcessBuilder("logcat", "-d", "-v", "time", "-t", "4000").redirectErrorStream(true).start()
                val t = p.inputStream.bufferedReader().readText(); p.waitFor(5, TimeUnit.SECONDS)
                put("android.txt", t)
            } catch (_: IOException) { }
        }
        Intent.createChooser(Intent(Intent.ACTION_SEND).setType("application/zip").putExtra(Intent.EXTRA_STREAM, FileProvider.getUriForFile(c, c.packageName + ".files", out)).addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION), null)
    }
}
