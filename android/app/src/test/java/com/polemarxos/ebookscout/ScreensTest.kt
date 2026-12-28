package com.polemarxos.ebookscout

import android.app.Application
import android.graphics.Bitmap
import android.graphics.Canvas
import androidx.compose.ui.platform.ComposeView
import androidx.compose.ui.test.*
import androidx.compose.ui.test.junit4.createAndroidComposeRule
import androidx.activity.ComponentActivity
import androidx.test.ext.junit.runners.AndroidJUnit4
import org.junit.Assert.*
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RuntimeEnvironment
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode
import java.io.File

/** Every screen with books whose rights ended long ago. Nothing is asked from the internet. */
@RunWith(AndroidJUnit4::class)
@Config(sdk = [35], qualifiers = "el-w411dp-h891dp-xhdpi")
@GraphicsMode(GraphicsMode.Mode.NATIVE)
class ScreensTest {
    @get:Rule val rule = createAndroidComposeRule<ComponentActivity>()
    private var tag = "el"

    private fun shot(name: String, view: android.view.View? = null) {
        rule.waitForIdle()
        val out = System.getProperty("shots").orEmpty(); if (out.isEmpty()) return
        val v = view ?: rule.activity.window.decorView
        val b = Bitmap.createBitmap(v.width, v.height, Bitmap.Config.ARGB_8888); v.draw(Canvas(b))
        File(out).mkdirs(); File(out, "$name-$tag.png").outputStream().use { b.compress(Bitmap.CompressFormat.PNG, 100, it) }
    }

    /** A dialog is a window of its own. */
    private fun dialog(text: Int, name: String) {
        rule.waitForIdle(); rule.onNodeWithText(rule.activity.getString(text)).assertExists()
        val out = System.getProperty("shots").orEmpty(); if (out.isEmpty()) return
        val v = org.robolectric.shadows.ShadowDialog.getLatestDialog().window!!.decorView
        val b = Bitmap.createBitmap(v.width, v.height, Bitmap.Config.ARGB_8888); v.draw(Canvas(b))
        File(out).mkdirs(); File(out, "$name-$tag.png").outputStream().use { b.compress(Bitmap.CompressFormat.PNG, 100, it) }
    }

    private fun show(m: AppModel, p: Page = Page.BOOKS) = rule.activity.runOnUiThread { rule.activity.setContentView(ComposeView(rule.activity).apply { setContent { App(m, first = p) } }) }

