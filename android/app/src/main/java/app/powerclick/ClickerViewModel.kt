package app.powerclick

import android.app.Application
import android.content.Context
import android.os.Build
import android.os.SystemClock
import android.provider.Settings
import android.view.KeyEvent
import androidx.annotation.StringRes
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.viewModelScope
import app.powerclick.net.ClickerConnection
import app.powerclick.net.Command
import app.powerclick.net.Credentials
import app.powerclick.net.Discovery
import app.powerclick.net.Pairing
import app.powerclick.net.PresentationStatus
import app.powerclick.net.Protocol
import app.powerclick.net.ServerInfo
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import java.util.concurrent.atomic.AtomicInteger

sealed interface ConnState {
    data object Idle : ConnState
    data class Connecting(val server: ServerInfo) : ConnState
    data class Connected(val server: ServerInfo, val pcName: String) : ConnState
    data class Reconnecting(val server: ServerInfo, val pcName: String) : ConnState
}

enum class PinReason { FIRST_PAIRING, WRONG_PIN, UNPAIRED }

data class PinPrompt(val server: ServerInfo, val reason: PinReason = PinReason.FIRST_PAIRING)

/** @param repair gesetzt, wenn die Meldung einen "Neu koppeln"-Knopf für diesen PC anbieten soll. */
data class UiMessage(@param:StringRes val res: Int, val arg: String? = null, val repair: ServerInfo? = null)

data class TimerState(
    val running: Boolean = false,
    val accumulatedMs: Long = 0,
    val startedAt: Long = 0,
) {
    fun elapsed(now: Long): Long = accumulatedMs + if (running) now - startedAt else 0
    fun start(now: Long) = if (running) this else copy(running = true, startedAt = now)
    fun pause(now: Long) = if (!running) this else copy(running = false, accumulatedMs = elapsed(now))
}

data class UiState(
    val settings: AppSettings,
    val lastServer: ServerInfo?,
    val discovered: List<ServerInfo> = emptyList(),
    val scanning: Boolean = false,
    val conn: ConnState = ConnState.Idle,
    val pinPrompt: PinPrompt? = null,
    val message: UiMessage? = null,
    val status: PresentationStatus? = null,
    val timer: TimerState = TimerState(),
) {
    val isRemoteActive: Boolean
        get() = conn is ConnState.Connected || conn is ConnState.Reconnecting
}

class ClickerViewModel(app: Application) : AndroidViewModel(app) {

    private val prefs = Prefs(app)
    private val haptics = Haptics(app)
    private val deviceName = deviceName(app)

    private val _state = MutableStateFlow(UiState(settings = prefs.loadSettings(), lastServer = prefs.lastServer))
    val state: StateFlow<UiState> = _state.asStateFlow()

    private val sessionId = AtomicInteger()
    private var sessionJob: Job? = null

    @Volatile
    private var connection: ClickerConnection? = null

    private var scanJob: Job? = null
    private var previousScan: List<ServerInfo> = emptyList()

    init {
        // Beim Start leise mit dem zuletzt benutzten PC verbinden.
        prefs.lastServer?.let { last ->
            prefs.pairingFor(last)?.let { pairing -> connect(last, Credentials.Token(pairing), silentFailure = true) }
        }
    }

    // ---------------------------------------------------------------- Suche

    fun startScanning() {
        if (scanJob?.isActive == true) return
        scanJob = viewModelScope.launch {
            while (isActive) {
                if (_state.value.conn is ConnState.Idle) {
                    _state.update { it.copy(scanning = true) }
                    val found = Discovery.discover(getApplication())
                    // Was in einer der letzten beiden Runden gefunden wurde, bleibt stehen (UDP kann verloren gehen).
                    val shown = (found + previousScan).distinctBy { it.key }.sortedBy { it.name.lowercase() }
                    previousScan = found
                    _state.update { it.copy(discovered = shown, scanning = false) }
                }
                delay(SCAN_INTERVAL_MS)
            }
        }
    }

    fun stopScanning() {
        scanJob?.cancel()
        scanJob = null
        _state.update { it.copy(scanning = false) }
    }

    fun rescan() {
        previousScan = emptyList()
        stopScanning()
        startScanning()
    }

    // ---------------------------------------------------------------- Verbinden

    fun selectServer(server: ServerInfo) {
        val pairing = prefs.pairingFor(server)
        if (pairing != null) {
            connect(server, Credentials.Token(pairing))
        } else {
            _state.update { it.copy(pinPrompt = PinPrompt(server), message = null) }
        }
    }

