package com.polemarxos.ebookscout

import kotlinx.coroutines.runBlocking
import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import androidx.test.ext.junit.runners.AndroidJUnit4
import org.robolectric.annotation.Config
import java.io.File
import java.net.InetAddress
import java.net.ServerSocket
import java.net.URLDecoder
import java.util.Locale
import java.util.zip.ZipEntry
import java.util.zip.ZipOutputStream
import kotlin.concurrent.thread

@RunWith(AndroidJUnit4::class)
@Config(sdk = [35], application = android.app.Application::class)
class RulesTest {
    private val dir = File(System.getProperty("fixtures")!!)

    /** The same books and names, and the same answers, as in the tests of the Windows app. */
    @Test fun sameAsWindows() {
        val lines = File(dir, "books.txt").readLines().filter { it.isNotEmpty() }
        val books = lines.takeWhile { it != "---" }.map { it.split('|') }.map { p -> Book(p[0], p[1], p[2], p[3].split(';').filter { it.isNotEmpty() }) }
        val names = lines.dropWhile { it != "---" }.drop(1)
        val o = ArrayList<String>()
        fun Boolean.t() = if (this) "True" else "False"
        fun f(d: Double) = String.format(Locale.ROOT, "%.3f", d)
        for (n in names) o += "N|$n|${TextTools.normalize(n)}|${TextTools.toLatin(n)}|${TextTools.sound(n)}|${BookMatcher.formatOf(n)}|${BookMatcher.languageOf(n)}|${BookMatcher.isPack(n).t()}|${BookMatcher.isOther(n, 1000, false).t()}|${BookMatcher.isOther(n, 400000000, true).t()}|${BookMatcher.audioFormatOf(n)}|${BookMatcher.isNotAudio(n, false).t()}|${BookMatcher.isNotAudio(n, true).t()}"
        books.forEachIndexed { i, b ->
            o += "B|$i|${b.key}|${b.display}|" + (BookMatcher.queries(b, true) + BookMatcher.queries(b)).joinToString(";") { it.first + if (it.second) "+" else "" }
            names.forEachIndexed { j, n ->
                val r = BookMatcher.readLanguage(b, Release(title = n, seeders = j * 7 % 40, match = BookMatcher.score(b, n)))
                if (r.match > 0) o += "M|$i|$j|${r.match}|${r.language}|${r.guessed.t()}|${f(BookMatcher.rank(r, Wish("el")))}|${f(BookMatcher.rank(r, Wish(format = "PDF")))}"
            }
            val files = names.mapIndexed { j, n -> BookFile(j, "Books/$n" + listOf(".pdf", ".epub", ".txt")[j % 3], 1000L * (j + 1) * (j + 1)) }
            o += "C|$i|${BookMatcher.choose(b, files, Wish("el"))?.index ?: -1}"
        }
        for ((a, s, l) in listOf(Triple("", "trending", "el"), Triple("", "greek", ""), Triple("", "crime", "en"), Triple("", "fantasy", ""), Triple("νησί: των", "trending", ""), Triple("island (2)", "crime", "el"))) {
            val w = BookWalk(a, s, l)
            for (part in 1..3) { o += "W|" + URLDecoder.decode(w.next(), "UTF-8"); w.take(emptyList()); if (w.ended) break }
        }
        val want = File(dir, "same.txt").readLines()
        want.zip(o).forEach { (x, y) -> assertEquals(x, y) }
        assertEquals(want.size, o.size)
    }

    @Test fun languages() {
        File(dir, "texts.txt").readLines().filter { it.isNotEmpty() }.map { it.split('|') }.forEach { (l, t) -> assertEquals(t, l, BookLanguage.ofText("$t ".repeat(8))) }
        val f = File.createTempFile("book", ".epub")
        fun make(vararg e: Pair<String, String>) = ZipOutputStream(f.outputStream()).use { z -> e.forEach { (n, t) -> z.putNextEntry(ZipEntry(n)); z.write(t.toByteArray()); z.closeEntry() } }
        make("a/title.html" to "<p>Published by Example Press in the year of the example</p>", "a/1.xhtml" to "<html><style>p { the and of }</style><p>" + "Το σπίτι ήταν άδειο και κανείς δεν μιλούσε. ".repeat(30) + "</p>")
        assertEquals("el", BookLanguage.ofFile(f)); assertFalse(BookLanguage.isProtected(f))
        make("META-INF/rights.xml" to "x"); assertTrue(BookLanguage.isProtected(f)); assertEquals("?", BookLanguage.ofFile(f))
        val p = File.createTempFile("book", ".pdf").apply { writeText("%PDF-1.7 << /Lang (el-GR) >>") }
        assertEquals("el", BookLanguage.ofFile(p))
    }