    private fun demo(el: Boolean): AppModel {
        val app = RuntimeEnvironment.getApplication() as Application
        org.robolectric.Shadows.shadowOf(app.packageManager).setSystemFeature(android.content.pm.PackageManager.FEATURE_CAMERA_ANY, true)
        Downloads.service = false
        val m = AppModel(app); m.offline = true
        // nothing before the person agreed to the text about lawful use
        assertFalse(m.agreed); show(m); shot("legal"); rule.onNodeWithText(rule.activity.getString(R.string.legal)).assertIsDisplayed()
        rule.onNodeWithText(rule.activity.getString(R.string.agree)).performClick(); rule.waitForIdle(); assertTrue(m.agreed); assertTrue(m.choices.agreed)
        var n = 0
        fun b(gt: String, ga: String, et: String, ea: String, y: Int): Book { n++; return Book("OL${n}W", if (el) gt else et, if (el) et else "", listOf(if (el) ga else ea), y, 0, 4.4 - n * 0.03) }
        val books = listOf(b("Δράκουλας", "Μπραμ Στόκερ", "Dracula", "Bram Stoker", 1897), b("Υπερηφάνεια και Προκατάληψη", "Τζέιν Όστεν", "Pride and Prejudice", "Jane Austen", 1813), b("Φρανκενστάιν", "Μαίρη Σέλεϊ", "Frankenstein", "Mary Shelley", 1818),
            b("Η Φόνισσα", "Αλέξανδρος Παπαδιαμάντης", "The Murderess", "Alexandros Papadiamantis", 1903), b("Έγκλημα και Τιμωρία", "Φιόντορ Ντοστογιέφσκι", "Crime and Punishment", "Fyodor Dostoevsky", 1866), b("Οι Άθλιοι", "Βίκτωρ Ουγκό", "Les Misérables", "Victor Hugo", 1862),
            b("Μόμπι Ντικ", "Χέρμαν Μέλβιλ", "Moby Dick", "Herman Melville", 1851), b("Η Μηχανή του Χρόνου", "Χ. Τζ. Γουέλς", "The Time Machine", "H. G. Wells", 1895), b("Το Νησί των Θησαυρών", "Ρ. Λ. Στίβενσον", "Treasure Island", "Robert Louis Stevenson", 1883),
            b("Άννα Καρένινα", "Λέων Τολστόι", "Anna Karenina", "Leo Tolstoy", 1878), b("Μεγάλες Προσδοκίες", "Κάρολος Ντίκενς", "Great Expectations", "Charles Dickens", 1861), b("Τζέιν Έιρ", "Σαρλότ Μπροντέ", "Jane Eyre", "Charlotte Brontë", 1847))
        m.wall.clear(); m.wall.addAll(books)
        if (m.language != tag) m.changeLanguage(tag)
        val who = Book("x", "Δράκουλας", "Dracula", listOf("Bram Stoker", "Μπραμ Στόκερ"))
        m.results[books[0].key] = listOf(Triple("Bram Stoker - Dracula (1897) [EPUB]", 0.9, 48), Triple("Μπραμ Στόκερ - Δράκουλας (epub)", 1.4, 12), Triple("Dracula - Bram Stoker - ENG - PDF", 2.6, 31), Triple("Στόκερ - Δράκουλας (Ελληνικά) PDF", 6.8, 4), Triple("Bram Stoker - Complete Works - EPUB", 24.0, 19))
            .map { (t, z, s) -> BookMatcher.readLanguage(who, Release(t, 1, "Indexer A", t, (z * 1048576).toLong(), s, infoUrl = "https://example.org", match = BookMatcher.score(who, t))) }.sortedByDescending { BookMatcher.rank(it, m.choices.wish) }
        m.abouts[books[0].key] = if (el) "Ο νεαρός δικηγόρος Τζόναθαν Χάρκερ ταξιδεύει στην Τρανσυλβανία για να βοηθήσει έναν παράξενο κόμη να αγοράσει σπίτι στο Λονδίνο. Σύντομα καταλαβαίνει ότι είναι φυλακισμένος στο κάστρο." else "The young solicitor Jonathan Harker travels to Transylvania to help a strange count buy a house in London. Soon he understands that he is a prisoner in the castle."
        val done = File(app.cacheDir, "a.epub").apply { writeText("x") }.path
        fun d(i: Int, s: Load, size: Double, part: Double, file: String = "", l: String = "") = Download("d$i", books[i], "r", "", "/x", "n", s, file = file, language = l, size = (size * 1048576).toLong(), have = (size * part * 1048576).toLong(), speed = 1300000)
        Downloads.items.clear(); Downloads.items.addAll(listOf(d(4, Load.LOADING, 2.1, 0.64), d(2, Load.DONE, 0.8, 1.0, done, "en"), d(6, Load.PAUSED, 3.4, 0.3), d(3, Load.DONE, 1.1, 1.0, done, tag), d(8, Load.DONE, 210.0, 1.0, File(app.cacheDir, "a.txt").apply { writeText((1..6).joinToString("\n") { n -> File(app.cacheDir, "Chapter 0$n.mp3").writeText("x"); "Chapter 0$n.mp3" }) }.path, "?").copy(audio = true, inside = "a/b.mp3")))
        m.server = Server("http://192.168.1.10:9896", "k"); m.link = Link.OK; m.linkText = m.text(R.string.connected, "3.2.1", 6)
        return m
    }

