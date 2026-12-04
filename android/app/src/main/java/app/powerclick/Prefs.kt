package app.powerclick

import android.content.Context
import androidx.core.content.edit
import app.powerclick.net.Pairing
import app.powerclick.net.Protocol
import app.powerclick.net.ServerInfo

data class AppSettings(
    val volumeKeys: Boolean = true,
    val swapVolumeKeys: Boolean = false,
    val haptics: Boolean = true,
    val keepScreenOn: Boolean = true,
    val showNotes: Boolean = true,
)

/**
 * Einstellungen, Kopplungen und der zuletzt benutzte PC (app-privater Speicher, vom Backup ausgenommen).
 * Kopplungen hängen an der Kennung des PCs (Fingerabdruck seines Schlüssels), nicht an der IP –
 * zusätzlich wird gemerkt, welche Kennung zuletzt unter welcher Adresse lief.
 */
class Prefs(context: Context) {
    private val sp = context.getSharedPreferences("powerclick", Context.MODE_PRIVATE)

    init {
        // PINs aus Version 1 wurden im Klartext gespeichert – weg damit.
        val legacy = sp.all.keys.filter { it.startsWith("pin@") || it.startsWith("pinName@") }
        if (legacy.isNotEmpty()) sp.edit { legacy.forEach { remove(it) } }
    }

    fun loadSettings() = AppSettings(
        volumeKeys = sp.getBoolean("volumeKeys", true),
        swapVolumeKeys = sp.getBoolean("swapVolumeKeys", false),
        haptics = sp.getBoolean("haptics", true),
        keepScreenOn = sp.getBoolean("keepScreenOn", true),
        showNotes = sp.getBoolean("showNotes", true),
    )

    fun saveSettings(s: AppSettings) = sp.edit {
        putBoolean("volumeKeys", s.volumeKeys)
        putBoolean("swapVolumeKeys", s.swapVolumeKeys)
        putBoolean("haptics", s.haptics)
        putBoolean("keepScreenOn", s.keepScreenOn)
        putBoolean("showNotes", s.showNotes)
    }

    /**
     * Kopplung für diesen PC: zuerst über die Kennung aus der Suche, sonst über die Adresse.
     * Liefert die Adresse eine Kopplung mit anderer Kennung, schlägt später die Schlüsselprüfung
     * an – das ist gewollt (Warnung statt stillem Neu-Koppeln).
     */
    fun pairingFor(server: ServerInfo): Pairing? =
        server.id?.let { pairingById(it) } ?: sp.getString("idOf@${server.key}", null)?.let { pairingById(it) }

    fun savePairing(server: ServerInfo, pairing: Pairing) = sp.edit {
        putString("fp@${pairing.id}", pairing.fingerprint)
        putString("token@${pairing.id}", pairing.token)
        putString("idOf@${server.key}", pairing.id)
    }

    fun forgetPairing(server: ServerInfo) {
        val ids = listOfNotNull(server.id, sp.getString("idOf@${server.key}", null)).distinct()
        sp.edit {
            ids.forEach { remove("fp@$it"); remove("token@$it") }
            remove("idOf@${server.key}")
        }
    }

    private fun pairingById(id: String): Pairing? {
        val fingerprint = sp.getString("fp@$id", null) ?: return null
        val token = sp.getString("token@$id", null) ?: return null
        return Pairing(fingerprint, token)
    }

    var lastServer: ServerInfo?
        get() {
            val host = sp.getString("lastHost", null) ?: return null
            return ServerInfo(
                host = host,
                port = sp.getInt("lastPort", Protocol.TCP_PORT),
                name = sp.getString("lastName", null) ?: host,
                id = sp.getString("lastId", null),
            )
        }
        set(value) = sp.edit {
            if (value == null) {
                remove("lastHost"); remove("lastPort"); remove("lastName"); remove("lastId")
            } else {
                putString("lastHost", value.host)
                putInt("lastPort", value.port)
                putString("lastName", value.name)
                putString("lastId", value.id)
            }
        }
}
