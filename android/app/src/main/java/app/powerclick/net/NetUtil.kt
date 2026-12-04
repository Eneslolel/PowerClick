package app.powerclick.net

import android.content.Context
import android.net.ConnectivityManager
import android.net.Network
import android.net.NetworkCapabilities
import java.net.Inet4Address
import java.net.InetAddress
import java.net.NetworkInterface
import java.nio.ByteBuffer
import java.util.Collections

/**
 * Hilfen für lokale Netze.
 *
 * Wichtig: Hat das WLAN keinen Internetzugang (z. B. Router im Konferenzraum), schickt Android
 * Verbindungen sonst gern über die mobilen Daten – und erreicht den PC nie. Deshalb binden wir
 * Sockets an das WLAN, in dessen Subnetz der PC liegt.
 */
object NetUtil {

    data class LocalNetwork(val network: Network, val broadcasts: List<InetAddress>)

    /** WLAN-/Ethernet-Netze mit IPv4-Adresse und deren Broadcast-Adressen. */
    fun localNetworks(context: Context): List<LocalNetwork> {
        val cm = context.getSystemService(ConnectivityManager::class.java) ?: return emptyList()
        return runCatching {
            @Suppress("DEPRECATION")
            cm.allNetworks.mapNotNull { network ->
                val caps = cm.getNetworkCapabilities(network) ?: return@mapNotNull null
                if (!caps.isLocal()) return@mapNotNull null
                val props = cm.getLinkProperties(network) ?: return@mapNotNull null
                val broadcasts = props.linkAddresses.mapNotNull { la ->
                    (la.address as? Inet4Address)?.let { broadcastOf(it, la.prefixLength) }
                }
                if (broadcasts.isEmpty()) null else LocalNetwork(network, broadcasts)
            }
        }.getOrDefault(emptyList())
    }

    /** Das WLAN-/Ethernet-Netz, in dessen Subnetz [target] liegt – oder null. */
    fun networkFor(context: Context, target: InetAddress): Network? {
        if (target !is Inet4Address) return null
        val cm = context.getSystemService(ConnectivityManager::class.java) ?: return null
        return runCatching {
            @Suppress("DEPRECATION")
            cm.allNetworks.firstOrNull { network ->
                val caps = cm.getNetworkCapabilities(network) ?: return@firstOrNull false
                if (!caps.isLocal()) return@firstOrNull false
                val props = cm.getLinkProperties(network) ?: return@firstOrNull false
                props.linkAddresses.any { la ->
                    val own = la.address as? Inet4Address ?: return@any false
                    sameSubnet(own, target, la.prefixLength)
                }
            }
        }.getOrNull()
    }

    /** Broadcast-Adressen aller aktiven Schnittstellen (deckt auch den eigenen Hotspot ab). */
    fun interfaceBroadcasts(): List<InetAddress> = runCatching {
        val interfaces = NetworkInterface.getNetworkInterfaces() ?: return emptyList()
        Collections.list(interfaces)
            .filter { it.isUp && !it.isLoopback }
            .flatMap { nif -> nif.interfaceAddresses.mapNotNull { it.broadcast } }
    }.getOrDefault(emptyList())

    private fun NetworkCapabilities.isLocal() =
        hasTransport(NetworkCapabilities.TRANSPORT_WIFI) || hasTransport(NetworkCapabilities.TRANSPORT_ETHERNET)

    private fun Inet4Address.toInt(): Int = ByteBuffer.wrap(address).int

    private fun mask(prefix: Int): Int = if (prefix <= 0) 0 else -1 shl (32 - prefix.coerceAtMost(32))

    private fun broadcastOf(address: Inet4Address, prefix: Int): InetAddress? {
        if (prefix !in 1..30) return null
        val m = mask(prefix)
        val value = (address.toInt() and m) or m.inv()
        return InetAddress.getByAddress(ByteBuffer.allocate(4).putInt(value).array())
    }

    private fun sameSubnet(a: Inet4Address, b: Inet4Address, prefix: Int): Boolean {
        val m = mask(prefix)
        return (a.toInt() and m) == (b.toInt() and m)
    }
}
