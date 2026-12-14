# Ratio Console

**Eine Konsolen-Oberfläche für einen Windows-PC am Fernseher oder Beamer: Spiele, Browser und Streaming, bedient mit Switch-Controllern.**

Ratio Console ersetzt im Konto „Konsole“ den Windows-Desktop. Nach der Anmeldung erscheint der Startbildschirm, ohne Explorer und Taskleiste dazwischen. Alles ist mit dem Controller erreichbar, Maus und Tastatur sind nur für Notfälle nötig. Der eingebaute Browser geht ausschließlich über [Ratio VPN](../README.md) ins Netz.

Ratio Console liegt vorerst im Ordner `console/` des Ratio-VPN-Repos und hat eigene Releases mit dem Tag-Präfix `console-v`.

## Voraussetzungen

- Windows 11 ab 25H2 (Build 26200), 64 Bit. Ältere Versionen meldet das Setup-Skript, getestet ist nur 25H2.
- Ein eigenes Standardkonto für die Konsole (legt das Setup-Skript an). Es bekommt keine Adminrechte.
- [Ratio VPN](../README.md) 3.x für den Browser. Ohne Ratio VPN bleibt der Browser gesperrt, alles andere geht.
- Optional: Steam, [Equalizer APO](https://sourceforge.net/projects/equalizerapo/) für die Lippensynchron-Verzögerung, Microsoft Edge für Netflix und andere DRM-Dienste.

## Bauen

Voraussetzung: [.NET SDK 10](https://dotnet.microsoft.com/download/dotnet/10.0) oder neuer, Windows.

```
console\build.bat
```

Danach liegt alles in `console\publish\`: `RatioConsole.exe`, `RatioConsole.Watchdog.exe`, die .NET-Laufzeit und die beiden Setup-Skripte. Die Dateien müssen zusammenbleiben.

Zum Ausprobieren ohne Einrichtung: `RatioConsole.exe --demo` zeigt erfundene Spiele und fasst weder Registry noch Bildschirm an, `--fenster` startet im Fenster statt im Vollbild.

## Einrichten

`publish\setup-console.ps1` in einer PowerShell als Administrator starten (64 Bit, wie sie Windows öffnet). Das Skript läuft nur aus einem Ordner, den allein Administratoren ändern dürfen, etwa dem eigenen `publish\` oder einem entpackten Release im eigenen Profil. Aus dem Programmordner der Konsole startet es nicht, weil das Konto dort Dateien ändern darf; deshalb kopiert es sich auch nicht dorthin.

```
powershell -ExecutionPolicy Bypass -File .\setup-console.ps1
```

| Parameter | Bedeutung |
|---|---|
| `-UserName` | Name des Kontos, Standard `Konsole` |
| `-PublishDir` | Ordner mit den gebauten Dateien, Standard: Ordner des Skripts |
| `-SkipAutologon` | keine automatische Anmeldung einrichten |
| `-WhatIf` | nur anzeigen, was passieren würde |

Das Skript lässt sich wiederholen; was schon eingerichtet ist, bleibt. Es fragt einmal nach dem Passwort des Kontos und schreibt ein Protokoll nach `%ProgramData%\RatioConsole\setup.log`. Die Schritte:

1. Windows-Version prüfen.
2. Konto „Konsole“ als Standardbenutzer anlegen.
3. Profil des Kontos erzeugen.
4. Dateien nach `C:\Users\Konsole\AppData\Local\Programs\RatioConsole` kopieren, ohne Setup-Skripte und `Autologon64.exe`. Das Konto darf sie ändern, damit Updates ohne Adminrechte gehen.
5. Im Benutzer-Hive des Kontos den Wächter als Shell eintragen, Benachrichtigungen aus-, den Spielmodus und die Hintergrundaufnahme der Game Bar (für „Clip“) einschalten.
6. Verknüpfung „Ratio Console“ auf den Desktop des Kontos legen (für den Desktop-Modus).
7. Autologon mit Sysinternals Autologon. Liegt `Autologon64.exe` nicht neben dem Skript, lädt es die Datei von live.sysinternals.com und startet sie nur mit gültiger Signatur von Microsoft. Das Passwort liegt danach verschlüsselt als LSA-Geheimnis, nicht im Klartext in der Registry. Autologon bekommt es kurz auf der Befehlszeile; ein Passwort mit Leerzeichen darf deshalb nicht auf `\` enden.
8. Handy-Tastatur: URL-Freigabe für Port 47800 und eine Firewall-Regel, die nur das lokale Subnetz im privaten Profil zulässt.
9. Equalizer APO (falls installiert): die in der Konsole gespeicherte Lippensynchron-Verzögerung nach `config\ratio-console.txt` schreiben und die Datei einbinden. Das Konto darf sie nicht ändern, weil Equalizer APO jede Zeile darin im Audiodienst ausführt, auch das Laden von Plugins.
10. Bluetooth-Adapter: Windows darf sie nicht mehr zum Energiesparen abschalten.
11. Energieplan im Netzbetrieb: kein Ruhezustand und kein Bildschirm-aus durch Windows. Windows zählt Controller nicht als Eingabe; den Bildschirm schaltet die Konsole nach der Zeit unter Einstellungen → System aus.
12. Windows Update: Nutzungszeit 17 bis 24 Uhr, damit kein Neustart den Abend unterbricht.
13. Ratio VPN (falls installiert): `RatioVPN.exe --hintergrund-einrichten`, damit Ratio VPN ohne Adminkonto im Hintergrund läuft.
14. Liste der Dinge, die von Hand bleiben (siehe unten).

Von Hand bleibt danach:

- Steam: Steam Input für Switch-Pro-Controller einschalten. Die Guide-Taste darf Steam nicht nach vorn holen, sonst konkurriert Steam mit dem Overlay der Konsole.
- Im Konto „Konsole“ über den Desktop-Modus jeden Launcher (Epic, EA app, Ubisoft Connect, Battle.net, Riot) einmal öffnen und anmelden.
- Ausgabegerät auf 48 kHz stellen, am Freestyle den Bildmodus mit niedriger Latenz wählen.
- Lippensynchronität messen, in der Konsole unter Einstellungen → Ton eintragen und `setup-console.ps1` erneut ausführen; erst dann bekommt Equalizer APO den Wert.
- Das Heimnetz in Windows als privat einstufen, sonst erreicht das Handy die Tastatur nicht.

**Rückgängig machen:** `undo-console.ps1` als Administrator, aus demselben Ordner wie das Setup. Es entfernt Shell-Wert, Verknüpfung, Hintergrundaufnahme, Autologon samt gespeichertem Passwort, die URL-Freigabe des Kontos, die Firewall-Regel, die Einbindung in Equalizer APO und den Hintergrundmodus von Ratio VPN (`--hintergrund-entfernen`). Energieplan und Bluetooth-Energiesparen stellt es so her, wie das Setup sie vorfand; das Setup merkt sich beides unter `HKLM\SOFTWARE\RatioConsole`. Die Nutzungszeit von Windows Update bleibt. Das Konto bleibt bestehen; mit `-KontoLoeschen` werden Konto und Profil gelöscht. Andere Konten fasst das Skript nicht an.

## Bedienung

| Taste | Menü | Browser | Tastatur |
|---|---|---|---|
| Steuerkreuz / linker Stick | Fokus bewegen | Stick: Mauszeiger | Taste wählen |
| A | OK / Starten | Klick | Taste drücken |
| B | Zurück | Browser schließen (Tabs bleiben) | Tastatur schließen |
| X | Kontextblatt | Tastatur ein/aus | ⌫ |
| Y | Suchen | Suchfeld | Leertaste |
| + | Menü (Ein/Aus) | Tab-Liste | ↵ |
| − | ⓘ Infotext | neuer Tab | Ebene `?123` |
| L / R | Seite links/rechts | zurück / vor | Cursor |
| ZL / ZR | – | Rechtsklick / Klick | Umschalten / – |
| rechter Stick | – | scrollen | – |
| Home | Overlay | Overlay | Overlay |

- Die Tasten zählen nach Position, wie auf einem Switch-Controller: A rechts, B unten. „A/B tauschen“ in den Einstellungen nimmt die Xbox-Belegung.
- Mehrere Controller gehen gleichzeitig. Zwei Joy-Cons sind wahlweise ein Controller oder zwei Spieler.
- Läuft ein Spiel, reagiert die Konsole nur auf Home.
- Ohne Controller: Pfeiltasten, Enter oder Leertaste (A), Esc oder Rücktaste (B), F1 (−), F2 (X), F3 (Y), F10 (+), F11 (Home), Bild auf/ab (L/R).

## Einstellungen

Links stehen die Bereiche Ton, Bild, Controller, Netzwerk, VPN, Bibliothek und System, rechts ihre Zeilen. Rechts oder A wechselt in die Zeilen, B zurück zu den Bereichen, L/R springen zum vorigen oder nächsten Bereich. Bei `◀ Wert ▶` ändern links/rechts den Wert, ein Schalter wechselt mit A, `›` öffnet oder startet etwas. Steht ein ⓘ hinter der Bezeichnung, zeigt − die Erklärung.

- **Ton:** Ausgabegerät (wird Windows-Standard für alle Rollen), Lautstärke (A schaltet stumm), Lippensynchron-Verzögerung über Equalizer APO, Klänge der Oberfläche.
- **Bild:** Auflösung und Bildrate werden erst mit A angewendet. Danach fragt die Konsole „Behalten?“; ohne Antwort ist nach 15 Sekunden der alte Modus zurück. Gespeichert wird der neue Modus erst mit „Ja“.
- **Controller:** A/B tauschen, Joy-Cons zusammen oder getrennt, verbundene Controller mit Akkustand, neue Controller per Bluetooth koppeln (Y sucht neu).
- **Netzwerk:** WLANs in Reichweite; A verbindet, bei gesicherten Netzen nach dem Passwort. Ein leeres Passwort nimmt ein gespeichertes Profil.
- **VPN:** Land für Browser und obere Leiste, Status, Tunnel, IP und der Kill-Switch von Ratio VPN (Ausschalten nur nach Rückfrage).
- **Bibliothek:** Quellen an/aus, neu scannen, Spiel hinzufügen, SteamGridDB-Schlüssel, Pfade zu Ratio Launcher und Medienordner.
- **System:** Version und Updates, Desktop-Modus, Handy-Tastatur, Bildschirm aus nach 5 bis 60 Minuten oder nie, Steam beim Start.

## Bibliotheksquellen

Jede Quelle lässt sich in den Einstellungen abschalten. Die Konsole liest nur, sie ändert nichts an den Launchern.

| Quelle | Gelesen aus | Start |
|---|---|---|
| Steam | `HKCU\Software\Valve\Steam\SteamPath`, `steamapps\libraryfolders.vdf`, `appmanifest_*.acf` | `steam://rungameid/<id>` |
| Epic | `%ProgramData%\Epic\EpicGamesLauncher\Data\Manifests\*.item` | `com.epicgames.launcher://apps/…?action=launch&silent=true` |
| GOG | `HKLM\SOFTWARE\WOW6432Node\GOG.com\Games\<id>` | Programmdatei |
| EA app | Deinstallationseinträge von Electronic Arts, `__Installer\installerdata.xml` | `origin2://game/launch?offerIds=<id>`, sonst Programmdatei |
| Ubisoft Connect | `HKLM\SOFTWARE\WOW6432Node\Ubisoft\Launcher\Installs\<id>` | `uplay://launch/<id>/0` |
| Battle.net | Deinstallationseinträge von Blizzard Entertainment | `battlenet://<Code>` |
| Riot | `%ProgramData%\Riot Games\RiotClientInstalls.json`, `Metadata\*.live\*.product_settings.yaml` | `RiotClientServices.exe --launch-product=<produkt> --launch-patchline=live` |
| Xbox / Microsoft Store | installierte Pakete mit `MicrosoftGame.config`, App-ID aus `AppxManifest.xml` | `shell:AppsFolder\<Paketfamilie>!<AppId>` |
| Minecraft | Minecraft Launcher, Bedrock, Lunar Client, Ratio Launcher (Pfad in den Einstellungen) | Programmdatei |
| Moonlight | `Moonlight.exe`, falls installiert | Programmdatei |
| Manuell | `.exe` oder `.lnk` über die Dateiauswahl | Programmdatei |

Cover: eigenes Cover, sonst der Bild-Cache von Steam, sonst SteamGridDB (nur mit eigenem Schlüssel), sonst ein erzeugtes Cover. Die Pfade stammen aus öffentlichen Beschreibungen der Launcher; vor dem ersten Einsatz prüfen, ob alle Spiele auftauchen.

Nach dem Start sucht die Konsole Prozesse im Installationsordner des Spiels. Launcher bekommen 60 Sekunden Zeit, das Spiel zu starten. Läuft 5 Sekunden lang kein Prozess mehr, endet die Sitzung, die Spielzeit wird gespeichert und die Konsole kommt nach vorn.

## Browser und VPN

Der Browser (WebView2) geht nur über Ratio VPN ins Netz:

- In Ratio VPN muss **„Ratio Console erlauben“** eingeschaltet sein (`--hintergrund-einrichten` schaltet es ein). Die Konsole spricht über die Named Pipe `ratiovpn-control` mit Ratio VPN.
- Ratio VPN öffnet auf `127.0.0.1` einen SOCKS5-Proxy, der an ein Land gebunden ist. Der Browser startet mit `--proxy-server=socks5://127.0.0.1:<port>`, `--host-resolver-rules="MAP * ~NOTFOUND , EXCLUDE 127.0.0.1"` und `--force-webrtc-ip-handling-policy=disable_non_proxied_udp`.
- Namen löst der Proxy über den DNS-Server des Tunnels auf. Der Browser selbst fragt keinen DNS-Server.
- Ohne bestätigte Verbindung bleibt die Seite verborgen und die Sperre erscheint. Bricht die Verbindung ab, sperrt die Konsole in unter 2 Sekunden.
- Den Kill-Switch von Ratio VPN schaltet die Konsole nur nach einer Bestätigung.
- Solange „Ratio Console erlauben“ an ist, kann jedes Programm auf dem PC den Proxy nutzen. Auf dem Konsolen-PC ist das gewollt.

Die Update-Prüfung der Konsole fragt GitHub direkt, nicht über das VPN.

## Streaming

Kacheln für Netflix, Disney+, Prime Video, Joyn, ARD Mediathek, ZDFmediathek, YouTube und Spotify. Netflix und andere Dienste mit Kopierschutz laufen in Microsoft Edge im App-Modus mit eigenem Profil (`%LocalAppData%\RatioConsole\edge-profile`). Endet Edge, kommt die Konsole zurück. YouTube läuft als `youtube.com/tv` im eingebauten Browser; dort sendet das Steuerkreuz Pfeiltasten.

VPN lässt sich pro Kachel ein- und ausschalten. Standard: nur YouTube mit VPN, weil die anderen Dienste VPN-Adressen oft sperren.

## Handy-Tastatur

Längere Texte lassen sich auf dem Handy tippen. In den Einstellungen einschalten; die Konsole zeigt dann einen QR-Code mit Adresse und sechsstelligem Einmal-Code.

- Die Konsole hört auf Port 47800 und nimmt nur Anfragen aus privaten Adressbereichen an. Ausgeschaltet läuft kein Port.
- Nach der Kopplung gilt ein zufälliges Sitzungs-Token für 12 Stunden.
- Höchstens 2000 Zeichen pro Nachricht und 20 Anfragen pro Sekunde.

## Updates

- Releases der Konsole tragen das Tag `console-v<Version>` und werden **nicht** als „latest“ markiert, sonst fände das Update von Ratio VPN keine Version mehr. Die Konsole liest die Release-Liste und nimmt das neueste `console-v…`, Entwürfe und Vorabversionen zählen nicht.
- Ein Release enthält `RatioConsole-win-x64.zip` (Inhalt von `publish\`), `console-latest.json` mit Version, Dateiname und SHA-256 des Zips und `console-latest.json.sig`. Signiert wird mit dem Update-Schlüssel von Ratio VPN (ECDSA P-256).
- Die Konsole prüft kurz nach dem Start, falls in den Einstellungen eingeschaltet. Geladen wird erst auf Wunsch unter Einstellungen → System, und nur mit gültiger Signatur. Ohne Signatur steht dort nur „Update verfügbar“.
- Geladene Updates liegen in `updates\<Version>\`. Der Wächter prüft den SHA-256 beim nächsten Anmelden erneut, entpackt neben den Programmordner und tauscht die Dateien. Geht dabei etwas schief, baut er alles zurück und die alte Version startet. Setup-Skripte und `Autologon64.exe` aus dem Paket übernimmt er nicht.
- Die alte Version bleibt in `Programs\RatioConsole.old`, bis die neue einmal zwei Minuten am Stück lief. Endet die neue dreimal kurz nach dem Start, holt der Wächter die alte zurück.
- Lässt sich beim Zurückbauen ein Eintrag nicht verschieben, tauscht der Wächter nichts mehr und schreibt „Rückbau unvollständig“ ins Protokoll. Dann `setup-console.ps1` erneut ausführen.
- Ohne Netz oder bei einem Ratenlimit von GitHub bleibt es still; der Grund steht in `logs\konsole.log`.
- Repo und Tag-Präfix stehen in `settings.json` (`system.updateRepository`, `system.updateTagPrefix`).

### Release veröffentlichen

Für die Konsole gibt es keinen Release-Workflow; ein Release entsteht von Hand unter Windows, im Ordner `console\`:

1. Mit Version bauen: `build.bat 0.2.0`. Ohne Version trägt das Programm `0.1.0` aus `Directory.Build.props`, und die Konsole böte dasselbe Update immer wieder an.
2. Paket und Manifest in PowerShell schreiben (Version wie in Schritt 1):

   ```
   Compress-Archive -Path publish\* -DestinationPath RatioConsole-win-x64.zip
   $sha = (Get-FileHash RatioConsole-win-x64.zip -Algorithm SHA256).Hash.ToLowerInvariant()
   [IO.File]::WriteAllText("$PWD\console-latest.json", '{ "version": "0.2.0", "zip": "RatioConsole-win-x64.zip", "sha256": "' + $sha + '" }')
   ```

   Das Paket muss aus `build.bat` stammen, denn nur das bringt die .NET-Laufzeit mit. Das CI-Artefakt `RatioConsole-ci-framework-dependent` läuft nur mit installierter Laufzeit und taugt nicht als Release.
3. Mit dem Update-Schlüssel von Ratio VPN signieren (siehe `docs/RELEASE.md`). Das Werkzeug prüft die Signatur gegen den öffentlichen Schlüssel, den Konsole und Ratio VPN eingebaut haben:

   ```
   $env:UPDATE_SIGNING_KEY = Read-Host 'Privater Update-Schlüssel'
   dotnet run --project ..\tools\RatioVPN.ReleaseTool -- sign console-latest.json
   Remove-Item Env:UPDATE_SIGNING_KEY
   ```

4. Auf GitHub ein Release mit dem Tag `console-v0.2.0` anlegen, „Set as the latest release“ ausschalten, nicht als Vorabversion markieren und `RatioConsole-win-x64.zip`, `console-latest.json` und `console-latest.json.sig` anhängen.

## Wächter

`RatioConsole.Watchdog.exe` ist die Shell des Kontos und hat kein Fenster.

- Beim Anmelden spielt er ein geladenes Update ein.
- Er startet Steam mit `-silent` (abschaltbar) und die Autostart-Programme aus den Einstellungen, weil es ohne Explorer keinen Autostart gibt.
- Er startet die Konsole und nach jedem Ende eine Sekunde später neu. Endet sie mehr als fünfmal in zwei Minuten, wartet er 30 Sekunden.
- Läuft schon eine Konsole, etwa über die Verknüpfung im Desktop-Modus gestartet, übernimmt er sie, statt eine zweite zu starten.
- Lässt sich die Konsole dreimal in Folge nicht starten oder endet sie dreimal in den ersten zehn Sekunden, holt er nach einem Update die alte Version zurück. Sonst öffnet er einmal den Explorer mit Taskleiste und Startmenü, damit der PC bedienbar bleibt.
- Endet die Konsole mitten im Wechsel in den Desktop-Modus, stellt er den Shell-Wert wieder auf sich.
- Beim Abmelden und Herunterfahren startet er nichts mehr neu.
- Protokoll: `logs\waechter.log`.

## Dateien

| Ort | Inhalt |
|---|---|
| `%LocalAppData%\Programs\RatioConsole` | Programm (Konto „Konsole“) |
| `%LocalAppData%\RatioConsole\settings.json` | Einstellungen |
| `%LocalAppData%\RatioConsole\library.json` | Favoriten, Spielzeit, zuletzt gespielt, ausgeblendet, Party, eigene Cover |
| `%LocalAppData%\RatioConsole\secrets.json` | SteamGridDB-Schlüssel |
| `%LocalAppData%\RatioConsole\covers\` | geladene Cover |
| `%LocalAppData%\RatioConsole\logs\` | `konsole.log`, `waechter.log` (je ab 1 MB rotiert) |
| `%LocalAppData%\RatioConsole\webview\`, `edge-profile\` | Profile von Browser und Edge |
| `%LocalAppData%\RatioConsole\updates\` | geladene Updates |
| `%ProgramData%\RatioConsole\setup.log` | Protokoll von Setup und Undo |
| `HKLM\SOFTWARE\RatioConsole` | Was das Setup an Energieplan und Bluetooth vorfand, für Undo |

Ist eine JSON-Datei beschädigt, startet die Konsole mit Standardwerten und hebt die Datei als `.bad` auf.

## Grenzen

- **Adminabfragen (UAC)** erscheinen auf dem sicheren Desktop. Dort hilft keine Bildschirmtastatur und kein Controller. Launcher-Updates, Spielinstallationen und Anti-Cheat-Dienste können eine auslösen; dann eine echte Tastatur nehmen oder im Admin-Konto installieren. Die Konsole zeigt einen Hinweis, solange eine Abfrage offen ist.
- **Launcher-Anmeldungen** gelten pro Windows-Konto. Jeden Launcher einmal im Konto „Konsole“ über den Desktop-Modus anmelden.
- **Exklusives Vollbild:** Home holt die Konsole nach vorn, das Spiel geht dafür kurz in den Hintergrund.
- **Hintergrundmodus von Ratio VPN:** Er läuft als SYSTEM und sieht die Fenster des Kontos „Konsole“ nicht. Programmregeln, Automatik-Regeln ohne Fenstertitel, Länderwahl, DNS und IP-Prüfung gelten; Regeln mit Fenstertitel und Fenster-Regeln nicht.
- **Controller in Spielen** laufen über Steam Input oder das Spiel selbst. Die Konsole emuliert keinen Controller.
- **Equalizer APO:** Darf ein Standardkonto den Config-Ordner von Equalizer APO ändern (das Setup warnt dann), kann jedes Programm dort Befehle eintragen, die der Audiodienst ausführt, auch Plugins. Das liegt an der Installation von Equalizer APO, nicht an der Konsole.
- **Bildschirm im Spiel:** Windows schaltet den Bildschirm im Netzbetrieb nicht mehr selbst ab. Bleibt ein Spiel oder Video pausiert stehen, bleibt der Bildschirm an.

## Fehlerbehebung

| Problem | Lösung |
|---|---|
| Nach der Anmeldung bleibt der Bildschirm schwarz | Strg+Alt+Entf → Task-Manager → „Neuen Task ausführen“ → `explorer.exe`. Das öffnet nur ein Ordnerfenster ohne Taskleiste, reicht aber für `logs\waechter.log`. Steht dort „Rückbau unvollständig“, `setup-console.ps1` erneut ausführen. |
| Die Konsole startet immer wieder neu | `logs\konsole.log` nennt den Absturz, `logs\waechter.log` den Exit-Code. |
| Windows startet im Desktop statt in der Konsole | `setup-console.ps1` erneut ausführen; es trägt den Wächter wieder als Shell ein. |
| Browser bleibt gesperrt | Läuft Ratio VPN? Ist „Ratio Console erlauben“ an? Gibt es eine Verbindung im gewählten Land? |
| Handy erreicht die Tastatur nicht | Handy im selben Netz? Netzwerk in Windows als privat eingestuft? Handy-Tastatur in den Einstellungen an? |
| „Update ist nicht signiert“ | Dem Release fehlt eine gültige Signatur. Die Konsole installiert es nicht. |
| Ton läuft dem Bild hinterher | Equalizer APO installieren, Verzögerung unter Einstellungen → Ton setzen, dann `setup-console.ps1` erneut ausführen. |
| „Kein Zugriff auf WLAN“ | Windows lässt Desktop-Apps nur mit Standortzugriff nach WLANs suchen: im Desktop-Modus unter Datenschutz und Sicherheit → Standort den Standortdienst und den Zugriff für Desktop-Apps einschalten. |
| Nach einem neuen Bildmodus bleibt der Beamer schwarz | Nichts drücken: nach 15 Sekunden kommt der alte Modus zurück. |
| Ein Spiel fehlt in der Bibliothek | Quelle in den Einstellungen an? Sonst über „Spiel hinzufügen“ manuell eintragen. |

## Projektaufbau

```
console/
  build.bat                      veröffentlicht nach console\publish
  src/RatioConsole.Core/         plattformunabhängiger Kern, unter Linux testbar
    Input/  Navigation/          Tastenbelegung, Wiederholung, räumliche Navigation
    Audio/  Display/  Power/     Lautstärke, Equalizer-APO-Datei, Bildschirmmodi, Bildschirm aus
    Library/  Settings/          Spiele, Einstellungen, atomares Speichern
    Updates/  Watchdog/          Release-Liste, Signatur, Update einspielen, Neustart-Regel
  src/RatioConsole.App/          WPF-Oberfläche und Windows-Anbindung
    Shell/  Pages/  Controls/    Fenster, Seiten, Steuerelemente
    Overlay/  Services/          Home-Overlay, Dienste mit Demo-Varianten
    Windows/                     Win32-Aufrufe
  src/RatioConsole.Watchdog/     Wächter und Shell, ohne Fenster
  tests/RatioConsole.Tests/      xUnit, Beispieldateien unter Samples/
  tools/RatioConsole.Preview/    rendert die Bildschirme mit Demo-Daten als PNG
  setup/                         setup-console.ps1, undo-console.ps1
```

## Tests

```
dotnet test console/tests/RatioConsole.Tests
```

Die Tests laufen auch unter Linux. Die Vorschau rendert alle Bildschirme mit Demo-Daten:

```
RatioConsole.Preview.exe <Ausgabeordner> [Szene]
```

Die CI baut unter Linux und Windows, prüft die Setup-Skripte mit dem Parser von Windows PowerShell und lädt die Vorschaubilder als Artefakt `console-vorschau` hoch.
