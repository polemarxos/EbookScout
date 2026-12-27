package com.polemarxos.ebookscout

import java.text.Normalizer
import java.util.Locale
import kotlin.math.ln
import kotlin.math.max
import kotlin.math.min

/** A book as the catalogue knows it, or only the words that somebody typed. original = the title of the original when title is a translation. */
data class Book(
    val id: String = "", val title: String = "", val original: String = "", val authors: List<String> = emptyList(), val year: Int = 0,
    val cover: Long = 0, val rating: Double = 0.0, val inGreek: Boolean = false,
) {
    val author: String get() = authors.firstOrNull() ?: ""
    val key: String get() = id.ifEmpty { "typed:" + TextTools.normalize("$title $author") }
    val display: String get() = if (author.isEmpty()) title else "$author - $title"
}

/** One file inside a torrent. */
data class BookFile(val index: Int, val path: String, val size: Long) {
    val name: String get() = path.substringAfterLast('/')
    val format: String get() = if ('.' in name) name.substringAfterLast('.').uppercase(Locale.ROOT) else ""
    val bare: String get() = if ('.' in name) name.substringBeforeLast('.') else ""
}

/** What the reader likes best. Only an order: nothing is hidden because of it. */
data class Wish(val language: String = "", val format: String = "EPUB")

/** match: 2 = surely this book, 1 = maybe, or a collection that may have it, 0 = something else. guessed = the name does not say the language. */
data class Release(
    val guid: String = "", val indexerId: Int = 0, val indexer: String = "", val title: String = "", val size: Long = 0, val seeders: Int = 0, val ageDays: Int = 0,
    val torrent: Boolean = true, val downloadUrl: String = "", val magnetUrl: String = "", val infoUrl: String = "",
    val match: Int = 0, val language: String = BookMatcher.languageOf(title), val guessed: Boolean = false, val audio: Boolean = false,
) {
    val format: String get() = if (audio) BookMatcher.audioFormatOf(title) else BookMatcher.formatOf(title)
    val pack: Boolean get() = BookMatcher.isPack(title)
}

/** The same rules as in the Windows app. windows/tests/data/same.txt checks both. */
object TextTools {
    fun normalize(s: String): String {
        val b = StringBuilder()
        for (c in Normalizer.normalize(s.replace("&", " and "), Normalizer.Form.NFD)) {
            if (Character.getType(c) == Character.NON_SPACING_MARK.toInt() || c == '\'' || c == '\u2019' || c == '`') continue
            if (Character.isLetterOrDigit(c)) { val l = Character.toLowerCase(c); b.append(if (l == 'ς') 'σ' else l) } else b.append(' ')
        }
        return b.split(' ').filter(String::isNotEmpty).joinToString(" ")
    }

    private const val GREEK = "αβγδεζηθικλμνξοπρστυφχψω"
    private val latin = listOf("a", "v", "g", "d", "e", "z", "i", "th", "i", "k", "l", "m", "n", "x", "o", "p", "r", "s", "t", "y", "f", "h", "ps", "o")
    private val greek = Regex("[\u0370-\u03ff\u1f00-\u1fff]")
    fun hasGreek(s: String) = greek.containsMatchIn(s)

    /** Greek in Latin letters, as most people type it. */
    fun toLatin(s: String): String = normalize(s).replace("ου", "ou").map { c -> GREEK.indexOf(c).let { if (it < 0) c.toString() else latin[it] } }.joinToString("")

    private val first = listOf("μπ" to "b", "ντ" to "d", "γκ" to "g", "γγ" to "g", "αυ" to "av", "ευ" to "ev", "ου" to "u", "ει" to "i", "οι" to "i", "υι" to "i", "αι" to "e")
    private val second = listOf("mp" to "b", "nt" to "d", "gk" to "g", "gg" to "g", "ph" to "f", "kh" to "h", "ch" to "h", "ks" to "x", "ou" to "u", "ei" to "i", "oi" to "i", "ai" to "e", "af" to "av", "ef" to "ev", "w" to "o", "y" to "i", "u" to "i", "b" to "v", "j" to "z", "c" to "k")
    private val twice = Regex("([a-z])\\1+")

    /** How a word sounds. Greek is written with Latin letters in many ways, and all of them give the same here. */
    fun sound(s: String): String {
        var t = normalize(s)
        for ((a, b) in first) t = t.replace(a, b)
        t = toLatin(t)
        for ((a, b) in second) t = t.replace(a, b)
        return twice.replace(t, "$1")
    }

