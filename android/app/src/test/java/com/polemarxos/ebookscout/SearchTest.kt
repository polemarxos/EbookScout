package com.polemarxos.ebookscout

import android.app.Application
import androidx.test.ext.junit.runners.AndroidJUnit4
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.async
import kotlinx.coroutines.runBlocking
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RuntimeEnvironment
import org.robolectric.Shadows
import org.robolectric.annotation.Config
import java.io.Closeable
import java.io.IOException
import java.net.InetAddress
import java.net.ServerSocket
import java.net.URLDecoder
import java.util.concurrent.CopyOnWriteArrayList
import java.util.concurrent.CountDownLatch
import java.util.concurrent.TimeUnit
import kotlin.concurrent.thread

/** A made-up Prowlarr with one quick, one slow and one broken indexer. The same checks as in the Windows tests. */
@RunWith(AndroidJUnit4::class)
@Config(sdk = [35], application = Application::class)
class SearchTest {
    private class Fake : Closeable {
        private val s = ServerSocket(0, 50, InetAddress.getByName("127.0.0.1"))
        val asked = CopyOnWriteArrayList<String>()
        @Volatile var slow = CountDownLatch(1)
        @Volatile var indexers = """[{"id":1,"name":"Quick","enable":true},{"id":2,"name":"Slow"},{"id":3,"name":"Broken"},{"id":4,"name":"Off","enable":false}]"""
        /** indexer, words of the question, category -> title|seeders|guid; … */
        @Volatile var has: (String, String, String) -> String = { _, _, _ -> "" }
        val prowlarr get() = Prowlarr(server)
        val server get() = Server("http://127.0.0.1:${s.localPort}", "k")

        init { thread(isDaemon = true) { while (!s.isClosed) { val c = try { s.accept() } catch (_: IOException) { break }; thread(isDaemon = true) { try { c.use {
            val rd = c.getInputStream().bufferedReader(); val path = rd.readLine().split(" ")[1]; while (!rd.readLine().isNullOrEmpty()) { }
            val u = path.substringAfter("?", "").split("&").associate { it.substringBefore("=") to URLDecoder.decode(it.substringAfter("=", ""), "UTF-8") }
            var status = "200 OK"; var body = indexers
            if (path.startsWith("/api/v1/search")) {
                val id = u["indexerIds"] ?: "all"; asked += "$id ${u["query"]}"
                if (id == "2") slow.await(20, TimeUnit.SECONDS)
                if (id == "3") { status = "400 Bad Request"; body = """{"message":"unavailable"}""" }
                else body = has(id, u["query"]!!, u["categories"] ?: "").split(";").filter { it.isNotEmpty() }.map { it.split("|") }.joinToString(",", "[", "]") { (t, n, g) -> """{"guid":"$g","indexerId":${if (id == "all") "9" else id},"indexer":"i","title":"$t","size":1000000,"seeders":$n,"protocol":"torrent"}""" }
            } else if (!path.startsWith("/api/v1/indexer")) body = "{}"
            val b = body.toByteArray(); c.getOutputStream().write("HTTP/1.1 $status\r\nContent-Length: ${b.size}\r\nConnection: close\r\n\r\n".toByteArray() + b)
        } } catch (_: IOException) { } } } } }

        fun of(id: String) = asked.filter { it.startsWith("$id ") }
        override fun close() { slow.countDown(); s.close() }
    }

    private val dracula = Book("OL1W", "Dracula", "", listOf("Bram Stoker"))
    private fun until(what: () -> Boolean) { val end = System.currentTimeMillis() + 15000; while (!what()) { assertTrue("too late", System.currentTimeMillis() < end); Thread.sleep(15) } }

    @Test fun slowIndexersHoldNobodyUp() = Fake().use { f -> for (audio in listOf(false, true)) runBlocking {
        f.slow = CountDownLatch(1); f.asked.clear()
        f.has = { id, _, cat -> if (cat == if (audio) "3030" else "7000") "Bram Stoker - Dracula ${if (audio) "Audiobook MP3" else "EPUB"}|${if (id == "2") 90 else 7}|g$id" else "" }
        var early: Prowlarr.Part? = null
        val all = f.prowlarr.search(dracula, Wish(), audio) { p -> if (early == null && p.list.size == 1 && p.waiting.size == 1 && p.broken.size == 1) { early = p; f.slow.countDown() } }
        assertEquals("g1", early!!.list.single().guid); assertEquals(listOf("Slow"), early!!.waiting); assertEquals(listOf("Broken"), early!!.broken)
        assertEquals(listOf("g2", "g1"), all.map { it.guid }); assertTrue(all.all { it.audio == audio })
        assertTrue(f.of("4").isEmpty()); assertEquals(1, f.of("1").size) // it was sure at once
    } }

