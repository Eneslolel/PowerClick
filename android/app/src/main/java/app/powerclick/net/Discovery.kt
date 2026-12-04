package app.powerclick.net

import android.content.Context
import android.net.Network
import android.os.SystemClock
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.async
import kotlinx.coroutines.awaitAll
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.withContext
import org.json.JSONObject
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.InetAddress
import java.net.SocketTimeoutException

/** Findet PowerClick-Empfänger im lokalen Netz per UDP-Broadcast. */
object Discovery {
    private val ID_PATTERN = Regex("^[0-9a-f]{32}$")

    suspend fun discover(context: Context, timeoutMs: Long = 1500): List<ServerInfo> = coroutineScope {
        val probes = buildList {
            // Ungebunden: alle Schnittstellen inkl. eigenem Hotspot + allgemeiner Broadcast.
            add(null to (NetUtil.interfaceBroadcasts() + InetAddress.getByName("255.255.255.255")).distinct())
            // Gebunden an jedes WLAN – funktioniert auch, wenn das WLAN kein Internet hat.
            NetUtil.localNetworks(context).forEach { add(it.network to it.broadcasts) }
        }
        probes
            .map { (network, targets) -> async(Dispatchers.IO) { probe(network, targets, timeoutMs) } }
            .awaitAll()
            .flatten()
            .distinctBy { it.key }
            .sortedBy { it.name.lowercase() }
    }

    private suspend fun probe(network: Network?, targets: List<InetAddress>, timeoutMs: Long): List<ServerInfo> =
        withContext(Dispatchers.IO) {
            val found = LinkedHashMap<String, ServerInfo>()
            runCatching {
                DatagramSocket().use { socket ->
                    network?.bindSocket(socket)
                    socket.broadcast = true
                    socket.soTimeout = 200
                    val payload = Protocol.discoveryRequest
                    fun sendAll() = targets.forEach { target ->
                        runCatching {
                            socket.send(DatagramPacket(payload, payload.size, target, Protocol.DISCOVERY_PORT))
                        }
                    }

                    sendAll()
                    val start = SystemClock.elapsedRealtime()
                    var resent = false
                    val buffer = ByteArray(2048)
                    while (true) {
                        ensureActive()
                        val elapsed = SystemClock.elapsedRealtime() - start
                        if (elapsed >= timeoutMs) break
                        if (!resent && elapsed >= timeoutMs / 2) {
                            sendAll() // UDP kann verloren gehen – einmal nachlegen.
                            resent = true
                        }
                        val packet = DatagramPacket(buffer, buffer.size)
                        try {
                            socket.receive(packet)
                        } catch (_: SocketTimeoutException) {
                            continue
                        }
                        val json = runCatching {
                            JSONObject(String(packet.data, packet.offset, packet.length, Charsets.UTF_8))
                        }.getOrNull() ?: continue
                        if (json.optString("t") != "here") continue
                        val host = packet.address?.hostAddress ?: continue
                        val port = json.optInt("port", Protocol.TCP_PORT)
                        if (port !in 1..65535) continue
                        val name = json.optString("name").take(64).ifBlank { host }
                        val id = json.optString("id").lowercase().takeIf { ID_PATTERN.matches(it) }
                        val server = ServerInfo(host, port, name, id)
                        found[server.key] = server
                    }
                }
            }
            found.values.toList()
        }
}
