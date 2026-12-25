package com.polemarxos.ebookscout

import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.runInterruptible
import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject
import org.json.JSONTokener
import java.io.ByteArrayOutputStream
import java.io.IOException
import java.net.HttpURLConnection
import java.net.URI
import java.net.URL
import java.net.URLDecoder
import java.net.URLEncoder
import kotlin.coroutines.coroutineContext

class ProwlarrException(val code: Int, message: String = "") : Exception(message)

data class Target(val magnet: String = "", val data: ByteArray? = null)

data class Server(val url: String, val key: String) {
    companion object {
        fun clean(u: String): String = u.trim().trimEnd('/').let { if (it.isNotEmpty() && "://" !in it) "http://$it" else it }

        /** ebookscout://pair?u=address&k=key, the code shown by the Windows app. */
        fun fromCode(code: String): Server? {
            val q = PairCode.read(code) ?: return null
            val u = q["u"] ?: ""; val k = q["k"] ?: ""
            return if (k.isEmpty() || !(u.startsWith("http://") || u.startsWith("https://"))) null else Server(clean(u), k)
        }
    }
}

class Prowlarr(private val server: Server) {
    private class Reply(val code: Int, val location: String?, val body: ByteArray)

    private suspend fun call(method: String, url: String, body: String? = null, withKey: Boolean = true): Reply = NetEngine.route(url, false).let { u -> runInterruptible(Dispatchers.IO) {
        val began = System.nanoTime()
        fun ms() = (System.nanoTime() - began) / 1_000_000
        val c = try { Lan.open(u, 10_000) {
            requestMethod = method
            instanceFollowRedirects = false
            readTimeout = 150_000
            if (withKey) setRequestProperty("X-Api-Key", server.key)
            if (body != null) { doOutput = true; setRequestProperty("Content-Type", "application/json") }
        } } catch (e: IOException) { DebugLog.error("prowlarr", "$method $url failed after ${ms()} ms", e); throw e }
        try {
            if (body != null) {
                c.outputStream.use { it.write(body.toByteArray()) }
            }
            val code = c.responseCode
            DebugLog.write("prowlarr", "$method $url -> $code in ${ms()} ms")
            val bytes = (if (code >= 400) c.errorStream else c.inputStream)?.use { s ->
                val out = ByteArrayOutputStream(); val buf = ByteArray(16384)
                while (true) {
                    val n = s.read(buf); if (n < 0) break
                    out.write(buf, 0, n)
                    if (out.size() > 50_000_000) throw ProwlarrException(0)
                }
                out.toByteArray()
            } ?: ByteArray(0)
            Reply(code, c.getHeaderField("Location"), bytes)
        } catch (e: IOException) {
            DebugLog.error("prowlarr", "$method $url broke after ${ms()} ms", e); throw e
        } finally {
            c.disconnect()
        }
    } }

    private suspend fun api(method: String, path: String, body: String? = null): String {
        val r = call(method, server.url + path, body)
        if (r.code !in 200..299) throw ProwlarrException(r.code, errorText(String(r.body)))
        return String(r.body)
    }

    private fun errorText(s: String): String = try {
        when (val n = JSONTokener(s).nextValue()) {
            is JSONArray -> n.optJSONObject(0)?.optString("errorMessage") ?: ""
            is JSONObject -> n.optString("message")
            else -> ""
        }
    } catch (_: JSONException) { "" }

    suspend fun version(): String = try { JSONObject(api("GET", "/api/v1/system/status")).getString("version") } catch (_: JSONException) { throw ProwlarrException(404) }

    suspend fun count(what: String): Int = JSONArray(api("GET", "/api/v1/$what")).let { a -> (0 until a.length()).count { a.getJSONObject(it).optBoolean("enable", true) } }

    /** Everything that the indexers have for this book, the best first. It stops at the first question that brings a sure answer. */
    suspend fun search(b: Book, w: Wish, audio: Boolean = false): List<Release> {
        val all = LinkedHashMap<String, Release>()
        val greek = w.language == "el" || TextTools.hasGreek(b.title); val foreign = if (b.original.isEmpty()) "" else TextTools.normalize(BookMatcher.main(b.original))
        for ((text, anyKind) in BookMatcher.queries(b, w.language == "el")) {
            coroutineContext.ensureActive()
            // 3030 is audiobooks, and 7000 is every kind of book. Many indexers put books somewhere else, so the last question is about all kinds.
            for (r in parse(api("GET", "/api/v1/search?query=${URLEncoder.encode(if (audio && anyKind) "$text audiobook" else text, "UTF-8")}&type=search${if (anyKind) "" else if (audio) "&categories=3030" else "&categories=7000"}&limit=100&offset=0"))) {
                if (!r.torrent || (if (audio) BookMatcher.isNotAudio(r.title, anyKind) else BookMatcher.isOther(r.title, r.size, anyKind))) continue
                all["${r.indexerId}|${r.guid}"] = BookMatcher.readLanguage(b, r.copy(match = BookMatcher.score(b, r.title), audio = audio))
            }
            // Who wants it in Greek is not served by the first English one: the questions with the Greek title are all asked.
            val enough = !greek || (foreign.isNotEmpty() && TextTools.normalize(text).startsWith(foreign)) || (foreign.isEmpty() && !TextTools.hasGreek(b.title) && !text.endsWith(" greek"))
            if (all.values.any { it.match == 2 && it.seeders > 0 && (enough || it.language == "el") }) break
        }
        return all.values.sortedByDescending { BookMatcher.rank(it, w) }
    }

    /** Follows Prowlarr's link by hand, because it often ends in a magnet: address. */
    suspend fun resolve(r: Release): Target {
        var u = r.magnetUrl.ifEmpty { r.downloadUrl }
        repeat(7) {
            if (u.startsWith("magnet:", true)) return Target(magnet = u)
            if (!u.startsWith("http://", true) && !u.startsWith("https://", true)) throw ProwlarrException(0)
            val a = call("GET", u, withKey = u.startsWith(server.url + "/", true))
            if (a.code in 300..399 && a.location != null) {
                u = if (a.location.startsWith("magnet:", true)) a.location else URI(u).resolve(a.location).toString()
            } else if (a.code !in 200..299) throw ProwlarrException(a.code)
            else return Target(data = a.body)
        }
        throw ProwlarrException(0)
    }

    companion object {
        fun parse(json: String): List<Release> {
            val a = JSONArray(json)
            return (0 until a.length()).map { i ->
                val o = a.getJSONObject(i)
                fun s(k: String) = if (o.isNull(k)) "" else o.optString(k)
                val guid = s("guid")
                Release(
                    guid, o.optInt("indexerId"), s("indexer"), s("title"), o.optLong("size"), o.optInt("seeders"), o.optInt("age"),
                    s("protocol") != "usenet", s("downloadUrl"), s("magnetUrl").ifEmpty { if (guid.startsWith("magnet:", true)) guid else "" }, s("infoUrl"),
                )
            }
        }
    }
}