    @Test fun eachIndexerGoesAtItsOwnSpeed() = Fake().use { f -> runBlocking {
        val job = async(Dispatchers.IO) { f.prowlarr.search(dracula, Wish()) }
        until { "1 Dracula" in f.asked }; assertEquals(1, f.of("2").size)
        f.slow.countDown(); assertTrue(job.await().isEmpty())
        assertTrue("2 Dracula" in f.asked); assertEquals(1, f.of("3").size)
        f.indexers = """[{"id":3,"name":"Broken"}]"""
        try { f.prowlarr.search(dracula, Wish()); fail() } catch (e: ProwlarrException) { assertEquals(400, e.code) }
        f.indexers = "[]"; f.has = { id, _, _ -> if (id == "all") "Bram Stoker - Dracula EPUB|7|g" else "" }
        assertEquals(1, f.prowlarr.search(dracula, Wish()).size)
    } }

    @Test fun theFirstEnglishOneDoesNotEndAGreekSearch() = Fake().use { f -> runBlocking {
        val b = Book("OL1W", "Δράκουλας", "Dracula", listOf("Bram Stoker"))
        f.has = { id, q, _ -> if (id == "1") "Bram Stoker - Dracula EPUB|90|en" else if (q.startsWith("Dracula")) "" else "Stoker - Drakoulas epub|3|el" }
        val parts = CopyOnWriteArrayList<Prowlarr.Part>()
        val job = async(Dispatchers.IO) { f.prowlarr.search(b, Wish("el")) { parts += it } }
        val greek = BookMatcher.queries(b, true).map { it.first }.filter { !BookMatcher.enough(b, true, it) }; assertTrue(greek.size >= 2)
        until { greek.all { "1 $it" in f.asked } } // it was sure of the English one after the first
        until { parts.any { it.list.size == 1 && it.waiting.size == 1 } }
        assertTrue(parts.all { p -> p.list.none { it.language == "el" } })
        f.slow.countDown()
        assertEquals(listOf("el", "en"), job.await().map { it.language }); assertEquals(1, f.of("2").size) // a sure Greek one ends it
    } }

    @Test fun theBetterMatchOfTheSameReleaseStays() = Fake().use { f -> runBlocking {
        f.indexers = """[{"id":1,"name":"Quick"}]"""
        f.has = { _, q, cat -> if (q != "Dracula" && cat.isNotEmpty()) "Bram Stoker - Dracula EPUB|0|same" else "Something else|0|same" }
        assertEquals(2 to "Bram Stoker - Dracula EPUB", f.prowlarr.search(dracula, Wish()).single().let { it.match to it.title })
    } }

    /** The whole way in the app: results of the first book must not land in the second. */
    @Test fun anotherBookGetsOnlyItsOwnResults() = Fake().use { f ->
        Downloads.service = false
        val m = AppModel(RuntimeEnvironment.getApplication() as Application); m.offline = true; m.changeLanguage(""); m.server = f.server; m.offline = false
        fun wait(what: () -> Boolean) = until { Shadows.shadowOf(android.os.Looper.getMainLooper()).idleFor(20, TimeUnit.MILLISECONDS); what() }
        val emma = Book("", "Emma", "", listOf("Jane Austen")); val first = dracula.copy(id = "")
        f.has = { id, q, _ -> if ("Emma" in q) "Jane Austen - Emma EPUB|5|e$id" else "Bram Stoker - Dracula EPUB|7|d$id" }
        m.open(first); wait { m.part?.second?.list?.size == 1 }
        assertEquals("d1", m.part!!.second.list.single().guid); assertNull(m.results[first.key])
        m.open(emma); assertNull(m.part)
        wait { m.part?.second?.list?.size == 1 }; assertEquals("e1", m.part!!.second.list.single().guid); assertEquals(emma.key, m.part!!.first)
        f.slow.countDown(); wait { m.results[emma.key] != null }
        assertEquals(setOf("e1", "e2"), m.results[emma.key]!!.map { it.guid }.toSet()); assertNull(m.results[first.key]); assertNull(m.part)
        assertEquals(listOf("Broken"), m.broken[emma.key]) // stays after the end
        m.offline = true
    }
}
