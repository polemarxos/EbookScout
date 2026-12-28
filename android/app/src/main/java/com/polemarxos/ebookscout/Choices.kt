package com.polemarxos.ebookscout

import android.content.Context
import java.security.GeneralSecurityException
import javax.crypto.Cipher
import javax.crypto.spec.GCMParameterSpec
import javax.crypto.spec.SecretKeySpec
import java.net.URLDecoder

/** What the person chose once. */
class Choices(c: Context) {
    private val p = c.getSharedPreferences("ebookscout", 0)
    var shelf: String get() = p.getString("shelf", "trending")!!; set(v) = p.edit().putString("shelf", v).apply()
    /** Books in this language come first: "el", "en" or "" for any. */
    var language: String get() = p.getString("language", "")!!; set(v) = p.edit().putString("language", v).apply()
    var format: String get() = p.getString("format", "EPUB")!!; set(v) = p.edit().putString("format", v).apply()
    var autoUpdate: Boolean get() = p.getBoolean("autoUpdate", true); set(v) = p.edit().putBoolean("autoUpdate", v).apply()
    var debug: Boolean get() = p.getBoolean("debug", true); set(v) = p.edit().putBoolean("debug", v).apply()
    var noticeSeen: Boolean get() = p.getBoolean("notice", false); set(v) = p.edit().putBoolean("notice", v).apply()
    /** The person agreed to the text about lawful use. */
    var agreed: Boolean get() = p.getBoolean("agreed", false); set(v) = p.edit().putBoolean("agreed", v).apply()
    val wish: Wish get() = Wish(language, format)
}

/** The computer that has our key: its address with the port where it answers phones. */
data class Peer(val address: String, val key: String) {
    companion object {
        fun fromCode(code: String): Peer? {
            val q = PairCode.read(code) ?: return null
            val a = q["s"] ?: ""; val k = q["sk"] ?: ""
            // only an address inside the home
            return if (!Regex("[0-9.]+:\\d{2,5}").matches(a) || !NetEngine.isHome(a.substringBefore(':')) || !Regex("[0-9a-f]{64}").matches(k)) null else Peer(a, k)
        }
    }
}

object PairCode {
    fun read(code: String): Map<String, String>? = if (!code.trim().startsWith("ebookscout://pair?")) null else code.trim().substringAfter('?').split('&').associate {
        it.substringBefore('=') to runCatching { URLDecoder.decode(it.substringAfter('=', "").replace("+", "%2B"), "UTF-8") }.getOrDefault("")
    }
}

/** AES-256-GCM: 12 random bytes, the text, 16 bytes of proof. */
object Crypt {
    @Throws(GeneralSecurityException::class)
    fun open(key: String, data: ByteArray, purpose: String): String {
        if (data.size < 28) throw GeneralSecurityException()
        val c = Cipher.getInstance("AES/GCM/NoPadding").apply {
            init(Cipher.DECRYPT_MODE, SecretKeySpec(ByteArray(32) { key.substring(it * 2, it * 2 + 2).toInt(16).toByte() }, "AES"), GCMParameterSpec(128, data.copyOf(12))); updateAAD(purpose.toByteArray())
        }
        return String(c.doFinal(data, 12, data.size - 12))
    }
}
