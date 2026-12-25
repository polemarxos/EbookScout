package com.polemarxos.ebookscout

import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withContext
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import java.io.ByteArrayOutputStream
import java.io.File
import java.io.IOException
import java.net.InetAddress
import java.net.ServerSocket
import java.security.MessageDigest
import java.util.zip.CRC32
import java.util.zip.ZipEntry
import java.util.zip.ZipOutputStream
import kotlin.concurrent.thread

/** Runs on a real Android system: things that a computer can't tell. */
@RunWith(AndroidJUnit4::class)
class DeviceTest {
    private val app = InstrumentationRegistry.getInstrumentation().targetContext

    @Test fun engineRunsAndLetsNothingOut() = runBlocking {
        NetEngine.setUp(app); NetEngine.use("")
        assertTrue(NetEngine.up())
        val seen = NetEngine.check()
        assertTrue(seen, Regex("\\S+ \\(..\\)").matches(seen))
        // a tunnel to nowhere starts, but lets nothing out
        val k = java.util.Base64.getEncoder().encodeToString(ByteArray(32) { 7 })
        NetEngine.use("[Interface]\nPrivateKey = $k\nAddress = 10.0.0.2/32\nDNS = 1.1.1.1\n[Peer]\nPublicKey = $k\nAllowedIPs = 0.0.0.0/0\nEndpoint = 127.0.0.1:9")
        assertFalse(NetEngine.up())
        try { NetEngine.check(); fail("left outside the tunnel") } catch (_: IOException) { }
        try { Catalog.ask(Catalog.trending(1)); fail("the catalogue left outside the tunnel") } catch (_: IOException) { }
        NetEngine.use("")
    }

    private fun epub(text: String) = ByteArrayOutputStream().also { o -> ZipOutputStream(o).use { z ->
        val m = "application/epub+zip".toByteArray()
        z.putNextEntry(ZipEntry("mimetype").apply { method = ZipEntry.STORED; size = m.size.toLong(); compressedSize = size; crc = CRC32().apply { update(m) }.value }); z.write(m); z.closeEntry()
        z.putNextEntry(ZipEntry("META-INF/container.xml")); z.write("<container/>".toByteArray()); z.closeEntry()
        z.putNextEntry(ZipEntry("a/1.xhtml")); z.write(text.toByteArray()); z.closeEntry()
    } }.toByteArray()

    private fun serve(files: List<Pair<String, ByteArray>>, asked: MutableList<String>): ServerSocket {
        val server = ServerSocket(0, 50, InetAddress.getByName("127.0.0.1"))
        thread(isDaemon = true) {
            while (true) {
                val c = try { server.accept() } catch (_: IOException) { return@thread }
                thread(isDaemon = true) {
                    try {
                        val r = c.getInputStream().bufferedReader(); val name = java.net.URLDecoder.decode((r.readLine() ?: "").split(' ').getOrElse(1) { "" }, "UTF-8").substringAfterLast('/')
                        val data = files.firstOrNull { it.first == name }?.second ?: ByteArray(0); asked += name; var range = 0 to data.size - 1
                        while (true) { val l = r.readLine() ?: break; Regex("(?i)range: bytes=(\\d+)-(\\d*)").find(l)?.let { m -> range = m.groupValues[1].toInt() to (m.groupValues[2].toIntOrNull() ?: (data.size - 1)) }; if (l.isEmpty()) break }
                        c.getOutputStream().apply { write("HTTP/1.1 206 Partial Content\r\nContent-Length: ${range.second - range.first + 1}\r\nContent-Range: bytes ${range.first}-${range.second}/${data.size}\r\nConnection: close\r\n\r\n".toByteArray()); write(data, range.first, range.second - range.first + 1); flush() }
                    } catch (_: IOException) { }
                    c.close()
                }
            }
        }
        return server
    }

