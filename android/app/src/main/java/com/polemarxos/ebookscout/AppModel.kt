package com.polemarxos.ebookscout

import android.app.Application
import android.net.Uri
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateMapOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.viewModelScope
import coil.Coil
import coil.request.ImageRequest
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.json.JSONException
import java.io.IOException
import java.net.SocketTimeoutException

enum class Link { NONE, BUSY, OK, WARN, ERROR }

class AppModel(app: Application) : AndroidViewModel(app) {
    private val ctx get() = getApplication<Application>()
    private val prefs = app.getSharedPreferences("ebookscout", 0)
    val choices = Choices(app)
    /** Set for pictures and tests: nothing is asked from any network. */
    var offline = false

    private var msg by mutableStateOf<String?>(null)
    var message: String?
        get() = msg
        set(v) { if (v != null) DebugLog.write("told", v); msg = v }
    fun text(id: Int, vararg a: Any): String = ctx.getString(id, *a)

    // ---- the wall

    val wall = mutableStateListOf<Book>()
    var shelf by mutableStateOf(choices.shelf); private set
    var language by mutableStateOf(choices.language); private set
    var format by mutableStateOf(choices.format); private set
    var find by mutableStateOf(""); private set
    var wallBusy by mutableStateOf(false)
    var wallError by mutableStateOf(false)
    /** Changes with every new wall, so that the list goes to its top. */
    var wallKey by mutableStateOf(0); private set
    private var walk: BookWalk? = null
    private var wallJob: Job? = null
    private var typing: Job? = null

    fun changeShelf(s: String) { choices.shelf = s; shelf = s; find = ""; loadWall(true) }
    /** Another language asks other questions, so what was found before does not count. */
    fun changeLanguage(l: String) { choices.language = l; language = l; findJob?.cancel(); part = null; results.clear(); broken.clear(); wishChanged(); loadWall(true) }
    fun changeFormat(f: String) { choices.format = f; format = f; wishChanged() }
    private fun wishChanged() {
        Downloads.wish = choices.wish
        results.keys.toList().forEach { k -> results[k] = results.getValue(k).sortedByDescending { BookMatcher.rank(it, choices.wish) } }
    }

    /** The search starts by itself when the typing pauses. */
    fun typed(t: String) { find = t; typing?.cancel(); typing = viewModelScope.launch { delay(if (t.isBlank()) 0 else 600); loadWall(true) } }
    fun findNow() { typing?.cancel(); loadWall(true) }

    fun loadWall(fresh: Boolean) {
        if (offline || (!fresh && (wallBusy || walk?.ended != false))) return
        val text = find.trim(); val key = "$shelf-$language"
        if (fresh) { wallJob?.cancel(); walk = BookWalk(text, shelf, language); wall.clear(); wallKey++ }
        val w = walk ?: return
        wallBusy = true; wallError = false
        wallJob = viewModelScope.launch {
            var old = 0
            // The shelf of last time is there at once, and changes places with the new one when that comes.
            if (fresh && text.isEmpty()) { val l = Catalog.old(key); wall.addAll(l); old = l.size; ahead(l) }
            try {
                val l = w.load()
                if (fresh && text.isEmpty()) {
                    Catalog.keep(key, l)
                    // Nothing jumps when it is the same.
                    if (wall.map { it.id } != l.take(old).map { it.id }) wall.clear()
                }
                val have = wall.map { it.key }.toHashSet()
                wall.addAll(l.filter { have.add(it.key) })
                ahead(l)
            } catch (e: CancellationException) { throw e } catch (e: Exception) { DebugLog.error("catalogue", "shelf", e); wallError = true }
            wallBusy = false
        }
    }

    /** Brings covers before anybody scrolls to them. */
    private fun ahead(l: List<Book>) { val c = Coil.imageLoader(ctx); l.forEach { b -> Catalog.cover(b)?.let { c.enqueue(ImageRequest.Builder(ctx).data(it).size(Covers.WIDTH, Covers.HEIGHT).build()) } } }

