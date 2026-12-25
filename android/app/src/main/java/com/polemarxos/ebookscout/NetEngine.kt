package com.polemarxos.ebookscout

import android.content.Context
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.runInterruptible
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import org.json.JSONException
import org.json.JSONObject
import java.io.File
import java.io.IOException
import java.net.HttpURLConnection
import java.net.URL
import java.net.URLEncoder
import java.util.Base64
import java.util.UUID
import java.util.concurrent.TimeUnit

/** code: start, wgconfig, wgendpoint, nobook, notbook, space, torrent */
class NetException(val code: String, detail: String = "") : IOException(detail)

/**
 * Runs the bundled network engine. With WireGuard on, everything that leaves the app goes through
 * its tunnel; there is no other way out, so when the tunnel is down requests fail.
 */
object NetEngine {
    var program = ""
    var folder = File("")
    @Volatile var wireGuard = ""; private set
    val on: Boolean get() = wireGuard.isNotEmpty()

    private val lock = Mutex()
    @Volatile private var process: Process? = null
    @Volatile private var base = ""
    fun setUp(c: Context) {
        DebugLog.setUp(c); Lan.setUp(c)
        if (program.isEmpty()) program = File(c.applicationInfo.nativeLibraryDir, "libebookscoutnet.so").path
        folder = File(c.cacheDir, "engine")
        wireGuard = c.getSharedPreferences("network", 0).let { if (it.getBoolean("on", false)) it.getString("wg", "") ?: "" else "" }
    }

    /** Empty text = normal connection. The engine starts again when it is next needed. */
    suspend fun use(text: String) = lock.withLock { withContext(Dispatchers.IO) { end(); wireGuard = text } }

    private fun end() {
        val p = process ?: return
        process = null
        try { p.outputStream.close() } catch (_: IOException) { }
        if (!p.waitFor(4, TimeUnit.SECONDS)) p.destroyForcibly()
    }

    /** What the engine left behind when the app was ended. */
    suspend fun sweep() = lock.withLock { withContext(Dispatchers.IO) { if (process?.isAlive != true) folder.listFiles()?.forEach { it.deleteRecursively() } } }

    suspend fun ensure(): String = lock.withLock {
        withContext(Dispatchers.IO) {
            if (process?.isAlive == true) return@withContext base
            end()
            folder.deleteRecursively(); folder.mkdirs()
            val token = UUID.randomUUID().toString().replace("-", "")
            val p = try {
                ProcessBuilder(program).directory(folder).redirectError(File("/dev/null")).apply { environment()["TMPDIR"] = folder.path; environment()["TORRENT_WEBSEED_REQUEST_CHUNK_SIZE"] = "1048576"; environment()["HOME"] = folder.path }.start()
            } catch (e: IOException) { throw NetException("start", e.message ?: "") }
            try {
                val c = JSONObject().put("token", token).put("data", folder.path).put("mode", if (on) "wireguard" else "direct").put("wireguard", wireGuard).put("log", DebugLog.engineFile())
                DebugLog.hide(token)
                DebugLog.write("engine", "start, WireGuard $on")
                p.outputStream.write((c.toString() + "\n").toByteArray()); p.outputStream.flush()
                val r = JSONObject(p.inputStream.bufferedReader().readLine() ?: throw NetException("start"))
                if (r.has("error")) throw NetException(r.getString("error"), r.optString("detail"))
                base = "http://127.0.0.1:${r.getInt("port")}/$token"
                process = p
                base
            } catch (e: Exception) {
                DebugLog.error("engine", "did not start", e)
                p.destroyForcibly()
                throw if (e is NetException) e else NetException("start", e.message ?: "")
            }
        }
    }

    /** Addresses inside the home are reached directly. */
    fun isHome(host: String): Boolean {
        val h = host.trim('[', ']').lowercase()
        if (h == "::1" || h.startsWith("fe80:") || Regex("f[cd][0-9a-f]{2}:.*").matches(h)) return true
        if (':' in h) return false
        val b = h.split('.').map { it.toIntOrNull() }
        if (b.size != 4 || b.any { it == null }) return '.' !in h || h.endsWith(".local") || h.endsWith(".ts.net")
        if (b[0] == 100 && b[1]!! in 64..127) return true // Tailscale, a private network too
        return b[0] == 127 || b[0] == 10 || (b[0] == 172 && b[1]!! in 16..31) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254)
    }

    /** The address to really open for this one: itself, or the engine that brings it through the tunnel. */
    suspend fun route(url: String, follow: Boolean = true): String =
        if (!on || isHome(URL(url).host)) url else ensure() + "/fetch?" + (if (follow) "" else "follow=0&") + "url=" + URLEncoder.encode(url, "UTF-8")

    private suspend fun call(method: String, path: String, body: String? = null, wait: Int = 35_000): JSONObject {
        val b = ensure()
        return runInterruptible(Dispatchers.IO) {
            val c = URL(b + path).openConnection() as HttpURLConnection
            try {
                c.requestMethod = method; c.connectTimeout = 5000; c.readTimeout = wait
                if (body != null) { c.doOutput = true; c.outputStream.use { it.write(body.toByteArray()) } }
                val ok = c.responseCode == 200
                val j = try { JSONObject((if (ok) c.inputStream else c.errorStream).use { String(it.readBytes()) }) } catch (_: JSONException) { throw NetException("start") }
                if (!ok) throw NetException(j.optString("error"), j.optString("detail"))
                j
            } finally { c.disconnect() }
        }
    }

    /** True when the VPN server answers. */
    suspend fun up(): Boolean = call("GET", "/status").getBoolean("up")

    /** The address and country that the world sees. */
    suspend fun check(): String = call("GET", "/check").let { "${it.optString("ip")} (${it.optString("loc")})" }

    /** Starts a download that is kept, or goes on with it. */
    suspend fun add(d: Download, t: Target, free: Long) {
        val b = JSONObject().put("id", d.id).put("folder", d.folder).put("name", d.name).put("magnet", t.magnet).put("free", free).put("file", d.inside).put("audio", d.audio).put("list", "txt")
        if (t.data != null) b.put("torrent", Base64.getEncoder().encodeToString(t.data))
        call("POST", "/add", b.toString())
    }

    /** Says which book of the torrent it is. */
    suspend fun choose(id: String, index: Int) { call("POST", "/choose?id=$id&index=$index", "") }

    suspend fun jobs(): Map<String, JSONObject> = call("GET", "/jobs").getJSONArray("jobs").let { a -> (0 until a.length()).map { a.getJSONObject(it) }.associateBy { it.getString("id") } }

    /** Ends a download. With a folder its parts are deleted too. */
    suspend fun drop(id: String, folder: String) {
        if (process?.isAlive == true) call("POST", "/drop?id=$id" + if (folder.isEmpty()) "" else "&delete=1&folder=" + URLEncoder.encode(folder, "UTF-8"), "")
    }
}