    /** The real way: a torrent with three files, only the wanted book comes, gets its name in Download/EbookScout, and its language is read. */
    @Test fun aBookOutOfATorrent() = runBlocking {
        if (android.os.Build.VERSION.SDK_INT == 29) InstrumentationRegistry.getInstrumentation().uiAutomation.executeShellCommand("pm grant ${app.packageName} ${android.Manifest.permission.WRITE_EXTERNAL_STORAGE}").use { android.os.ParcelFileDescriptor.AutoCloseInputStream(it).readBytes() }
        val want = epub("<p>" + "Το κάστρο ήταν σκοτεινό και κανείς δεν μιλούσε. ".repeat(200) + "</p>")
        val files = listOf("Dracula.epub" to want, "Frankenstein.epub" to epub(java.util.Base64.getEncoder().encodeToString(ByteArray(60_000).also { java.util.Random(5).nextBytes(it) })), "setup.exe" to "MZ".toByteArray())
        val whole = files.map { it.second }.reduce { a, b -> a + b }; val piece = 16384
        val sha = MessageDigest.getInstance("SHA-1")
        val hashes = (whole.indices step piece).map { sha.digest(whole.copyOfRange(it, minOf(it + piece, whole.size))) }.reduce { x, y -> x + y }
        val asked = java.util.Collections.synchronizedList(ArrayList<String>())
        val server = serve(files, asked)
        val seed = "http://127.0.0.1:${server.localPort}/"
        val torrent = ("d4:infod5:filesl" + files.joinToString("") { (n, d) -> "d6:lengthi${d.size}e4:pathl${n.length}:${n}ee" } + "e4:name11:Bram Stoker12:piece lengthi${piece}e6:pieces${hashes.size}:").toByteArray() + hashes + "e8:url-list${seed.length}:${seed}e".toByteArray()
        NetEngine.setUp(app); NetEngine.use(""); Downloads.setUp(app)
        withContext(Dispatchers.Main) {
            Downloads.items.toList().forEach { Downloads.remove(it, true) }
            suspend fun wait(id: String, ok: (Download) -> Boolean): Download { for (i in 1..160) { delay(500); val d = Downloads.items.first { it.id == id }; if (ok(d) || d.state == Load.FAILED) return d }; return Downloads.items.first { it.id == id } }
            val a = Downloads.add(Book(title = "Dracula", authors = listOf("Bram Stoker")), "Example pack", Target(data = torrent))
            val end = wait(a.id) { it.state == Load.DONE && it.language.isNotEmpty() }
            android.util.Log.i("EbookScoutTest", end.toString() + " asked " + asked.distinct())
            assertEquals(end.toString(), Load.DONE, end.state); assertEquals("el", end.language)
            val f = File(end.file)
            assertTrue(end.file, f.path.endsWith((if (Downloads.own) "/Books" else "/Download/EbookScout") + "/Bram Stoker - Dracula.epub") && f.readBytes().contentEquals(want))
            assertFalse(File(end.folder, ".ebookscout-${end.id}").exists())
            assertEquals(listOf(f.name), File(end.folder).list()!!.toList())
            // an app that reads books gets it through this address
            androidx.core.content.FileProvider.getUriForFile(app, app.packageName + ".files", f).let { u -> app.contentResolver.openInputStream(u)!!.use { assertEquals(want.size, it.readBytes().size) } }
            // a book that is not surely in it: the reader is asked, and only books are offered
            val b = Downloads.add(Book(title = "Emma", authors = listOf("Jane Austen")), "Example pack", Target(data = torrent))
            val ask = wait(b.id) { it.state == Load.CHOOSING }
            assertEquals(listOf("Dracula.epub", "Frankenstein.epub"), ask.choices.map { it.name }.sorted())
            Downloads.take(ask, ask.choices.first { it.name == "Frankenstein.epub" })
            val two = wait(b.id) { it.state == Load.DONE }
            assertEquals(two.toString(), "Frankenstein.epub", File(two.file).name)
            Downloads.remove(end, true); Downloads.remove(two, true); delay(1500)
            assertFalse(f.exists())
        }
        server.close()
    }

    /** An audiobook of three parts comes whole and in order, plays, and goes on where it stopped. */
    @Test fun anAudiobookPlays() = runBlocking {
        if (android.os.Build.VERSION.SDK_INT == 29) InstrumentationRegistry.getInstrumentation().uiAutomation.executeShellCommand("pm grant ${app.packageName} ${android.Manifest.permission.WRITE_EXTERNAL_STORAGE}").use { android.os.ParcelFileDescriptor.AutoCloseInputStream(it).readBytes() }
        fun wav(seconds: Int): ByteArray { val n = 8000 * seconds; val b = java.nio.ByteBuffer.allocate(44 + n).order(java.nio.ByteOrder.LITTLE_ENDIAN)
            b.put("RIFF".toByteArray()).putInt(36 + n).put("WAVEfmt ".toByteArray()).putInt(16).putShort(1).putShort(1).putInt(8000).putInt(8000).putShort(1).putShort(8).put("data".toByteArray()).putInt(n); while (b.hasRemaining()) b.put(128.toByte()); return b.array() }
        val files = listOf("1.wav" to wav(20), "10.wav" to wav(21), "2.wav" to wav(22))
        val whole = files.map { it.second }.reduce { a, b -> a + b }; val piece = 32768
        val sha = MessageDigest.getInstance("SHA-1")
        val hashes = (whole.indices step piece).map { sha.digest(whole.copyOfRange(it, minOf(it + piece, whole.size))) }.reduce { x, y -> x + y }
        val server = serve(files, ArrayList())
        val seed = "http://127.0.0.1:${server.localPort}/"
        val torrent = ("d4:infod5:filesl" + files.joinToString("") { (n, d) -> "d6:lengthi${d.size}e4:pathl${n.length}:${n}ee" } + "e4:name7:Dracula12:piece lengthi${piece}e6:pieces${hashes.size}:").toByteArray() + hashes + "e8:url-list${seed.length}:${seed}e".toByteArray()
        NetEngine.setUp(app); NetEngine.use(""); Downloads.setUp(app)
        withContext(Dispatchers.Main) {
            Downloads.items.toList().forEach { Downloads.remove(it, true) }
            val a = Downloads.add(Book(title = "Dracula", authors = listOf("Bram Stoker")), "Example", Target(data = torrent), true)
            var d = a
            for (i in 1..160) { delay(500); d = Downloads.items.first { it.id == a.id }; if (d.state == Load.DONE || d.state == Load.FAILED) break }
            assertEquals(d.toString(), Load.DONE, d.state); assertTrue(d.file, d.hasList && d.file.endsWith("/Bram Stoker - Dracula/Bram Stoker - Dracula.txt"))
            assertEquals(listOf("1.wav", "2.wav", "10.wav"), Audio.parts(d).map { it.name })
            val f = androidx.media3.session.MediaController.Builder(app, androidx.media3.session.SessionToken(app, android.content.ComponentName(app, ListenService::class.java))).buildAsync()
            while (!f.isDone) delay(100)
            val p = f.get()
            p.setMediaItems(Audio.items(d), 1, 5000); p.prepare(); p.play()
            for (i in 1..60) { delay(500); if (p.currentPosition > 7000) break }
            android.util.Log.i("EbookScoutTest", "plays part ${p.currentMediaItemIndex} at ${p.currentPosition} of ${p.duration}, error ${p.playerError}")
            assertTrue("${p.playerError}", p.currentPosition > 7000); assertEquals(1, p.currentMediaItemIndex); assertTrue(p.duration in 21_000..23_000)
            p.pause(); delay(800)
            val kept = Audio.place(app, d.id); assertEquals(1, kept.first); assertTrue("$kept", kept.second > 7000)
            p.stop(); p.release()
            Downloads.remove(d, true); delay(1500)
            assertFalse(File(d.file).parentFile!!.exists())
        }
        server.close()
    }

