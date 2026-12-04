package app.powerclick.net

import org.json.JSONObject

/**
 * Gleiches Protokoll wie der PC-Empfänger (siehe pc/ClickerServer.cs): TLS über TCP,
 * eine JSON-Nachricht pro Zeile, Suche per UDP-Broadcast.
 */
object Protocol {
    const val TCP_PORT = 50501
    const val DISCOVERY_PORT = 50502
    const val VERSION = 2
    private const val DISCOVERY_REQUEST = "POWERCLICK_DISCOVER"

    /** Auf 256 Bytes aufgefüllt – der PC antwortet nur auf Anfragen, die größer als seine Antwort sind. */
    val discoveryRequest: ByteArray = DISCOVERY_REQUEST.padEnd(256, ' ').toByteArray(Charsets.US_ASCII)

    const val PING = """{"t":"ping"}"""

    fun hello(credentials: Credentials, deviceName: String): String {
        val json = JSONObject()
            .put("t", "hello")
            .put("v", VERSION)
            .put("name", deviceName)
        when (credentials) {
            is Credentials.Pin -> json.put("pin", credentials.pin)
            is Credentials.Token -> json.put("token", credentials.pairing.token)
        }
        return json.toString()
    }

    fun command(command: Command): String =
        JSONObject().put("t", "cmd").put("c", command.wire).toString()
}

enum class Command(val wire: String) {
    NEXT("next"),
    PREV("prev"),
    START("start"),
    RESUME("resume"),
    END("end"),
    BLACK("black"),
    WHITE("white"),
}

/**
 * @param id Kennung aus der Suche (erste 32 Hex-Zeichen des Schlüssel-Fingerabdrucks), falls bekannt.
 */
data class ServerInfo(
    val host: String,
    val port: Int = Protocol.TCP_PORT,
    val name: String = host,
    val id: String? = null,
) {
    val key: String get() = "$host:$port"
    val address: String get() = if (port == Protocol.TCP_PORT) host else "$host:$port"
}

/** Ergebnis des Koppelns: Fingerabdruck des PC-Schlüssels (64 Hex) + Geräteschlüssel. */
data class Pairing(val fingerprint: String, val token: String) {
    val id: String get() = fingerprint.take(32)
}

sealed interface Credentials {
    /** Erstes Koppeln: PIN, PC-Schlüssel wird beim Handshake gemerkt. */
    data class Pin(val pin: String) : Credentials

    /** Danach: Geräteschlüssel, PC-Schlüssel muss zum gemerkten Fingerabdruck passen. */
    data class Token(val pairing: Pairing) : Credentials
}

data class PresentationStatus(
    val available: Boolean,
    val running: Boolean,
    val slide: Int,
    val total: Int,
    val notes: String,
    val screen: String,
    val title: String,
) {
    companion object {
        fun fromJson(json: JSONObject) = PresentationStatus(
            available = json.optBoolean("available"),
            running = json.optBoolean("running"),
            slide = json.optInt("slide"),
            total = json.optInt("total"),
            notes = json.optString("notes"),
            screen = json.optString("screen", "normal"),
            title = json.optString("title").take(200),
        )
    }
}