    private fun all(el: Boolean) {
        tag = if (el) "el" else "en"
        val m = demo(el)
        show(m); shot("books")
        rule.onNodeWithText(if (el) "Δράκουλας" else "Dracula", useUnmergedTree = false).let { }
        rule.activity.runOnUiThread { m.open(m.wall[0]) }; shot("book")
        rule.onNodeWithText("Bram Stoker - Dracula (1897) [EPUB]", substring = true).performScrollTo(); shot("book2")
        // a search that still runs: some results, no word yet about the language
        rule.activity.runOnUiThread {
            val key = m.wall[0].key; val l = m.results.remove(key)!!.filter { it.match > 0 }
            m.part = key to Prowlarr.Part(l.filter { it.language != "el" }.take(2), listOf("Indexer D", "Indexer E"), listOf("Indexer F")); m.broken[key] = listOf("Indexer F"); m.results[key + "x"] = l
        }
        shot("search"); rule.onNodeWithText(rule.activity.getString(R.string.no_greek)).assertDoesNotExist()
        rule.onNodeWithText(rule.activity.getString(R.string.waiting_for, "Indexer D, Indexer E")).assertIsDisplayed(); rule.onNodeWithText(rule.activity.getString(R.string.not_working, "Indexer F")).assertIsDisplayed()
        rule.activity.runOnUiThread { m.part = null; m.broken.clear(); m.results[m.wall[0].key] = m.results.remove(m.wall[0].key + "x")!! }
        rule.activity.runOnUiThread { m.close(); m.server = null; m.link = Link.NONE }; shot("first")
        rule.activity.runOnUiThread { m.offer = Computer("HOME-PC", "192.168.1.10", 9896, 9997, false) }; dialog(R.string.fi_offer, "offer")
        rule.activity.runOnUiThread { m.offer = null; m.digits = "407215" }; dialog(R.string.fi_digits, "digits"); rule.activity.runOnUiThread { m.digits = null }
        rule.activity.runOnUiThread { m.computers.clear(); m.computers.add(Computer("HOME-PC", "192.168.1.10", 9896, 9997, false)); m.searched = true }; show(m, Page.CONNECT); shot("found"); rule.activity.runOnUiThread { m.computers.clear() }; shot("notfound"); rule.activity.runOnUiThread { m.searched = false }; show(m)
        rule.activity.runOnUiThread { m.server = Server("http://192.168.1.10:9896", "k"); m.link = Link.OK }
        show(m, Page.MINE); shot("mine")
        rule.activity.runOnUiThread { m.listening = Downloads.items.last() }; shot("listen"); rule.activity.runOnUiThread { m.listening = null }
        show(m, Page.SETTINGS); shot("settings")
        show(m, Page.CONNECT); shot("connect")
        show(m, Page.NETWORK); shot("network")
        rule.activity.runOnUiThread { Downloads.items.clear() }; show(m, Page.MINE); shot("empty")
        Downloads.items.clear()
    }

    @Test fun greek() = all(true)
    @Test @Config(sdk = [35], qualifiers = "en-w411dp-h891dp-xhdpi") fun english() = all(false)
    @Test @Config(sdk = [26], qualifiers = "el-w320dp-h568dp-xhdpi", fontScale = 1.3f) fun small() { tag = "small"; val m = demo(true); show(m); shot("books"); rule.activity.runOnUiThread { m.open(m.wall[0]) }; shot("book"); show(m, Page.MINE); shot("mine"); show(m, Page.CONNECT); shot("connect"); show(m, Page.SETTINGS); shot("settings"); Downloads.items.clear() }

    /** What a person does: shelf, book, release, download button. */
    @Test fun aBookIsOpenedAndChosen() {
        val m = demo(true); show(m)
        rule.onNodeWithText("Δημοφιλή τώρα").performClick(); rule.waitForIdle(); rule.onNodeWithText("Παιδικά").assertIsDisplayed()
        tag = "el"; shot("shelves", android.view.inspector.WindowInspector.getGlobalWindowViews().last())
        rule.onNodeWithText("Παιδικά").performClick(); rule.waitForIdle(); assertEquals("children", m.shelf)
        rule.onAllNodesWithText("Δράκουλας")[0].performClick(); rule.waitForIdle(); assertEquals("Δράκουλας", m.opened?.title)
        rule.onNodeWithText("Μπραμ Στόκερ - Δράκουλας (epub)").performScrollTo().performClick(); rule.waitForIdle()
        rule.onNodeWithText("Λήψη").assertIsEnabled()
        rule.activity.runOnUiThread { rule.activity.onBackPressedDispatcher.onBackPressed() }; rule.waitForIdle()
        Downloads.items.clear()
    }
}