    /** A thick book must not fill the memory of the phone while its language is read. */
    @Test fun aThickBookIsReadLightly() {
        val f = File(app.cacheDir, "thick.epub"); f.writeBytes(epub("<p>" + "the cat and the dog that was with his hat of straw. ".repeat(20_000) + "</p>"))
        fun kb() = android.os.Debug.MemoryInfo().also { android.os.Debug.getMemoryInfo(it) }.totalPss
        val before = kb(); val began = System.nanoTime()
        assertEquals("en", BookLanguage.ofFile(f))
        val more = (kb() - before) / 1024
        android.util.Log.i("EbookScoutTest", "a thick book: ${(System.nanoTime() - began) / 1_000_000} ms, $more MB more, ${kb() / 1024} MB in all")
        assertTrue("$more MB", more < 60); f.delete()
    }

    /** The covers of a whole shelf, the way the app loads them, and again from the phone. */
    @Test fun coversComeQuickly() = runBlocking {
        NetEngine.setUp(app); NetEngine.use("")
        val l = try { BookWalk("", "trending", "").load() } catch (e: IOException) { android.util.Log.i("EbookScoutTest", "Open Library does not answer: $e"); return@runBlocking }
        val loader = coil.Coil.imageLoader(app)
        for (round in 1..2) {
            val began = System.nanoTime(); val times = java.util.Collections.synchronizedList(ArrayList<Long>())
            val jobs = l.mapNotNull(Catalog::cover).take(39).map { u -> loader.enqueue(coil.request.ImageRequest.Builder(app).data(u).size(Covers.WIDTH, Covers.HEIGHT).memoryCachePolicy(coil.request.CachePolicy.WRITE_ONLY).listener(onSuccess = { _, _ -> times += (System.nanoTime() - began) / 1_000_000 }).build()) }
            jobs.forEach { it.job.await() }; delay(300)
            val t = times.sorted()
            android.util.Log.i("EbookScoutTest", "covers, round $round: ${t.size} of ${jobs.size}, first ${t.firstOrNull()} ms, half ${t.getOrNull(t.size / 2)} ms, all ${t.lastOrNull()} ms")
            assertTrue(t.size >= jobs.size * 8 / 10)
        }
    }

    /** An old version finds the newest release, and the file is the one that was published. Before the first release there is nothing to find. */
    @Test fun findsTheNewestRelease() = runBlocking {
        NetEngine.setUp(app); NetEngine.use("")
        val u = try { Updater.check("0.0.1") } catch (e: IOException) { android.util.Log.i("EbookScoutTest", "GitHub does not answer: $e"); return@runBlocking } ?: return@runBlocking
        val f = Updater.fetch(app, u) { }
        val i = app.packageManager.getPackageArchiveInfo(f.path, 0)!!
        android.util.Log.i("EbookScoutTest", "newest release ${u.version}, file ${i.packageName} ${i.versionName}")
        assertEquals(app.packageName, i.packageName); assertEquals(u.version, i.versionName); f.delete(); Unit
    }

    /** The app opens on a real system and stays open. */
    @Test fun opens() {
        val i = app.packageManager.getLaunchIntentForPackage(app.packageName)!!.addFlags(android.content.Intent.FLAG_ACTIVITY_NEW_TASK)
        val a = InstrumentationRegistry.getInstrumentation().startActivitySync(i)
        Thread.sleep(6000)
        assertFalse(a.isDestroyed); a.finish()
        assertFalse("CRASH" in (File(app.filesDir, "logs/ebookscout.log").takeIf { it.exists() }?.readText() ?: ""))
    }
}