    fun size(bytes: Long): String {
        if (bytes <= 0) return "–"
        var v = bytes.toDouble(); val u = listOf("B", "KB", "MB", "GB", "TB"); var i = 0
        while (v >= 1024 && i < u.size - 1) { v /= 1024; i++ }
        return String.format(Locale.ROOT, if (i >= 3 || (i == 2 && v < 10)) "%.1f" else "%.0f", v) + " " + u[i]
    }
}

/** Which release, and which file inside it, is the book that is looked for. */
object BookMatcher {
    // Java's own word boundary knows only Latin letters on some systems, so it is written out.
    private fun words(p: String) = Regex("(?<![\\p{L}\\p{N}])(?:$p)(?![\\p{L}\\p{N}])")
    private val formats = listOf("EPUB", "AZW3", "MOBI", "PDF", "FB2", "CBZ", "CBR", "DJVU", "RTF", "TXT")
    private val rePack = words("collection|collected|complete works|books|ebooks|bundle|pack|library|trilogy|omnibus|series|saga|anthology|bibliography|\\d+ ?book|απαντα|συλλογη|βιβλια|τριλογια|sillogi|syllogi|vivlia")
    private val reAudio = words("audiobook|audiobooks|audio book|audio books|audible|m4b|mp3|flac|aac|unabridged|abridged|narrated|\\d+ ?kbps|ηχητικο")
    private val reVideo = words("\\d{3,4}p|x26[45]|h ?26[45]|hevc|xvid|bluray|blu ray|brrip|bdrip|webrip|web dl|hdtv|dvdrip|dvd|hdcam|s\\d\\de\\d\\d|flac|discography|repack|fitgirl|codex|nsw|ps[345]|xbox")
    private val reFilm = words("\\d{3,4}p|x26[45]|h ?26[45]|hevc|xvid|bluray|blu ray|brrip|bdrip|webrip|web dl|hdtv|dvdrip|hdcam|s\\d\\de\\d\\d|discography|repack|fitgirl|codex|nsw|ps[345]|xbox")
    private val reSpoken = words("audiobook|audiobooks|audio book|audio books|audible|m4b|unabridged|abridged|narrated|read by|ηχητικο|ακουστικο")
    private val sounds = listOf("M4B", "MP3", "M4A", "FLAC", "AAC", "OGG", "OPUS")
    private val reGreek = words("greek|gr|ell|ελληνικα|ελληνικο|ellinika|ellhnika")
    private val reEnglish = words("english|eng|en")
    private val reOther = words("french|francais|fre|german|deutsch|ger|spanish|espanol|castellano|spa|esp|italian|italiano|ita|portuguese|portugues|russian|rus|polish|polski|dutch|nederlands|nl|swedish|turkish|hungarian|romanian|chinese|japanese|bulgarian|czech")
    private val reForeign = Regex("[\u0400-\u04ff\u4e00-\u9fff\u3040-\u30ff]")
    private val reBook = words("e ?books?")
    private val noise = "epub mobi pdf fb2 cbz cbr djvu rtf txt lit ebook ebooks book novel by retail scan ocr illustrated edition ed revised updated anniversary 1st 2nd 3rd english eng en greek gr ell a the and or με του τησ των απο και libgen z lib zlib org kindle true converted fixed proper hq isbn unknown μυθιστορημα εκδοσεισ βιβλιο ελληνικα ελληνικο ellinika series part vol volume azw azw3 audiobook audiobooks audio audible unabridged abridged mp3 m4b m4a flac narrated read kbps 32kbps 64kbps 96kbps 128kbps ηχητικο ακουστικο".split(' ')
    private val allNoise = (noise + noise.map(TextTools::sound)).toHashSet()
    private val reNumber = Regex("v?\\d+(th)?")
    private val joins = setOf("and", "και", "or", "του", "των", "τησ")

    fun formatOf(title: String): String { val t = " " + TextTools.normalize(title) + " "; return formats.firstOrNull { " ${it.lowercase(Locale.ROOT)} " in t } ?: "" }

    fun languageOf(title: String): String {
        val t = TextTools.normalize(title)
        return if (TextTools.hasGreek(title) || reGreek.containsMatchIn(t)) "el" else if (reOther.containsMatchIn(t) || reForeign.containsMatchIn(t)) "other" else if (reEnglish.containsMatchIn(t)) "en" else ""
    }

