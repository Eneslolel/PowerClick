package app.powerclick.ui

import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.toggleable
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import app.powerclick.AppSettings
import app.powerclick.ClickerViewModel
import app.powerclick.PinPrompt
import app.powerclick.PinReason
import app.powerclick.R
import app.powerclick.net.ServerInfo

private const val PIN_LENGTH = 6

@Composable
fun PinDialog(prompt: PinPrompt, onSubmit: (String) -> Unit, onDismiss: () -> Unit) {
    var pin by rememberSaveable { mutableStateOf("") }
    val focus = remember { FocusRequester() }

    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text(stringResource(R.string.pin_title)) },
        text = {
            Column {
                Text(
                    stringResource(
                        if (prompt.reason == PinReason.UNPAIRED) R.string.pin_unpaired else R.string.pin_hint,
                        prompt.server.name,
                    )
                )
                Spacer(Modifier.height(16.dp))
                OutlinedTextField(
                    value = pin,
                    onValueChange = { value ->
                        val digits = value.filter(Char::isDigit).take(PIN_LENGTH)
                        pin = digits
                        if (digits.length == PIN_LENGTH) onSubmit(digits) // direkt verbinden
                    },
                    label = { Text(stringResource(R.string.pin_label)) },
                    singleLine = true,
                    isError = prompt.reason == PinReason.WRONG_PIN && pin.isEmpty(),
                    supportingText = if (prompt.reason == PinReason.WRONG_PIN && pin.isEmpty()) {
                        { Text(stringResource(R.string.pin_wrong)) }
                    } else {
                        null
                    },
                    textStyle = MaterialTheme.typography.headlineMedium.copy(
                        letterSpacing = 6.sp,
                        textAlign = TextAlign.Center,
                    ),
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.NumberPassword, imeAction = ImeAction.Done),
                    keyboardActions = KeyboardActions(onDone = { if (pin.length == PIN_LENGTH) onSubmit(pin) }),
                    modifier = Modifier
                        .fillMaxWidth()
                        .focusRequester(focus),
                )
                LaunchedEffect(Unit) { runCatching { focus.requestFocus() } }
            }
        },
        confirmButton = {
            TextButton(onClick = { onSubmit(pin) }, enabled = pin.length == PIN_LENGTH) {
                Text(stringResource(R.string.connect))
            }
        },
        dismissButton = {
            TextButton(onClick = onDismiss) { Text(stringResource(R.string.cancel)) }
        },
    )
}

@Composable
fun ManualConnectDialog(onDismiss: () -> Unit, onConnect: (ServerInfo) -> Unit) {
    var text by rememberSaveable { mutableStateOf("") }
    var showError by rememberSaveable { mutableStateOf(false) }
    val focus = remember { FocusRequester() }

    fun submit() {
        val server = ClickerViewModel.parseAddress(text)
        if (server != null) onConnect(server) else showError = true
    }

    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text(stringResource(R.string.manual_title)) },
        text = {
            Column {
                Text(stringResource(R.string.manual_hint))
                Spacer(Modifier.height(16.dp))
                OutlinedTextField(
                    value = text,
                    onValueChange = {
                        text = it.trim()
                        showError = false
                    },
                    label = { Text(stringResource(R.string.manual_label)) },
                    placeholder = { Text("192.168.178.20") },
                    singleLine = true,
                    isError = showError,
                    supportingText = if (showError) {
                        { Text(stringResource(R.string.msg_invalid_address)) }
                    } else {
                        null
                    },
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal, imeAction = ImeAction.Go),
                    keyboardActions = KeyboardActions(onGo = { submit() }),
                    modifier = Modifier
                        .fillMaxWidth()
                        .focusRequester(focus),
                )
                LaunchedEffect(Unit) { runCatching { focus.requestFocus() } }
            }
        },
        confirmButton = {
            TextButton(onClick = { submit() }, enabled = text.isNotBlank()) {
                Text(stringResource(R.string.connect))
            }
        },
        dismissButton = {
            TextButton(onClick = onDismiss) { Text(stringResource(R.string.cancel)) }
        },
    )
}

@Composable
fun SettingsDialog(settings: AppSettings, onChange: (AppSettings) -> Unit, onDismiss: () -> Unit) {
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text(stringResource(R.string.settings)) },
        text = {
            Column(Modifier.verticalScroll(rememberScrollState())) {
                SwitchRow(
                    title = stringResource(R.string.setting_volume),
                    description = stringResource(
                        if (settings.swapVolumeKeys) R.string.setting_volume_desc_swapped else R.string.setting_volume_desc
                    ),
                    checked = settings.volumeKeys,
                ) { onChange(settings.copy(volumeKeys = it)) }
                SwitchRow(
                    title = stringResource(R.string.setting_swap),
                    checked = settings.swapVolumeKeys,
                    enabled = settings.volumeKeys,
                ) { onChange(settings.copy(swapVolumeKeys = it)) }
                SwitchRow(
                    title = stringResource(R.string.setting_haptics),
                    checked = settings.haptics,
                ) { onChange(settings.copy(haptics = it)) }
                SwitchRow(
                    title = stringResource(R.string.setting_screen),
                    checked = settings.keepScreenOn,
                ) { onChange(settings.copy(keepScreenOn = it)) }
                SwitchRow(
                    title = stringResource(R.string.setting_notes),
                    checked = settings.showNotes,
                ) { onChange(settings.copy(showNotes = it)) }
                Spacer(Modifier.height(12.dp))
                Text(
                    text = stringResource(R.string.settings_footer),
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }
        },
        confirmButton = {
            TextButton(onClick = onDismiss) { Text(stringResource(R.string.done)) }
        },
    )
}

@Composable
private fun SwitchRow(
    title: String,
    checked: Boolean,
    description: String? = null,
    enabled: Boolean = true,
    onChange: (Boolean) -> Unit,
) {
    Row(
        verticalAlignment = Alignment.CenterVertically,
        modifier = Modifier
            .fillMaxWidth()
            .toggleable(value = checked, enabled = enabled, role = Role.Switch, onValueChange = onChange)
            .padding(vertical = 10.dp)
            .alpha(if (enabled) 1f else 0.45f),
    ) {
        Column(Modifier.weight(1f)) {
            Text(title, style = MaterialTheme.typography.bodyLarge)
            if (description != null) {
                Text(
                    text = description,
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }
        }
        Spacer(Modifier.width(12.dp))
        Switch(checked = checked, onCheckedChange = null, enabled = enabled)
    }
}