    // ---- the page of a book

    var opened by mutableStateOf<Book?>(null); private set
    val abouts = mutableStateMapOf<String, String>()
    val results = mutableStateMapOf<String, List<Release>>()
    var findError by mutableStateOf<Pair<String, String>?>(null); private set
    /** What the search that runs has so far, and for which book. */
    var part by mutableStateOf<Pair<String, Prowlarr.Part>?>(null)
    /** The indexers that gave only an error in the last search of a book. */
    val broken = mutableStateMapOf<String, List<String>>()
    private var findTurn = 0
    private var findJob: Job? = null
    private val foundAt = HashMap<String, Long>()

    /** To listen to, not to read. */
    var audio by mutableStateOf(false); private set
    fun changeAudio(on: Boolean) { audio = on; opened?.let { seek(it) } }
    fun resultKey(b: Book) = b.key + if (audio) "+audio" else ""

    fun open(b: Book) {
        opened = b; seek(b)
        if (offline || b.id.isEmpty() || b.key in abouts) return
        viewModelScope.launch { try { abouts[b.key] = Catalog.about(b.id) } catch (_: IOException) { } catch (_: JSONException) { } }
    }

    /** Many books, Greek ones above all, are not in the catalogue. Then the typed words are the book. */
    fun openTyped() { if (find.isNotBlank()) open(Book(title = find.trim())) }
    fun close() { opened = null; findTurn++; findJob?.cancel(); part = null }

    /** Asks the indexers for the open book. It waits a moment, so that going quickly through many asks only for the last one. */
    fun seek(b: Book, again: Boolean = false) {
        val s = server
        findJob?.cancel(); findError = null; part = null
        val turn = ++findTurn // a search that was given up must not touch the page of the next book
        val key = resultKey(b); val sound = audio
        if (offline || s == null || (!again && key in results && System.currentTimeMillis() - (foundAt[key] ?: 0) < 1_800_000)) return
        if (again) results.remove(key)
        findJob = viewModelScope.launch {
            try {
                delay(if (again) 0 else 300)
                val l = Prowlarr(s).search(b, choices.wish, sound) { p -> if (turn == findTurn) { part = key to p; broken[key] = p.broken } }
                if (turn == findTurn) { results[key] = l; foundAt[key] = System.currentTimeMillis() }
            } catch (e: CancellationException) { throw e } catch (e: Exception) {
                DebugLog.error("search", "not done", e); findError = key to explain(e)
                if (e is IOException && e !is NetException) connect()
            } finally { if (turn == findTurn) part = null }
        }
    }

    /** The reader wants this book in Greek: chosen above the wall, or opened by its Greek title. */
    fun wantsGreek(b: Book) = language == "el" || TextTools.hasGreek(b.title)
    /** A download that turned out to be in another language does not stand in the way of a Greek one. */
    fun kept(b: Book): Download? = Downloads.find(b, audio)?.takeIf { !Downloads.isForeign(it) }

    var working by mutableStateOf(false); private set
    fun download(b: Book, r: Release) {
        val s = server ?: return
        if (working) return
        if (kept(b) != null) { message = text(R.string.dl_already); return }
        working = true
        viewModelScope.launch {
            try { Downloads.add(b, r.title, Prowlarr(s).resolve(r), r.audio); message = text(R.string.dl_started) }
            catch (e: CancellationException) { throw e } catch (e: Exception) { message = explain(e) } finally { working = false }
        }
    }

    fun metered(): Boolean = ctx.getSystemService(android.net.ConnectivityManager::class.java).isActiveNetworkMetered

    // ---- the computer