    /** A release that uses the Greek title is Greek, also in Latin letters. One that uses the foreign title is most likely not. */
    fun readLanguage(b: Book, r: Release): Release {
        val said = languageOf(r.title)
        if (said.isNotEmpty() || r.match == 0 || r.pack) return r.copy(language = said, guessed = false)
        val both = listOf(b.title, b.original)
        val greek = both.firstOrNull(TextTools::hasGreek); val foreign = both.firstOrNull { it.isNotBlank() && !TextTools.hasGreek(it) }
        if (foreign != null && score(Book(title = foreign, authors = b.authors), r.title) > 0) return if (b.id.isNotEmpty()) r.copy(language = "en", guessed = true) else r.copy(language = "", guessed = false)
        return if (greek != null) r.copy(language = "el", guessed = true) else r.copy(language = "", guessed = false)
    }

    fun isPack(title: String) = rePack.containsMatchIn(TextTools.normalize(title))

    /** Audiobooks, films and games. When all kinds were asked for, only what surely is a book stays. */
    fun isOther(title: String, size: Long, anyKind: Boolean): Boolean {
        val t = TextTools.normalize(title)
        if (reAudio.containsMatchIn(t) || reVideo.containsMatchIn(t)) return formatOf(title).isEmpty() || reVideo.containsMatchIn(t)
        return anyKind && formatOf(title).isEmpty() && !reBook.containsMatchIn(t) && size > 300_000_000
    }

    fun audioFormatOf(title: String): String { val t = " " + TextTools.normalize(title) + " "; return sounds.firstOrNull { " ${it.lowercase(Locale.ROOT)} " in t } ?: "" }

    /** The same question for a search of audiobooks: films, games, and books to read that were put in the wrong place. */
    fun isNotAudio(title: String, anyKind: Boolean): Boolean {
        val t = TextTools.normalize(title)
        return reFilm.containsMatchIn(t) || (!reSpoken.containsMatchIn(t) && (anyKind || (formatOf(title).isNotEmpty() && audioFormatOf(title).isEmpty())))
    }

    private val brackets = Regex("\\s*[(\\[].*?[)\\]]")

    /** The title without what comes after a colon or in brackets, because releases seldom have that. */
    fun main(title: String): String {
        var t = brackets.replace(title, " ").trim()
        val i = t.indexOfAny(charArrayOf(':', ';'))
        if (i >= 3) t = t.substring(0, i)
        return if (TextTools.normalize(t).isEmpty()) title else t.trim()
    }

    /** The family name, also of "Kazantzakis, Nikos". */
    fun family(author: String): String = TextTools.normalize(author.substringBefore(',')).split(' ').lastOrNull { it.isNotEmpty() && it !in setOf("jr", "sr", "iii", "ii") } ?: ""

    private val notWord = Regex("[^\\p{L}\\p{N}' ]+")
    private val spaces = Regex("\\s+")

    /** The questions for the indexers, in order, until one brings a sure answer. The second part: ask for all kinds and not only books. */
    fun queries(b: Book, greek: Boolean = false): List<Pair<String, Boolean>> {
        val q = ArrayList<Pair<String, Boolean>>()
        val f = family(b.author)
        if (greek && !TextTools.hasGreek(b.title)) q += notWord.replace(main(b.title), " ").trim() + " greek" to false
        for (t in listOf(b.title, b.original).filter { it.isNotBlank() }.map(::main).distinct()) {
            val plain = notWord.replace(t, " ").trim()
            q += "$plain $f".trim() to false
            if (TextTools.hasGreek(plain)) q += TextTools.toLatin("$plain $f").trim() to false
            if (f.isNotEmpty()) q += plain to false
        }
        if (q.isNotEmpty()) q += q[if (q[0].first.endsWith(" greek") && q.size > 1) 1 else 0].first to true
        return q.map { spaces.replace(it.first, " ") to it.second }.filter { it.first.isNotEmpty() }.distinct()
    }

