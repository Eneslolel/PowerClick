# PowerClick – Handy als Präsentations-Clicker

PowerClick macht dein Android-Handy zur Fernbedienung für PowerPoint (und jede andere Präsentation).
Es besteht aus zwei Teilen:

| Datei | Wofür |
|---|---|
| `PowerClick.exe` | Empfänger für den Windows-PC |
| `PowerClick.apk` | App fürs Android-Handy (ab Android 8) |

Beide Dateien gibt es unter **Releases** auf der GitHub-Seite des Projekts (oder selbst bauen, siehe unten).

## Einrichten (einmalig)

1. **PC:** `PowerClick.exe` starten.
   - Braucht die *.NET Desktop Runtime* 9 oder neuer. Fehlt sie, zeigt Windows einen Download-Link an.
   - Fragt die Windows-Firewall nach, auf **Zulassen** klicken. Erscheint im PowerClick-Fenster ein roter Hinweis
     „Die Firewall blockiert PowerClick“, auf **Jetzt freigeben** klicken.
2. **Handy:** `PowerClick.apk` aufs Handy kopieren und öffnen. Android fragt einmal, ob Installationen aus dieser
   Quelle erlaubt sind; das bestätigen.
3. Handy und PC ins **selbe WLAN** bringen.
4. App öffnen. Der PC erscheint unter „PCs im Netzwerk“. Antippen und die **6-stellige PIN** aus dem PC-Fenster eingeben.

Die PIN brauchst du nur beim ersten Mal. Danach sind Handy und PC gekoppelt, und die App verbindet sich beim Start von selbst.

Tipp: Im PC-Fenster **„Mit Windows starten“** anhaken – dann läuft PowerClick nach jedem Neustart unsichtbar im
Infobereich, und du musst nicht daran denken.

## Bedienung

- **Weiter / Zurück**: die großen Tasten
- **Lautstärketasten**: leiser = weiter, lauter = zurück (in den Einstellungen tauschbar oder abschaltbar).
  Funktioniert auch mit Bluetooth-Selfie-Auslösern und Bluetooth-Presentern, die mit dem Handy gekoppelt sind.
- **Start** (von vorne), **Ab hier** (ab aktueller Folie), **Schwarz** / **Weiß** (Bildschirm ausblenden), **Beenden**
- **Zeit**: Tippen = Start/Pause, Halten = zurücksetzen. Startet automatisch mit der Präsentation.
- Jeder Klick, der am PC ankommt, wird mit einem kurzen Vibrieren bestätigt. Doppeltes Vibrieren heißt: nicht angekommen.
- Bricht die Verbindung ab (WLAN-Wackler, PC kurz weg), verbindet sich die App selbst neu.

### PowerPoint direkt steuern vs. Tastatur

Im PC-Fenster ist **„PowerPoint direkt steuern“** standardmäßig an:

- **Läuft eine PowerPoint-Bildschirmpräsentation**, wird PowerPoint direkt gesteuert (COM-Automation).
  Das klappt auch dann, wenn ein anderes Fenster im Vordergrund ist. Das Handy zeigt dann zusätzlich
  **Foliennummer** und **Sprechernotizen**.
- **Sonst** (Google Slides im Browser, PDF, LibreOffice …) schickt PowerClick die Tasten eines normalen Presenters
  an das **aktive Fenster**:

| Handy | Taste |
|---|---|
| Weiter / Zurück | Bild↓ / Bild↑ |
| Start / Ab hier | F5 / Umschalt+F5 |
| Beenden | Esc |
| Schwarz / Weiß | B / W |

## Sicherheit

PowerClick ist für den Einsatz in fremden Netzen (Konferenz, Hotel, Uni, Firma) ausgelegt:

- **Verschlüsselt:** Die Verbindung läuft über TLS 1.3. Wer im selben WLAN mitliest, sieht weder PIN noch Notizen noch Befehle.
- **Kein falscher PC:** Beim Koppeln merkt sich die App den Schlüssel des PCs. Meldet sich später unter dem Namen
  oder der Adresse ein anderer Schlüssel, verbindet sie sich nicht und zeigt eine Sicherheitswarnung.
- **Kopplung statt Dauer-PIN:** Die 6-stellige PIN wird nur einmal gebraucht. Danach meldet sich das Handy mit einem
  zufälligen 256-Bit-Schlüssel an, den der PC nur als Hash speichert.
- **PIN-Raten wird gebremst:** 5 falsche PINs sperren die Adresse für 5 Minuten. 20 falsche PINs insgesamt sperren das Koppeln
  neuer Handys für 10 Minuten; bereits gekoppelte Handys funktionieren weiter.
- **Nur lokales Netz:** Der PC nimmt nur Verbindungen aus privaten Adressbereichen bzw. dem eigenen Subnetz an. Die
  Firewall-Freigabe von PowerClick gilt nur für das lokale Subnetz.
- **Wenig Angriffsfläche:** Der PC kennt genau 7 Befehle (die Tasten oben). Er führt keine anderen Tasten, Programme oder
  Dateien aus. Eingaben sind in der Größe begrenzt, halb offene Verbindungen pro Adresse ebenfalls.
