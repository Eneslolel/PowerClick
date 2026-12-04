@file:OptIn(ExperimentalFoundationApi::class)

package app.powerclick.ui

import android.os.SystemClock
import android.text.format.DateFormat
import androidx.activity.compose.BackHandler
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.combinedClickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.IntrinsicSize
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.RowScope
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawing
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.windowInsetsPadding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.KeyboardArrowLeft
import androidx.compose.material.icons.automirrored.filled.KeyboardArrowRight
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.filled.Settings
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.pluralStringResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.min
import androidx.compose.ui.unit.sp
import app.powerclick.ClickerViewModel
import app.powerclick.ConnState
import app.powerclick.R
import app.powerclick.TimerState
import app.powerclick.UiState
import app.powerclick.net.Command
import app.powerclick.net.PresentationStatus
import app.powerclick.ui.theme.OnlineGreen
import kotlinx.coroutines.delay
import java.util.Date
import java.util.Locale

@Composable
fun RemoteScreen(state: UiState, vm: ClickerViewModel, onOpenSettings: () -> Unit) {
    var confirmDisconnect by rememberSaveable { mutableStateOf(false) }
    // Zurück-Taste trennt nicht versehentlich mitten im Vortrag.
    BackHandler { confirmDisconnect = true }

    val (pcName, connected) = when (val c = state.conn) {
        is ConnState.Connected -> c.pcName to true
        is ConnState.Reconnecting -> c.pcName to false
        else -> "" to false
    }
    val status = state.status
    val notes = status?.notes?.takeIf { state.settings.showNotes && it.isNotBlank() }

    Column(
        modifier = Modifier
            .fillMaxSize()
            .windowInsetsPadding(WindowInsets.safeDrawing)
            .padding(horizontal = 16.dp, vertical = 8.dp),
        verticalArrangement = Arrangement.spacedBy(12.dp),
    ) {
        TopBar(
            pcName = pcName,
            connected = connected,
            onOpenSettings = onOpenSettings,
            onDisconnect = { confirmDisconnect = true },
        )

        AnimatedVisibility(visible = !connected) { ReconnectBanner() }

        InfoRow(status = status, timer = state.timer, onToggleTimer = vm::toggleTimer, onResetTimer = vm::resetTimer)

        if (notes != null) {
            NotesCard(
                notes = notes,
                slide = status?.slide ?: 0,
                modifier = Modifier
                    .weight(1f)
                    .fillMaxWidth(),
            )
        }

        BigButton(
            label = stringResource(R.string.next),
            icon = Icons.AutoMirrored.Filled.KeyboardArrowRight,
            enabled = connected,
            primary = true,
            modifier = Modifier
                .weight(if (notes != null) 1.15f else 1f)
                .fillMaxWidth(),
        ) { vm.send(Command.NEXT) }

        BigButton(
            label = stringResource(R.string.previous),
            icon = Icons.AutoMirrored.Filled.KeyboardArrowLeft,
            enabled = connected,
            primary = false,
            modifier = Modifier
                .height(88.dp)
                .fillMaxWidth(),
        ) { vm.send(Command.PREV) }

        ActionRow(status = status, enabled = connected, onSend = vm::send)
    }

    if (confirmDisconnect) {
        AlertDialog(
            onDismissRequest = { confirmDisconnect = false },
            title = { Text(stringResource(R.string.disconnect_title)) },
            text = { Text(stringResource(R.string.disconnect_text, pcName)) },
            confirmButton = {
                TextButton(onClick = {
                    confirmDisconnect = false
                    vm.disconnect()
                }) { Text(stringResource(R.string.disconnect)) }
            },
            dismissButton = {
                TextButton(onClick = { confirmDisconnect = false }) { Text(stringResource(R.string.cancel)) }
            },
        )
    }
}

@Composable
private fun TopBar(pcName: String, connected: Boolean, onOpenSettings: () -> Unit, onDisconnect: () -> Unit) {
    Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.fillMaxWidth()) {
        Box(
            Modifier
                .size(10.dp)
                .clip(CircleShape)
                .background(if (connected) OnlineGreen else MaterialTheme.colorScheme.error)
        )
        Spacer(Modifier.width(10.dp))
        Text(
            text = if (connected) stringResource(R.string.connected_to, pcName) else pcName,
            style = MaterialTheme.typography.titleMedium,
            maxLines = 1,
            overflow = TextOverflow.Ellipsis,
            modifier = Modifier.weight(1f),
        )
        IconButton(onClick = onOpenSettings) {
            Icon(Icons.Filled.Settings, contentDescription = stringResource(R.string.settings))
        }
        IconButton(onClick = onDisconnect) {
            Icon(Icons.Filled.Close, contentDescription = stringResource(R.string.disconnect))
        }
    }
}