    fun submitPin(pin: String) {
        val prompt = _state.value.pinPrompt ?: return
        connect(prompt.server, Credentials.Pin(pin))
    }

    /** Nach einer Schlüssel-Warnung: alte Kopplung vergessen und mit PIN neu koppeln. */
    fun repair(server: ServerInfo) {
        prefs.forgetPairing(server)
        // Ohne Kennung aus der Suche: der Schlüssel, den der PC jetzt vorzeigt, wird neu gemerkt.
        _state.update { it.copy(pinPrompt = PinPrompt(server.copy(id = null)), message = null) }
    }

    fun dismissPin() = _state.update { it.copy(pinPrompt = null) }

    fun dismissMessage() = _state.update { it.copy(message = null) }

    fun disconnect() {
        sessionId.incrementAndGet()
        sessionJob?.cancel()
        sessionJob = null
        connection?.close()
        connection = null
        _state.update { it.copy(conn = ConnState.Idle, status = null) }
    }

    private fun connect(server: ServerInfo, initialCredentials: Credentials, silentFailure: Boolean = false) {
        val id = sessionId.incrementAndGet()
        sessionJob?.cancel()
        connection?.close()
        _state.update {
            it.copy(conn = ConnState.Connecting(server), pinPrompt = null, message = null, status = null)
        }

        sessionJob = viewModelScope.launch {
            var everConnected = false
            var attempt = 0
            var pcName = server.name
            var credentials = initialCredentials

            while (isActive) {
                val listener = object : ClickerConnection.Listener {
                    override fun onWelcome(name: String, newPairing: Pairing?) {
                        everConnected = true
                        attempt = 0
                        pcName = name
                        if (newPairing != null) {
                            // Ab jetzt mit Geräteschlüssel statt PIN – auch beim Wiederverbinden.
                            prefs.savePairing(server, newPairing)
                            credentials = Credentials.Token(newPairing)
                        }
                        val pairingId = (credentials as? Credentials.Token)?.pairing?.id ?: server.id
                        val named = server.copy(name = name, id = pairingId)
                        prefs.lastServer = named
                        updateIfCurrent(id) {
                            it.copy(conn = ConnState.Connected(server, name), lastServer = named, message = null)
                        }
                    }

                    override fun onStatus(status: PresentationStatus) = onStatusReceived(id, status)

                    override fun onAck(command: String, ok: Boolean) {
                        if (sessionId.get() != id) return
                        if (ok) feedbackClick() else feedbackError()
                    }
                }

                val conn = ClickerConnection(getApplication(), server, credentials, deviceName, listener)
                connection = conn
                val result = conn.run()
                conn.close()
                if (!isActive || sessionId.get() != id) break

                fun stop(pinPrompt: PinPrompt? = null, message: UiMessage? = null) = _state.update {
                    it.copy(conn = ConnState.Idle, status = null, pinPrompt = pinPrompt, message = message)
                }

                when (result) {
                    ClickerConnection.Result.WrongPin -> {
                        stop(pinPrompt = PinPrompt(server.copy(name = pcName), PinReason.WRONG_PIN))
                        break
                    }

                    ClickerConnection.Result.Unpaired -> {
                        // Am PC wurde "Neue PIN" gedrückt – Kopplung ist ungültig.
                        prefs.forgetPairing(server)
                        stop(pinPrompt = PinPrompt(server.copy(name = pcName), PinReason.UNPAIRED))
                        break
                    }

                    ClickerConnection.Result.IdentityChanged -> {
                        // Nicht automatisch weiterprobieren und schon gar nicht still neu koppeln.
                        feedbackError()
                        stop(message = UiMessage(R.string.msg_identity_changed, pcName, repair = server.copy(name = pcName)))
                        break
                    }

                    ClickerConnection.Result.Outdated -> {
                        stop(message = UiMessage(R.string.msg_outdated, pcName))
                        break
                    }

                    ClickerConnection.Result.Blocked -> {
                        stop(message = UiMessage(R.string.msg_blocked))
                        break
                    }

                    is ClickerConnection.Result.Failed -> {
                        if (!everConnected) {
                            _state.update {
                                it.copy(
                                    conn = ConnState.Idle,
                                    status = null,
                                    message = if (silentFailure) null else UiMessage(R.string.msg_connect_failed, server.name),
                                )
                            }
                            break
                        }
                        // Verbindung war schon da → im Hintergrund neu verbinden.
                        if (_state.value.conn is ConnState.Connected) feedbackError()
                        _state.update { it.copy(conn = ConnState.Reconnecting(server, pcName)) }
                        attempt++
                        delay(attempt.coerceAtMost(4) * 1000L)
                    }
                }
            }
        }
    }

