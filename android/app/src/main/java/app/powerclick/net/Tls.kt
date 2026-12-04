package app.powerclick.net

import android.annotation.SuppressLint
import java.io.InputStream
import java.io.ByteArrayOutputStream
import java.io.IOException
import java.security.MessageDigest
import java.security.SecureRandom
import java.security.cert.CertificateException
import java.security.cert.X509Certificate
import javax.net.ssl.SSLContext
import javax.net.ssl.SSLSocketFactory
import javax.net.ssl.X509TrustManager

/**
 * Prüft den PC über den Fingerabdruck seines öffentlichen Schlüssels (SHA-256 über SubjectPublicKeyInfo),
 * nicht über eine Zertifizierungsstelle – der PC hat ein selbstsigniertes Zertifikat.
 *
 * - [expectedFingerprint] gesetzt (gekoppelter PC): nur genau dieser Schlüssel wird akzeptiert.
 * - [expectedIdPrefix] gesetzt (erstes Koppeln, PC aus der Suche): Schlüssel muss zur angezeigten Kennung passen.
 * - sonst (erstes Koppeln per IP): Schlüssel wird gemerkt ("trust on first use", wie bei SSH).
 */
// Lint warnt vor eigenen TrustManagern, weil sie oft die Prüfung abschalten. Dieser prüft stattdessen
// strenger als üblich: exakt einen gemerkten Schlüssel. Nur beim allerersten Koppeln per IP wird
// der vorgezeigte Schlüssel ungeprüft gemerkt (TOFU) – das ist in der README dokumentiert.
@SuppressLint("CustomX509TrustManager")
class PinningTrustManager(
    private val expectedFingerprint: String?,
    private val expectedIdPrefix: String?,
) : X509TrustManager {

    @Volatile
    var observedFingerprint: String? = null
        private set

    @Volatile
    var mismatch: Boolean = false
        private set

    override fun checkServerTrusted(chain: Array<out X509Certificate>?, authType: String?) {
        val leaf = chain?.firstOrNull() ?: throw CertificateException("Kein Zertifikat")
        val fingerprint = fingerprintOf(leaf)
        observedFingerprint = fingerprint
        val ok = when {
            expectedFingerprint != null -> MessageDigest.isEqual(
                fingerprint.toByteArray(), expectedFingerprint.lowercase().toByteArray()
            )
            expectedIdPrefix != null -> fingerprint.startsWith(expectedIdPrefix.lowercase())
            else -> true
        }
        if (!ok) {
            mismatch = true
            throw CertificateException("Unerwarteter Schlüssel des PCs")
        }
    }

    override fun checkClientTrusted(chain: Array<out X509Certificate>?, authType: String?) =
        throw CertificateException("Nicht unterstützt")

    override fun getAcceptedIssuers(): Array<X509Certificate> = emptyArray()

    fun socketFactory(): SSLSocketFactory =
        SSLContext.getInstance("TLS").apply { init(null, arrayOf(this@PinningTrustManager), SecureRandom()) }
            .socketFactory

    companion object {
        fun fingerprintOf(cert: X509Certificate): String =
            MessageDigest.getInstance("SHA-256").digest(cert.publicKey.encoded)
                .joinToString("") { "%02x".format(it) }
    }
}

/**
 * Liest Zeilen (UTF-8, '\n') mit Obergrenze – ein fremdes Gerät kann die App so nicht mit einer
 * endlosen Zeile zum Absturz bringen.
 */
class BoundedLineReader(private val input: InputStream, private val maxBytes: Int) {
    private val line = ByteArrayOutputStream()

    /** @return die Zeile oder null am Ende des Streams. */
    fun readLine(): String? {
        line.reset()
        while (true) {
            val b = input.read()
            if (b == -1) return null
            if (b == '\n'.code) return line.toString(Charsets.UTF_8.name()).trimEnd('\r')
            if (line.size() >= maxBytes) throw IOException("Zeile zu lang")
            line.write(b)
        }
    }
}