@Composable
private fun ReconnectBanner() {
    Surface(
        color = MaterialTheme.colorScheme.errorContainer,
        contentColor = MaterialTheme.colorScheme.onErrorContainer,
        shape = RoundedCornerShape(14.dp),
        modifier = Modifier.fillMaxWidth(),
    ) {
        Row(Modifier.padding(horizontal = 16.dp, vertical = 12.dp), verticalAlignment = Alignment.CenterVertically) {
            CircularProgressIndicator(
                modifier = Modifier.size(18.dp),
                strokeWidth = 2.dp,
                color = MaterialTheme.colorScheme.onErrorContainer,
            )
            Spacer(Modifier.width(12.dp))
            Text(stringResource(R.string.reconnecting), style = MaterialTheme.typography.bodyMedium)
        }
    }
}

@Composable
private fun InfoRow(
    status: PresentationStatus?,
    timer: TimerState,
    onToggleTimer: () -> Unit,
    onResetTimer: () -> Unit,
) {
    Row(
        horizontalArrangement = Arrangement.spacedBy(12.dp),
        modifier = Modifier
            .fillMaxWidth()
            .height(IntrinsicSize.Min),
    ) {
        if (status != null && status.available) {
            SlideTile(
                status = status,
                modifier = Modifier
                    .weight(1f)
                    .fillMaxHeight(),
            )
        }
        TimerTile(
            timer = timer,
            onToggle = onToggleTimer,
            onReset = onResetTimer,
            modifier = Modifier
                .weight(1f)
                .fillMaxHeight(),
        )
    }
}

@Composable
private fun SlideTile(status: PresentationStatus, modifier: Modifier) {
    val (value, detail) = when {
        status.running && status.slide > 0 ->
            stringResource(R.string.slide_value, status.slide, status.total) to status.title
        status.running ->
            stringResource(R.string.slide_end) to status.title
        status.total > 0 ->
            stringResource(R.string.slide_not_running) to pluralStringResource(R.plurals.slide_count, status.total, status.total)
        else -> "–" to ""
    }
    InfoTile(label = stringResource(R.string.slide), modifier = modifier) {
        Text(
            text = value,
            style = MaterialTheme.typography.headlineSmall,
            fontWeight = FontWeight.Bold,
            maxLines = 1,
            overflow = TextOverflow.Ellipsis,
        )
        if (detail.isNotBlank()) {
            Text(
                text = detail,
                style = MaterialTheme.typography.bodySmall,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
            )
        }
    }
}

@Composable
private fun TimerTile(timer: TimerState, onToggle: () -> Unit, onReset: () -> Unit, modifier: Modifier) {
    val context = LocalContext.current
    var now by remember { mutableLongStateOf(SystemClock.elapsedRealtime()) }
    LaunchedEffect(Unit) {
        while (true) {
            now = SystemClock.elapsedRealtime()
            delay(250)
        }
    }
    val clock = remember(now / 1000) { DateFormat.getTimeFormat(context).format(Date()) }

    InfoTile(
        label = stringResource(R.string.timer),
        trailingLabel = clock,
        modifier = modifier
            .clip(RoundedCornerShape(18.dp))
            .combinedClickable(onClick = onToggle, onLongClick = onReset),
    ) {
        Text(
            text = formatDuration(timer.elapsed(now)),
            style = MaterialTheme.typography.headlineSmall,
            fontWeight = FontWeight.Bold,
            color = if (timer.running) MaterialTheme.colorScheme.onSurface else MaterialTheme.colorScheme.onSurfaceVariant,
        )
        val elapsed = timer.elapsed(now)
        Text(
            text = stringResource(
                when {
                    timer.running -> R.string.timer_hint_running
                    elapsed > 0 -> R.string.timer_hint_paused
                    else -> R.string.timer_hint_start
                }
            ),
            style = MaterialTheme.typography.bodySmall,
            color = MaterialTheme.colorScheme.onSurfaceVariant,
            maxLines = 1,
            overflow = TextOverflow.Ellipsis,
        )
    }
}

@Composable
private fun InfoTile(
    label: String,
    modifier: Modifier,
    trailingLabel: String? = null,
    content: @Composable () -> Unit,
) {
    Surface(
        color = MaterialTheme.colorScheme.surfaceContainerHigh,
        contentColor = MaterialTheme.colorScheme.onSurface,
        shape = RoundedCornerShape(18.dp),
        modifier = modifier,
    ) {
        Column(Modifier.padding(horizontal = 16.dp, vertical = 12.dp)) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text(
                    text = label.uppercase(Locale.getDefault()),
                    style = MaterialTheme.typography.labelSmall,
                    color = MaterialTheme.colorScheme.primary,
                    letterSpacing = 1.sp,
                    modifier = Modifier.weight(1f),
                )
                if (trailingLabel != null) {
                    Text(
                        text = trailingLabel,
                        style = MaterialTheme.typography.labelMedium,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                }
            }
            Spacer(Modifier.height(4.dp))
            content()
        }
    }
}