    @Test fun catalogue() {
        val l = Catalog.parse("""{"docs":[{"key":"/works/OL1W","title":"Dracula","author_name":["Bram Stoker"],"first_publish_year":1897,"cover_i":5,"ratings_average":4.1,"editions":{"docs":[{"title":"Δράκουλας","cover_i":9}]}},{"key":"/works/OL1W","title":"Dracula"},{"key":"/works/OL2W","title":"No cover","cover_i":-1}]}""")
        assertEquals(listOf(Book("OL1W", "Δράκουλας", "Dracula", listOf("Bram Stoker"), 1897, 9, 4.1), Book("OL2W", "No cover")), l)
        assertEquals("https://covers.openlibrary.org/b/id/9-M.jpg?default=false", Catalog.cover(l[0])); assertNull(Catalog.cover(l[1]))
        assertEquals(l[0], Catalog.fromJson(JSONObject(Catalog.toJson(l[0]).toString())))
        assertEquals("A count.", Catalog.parseAbout("""{"description":{"value":"A [count](http://x).\r\n----------\r\nlinks"}}"""))
        // 60 of 100 wished ones: there are no more, and the others follow. Known ones don't come twice.
        val w = BookWalk("", "crime", "el")
        assertTrue(w.take(List(40) { Book("OL${it}W", "Title $it") }).all { it.inGreek })
        assertFalse("language:gre" in URLDecoder.decode(w.next(), "UTF-8")); assertEquals(1, w.take(List(41) { Book("OL${it}W", "Title $it") }).size)
    }

    @Test fun codes() {
        val key = "0123456789abcdef".repeat(4)
        val c = "ebookscout://pair?u=http%3A%2F%2F192.168.1.10%3A9896&k=a%2Bb&s=192.168.1.10%3A9997&sk=$key"
        assertEquals(Server("http://192.168.1.10:9896", "a+b"), Server.fromCode(c)); assertEquals(Peer("192.168.1.10:9997", key), Peer.fromCode(c))
        assertNull(Server.fromCode(c.replace("ebookscout", "cinescout"))); assertNull(Peer.fromCode(c.replace("192.168.1.10%3A9997", "8.8.8.8%3A9997")))
        assertNull(Server.fromCode("ebookscout://pair?u=file%3A%2F%2F%2Fx&k=y"))
        assertEquals("""{"ebookscout":"find","x":"abcdefgh"}""", String(Finder.question("abcdefgh")))
        val a = JSONObject().put("ebookscout", "here").put("name", "PC").put("server", 9896).put("sync", 9997).put("proof", Finder.proof(key, "abcdefgh|9896|9997"))
        assertEquals(Computer("PC", "192.168.1.10", 9896, 9997, true), Finder.read(a.toString(), "192.168.1.10", "abcdefgh", key))
        assertFalse(Finder.read(a.toString(), "192.168.1.10", "another1", key)!!.trusted); assertNull(Finder.read(a.toString(), "8.8.8.8", "abcdefgh", key))
    }

    /** By hand, together with the Windows test WaitsForTheAndroidTest: the two real programs talk to each other. */
    @Test fun connectsToTheWindowsCode() = runBlocking {
        val f = File(System.getProperty("pair").orEmpty()); if (f.path.isEmpty()) return@runBlocking
        while (!f.exists() || f.readText().isEmpty()) Thread.sleep(200)
        val (port, digits) = f.readText().split(' ')
        val c = Computer("PC", "127.0.0.1", 0, port.toInt(), false)
        try { Finder.byCode(c, if (digits == "0000") "1111" else "0000"); fail() } catch (_: CodeWrong) { }
        val t = Finder.byCode(c, digits)
        assertEquals(Server("http://127.0.0.1:9896", "a+b"), Server.fromCode(t)); val p = Peer.fromCode(t)!!; assertTrue(Finder.knows(p)); assertFalse(Finder.knows(p.copy(key = "f".repeat(64))))
        try { Finder.byCode(c, digits); fail() } catch (_: CodeGone) { }
        var shown = ""
        assertEquals(p, Peer.fromCode(Finder.pair(c) { shown = it }!!)); assertEquals(6, shown.length)
    }