    var server by mutableStateOf<Server?>(null)
    var link by mutableStateOf(Link.NONE)
    var linkText by mutableStateOf("")
    var peer by mutableStateOf<Peer?>(null)
    val computers = mutableStateListOf<Computer>()
    var finding by mutableStateOf(false)
    var searched by mutableStateOf(false)
    /** Asks "is this your computer?" once, when one was found by itself. */
    var offer by mutableStateOf<Computer?>(null)
    /** The six digits while the computer waits for an answer; "" = still connecting. */
    var digits by mutableStateOf<String?>(null)
    private var offered = false
    private var seeking: Job? = null
    private var pairJob: Job? = null
    private var pairTurn = 0
    private var linkJob: Job? = null
    private var followed = 0L
    private var awake = false

    fun connect(s: Server? = server, done: (Boolean) -> Unit = {}) {
        if (s == null || offline) return
        linkJob?.cancel()
        link = Link.BUSY; linkText = text(R.string.connecting)
        linkJob = viewModelScope.launch {
            try {
                val p = Prowlarr(s); val v = p.version(); val n = p.count("indexer")
                if (server != s) { server = s; results.clear(); prefs.edit().putString("url", s.url).putString("key", s.key).apply() }
                link = if (n == 0) Link.WARN else Link.OK
                linkText = if (n == 0) text(R.string.no_indexers, v) else text(R.string.connected, v, n)
                opened?.let { if (resultKey(it) !in results) seek(it) }
                done(true)
            } catch (e: CancellationException) { throw e } catch (e: Exception) {
                DebugLog.error("prowlarr", "not connected", e)
                link = Link.ERROR; linkText = explain(e); done(false)
                if (e is IOException && e !is NetException) follow()
            }
        }
    }

    /** What the QR code or the four digits brought. */
    fun take(code: String): Boolean {
        val s = Server.fromCode(code) ?: return false
        val p = Peer.fromCode(code)
        DebugLog.hide(s.key); DebugLog.hide(p?.key ?: "")
        peer = p; prefs.edit().putString("peer", p?.address ?: "").putString("peerKey", p?.key ?: "").apply()
        // Also when it does not answer yet, so that it is tried again.
        server = s; results.clear(); prefs.edit().putString("url", s.url).putString("key", s.key).apply()
        connect(s)
        return true
    }

    /** Who disconnects is not asked again at once. The button on the page of the computer still finds it. */
    fun forget() { offered = true; linkJob?.cancel(); server = null; peer = null; link = Link.NONE; linkText = ""; results.clear(); prefs.edit().remove("url").remove("key").remove("peer").remove("peerKey").apply() }

    fun look() {
        if (finding || offline) return
        finding = true
        viewModelScope.launch { try { val l = Finder.find(peer?.key ?: ""); computers.clear(); computers.addAll(l) } finally { finding = false; searched = true } }
    }

    /**
     * Without a computer the app keeps looking while it is open, until one was offered. One try is not enough: the Wi-Fi may
     * still connect, or EbookScout is opened on the computer only afterwards. Every address is asked only now and then.
     */
    private fun lookByItself() {
        if (offline || server != null || offered || seeking?.isActive == true) return
        seeking = viewModelScope.launch {
            var n = 0
            while (awake && server == null && !offered) {
                if (Lan.home() && !finding && !codeBusy && digits == null) {
                    val l = Finder.find("", knocks = n % 4 == 0)
                    if (!awake || server != null || digits != null || codeBusy) { delay(3000); continue }
                    l.firstOrNull { it.sync > 0 }?.let { offered = true; computers.clear(); computers.addAll(l); offer = it }
                    n++
                }
                delay(if (n < 8) 6_000 else 30_000)
            }
        }
    }

    /** Both screens show the same six digits, and the person says yes on the computer. */
    fun join(c: Computer, done: () -> Unit = {}) {
        offer = null; digits = ""
        val turn = ++pairTurn
        pairJob?.cancel()
        pairJob = viewModelScope.launch {
            try {
                val t = Finder.pair(c) { viewModelScope.launch { if (turn == pairTurn && digits != null) digits = it } }
                if (turn != pairTurn) return@launch
                if (t == null) message = text(R.string.fi_no) else if (take(t)) { message = text(R.string.fi_yes, c.name); done() } else throw IOException("code")
            } catch (e: CancellationException) { throw e } catch (_: PairBusy) { message = text(R.string.fi_busy) } catch (_: OldComputer) { message = text(R.string.fi_old) } catch (e: IOException) {
                DebugLog.error("home", "connecting to ${c.address}", e); message = text(R.string.fi_failed); offered = false
            } finally { if (turn == pairTurn) digits = null }
            lookByItself()
        }
    }
    fun stopJoin() { pairTurn++; pairJob?.cancel(); digits = null }

