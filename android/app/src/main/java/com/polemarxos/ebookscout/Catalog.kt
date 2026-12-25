package com.polemarxos.ebookscout

import android.content.Context
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.runInterruptible
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject
import java.io.File
import java.io.IOException
import java.net.HttpURLConnection
import java.net.URL
import java.net.URLEncoder

/** Titles, covers and texts from Open Library. No key and no account are needed. */
object Catalog {
    const val PAGE = 40
    private const val SITE = "https://openlibrary.org"
    private const val FIELDS = "key,title,author_name,first_publish_year,cover_i,ratings_average,editions,editions.title,editions.language,editions.cover_i"
    const val AGENT = "EbookScout/1.0 (+https://github.com/polemarxos/EbookScout)"

    /** The shelves of the first page: a name for the program and what Open Library is asked. */
    val shelves = listOf("trending" to "", "greek" to "language:gre", "classics" to "subject:\"classic literature\"", "crime" to "subject:\"detective and mystery stories\"", "thriller" to "subject:thriller",
        "fantasy" to "subject:fantasy", "scifi" to "subject:\"science fiction\"", "romance" to "subject:romance", "historical" to "subject:\"historical fiction\"",
        "horror" to "subject:horror", "biography" to "subject:biography", "history" to "subject:history", "science" to "subject:science", "children" to "subject:\"children's fiction\"")

    fun cover(b: Book): String? = if (b.cover > 0) "https://covers.openlibrary.org/b/id/${b.cover}-M.jpg?default=false" else null

    private val gate = Mutex()
    private var last = 0L

    // Open Library asks programs to say who they are, and to ask no more than once a second. Pictures by their number have no such limit.
    private suspend fun get(url: String): String = gate.withLock {
        delay(last + 1000 - System.currentTimeMillis())
        // It is overloaded now and then for a moment, and answers the next time.
        for (i in 1..2) try { return@withLock once(url) } catch (_: Busy) { delay(i * 2000L) }
        once(url)
    }

    private class Busy(m: String) : IOException(m)

    private suspend fun once(url: String): String {
        return try {
            val u = NetEngine.route(url)
            runInterruptible(Dispatchers.IO) {
                val c = (URL(u).openConnection() as HttpURLConnection).apply { connectTimeout = 15_000; readTimeout = 40_000; setRequestProperty("User-Agent", AGENT) }
                try {
                    if (c.responseCode >= 500 || c.responseCode == 429) throw Busy("HTTP ${c.responseCode}")
                    if (c.responseCode != 200) throw IOException("HTTP ${c.responseCode}")
                    c.inputStream.use { String(it.readBytes()) }
                } finally { c.disconnect() }
            }
        } finally { last = System.currentTimeMillis() }
    }

    fun address(query: String, language: String, page: Int, size: Int = PAGE) = "$SITE/search.json?q=" + URLEncoder.encode(query, "UTF-8") + "&fields=$FIELDS&limit=$size&page=$page" + if (language.isEmpty()) "" else "&lang=$language"
    fun trending(page: Int) = "$SITE/trending/weekly.json?limit=$PAGE&page=$page"
    suspend fun ask(address: String): List<Book> = parse(get(address))

    /** Answers of the search ("docs") and of the trending list ("works"). */
    fun parse(json: String): List<Book> {
        val n = JSONObject(json)
        val all = n.optJSONArray("docs") ?: n.optJSONArray("works") ?: return emptyList()
        val seen = HashSet<String>()
        fun text(o: JSONObject, k: String) = if (o.isNull(k)) "" else o.optString(k).trim()
        return (0 until all.length()).mapNotNull { all.optJSONObject(it) }.mapNotNull { d ->
            val id = text(d, "key").replace("/works/", ""); val title = text(d, "title")
            if (id.isEmpty() || title.isEmpty() || !seen.add(id)) return@mapNotNull null
            val a = d.optJSONArray("author_name")
            var b = Book(id, title, "", (0 until (a?.length() ?: 0)).map { a!!.optString(it) }.filter { it.isNotEmpty() }.take(4), d.optInt("first_publish_year").coerceAtLeast(0), d.optLong("cover_i").coerceAtLeast(0), d.optDouble("ratings_average", 0.0).coerceAtLeast(0.0))
            d.optJSONObject("editions")?.optJSONArray("docs")?.optJSONObject(0)?.let { e ->
                val t = text(e, "title")
                if (t.isNotEmpty() && TextTools.normalize(t) != TextTools.normalize(title)) b = b.copy(original = title, title = t)
                if (e.optLong("cover_i") > 0) b = b.copy(cover = e.optLong("cover_i"))
            }
            b
        }
    }