- **„Neue PIN“** im PC-Fenster erzeugt eine neue PIN *und* entkoppelt alle Handys. Das ist sinnvoll, wenn jemand
  Unbefugtes die PIN gesehen hat.

Bekannte Grenzen:

- **Erstes Koppeln:** Beim allerersten Koppeln kann die App nicht wissen, welcher Schlüssel der richtige ist. Sie vertraut
  dem ersten (wie SSH). Ein Angreifer, der genau in diesem Moment aktiv im Netz dazwischensitzt, könnte das ausnutzen.
  Wer ganz sicher gehen will, koppelt im eigenen WLAN oder über den Handy-Hotspot.
- **Tastatur-Modus:** Ohne PowerPoint-Präsentation gehen die Tasten an das aktive Fenster. Ist das gerade z. B. ein
  Textfeld, landen dort ein „b“ oder „w“, genau wie bei einem normalen Presenter.
- Wer Zugriff auf dein Windows-Benutzerkonto hat, kann die PIN in `%APPDATA%\PowerClick\settings.json` lesen.

Sicherheitsprobleme bitte nicht als öffentliches Issue melden, sondern über „Report a vulnerability“
(Security-Tab) auf GitHub.

## Wenn's nicht klappt

- **PC wird nicht gefunden**
  - Läuft `PowerClick.exe`? Das Symbol muss im Infobereich der Taskleiste sein. Nach einem Neustart des PCs muss
    PowerClick wieder gestartet werden – außer „Mit Windows starten“ ist angehakt.
  - Gelber Hinweis **„VPN aktiv“** im PC-Fenster? VPNs (z. B. NordVPN) blockieren oft Verbindungen aus dem eigenen
    WLAN. VPN trennen oder dort den Zugriff aufs lokale Netzwerk erlauben.
  - Im **Verlauf** des PC-Fensters steht beim Verbindungsversuch nichts? Dann kommt das Handy gar nicht bis zum PC
    (WLAN, VPN, Firewall). Steht dort „Verbindungsversuch … abgebrochen“, erreicht es den PC, die Verbindung scheitert
    aber danach.
  - Roter Hinweis im PC-Fenster? → **Jetzt freigeben**. Das entfernt auch Blockier-Regeln, die entstehen, wenn man bei der
    ersten Firewall-Abfrage „Abbrechen“ drückt.
  - Gäste-WLANs (Hotel, Konferenz, Uni) blockieren oft Verbindungen zwischen Geräten. Dann den **Hotspot des Handys**
    einschalten und den PC damit verbinden.
  - Notfalls **„IP-Adresse manuell eingeben“** und die IP aus dem PC-Fenster eintippen.
- **Sicherheitswarnung „anderer Schlüssel“**: Wurde PowerClick auf dem PC neu installiert, Windows neu aufgesetzt
  oder ist es ein anderer PC mit derselben Adresse, einfach **Neu koppeln**. Sonst lieber nicht verbinden.
- **„Zu viele falsche PINs“**: ein paar Minuten warten.
- **Klicks kommen an, aber die Folie wechselt nicht** (Tastatur-Modus): Einmal mit der Maus in die Präsentation klicken.

## Technik

- TCP-Port **50501** (TLS, Befehle) und UDP-Port **50502** (automatische Suche). Protokoll beschrieben in
  `pc/ClickerServer.cs`.
- Der Schlüssel des PCs liegt nicht exportierbar im Windows-Schlüsselspeicher des Benutzers („PowerClick Receiver Key“).
- Einstellungen und gekoppelte Handys des PCs: `%APPDATA%\PowerClick\settings.json`
- Unerwartete Fehler protokolliert PowerClick in `%APPDATA%\PowerClick\error.log`, statt sich zu beenden.

### Selbst bauen

```powershell
# Android-App (APK landet in android/app/build/outputs/apk/release/)
cd android
.\gradlew.bat assembleRelease

# PC-Empfänger (einzelne EXE, braucht .NET-Runtime auf dem Ziel-PC)
cd pc
dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o ..\dist

# Variante ohne .NET-Voraussetzung (größer, ca. 60–70 MB) – z. B. für fremde Präsentations-Laptops
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -o ..\dist\standalone
```

**Signieren der APK:** Ohne weitere Einrichtung wird die Release-APK mit deinem lokalen Debug-Schlüssel signiert. Das reicht
zum Ausprobieren. Für Veröffentlichungen einen eigenen Schlüssel anlegen und `android/keystore.properties.example` nach
`android/keystore.properties` kopieren und ausfüllen. Schlüssel und Passwort gut aufbewahren: Updates der App müssen
immer mit demselben Schlüssel signiert sein. Beide Dateien sind per `.gitignore` vom Repository ausgeschlossen.

```powershell
keytool -genkeypair -keystore android\keystore\powerclick-release.jks -storetype PKCS12 -alias powerclick `
  -keyalg EC -groupname secp256r1 -validity 10000 -dname "CN=PowerClick"
```

Zum Testen ohne echte Tastendrücke: `POWERCLICK_DRYRUN=1` (führt nichts aus), `POWERCLICK_BIND=127.0.0.1`
(nur lokal erreichbar) und `POWERCLICK_KEYNAME=<Name>` (eigener Test-Schlüssel statt des echten).