@Composable
private fun NotesCard(notes: String, slide: Int, modifier: Modifier) {
    val scroll = rememberScrollState()
    // Bei neuer Folie wieder oben anfangen.
    LaunchedEffect(slide) { scroll.scrollTo(0) }
    Surface(
        color = MaterialTheme.colorScheme.surfaceContainer,
        shape = RoundedCornerShape(18.dp),
        modifier = modifier,
    ) {
        Column(Modifier.padding(16.dp)) {
            Text(
                text = stringResource(R.string.notes).uppercase(Locale.getDefault()),
                style = MaterialTheme.typography.labelSmall,
                color = MaterialTheme.colorScheme.primary,
                letterSpacing = 1.sp,
            )
            Spacer(Modifier.height(6.dp))
            Text(
                text = notes,
                style = MaterialTheme.typography.bodyLarge.copy(fontSize = 18.sp, lineHeight = 26.sp),
                modifier = Modifier.verticalScroll(scroll),
            )
        }
    }
}

@Composable
private fun BigButton(
    label: String,
    icon: ImageVector,
    enabled: Boolean,
    primary: Boolean,
    modifier: Modifier,
    onClick: () -> Unit,
) {
    val colors = MaterialTheme.colorScheme
    Surface(
        onClick = onClick,
        enabled = enabled,
        shape = RoundedCornerShape(if (primary) 32.dp else 24.dp),
        color = when {
            !enabled -> colors.surfaceContainerHigh
            primary -> colors.primary
            else -> colors.secondaryContainer
        },
        contentColor = when {
            !enabled -> colors.onSurfaceVariant
            primary -> colors.onPrimary
            else -> colors.onSecondaryContainer
        },
        modifier = modifier,
    ) {
        BoxWithConstraints(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
            if (primary && maxHeight > 140.dp) {
                // Groß: Pfeil über Text
                val iconSize: Dp = min(maxHeight * 0.45f, 140.dp)
                Column(horizontalAlignment = Alignment.CenterHorizontally) {
                    Icon(icon, contentDescription = null, modifier = Modifier.size(iconSize))
                    Text(label, style = MaterialTheme.typography.headlineMedium, fontWeight = FontWeight.Bold)
                }
            } else {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Icon(icon, contentDescription = null, modifier = Modifier.size(40.dp))
                    Spacer(Modifier.width(8.dp))
                    Text(label, style = MaterialTheme.typography.titleLarge, fontWeight = FontWeight.SemiBold)
                }
            }
        }
    }
}

@Composable
private fun ActionRow(status: PresentationStatus?, enabled: Boolean, onSend: (Command) -> Unit) {
    Row(
        horizontalArrangement = Arrangement.spacedBy(8.dp),
        modifier = Modifier.fillMaxWidth(),
    ) {
        ActionTile(stringResource(R.string.start), enabled, onClick = { onSend(Command.START) }) {
            Icon(painterResource(R.drawable.ic_replay), contentDescription = null, modifier = Modifier.size(24.dp))
        }
        ActionTile(stringResource(R.string.start_here), enabled, onClick = { onSend(Command.RESUME) }) {
            Icon(Icons.Filled.PlayArrow, contentDescription = null, modifier = Modifier.size(26.dp))
        }
        ActionTile(
            stringResource(R.string.black),
            enabled,
            active = status?.screen == "black",
            onClick = { onSend(Command.BLACK) },
        ) { Swatch(Color.Black) }
        ActionTile(
            stringResource(R.string.white),
            enabled,
            active = status?.screen == "white",
            onClick = { onSend(Command.WHITE) },
        ) { Swatch(Color.White) }
        ActionTile(stringResource(R.string.end_show), enabled, onClick = { onSend(Command.END) }) {
            Icon(Icons.Filled.Close, contentDescription = null, modifier = Modifier.size(24.dp))
        }
    }
}

@Composable
private fun RowScope.ActionTile(
    label: String,
    enabled: Boolean,
    active: Boolean = false,
    onClick: () -> Unit,
    icon: @Composable () -> Unit,
) {
    val colors = MaterialTheme.colorScheme
    Surface(
        onClick = onClick,
        enabled = enabled,
        shape = RoundedCornerShape(16.dp),
        color = if (active) colors.primary else colors.surfaceContainerHigh,
        contentColor = if (active) colors.onPrimary else colors.onSurface,
        modifier = Modifier
            .weight(1f)
            .height(72.dp)
            .alpha(if (enabled) 1f else 0.4f),
    ) {
        Column(
            horizontalAlignment = Alignment.CenterHorizontally,
            verticalArrangement = Arrangement.Center,
            modifier = Modifier
                .fillMaxSize()
                .padding(horizontal = 2.dp, vertical = 6.dp),
        ) {
            icon()
            Spacer(Modifier.height(6.dp))
            Text(label, style = MaterialTheme.typography.labelSmall, maxLines = 1, overflow = TextOverflow.Ellipsis)
        }
    }
}

@Composable
private fun Swatch(color: Color) {
    val shape = RoundedCornerShape(5.dp)
    Box(
        Modifier
            .size(22.dp)
            .clip(shape)
            .background(color)
            .border(1.5.dp, MaterialTheme.colorScheme.outline, shape)
    )
}

private fun formatDuration(ms: Long): String {
    val total = ms / 1000
    val h = total / 3600
    val m = (total % 3600) / 60
    val s = total % 60
    return if (h > 0) String.format(Locale.ROOT, "%d:%02d:%02d", h, m, s)
    else String.format(Locale.ROOT, "%02d:%02d", m, s)
}