    /** The router can give the computer another address. Only one that proves it has our key is followed by itself. */
    private fun follow() {
        val p = peer; val s = server ?: return
        if (finding || !awake || !Lan.home() || System.currentTimeMillis() - followed < 45_000) return
        followed = System.currentTimeMillis(); finding = true
        viewModelScope.launch {
            try {
                val l = Finder.find(p?.key ?: "")
                val c = l.firstOrNull { it.trusted && it.sync > 0 }
                // It may be the same computer after "Stop phone access" or a new installation: only the person can say so.
                if (p == null || c == null) { if (p != null && link == Link.ERROR && !offered && l.none { it.trusted }) l.firstOrNull { it.sync > 0 }?.let { offered = true; offer = it }; return@launch }
                val now = "${c.address}:${c.sync}"
                if (now != p.address) { DebugLog.write("home", "the computer is now at $now"); peer = Peer(now, p.key); prefs.edit().putString("peer", now).apply() }
                if (c.server > 0) Server("http://${c.address}:${c.server}", s.key).let { if (it != s) connect(it) }
            } finally { finding = false }
        }
    }

    var codeBusy by mutableStateOf(false)
    var codeNote by mutableStateOf("")
    var codeAddress by mutableStateOf(false)

    /** Finds the computers of the home network by itself and shows them the four digits that the person read on one of them. */
    fun joinCode(digits: String, address: String, done: () -> Unit) {
        if (codeBusy || digits.length != 4) return
        codeBusy = true; codeNote = ""
        viewModelScope.launch {
            try {
                val typed = address.trim()
                val all = if (typed.isNotEmpty()) listOf(Computer(typed, typed.substringBefore(':'), 0, typed.substringAfter(':', "").toIntOrNull() ?: 9997, false)) else Finder.find("").filter { it.sync > 0 }
                if (all.isEmpty()) { codeAddress = true; codeNote = text(R.string.co_none); return@launch }
                var note = R.string.fi_failed
                for (c in all) try {
                    if (!take(Finder.byCode(c, digits))) throw IOException("code")
                    message = text(R.string.fi_yes, c.name); done()
                    return@launch
                } catch (_: CodeWrong) { note = R.string.co_wrong } catch (_: CodeGone) { if (note != R.string.co_wrong) note = R.string.co_gone } catch (e: IOException) { DebugLog.error("home", "four digits at ${c.address}", e) }
                if (note == R.string.fi_failed) codeAddress = true
                codeNote = text(note)
            } finally { codeBusy = false }
        }
    }

    // ---- WireGuard

    private val netPrefs = app.getSharedPreferences("network", 0)
    var wgText by mutableStateOf(netPrefs.getString("wg", "") ?: ""); private set
    var wgOn by mutableStateOf(netPrefs.getBoolean("on", false)); private set
    /** null = not known yet */
    var netUp by mutableStateOf<Boolean?>(null)
    var netBusy by mutableStateOf(false)
    var netNote by mutableStateOf("")
    var netGood by mutableStateOf(false)

    fun takeWg(t: String): Boolean {
        val ok = t.contains("[Interface]", true) && t.contains("[Peer]", true)
        netGood = false
        if (ok) { hideWg(t); wgText = t.trim(); netPrefs.edit().putString("wg", wgText).apply(); netNote = ""; if (wgOn) switchNet(true) } else netNote = text(R.string.wg_not)
        return ok
    }

