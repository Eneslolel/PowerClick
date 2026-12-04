package app.powerclick.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.unit.Dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import app.powerclick.ClickerViewModel
import app.powerclick.R
import app.powerclick.ui.theme.Amber
import app.powerclick.ui.theme.AmberDeep
import app.powerclick.ui.theme.Ink

@Composable
fun PowerClickApp(vm: ClickerViewModel) {
    val state by vm.state.collectAsStateWithLifecycle()
    var showSettings by rememberSaveable { mutableStateOf(false) }

    // Bildschirm anlassen, solange die Fernbedienung benutzt wird.
    val view = LocalView.current
    val keepOn = state.settings.keepScreenOn && state.isRemoteActive
    DisposableEffect(keepOn) {
        view.keepScreenOn = keepOn
        onDispose { view.keepScreenOn = false }
    }

    Surface(modifier = Modifier.fillMaxSize(), color = MaterialTheme.colorScheme.background) {
        if (state.isRemoteActive) {
            RemoteScreen(state = state, vm = vm, onOpenSettings = { showSettings = true })
        } else {
            ConnectScreen(state = state, vm = vm, onOpenSettings = { showSettings = true })
        }
    }

    state.pinPrompt?.let { prompt ->
        PinDialog(prompt = prompt, onSubmit = vm::submitPin, onDismiss = vm::dismissPin)
    }
    if (showSettings) {
        SettingsDialog(settings = state.settings, onChange = vm::updateSettings, onDismiss = { showSettings = false })
    }
}

@Composable
fun LogoBadge(size: Dp) {
    Box(
        modifier = Modifier
            .size(size)
            .clip(RoundedCornerShape(size * 0.28f))
            .background(Brush.verticalGradient(listOf(Amber, AmberDeep))),
        contentAlignment = Alignment.Center,
    ) {
        Icon(
            painter = painterResource(R.drawable.ic_skip_next),
            contentDescription = null,
            tint = Ink,
            modifier = Modifier.size(size * 0.62f),
        )
    }
}
