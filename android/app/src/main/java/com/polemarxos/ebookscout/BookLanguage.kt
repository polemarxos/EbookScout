package com.polemarxos.ebookscout

import java.io.File
import java.io.IOException
import java.io.InputStream
import java.io.RandomAccessFile
import java.util.zip.ZipFile

/** In which language a finished book really is, from what is written in it and not from its name. */
object BookLanguage {
    private val english = setOf("the", "and", "of", "was", "that", "with", "his", "her")

    /** "el", "en", "other", or "?" when it can't be told (a scanned PDF, a comic). */
    fun ofFile(f: File): String = try {
        when (f.extension.lowercase()) {
            "epub" -> ofEpub(f)
            "txt", "fb2", "rtf" -> f.inputStream().use { ofText(decode(it, 400_000)) }
            "mobi", "azw", "azw3" -> ofMobi(f)
            "pdf" -> ofPdf(f)
            else -> "?"
        }
    } catch (_: IOException) { "?" } catch (_: IllegalArgumentException) { "?" }

    private fun start(s: InputStream, most: Int): ByteArray {
        val b = ByteArray(most); var n = 0
        while (n < most) { val k = s.read(b, n, most - n); if (k < 0) break; n += k }
        return b.copyOf(n)
    }

    private fun decode(s: InputStream, most: Int): String {
        val b = start(s, most)
        return if (b.size > 1 && b[0] == 0xFF.toByte() && b[1] == 0xFE.toByte()) String(b, Charsets.UTF_16LE) else if (b.size > 1 && b[0] == 0xFE.toByte() && b[1] == 0xFF.toByte()) String(b, Charsets.UTF_16BE) else String(b)
    }

    // The biggest chapters. Title pages and notes of publishers are small and often in another language.
    private fun ofEpub(f: File): String = ZipFile(f).use { z ->
        ofText(z.entries().toList().filter { Regex("(?i).*\\.x?html?").matches(it.name) }.sortedByDescending { it.size }.take(3).joinToString(" ") { e -> z.getInputStream(e).use { decode(it, 200_000) } })
    }

    fun ofText(text: String): String {
        val t = Regex("(?is)<(style|script)\\b.*?</\\1>|<[^>]*>|&#?\\w+;").replace(text, " ")
        var greek = 0; var latin = 0; var others = 0
        for (c in t) if (c.isLetter()) { if (c in '\u0370'..'\u03ff' || c in '\u1f00'..'\u1fff') greek++ else if (c < '\u0250') latin++ else others++ }
        val all = greek + latin + others
        if (all < 200) return "?"
        if (greek * 10 > all * 4) return "el"
        if (others * 2 > all) return "other"
        // In English text about one word in ten is one of these, in other languages almost none.
        // Counted by hand: Regex.findAll copies the whole text again for every word on Android.
        var words = 0; var hits = 0; var from = -1
        for (i in 0..t.length) if (i < t.length && t[i].isLetter()) { if (from < 0) from = i } else if (from >= 0) { words++; if (i - from <= 4 && t.substring(from, i).lowercase() in english) hits++; from = -1 }
        return if (hits * 100 > words * 5) "en" else "other"
    }

    // The number of the language that Windows uses is in the first record: 8 is Greek, 9 is English.
    private fun ofMobi(f: File): String = RandomAccessFile(f, "r").use { r ->
        fun number(at: Long): Long { r.seek(at); return r.readInt().toLong() and 0xFFFFFFFFL }
        when ((number(number(78) + 0x5C) and 255).toInt()) { 8 -> "el"; 9 -> "en"; 0 -> "?"; else -> "other" }
    }

    private fun ofPdf(f: File): String = f.inputStream().use { s ->
        val m = Regex("/Lang\\s*\\(\\s*([A-Za-z]{2})").find(String(start(s, minOf(f.length(), 12_000_000L).toInt()), Charsets.ISO_8859_1)) ?: return "?"
        m.groupValues[1].lowercase().let { if (it == "el" || it == "en") it else "other" }
    }

    /** A book with copy protection opens only in the app of the shop that sold it. */
    fun isProtected(f: File): Boolean = f.extension.lowercase() == "epub" && try { ZipFile(f).use { z -> z.entries().asSequence().any { it.name.equals("META-INF/rights.xml", true) || it.name.equals("META-INF/license.lcpl", true) } } } catch (_: IOException) { false }
}