    private fun hideWg(t: String) = Regex("(?im)^\\s*(?:PrivateKey|PresharedKey|PublicKey)\\s*=\\s*(\\S+)").findAll(t).forEach { DebugLog.hide(it.groupValues[1]) }

    fun loadWg(uri: Uri) {
        viewModelScope.launch {
            val t = try { withContext(Dispatchers.IO) { ctx.contentResolver.openInputStream(uri)?.use { s -> val b = ByteArray(100_000); var n = 0; while (n < b.size) { val k = s.read(b, n, b.size - n); if (k < 0) break; n += k }; String(b, 0, n) } } } catch (_: IOException) { null } catch (_: SecurityException) { null }
            takeWg(t ?: "")
        }
    }

    /** The choice stays on even if the tunnel fails, so nothing leaves outside it. */
    fun switchNet(on: Boolean) {
        if (on && wgText.isEmpty()) { netNote = text(R.string.wg_first); netGood = false; return }
        if (netBusy) return
        wgOn = on; netUp = null; netBusy = true; netGood = false; netNote = text(R.string.connecting)
        netPrefs.edit().putBoolean("on", on).commit()
        viewModelScope.launch {
            NetEngine.use(if (on) wgText else "")
            try {
                netNote = text(R.string.net_ok, NetEngine.check()); netGood = true; if (on) netUp = true
                loadWall(true)
            } catch (e: CancellationException) { throw e } catch (e: Exception) {
                netNote = (if (e is NetException && e.code.length in 1..11 && e.code != "start") netText(ctx, e) else text(R.string.net_fail)) + if (on) "\n" + text(R.string.net_closed) else ""
            }
            netBusy = false
        }
    }

    // ---- new versions

    val version: String = app.packageManager.getPackageInfo(app.packageName, 0).versionName ?: "0"
    var update by mutableStateOf<Update?>(null)
    var updating by mutableStateOf<Float?>(null)
    private var looked = 0L

    fun lookForUpdate(asked: Boolean) {
        val now = android.os.SystemClock.elapsedRealtime()
        if (offline || (looked > 0 && now - looked < 1_800_000 && !asked)) return
        looked = now
        viewModelScope.launch {
            try { update = Updater.check(version); if (asked && update == null) message = text(R.string.up_newest) }
            catch (e: CancellationException) { throw e } catch (e: Exception) { looked = 0; DebugLog.error("update", "check", e); if (asked) message = text(R.string.up_failed, e.message ?: "") }
        }
    }

    @OptIn(coil.annotation.ExperimentalCoilApi::class)
    fun install(u: Update) {
        if (updating != null) return
        updating = 0f
        viewModelScope.launch {
            UpdateReceiver.told = { message = it }
            try {
                Updater.tidy(ctx)
                if (Updater.narrow(ctx)) { NetEngine.sweep(); withContext(Dispatchers.IO) { Coil.imageLoader(ctx).diskCache?.clear() } }
                if (!Updater.narrow(ctx)) ctx.startActivity(Updater.download(ctx, u) { updating = it })
                else { Updater.install(ctx, u, true, { updating = it }); message = text(R.string.up_closes) }
            } catch (e: CancellationException) { throw e } catch (e: Exception) { DebugLog.error("update", "install of ${u.version}", e); message = if ("space" in (e.message ?: "") || ctx.cacheDir.usableSpace < 300_000_000) text(R.string.up_space) else text(R.string.up_failed, e.message ?: "") }
            updating = null
        }
    }

    fun changeAuto(on: Boolean) { choices.autoUpdate = on; UpdateWorker.plan(ctx, on) }

    /** Downloads whose question was put off. My books still shows it. */
    val later = mutableStateListOf<String>()

    /** Opens a finished book: an audiobook here, all others in the app that the phone has for them. */
    fun start(c: android.content.Context, d: Download) {
        if (!d.audio) return openBook(c, d) { message = it }
        if (Audio.parts(d).isEmpty()) { message = text(R.string.dl_gone); return }
        prefs.edit().putString("listened", d.id).apply(); listening = d
    }