    /** A Greek book: the first questions bring only English, so it goes on until a Greek one is there. */
    @Test fun searchGoesOnUntilGreek() = runBlocking {
        val seen = ArrayList<String>()
        val s = ServerSocket(0, 10, InetAddress.getByName("127.0.0.1"))
        thread(isDaemon = true) {
            while (true) {
                val c = try { s.accept() } catch (_: java.io.IOException) { return@thread }
                val r = c.getInputStream().bufferedReader(); val first = r.readLine() ?: continue
                while (!r.readLine().isNullOrEmpty()) { }
                val u = URLDecoder.decode(first.split(' ')[1], "UTF-8")
                if ("query=" in u) seen += u.substringAfter("query=").substringBefore("&limit")
                val (head, b) = when {
                    u == "/api/v1/indexer" -> "200 OK" to "[]"
                    u.startsWith("/dl") -> "302 Found\r\nLocation: magnet:?xt=urn:btih:0000" to ""
                    "drakoylas" in u || "Δράκουλας" in u -> "200 OK" to """[{"guid":"2","indexerId":1,"indexer":"A","title":"Stoker - Drakoulas epub","size":1,"seeders":3,"protocol":"torrent","downloadUrl":"http://127.0.0.1:${s.localPort}/dl"}]"""
                    else -> "200 OK" to """[{"guid":"1","indexerId":1,"title":"Bram Stoker - Dracula EPUB","size":1,"seeders":90,"protocol":"torrent"},{"guid":"3","indexerId":1,"title":"Dracula 1080p x264","size":1,"seeders":90,"protocol":"torrent"}]"""
                }
                c.getOutputStream().write("HTTP/1.1 $head\r\nContent-Length: ${b.toByteArray().size}\r\nConnection: close\r\n\r\n$b".toByteArray()); c.close()
            }
        }
        val p = Prowlarr(Server("http://127.0.0.1:${s.localPort}", "k"))
        val l = p.search(Book("OL1W", "Δράκουλας", "Dracula", listOf("Bram Stoker")), Wish("el"))
        assertEquals(seen.toString(), "Stoker - Drakoulas epub|el", l.first().title + "|" + l.first().language)
        assertTrue(l.none { "1080p" in it.title })
        assertEquals("magnet:?xt=urn:btih:0000", p.resolve(l.first()).magnet)
        s.close()
    }

    @Test fun downloadsAreRemembered() {
        val l = listOf(Download("a1", Book("OL1W", "Τίτλος", "Title", listOf("A", "B"), 1900, 5, 4.0), "r", "magnet:x", "/x", "n", Load.DONE, file = "/x/n.epub", language = "el", size = 9, have = 9), Download("a2", Book(title = "T"), "r", "", "/x", "n", Load.CHOOSING, choices = listOf(BookFile(1, "a", 2))))
        val got = Downloads.parse(Downloads.text(l))
        assertEquals(l[0], got[0]); assertEquals(Load.WAITING, got[1].state)
        assertEquals("Example Writer - A B C", Downloads.clean("Example/Writer: - A?B  C.. ")); assertEquals("Book", Downloads.clean("..."))
    }

    @Test fun audiobooks() {
        val dir = File.createTempFile("audio", "").apply { delete(); mkdirs() }
        listOf("CD1 - 2.mp3", "CD1 - 10.mp3", "other.jpg").forEach { File(dir, it).writeText("x") }
        val list = File(dir, "Book.txt").apply { writeText("CD1 - 2.mp3\r\nCD1 - 10.mp3\r\n../secret.mp3\r\nmissing.mp3\r\n") }
        val d = Download("a1", Book(title = "T"), "r", "", "/x", "n", Load.DONE, file = list.path, inside = "P/T.mp3", audio = true)
        assertEquals(listOf("CD1 - 2.mp3", "CD1 - 10.mp3"), Audio.parts(d).map { it.name }); assertEquals("MP3", d.format)
        assertEquals(d, Downloads.parse(Downloads.text(listOf(d))).single())
        val c = org.robolectric.RuntimeEnvironment.getApplication(); assertEquals(0 to 0L, Audio.place(c, "a1")); Audio.keep(c, "a1", 1, 65000); assertEquals(1 to 65000L, Audio.place(c, "a1"))
        assertEquals("1:01:05", Audio.time(3665000)); assertEquals("1:05", Audio.time(65000))
    }

    @Test fun updates() {
        fun j(v: String, host: String = "https://github.com/polemarxos/EbookScout/releases/download/v$v") = """{"tag_name":"v$v","body":"x","assets":[{"name":"EbookScout.apk","browser_download_url":"$host/EbookScout.apk"},{"name":"EbookScout-armeabi-v7a.apk","browser_download_url":"$host/EbookScout-armeabi-v7a.apk"},{"name":"SHA256SUMS.txt","browser_download_url":"$host/SHA256SUMS.txt"}]}"""
        assertTrue(Updater.parse(j("1.10.0"), "1.9.9", false)!!.apk.endsWith("/EbookScout.apk")); assertTrue(Updater.parse(j("1.10.0"), "1.9.9", true)!!.apk.endsWith("v7a.apk"))
        assertNull(Updater.parse(j("1.0.0"), "1.0.0", false)); assertNull(Updater.parse(j("2.0.0", "https://example.org"), "1.0.0", false))
    }

    @Test fun logHasNoSecrets() {
        DebugLog.hide("supersecret")
        val t = DebugLog.clean("GET http://192.168.1.10/api?apikey=abc123def&q=x magnet:?xt=urn:btih:0123456789abcdef0123&dn=n supersecret")
        listOf("abc123def", "supersecret", "&dn=n").forEach { assertFalse(t, it in t) }
    }
}
