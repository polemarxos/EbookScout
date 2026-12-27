package com.polemarxos.ebookscout

import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.async
import kotlinx.coroutines.awaitAll
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.runInterruptible
import kotlinx.coroutines.sync.Semaphore
import kotlinx.coroutines.sync.withPermit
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

    /** What a search has so far: the results in order, the indexers that are still asked, and those that gave only an error. */
    class Part(val list: List<Release>, val waiting: List<String>, val broken: List<String>)

    private suspend fun indexers(): List<Pair<Int, String>> = JSONArray(api("GET", "/api/v1/indexer")).let { a ->
        (0 until a.length()).map { a.getJSONObject(it) }.filter { it.optBoolean("enable", true) }.map { it.optInt("id") to it.optString("name") }
    }

    /**
     * Everything that the indexers have for this book, the best first. Every indexer is asked by itself, because Prowlarr answers a
     * question to all of them only after the slowest one. Each goes through the questions at its own speed, until one of them all has
     * brought a sure answer. What has come so far goes to part. An indexer that fails is left out; the search fails only when all do.
     */
    suspend fun search(b: Book, w: Wish, audio: Boolean = false, part: ((Part) -> Unit)? = null): List<Release> {
        val all = LinkedHashMap<String, Release>()
        fun sorted() = all.values.sortedByDescending { BookMatcher.rank(it, w) }
        val whom = indexers().ifEmpty { listOf(0 to "") } // 0 = one question to all
        val waiting = whom.toMutableList(); val broken = ArrayList<String>(); var failed: Exception? = null
        fun named(l: List<String>) = l.filter { it.isNotEmpty() }
        fun tell() { part?.invoke(Part(sorted(), named(waiting.map { it.second }), named(broken))) } // only inside the lock
        val turns = Semaphore(16); val lock = Any(); val greek = w.language == "el"; val questions = BookMatcher.queries(b, greek)
        synchronized(lock) { tell() }
        coroutineScope {
            whom.map { who -> async {
                var answered = false
                for ((text, anyKind) in questions) {
                    // 3030 is audiobooks, and 7000 is every kind of book. Many indexers put books somewhere else, so the last question is about all kinds.
                    val path = "/api/v1/search?query=${URLEncoder.encode(if (audio && anyKind) "$text audiobook" else text, "UTF-8")}&type=search${if (anyKind) "" else if (audio) "&categories=3030" else "&categories=7000"}&limit=100&offset=0"
                    var began = 0L; var problem: Exception? = null
                    val got = try { turns.withPermit { began = System.nanoTime(); parse(api("GET", if (who.first == 0) path else "$path&indexerIds=${who.first}")) } }
                        catch (e: CancellationException) { throw e } catch (e: Exception) { coroutineContext.ensureActive(); problem = e; null }
                    DebugLog.write("search", "${who.second.ifEmpty { "all indexers" }}: ${got?.size?.let { "$it results" } ?: "no answer"} after ${(System.nanoTime() - began) / 1_000_000} ms")
                    val done = synchronized(lock) {
                        if (got == null) { if (!answered) { broken += who.second; if (failed == null) failed = problem }; true }
                        else {
                            answered = true
                            var more = false
                            for (r in got) {
                                if (!r.torrent || (if (audio) BookMatcher.isNotAudio(r.title, anyKind) else BookMatcher.isOther(r.title, r.size, anyKind))) continue
                                // The same release can come from two questions: the better match stays.
                                val k = "${r.indexerId}|${r.guid}"; val m = BookMatcher.score(b, r.title)
                                if ((all[k]?.match ?: -1) < m) { all[k] = BookMatcher.readLanguage(b, r.copy(match = m, audio = audio)); more = true }
                            }
                            val enough = BookMatcher.enough(b, greek, text)
                            val sure = all.values.any { it.match == 2 && it.seeders > 0 && (enough || it.language == "el") }
                            if (more && !sure) tell()
                            sure
                        }
                    }
                    if (done) break
                }
                synchronized(lock) { waiting.remove(who); tell() }
            } }.awaitAll()
        }
        failed?.let { if (broken.size == whom.size) throw it }
        DebugLog.write("search", "${all.size} results, ${all.values.count { it.match > 0 }} of them fit")
        return sorted()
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