    /** The audiobook whose player is open. */
    var listening by mutableStateOf<Download?>(null)

    // ---- life

    private var swept = false

    /** When the app comes back: what did not load is tried again. */
    fun wake() {
        awake = true
        if (offline || !agreed) return
        if (!swept) viewModelScope.launch { NetEngine.sweep() }
        swept = true
        lookForUpdate(false); UpdateWorker.plan(ctx, choices.autoUpdate)
        if (server != null && link != Link.OK && link != Link.BUSY) connect()
        lookByItself()
        if (!wallBusy && (walk == null || wallError)) loadWall(true)
        Downloads.start()
    }
    fun sleep() { awake = false }

    /** Nothing starts before this. */
    var agreed by mutableStateOf(choices.agreed); private set
    fun agree() { choices.agreed = true; agreed = true; wake() }

    fun about() = listOf("server ${server?.url ?: "none"} · $linkText", "computer ${peer?.address ?: "none"} · found " + computers.joinToString { "${it.name} ${it.address}" }, "WireGuard $wgOn up $netUp · VPN on the phone ${Lan.vpn()} · home network ${Lan.home()}",
        "downloads " + Downloads.items.joinToString { "${it.state} ${it.percent}% ${it.code} ${it.detail}" }).joinToString("\n")

    fun explain(e: Exception): String = when (e) {
        is NetException -> netText(ctx, e)
        is ProwlarrException -> when (e.code) { 0 -> text(R.string.e_link); 401, 403 -> text(R.string.e_key); 404 -> text(R.string.e_404); else -> text(R.string.e_code, e.code) } + if (e.message.isNullOrBlank()) "" else " (${e.message})"
        is SocketTimeoutException -> text(R.string.e_slow)
        is IOException -> text(R.string.e_net)
        else -> e.message ?: e.javaClass.simpleName
    }

    private val watcher = object : android.net.ConnectivityManager.NetworkCallback() {
        override fun onAvailable(n: android.net.Network) { viewModelScope.launch { delay(1500); if (awake && !offline && server != null && link == Link.ERROR) connect() } }
    }
    override fun onCleared() { ctx.getSystemService(android.net.ConnectivityManager::class.java).unregisterNetworkCallback(watcher) }

    init {
        NetEngine.setUp(app); Catalog.setUp(app); Downloads.setUp(app)
        listOf("key", "peerKey").forEach { DebugLog.hide(prefs.getString(it, "") ?: "") }
        hideWg(wgText)
        app.getSystemService(android.net.ConnectivityManager::class.java).registerDefaultNetworkCallback(watcher)
        Downloads.finished = { d -> message = text(if (Downloads.isForeign(d)) R.string.dl_foreign else if (d.audio) R.string.dl_ready_audio else R.string.dl_ready, d.book.title) }
        prefs.getString("peer", "")!!.let { if (it.isNotEmpty()) peer = Peer(it, prefs.getString("peerKey", "")!!) }
        prefs.getString("url", "")!!.let { if (it.isNotEmpty()) server = Server(it, prefs.getString("key", "")!!) }
        viewModelScope.launch {
            while (true) {
                if (NetEngine.on && !offline) netUp = try { NetEngine.up() } catch (e: CancellationException) { throw e } catch (_: Exception) { false }
                delay(if (netUp == true) 8000 else 2500)
            }
        }
    }
}

fun netText(c: android.content.Context, e: NetException): String = when (e.code) {
    "wgconfig" -> c.getString(R.string.wg_bad, e.message)
    "wgendpoint" -> c.getString(R.string.wg_host, e.message)
    "nobook" -> c.getString(R.string.dl_nobook)
    "notbook" -> c.getString(R.string.dl_notbook)
    "space" -> c.getString(R.string.dl_space)
    "torrent" -> c.getString(R.string.dl_torrent)
    else -> c.getString(R.string.net_start) + if (e.message.isNullOrBlank()) "" else " (${e.message})"
}