    /**
     * May a sure result end the search after this question, whatever its language? Who wants the book in Greek is not served by the
     * first English one: the questions with the Greek title are all asked.
     */
    fun enough(b: Book, greek: Boolean, question: String): Boolean {
        if (!greek && !TextTools.hasGreek(b.title)) return true
        val foreign = if (b.original.isEmpty()) "" else TextTools.normalize(main(b.original))
        if (foreign.isNotEmpty()) return TextTools.normalize(question).startsWith(foreign)
        return !TextTools.hasGreek(b.title) && !question.endsWith(" greek")
    }

    fun score(b: Book, name: String): Int {
        var best = 0
        for (t in listOf(b.title, b.original).filter { it.isNotBlank() }) {
            best = max(best, one(TextTools.normalize(main(t)), b, TextTools.normalize(name), TextTools::normalize))
            if (best < 2 && (TextTools.hasGreek(t) || TextTools.hasGreek(name))) best = max(best, one(TextTools.sound(main(t)), b, TextTools.sound(name), TextTools::sound))
        }
        if (best == 0 && isPack(name) && wroteIt(b, TextTools.normalize(name), TextTools::normalize)) best = 1
        return best
    }

    private fun wroteIt(b: Book, name: String, form: (String) -> String) = b.authors.any { a -> family(a).let { it.isNotEmpty() && " ${form(it)} " in " $name " } }

    private fun one(title: String, b: Book, name: String, form: (String) -> String): Int {
        if (title.isEmpty()) return 0
        val n = name.split(' '); val t = title.split(' ')
        val people = b.authors.flatMap { form(it).split(' ') }.filter { it.isNotEmpty() }.toHashSet()
        val known = wroteIt(b, name, form); var best = 0
        for (at in 0..n.size - t.size) {
            if (n.subList(at, at + t.size) != t) continue
            val before = n.subList(0, at); val after = n.subList(at + t.size, n.size)
            // A number before the title belongs to a series: Example Saga 02 - The Title
            val numbered = before.isNotEmpty() && before.last().length <= 3 && before.last().all { it.isDigit() } && before.last().isNotEmpty()
            val strangeBefore = !numbered && before.any { it !in people && !isNoise(it) }
            // The word right after decides: "Example Title Returns" is another book, "Example Title Author" is not.
            val strangeAfter = after.isNotEmpty() && after[0] !in people && (!isNoise(after[0]) || after[0] in joins)
            var s = if (strangeBefore || strangeAfter) (if (known) 1 else 0) else if (known || b.authors.isEmpty()) 2 else 1
            if (b.authors.isEmpty() && s == 0) s = 1 // only typed words: whoever typed them decides
            best = max(best, s)
        }
        return best
    }

    private fun isNoise(w: String) = w.length == 1 || w in allNoise || reNumber.matches(w)

    /** Orders the results: the right book first, then language and format, then how many people offer it. */
    fun rank(r: Release, w: Wish): Double {
        var s = r.match * 10000.0
        if (r.pack) s -= 1500
        if (w.language.isNotEmpty()) s += if (r.language == w.language) 900 else if (r.language.isEmpty()) (if (w.language == "en") 500 else 100) else 0
        else if (r.language == "other") s -= 300
        s += points(r.format, w)
        if (r.seeders <= 0) s -= 1200 else s += min(200.0, ln(1.0 + r.seeders) / ln(2.0) * 20)
        return s
    }

    private fun points(format: String, w: Wish): Int = if (format.isNotEmpty() && format == w.format) 400 else when (format) { "EPUB" -> 300; "M4B", "MP3" -> 250; "PDF" -> 200; "" -> 180; "AZW3", "MOBI" -> 150; else -> 100 }

    /** The file inside a torrent that is the book, null when that is not sure, and then the reader is asked. */
    fun choose(b: Book, files: List<BookFile>, w: Wish): BookFile? {
        val real = files.filter { it.format != "TXT" || it.size > 60_000 }.ifEmpty { files }
        fun best(l: List<BookFile>) = l.sortedWith(compareByDescending<BookFile> { points(it.format, w) }.thenByDescending { w.language.isNotEmpty() && languageOf(it.name) == w.language }.thenByDescending { it.size }).firstOrNull()
        if (real.map { TextTools.normalize(it.bare) }.distinct().size == 1) return best(real)
        val nobody = Book(title = b.title, original = b.original)
        // The author is often only in the name of the folder.
        return best(real.filter { f -> val n = TextTools.normalize(f.bare); score(b, n) == 2 || (score(nobody, n) == 2 && wroteIt(b, TextTools.normalize(f.path), TextTools::normalize)) })
    }
}