    private fun updateIfCurrent(id: Int, transform: (UiState) -> UiState) {
        _state.update { if (sessionId.get() == id) transform(it) else it }
    }

    private fun onStatusReceived(id: Int, status: PresentationStatus) {
        val now = SystemClock.elapsedRealtime()
        updateIfCurrent(id) { s ->
            val showJustStarted = status.running && s.status?.running != true
            val timer = if (showJustStarted && !s.timer.running && s.timer.accumulatedMs == 0L) s.timer.start(now) else s.timer
            s.copy(status = status, timer = timer)
        }
    }

    // ---------------------------------------------------------------- Fernbedienung

    fun send(command: Command) {
        val conn = connection
        if (_state.value.conn !is ConnState.Connected || conn == null || !conn.send(Protocol.command(command))) {
            feedbackError()
            return
        }
        if (command == Command.START || command == Command.RESUME) {
            val now = SystemClock.elapsedRealtime()
            _state.update { it.copy(timer = it.timer.start(now)) }
        }
    }

    /** Lautstärketasten, Bluetooth-Presenter (Bild↑/↓) und Medientasten. */
    fun onHardwareKey(event: KeyEvent): Boolean {
        val s = _state.value
        if (!s.isRemoteActive) return false
        val volume = s.settings.volumeKeys
        val swap = s.settings.swapVolumeKeys
        val command = when (event.keyCode) {
            KeyEvent.KEYCODE_VOLUME_DOWN -> if (!volume) return false else if (swap) Command.PREV else Command.NEXT
            KeyEvent.KEYCODE_VOLUME_UP -> if (!volume) return false else if (swap) Command.NEXT else Command.PREV
            KeyEvent.KEYCODE_PAGE_DOWN, KeyEvent.KEYCODE_MEDIA_NEXT -> Command.NEXT
            KeyEvent.KEYCODE_PAGE_UP, KeyEvent.KEYCODE_MEDIA_PREVIOUS -> Command.PREV
            else -> return false
        }
        // Nur einmal pro Tastendruck senden; Loslassen und Wiederholungen trotzdem schlucken,
        // damit sich die Lautstärke nicht ändert.
        if (event.action == KeyEvent.ACTION_DOWN && event.repeatCount == 0) send(command)
        return true
    }

    fun toggleTimer() {
        val now = SystemClock.elapsedRealtime()
        _state.update { it.copy(timer = if (it.timer.running) it.timer.pause(now) else it.timer.start(now)) }
    }

    fun resetTimer() {
        _state.update { it.copy(timer = TimerState()) }
        feedbackClick()
    }

    fun updateSettings(settings: AppSettings) {
        prefs.saveSettings(settings)
        _state.update { it.copy(settings = settings) }
    }

    private fun feedbackClick() {
        if (_state.value.settings.haptics) haptics.click()
    }

    private fun feedbackError() {
        if (_state.value.settings.haptics) haptics.error()
    }

    override fun onCleared() {
        connection?.close()
        super.onCleared()
    }

    companion object {
        private const val SCAN_INTERVAL_MS = 3000L
        private val HOST_PATTERN = Regex("^[A-Za-z0-9][A-Za-z0-9.-]*$")

        /** "192.168.1.20" oder "192.168.1.20:50501" → ServerInfo, sonst null. */
        fun parseAddress(input: String): ServerInfo? {
            val text = input.trim()
            if (text.isEmpty()) return null
            val parts = text.split(':')
            if (parts.size > 2) return null
            val host = parts[0]
            if (!HOST_PATTERN.matches(host)) return null
            val port = if (parts.size == 2) parts[1].toIntOrNull() ?: return null else Protocol.TCP_PORT
            if (port !in 1..65535) return null
            return ServerInfo(host = host, port = port, name = host)
        }

        private fun deviceName(context: Context): String {
            val configured = runCatching {
                Settings.Global.getString(context.contentResolver, Settings.Global.DEVICE_NAME)
            }.getOrNull()
            if (!configured.isNullOrBlank()) return configured
            val maker = Build.MANUFACTURER.orEmpty().replaceFirstChar { it.uppercase() }
            val model = Build.MODEL.orEmpty()
            return if (model.startsWith(maker, ignoreCase = true)) model else "$maker $model".trim()
        }
    }
}
