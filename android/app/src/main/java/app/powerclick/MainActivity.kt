package app.powerclick

import android.graphics.Color
import android.os.Bundle
import android.view.KeyEvent
import androidx.activity.ComponentActivity
import androidx.activity.SystemBarStyle
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.viewModels
import app.powerclick.ui.PowerClickApp
import app.powerclick.ui.theme.PowerClickTheme

class MainActivity : ComponentActivity() {

    private val viewModel: ClickerViewModel by viewModels()

    override fun onCreate(savedInstanceState: Bundle?) {
        enableEdgeToEdge(
            statusBarStyle = SystemBarStyle.dark(Color.TRANSPARENT),
            navigationBarStyle = SystemBarStyle.dark(Color.TRANSPARENT),
        )
        super.onCreate(savedInstanceState)
        setContent {
            PowerClickTheme {
                PowerClickApp(viewModel)
            }
        }
    }

    // Lautstärketasten & Bluetooth-Presenter abfangen, solange die Fernbedienung aktiv ist.
    // Auch das Loslassen wird geschluckt, damit sich die Lautstärke nicht ändert.
    override fun onKeyDown(keyCode: Int, event: KeyEvent): Boolean =
        viewModel.onHardwareKey(event) || super.onKeyDown(keyCode, event)

    override fun onKeyUp(keyCode: Int, event: KeyEvent): Boolean =
        viewModel.onHardwareKey(event) || super.onKeyUp(keyCode, event)
}