    suspend fun about(id: String): String = if (!Regex("OL\\d+W").matches(id)) "" else parseAbout(get("$SITE/works/$id.json"))

    fun parseAbout(json: String): String {
        val d = JSONObject(json).opt("description")
        var t = when (d) { is JSONObject -> d.optString("value"); is String -> d; else -> "" }
        // Below a line of dashes come lists of links, and links are written [text](address) or [text][1].
        t = t.split(Regex("\\r?\\n\\s*-{5,}"))[0]
        t = Regex("\\[([^\\]]+)\\](\\([^)]*\\)|\\[\\d+\\])").replace(t, "$1")
        return Regex("(?i)\\(\\[?source\\]?[^)]*\\)?|\\*\\*|__").replace(t, "").trim()
    }

    // ---- the shelf of last time, shown at once while the new one is on its way

    private var dir: File? = null
    fun setUp(c: Context) { dir = File(c.filesDir, "shelves") }

    suspend fun old(key: String): List<Book> = withContext(Dispatchers.IO) {
        try { dir?.let { File(it, "$key.json") }?.takeIf { it.exists() }?.let { list(JSONArray(it.readText())) } ?: emptyList() } catch (_: IOException) { emptyList() } catch (_: JSONException) { emptyList() }
    }

    suspend fun keep(key: String, l: List<Book>) = withContext(Dispatchers.IO) {
        val d = dir
        if (d != null && l.isNotEmpty()) try { d.mkdirs(); val t = File(d, "$key.tmp"); t.writeText(JSONArray().apply { l.take(PAGE).forEach { put(toJson(it)) } }.toString()); t.renameTo(File(d, "$key.json")); Unit } catch (_: IOException) { }
    }

    fun toJson(b: Book): JSONObject = JSONObject().put("i", b.id).put("t", b.title).put("o", b.original).put("a", JSONArray(b.authors)).put("y", b.year).put("c", b.cover).put("r", b.rating).put("g", b.inGreek)
    fun fromJson(o: JSONObject): Book { val a = o.optJSONArray("a") ?: JSONArray(); return Book(o.optString("i"), o.optString("t"), o.optString("o"), (0 until a.length()).map(a::getString), o.optInt("y"), o.optLong("c"), o.optDouble("r", 0.0), o.optBoolean("g")) }
    private fun list(a: JSONArray) = (0 until a.length()).map { fromJson(a.getJSONObject(it)) }
}

/**
 * One shelf or one search, read part by part. With a wished language the books that exist in it come first,
 * and when there are no more of them all the others follow.
 */
class BookWalk(text: String, shelf: String, wish: String) {
    private val greekOnly = text.isEmpty() && shelf == "greek"
    // A colon or a bracket would be read as a command.
    private val base = if (text.isNotEmpty()) Regex("[^\\p{L}\\p{N}'\\- ]+").replace(text, " ").trim() else if (greekOnly) "" else Catalog.shelves.first { it.first == shelf }.second
    private val sort = if (text.isNotEmpty()) "" else "&sort=readinglog"
    private val trends = text.isEmpty() && base.isEmpty() && !greekOnly
    private val language = if (greekOnly || (wish.isEmpty() && TextTools.hasGreek(text))) "el" else wish
    private var wished = greekOnly || wish.isNotEmpty()
    private var page = 0
    private val seen = HashSet<String>()
    var ended = text.isNotEmpty() && base.isEmpty(); private set

    fun next(): String = when {
        wished -> Catalog.address("$base language:${if (language == "el") "gre" else "eng"}".trim(), language, page + 1, 100) + if (trends) "&sort=trending" else sort
        trends -> Catalog.trending(page + 1)
        else -> Catalog.address(base, language, page + 1) + sort
    }

    /** Notes what came and keeps what is new. Of the Greek ones those whose Greek title is known come first. */
    fun take(l: List<Book>): List<Book> {
        val last = l.size < (if (wished) 100 else Catalog.PAGE) / 2
        // The same book is often in the catalogue twice, with another number.
        var fresh = l.filter { b -> seen.add(b.id) && (b.author.isEmpty() || seen.add(TextTools.normalize(b.title + "|" + b.author))) }
        if (wished && language == "el") fresh = fresh.map { it.copy(inGreek = true) }.sortedBy { if (TextTools.hasGreek(it.title)) 0 else 1 }
        page++
        if (last && wished && !greekOnly) { wished = false; page = 0 } else if (last) ended = true
        return fresh
    }

    suspend fun load(): List<Book> { val all = ArrayList<Book>(); while (!ended && all.size < Catalog.PAGE / 2) all += take(Catalog.ask(next())); return all }
}
