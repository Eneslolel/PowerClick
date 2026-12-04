package app.powerclick.net

import android.content.Context
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeoutOrNull
import org.json.JSONObject
import java.io.BufferedInputStream
import java.io.OutputStream
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.Socket
import javax.net.ssl.SSLSocket

/**
 * Eine einzelne TLS-Verbindung zum PC. [run] suspendiert, bis die Verbindung endet.
 * Wiederverbinden übernimmt das ViewModel.
 */
class ClickerConnection(
    private val context: Context,
    private val server: ServerInfo,
    private val credentials: Credentials,
    private val deviceName: String,
    private val listener: Listener,
) {
    interface Listener {
        /** @param newPairing nur beim Koppeln per PIN gesetzt – muss gespeichert werden. */
        fun onWelcome(name: String, newPairing: Pairing?)
        fun onStatus(status: PresentationStatus)
        fun onAck(command: String, ok: Boolean)
    }

    sealed interface Result {
        /** PIN falsch. */
        data object WrongPin : Result

        /** Zu viele falsche PINs – PC sperrt eine Weile. */
        data object Blocked : Result

        /** Der PC kennt dieses Handy nicht (mehr), z. B. nach "Neue PIN" am PC. */
        data object Unpaired : Result

        /** Der PC meldet sich mit einem anderen Schlüssel als beim Koppeln – möglicher Angriff. */
        data object IdentityChanged : Result

        /** Der PC hat eine ältere PowerClick-Version. */
        data object Outdated : Result

        /** Nicht erreichbar oder Verbindung abgebrochen. */
        data class Failed(val wasConnected: Boolean) : Result
    }

    private val outgoing = Channel<String>(capacity = 64)

    @Volatile
    private var socket: Socket? = null

    /** Stellt eine Nachricht in die Warteschlange. false, wenn die Warteschlange voll ist. */
    fun send(line: String): Boolean = outgoing.trySend(line).isSuccess

    fun close() {
        runCatching { socket?.close() }
        outgoing.close()
    }

    suspend fun run(): Result = withContext(Dispatchers.IO) {
        val raw = Socket()
        socket = raw
        var welcomed = false
        val trust = when (credentials) {
            is Credentials.Token -> PinningTrustManager(credentials.pairing.fingerprint, null)
            is Credentials.Pin -> PinningTrustManager(null, server.id)
        }
        try {
            val address = InetAddress.getByName(server.host)
            NetUtil.networkFor(context, address)?.bindSocket(raw)
            raw.connect(InetSocketAddress(address, server.port), CONNECT_TIMEOUT_MS)
            raw.tcpNoDelay = true
            raw.soTimeout = HANDSHAKE_TIMEOUT_MS

            val ssl = trust.socketFactory().createSocket(raw, server.host, server.port, true) as SSLSocket
            socket = ssl
            ssl.enabledProtocols = ssl.supportedProtocols.filter { it == "TLSv1.3" || it == "TLSv1.2" }.toTypedArray()
            ssl.startHandshake()
            val fingerprint = trust.observedFingerprint ?: return@withContext Result.Failed(false)

            val reader = BoundedLineReader(BufferedInputStream(ssl.inputStream), MAX_LINE_BYTES)
            val out = ssl.outputStream
            out.writeLine(Protocol.hello(credentials, deviceName))

            val first = reader.readLine() ?: return@withContext Result.Failed(false)
            val welcome = JSONObject(first)
            when (welcome.optString("t")) {
                "welcome" -> Unit
                "denied" -> return@withContext when (welcome.optString("reason")) {
                    "pin" -> Result.WrongPin
                    "blocked" -> Result.Blocked
                    "unpaired" -> Result.Unpaired
                    "version" -> Result.Outdated
                    else -> Result.Failed(false)
                }
                else -> return@withContext Result.Failed(false)
            }

            val newPairing = if (credentials is Credentials.Pin) {
                val token = welcome.optString("token")
                if (token.length < 32) return@withContext Result.Failed(false)
                Pairing(fingerprint, token)
            } else {
                null
            }

            welcomed = true
            listener.onWelcome(welcome.optString("name").take(64).ifBlank { server.name }, newPairing)
            // Der PC antwortet auf jeden Ping – kommt 8 s lang nichts, ist die Verbindung tot.
            ssl.soTimeout = READ_TIMEOUT_MS

            coroutineScope {
                val writer = launch {
                    try {
                        while (isActive) {
                            val line = withTimeoutOrNull(PING_INTERVAL_MS) { outgoing.receive() } ?: Protocol.PING
                            out.writeLine(line)
                        }
                    } catch (e: CancellationException) {
                        throw e
                    } catch (_: Exception) {
                        runCatching { ssl.close() } // weckt den Leser auf
                    }
                }
                try {
                    while (true) {
                        val line = reader.readLine() ?: break
                        handle(line)
                    }
                } finally {
                    writer.cancel()
                }
            }
            Result.Failed(wasConnected = true)
        } catch (e: CancellationException) {
            throw e
        } catch (_: Exception) {
            if (trust.mismatch) Result.IdentityChanged else Result.Failed(welcomed)
        } finally {
            runCatching { socket?.close() }
            runCatching { raw.close() }
        }
    }

    private fun handle(line: String) {
        val json = runCatching { JSONObject(line) }.getOrNull() ?: return
        when (json.optString("t")) {
            "status" -> listener.onStatus(PresentationStatus.fromJson(json))
            "ack" -> listener.onAck(json.optString("c"), json.optBoolean("ok"))
        }
    }

    private fun OutputStream.writeLine(line: String) {
        write((line + "\n").toByteArray(Charsets.UTF_8))
        flush()
    }

    private companion object {
        const val CONNECT_TIMEOUT_MS = 4000
        const val HANDSHAKE_TIMEOUT_MS = 6000
        const val READ_TIMEOUT_MS = 8000
        const val PING_INTERVAL_MS = 2000L

        /** Notizen bis 20.000 Zeichen, als JSON mit \\uXXXX-Escapes im schlimmsten Fall ~120 KB. */
        const val MAX_LINE_BYTES = 512 * 1024
    }
}
