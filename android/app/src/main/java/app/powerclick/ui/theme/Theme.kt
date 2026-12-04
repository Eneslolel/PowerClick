package app.powerclick.ui.theme

import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.darkColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.ui.graphics.Color

val Amber = Color(0xFFFFB547)
val AmberDeep = Color(0xFFFF9628)
val Ink = Color(0xFF1B1F2A)
val OnlineGreen = Color(0xFF34D399)

// Immer dunkel: blendet im abgedunkelten Vortragsraum nicht und schont den Akku.
private val Colors = darkColorScheme(
    primary = Amber,
    onPrimary = Color(0xFF2A1A00),
    primaryContainer = Color(0xFF4A3410),
    onPrimaryContainer = Color(0xFFFFDDB0),
    secondary = Color(0xFF9DB4D6),
    onSecondary = Color(0xFF0E1116),
    secondaryContainer = Color(0xFF262C37),
    onSecondaryContainer = Color(0xFFE3E7EE),
    background = Color(0xFF0E1116),
    onBackground = Color(0xFFE8EAED),
    surface = Color(0xFF0E1116),
    onSurface = Color(0xFFE8EAED),
    // Bewusst nicht gleich surfaceContainerHigh – sonst wählt contentColorFor() die graue Textfarbe.
    surfaceVariant = Color(0xFF22272F),
    onSurfaceVariant = Color(0xFF9AA3B2),
    surfaceContainerLowest = Color(0xFF0B0D11),
    surfaceContainerLow = Color(0xFF141820),
    surfaceContainer = Color(0xFF181C24),
    surfaceContainerHigh = Color(0xFF1E232C),
    surfaceContainerHighest = Color(0xFF262C37),
    outline = Color(0xFF3A4150),
    outlineVariant = Color(0xFF2A303B),
    error = Color(0xFFFF7A7A),
    onError = Color(0xFF2B0000),
    errorContainer = Color(0xFF4A1717),
    onErrorContainer = Color(0xFFFFDAD6),
)

@Composable
fun PowerClickTheme(content: @Composable () -> Unit) {
    MaterialTheme(colorScheme = Colors, content = content)
}
