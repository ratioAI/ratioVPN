<div align="center">

# Ratio VPN

**Split-Tunneling-VPN für Windows: pro Programm und sogar pro Fenster wählen, über welche VPN-Verbindung es ins Internet geht.**

[![CI](https://github.com/ratioAI/ratioVPN/actions/workflows/ci.yml/badge.svg)](https://github.com/ratioAI/ratioVPN/actions/workflows/ci.yml)
![.NET](https://img.shields.io/badge/.NET-8-512BD4?logo=dotnet&logoColor=white)
![C#](https://img.shields.io/badge/C%23-WPF-239120)
![Platform](https://img.shields.io/badge/platform-Windows%20x64-0078D6?logo=windows&logoColor=white)
![License](https://img.shields.io/badge/license-MIT-green)
<!-- SUPPORT-BADGE -->

**[⬇ Neueste Version herunterladen](https://github.com/ratioAI/ratioVPN/releases/latest)** · [English summary](#english-summary)

</div>

---

Ratio VPN ist **kostenlos und Open Source (MIT)**: alle Funktionen für alle, ohne Konto, ohne Lizenzschlüssel, ohne Telemetrie. Du entscheidest **pro Programm**, über welche VPN-Verbindung es ins Internet geht. Chrome kann über Frankfurt laufen, Discord über Amsterdam und alles andere direkt. Bis zu 10 Verbindungen (oder mehr) laufen gleichzeitig, jede mit eigener IP. Du brauchst dafür WireGuard-Dateien (`.conf`) eines VPN-Anbieters oder eines eigenen Servers.

## Installieren

1. Unter [Releases](https://github.com/ratioAI/ratioVPN/releases/latest) `RatioVPN-Setup-<Version>.exe` herunterladen und starten.
2. Beim ersten Start führt dich die Ersteinrichtung durch den Import deiner WireGuard-Dateien und die erste Zuweisung.

**Systemanforderungen:** Windows 10 22H2 oder Windows 11, 64 Bit (x64), Administratorrechte. .NET muss nicht installiert sein – es steckt im Programm.

**Updates:** Ratio VPN fragt beim Start und alle 24 Stunden bei GitHub nach einer neuen Version (abschaltbar). Geladen und installiert wird erst nach deinem Klick. Die Update-Beschreibung ist signiert, der Installer wird gegen seine Prüfsumme geprüft.

**Deinstallieren:** über *Apps & Features*. Dabei werden Autostart, die Aufgabe „Ratio VPN Hintergrund“ und der WinDivert-Dienst entfernt, und du wirst gefragt, ob deine Einstellungen gelöscht werden sollen.

## Bevor du installierst: zwei ehrliche Hinweise

- **DNS:** Ratio VPN leitet Namensanfragen durch einen verbundenen Tunnel, auch die von Browsern mit eigener Namensauflösung wie Chrome und Edge (siehe „DNS durch das VPN“ unten).
- **Manche Virenscanner schlagen an.** Ratio VPN leitet Pakete mit dem signierten Open-Source-Treiber [WinDivert](https://reqrypt.org/windivert.html) um. Weil auch Schadsoftware solche Treiber nutzen kann, stufen ihn einige Virenscanner vorsorglich als verdächtig ein. In dem Fall hilft eine Ausnahme für den Installationsordner.
- Solange ein Release noch nicht signiert ist, zeigt Windows SmartScreen „Unbekannter Herausgeber“. Das steht dann ausdrücklich in den Release-Notizen, zusammen mit dem SHA-256 des Installers.

## Was es kann

- **Regeln pro Programm und pro Fenster**: zwei Instanzen desselben Programms (z. B. zwei Java-Fenster) bekommen eigene Verbindungen.
- **Automatik**: Regeln mit Programmdatei und/oder Fenstertitel geben passenden Programmen automatisch eine Verbindung, wechseln bei Ausfall auf eine Reserve und blockieren, statt mit deiner echten IP zu verbinden.
- **Cockpit und Statistik**: Live-Kacheln je geschütztem Programm, Ausfälle, Wechsel, Kicks und Datenmenge.
- **Kill-Switch, IPv6-Leckschutz, MSS-Clamping**, Schlüssel DPAPI-verschlüsselt, Autostart ohne UAC-Abfrage.
- **Kompatibel mit WireGuard®** durch eine eigene Implementierung in C# ohne Fremdbibliotheken (Noise-IKpsk2, X25519, BLAKE2s, ChaCha20-Poly1305). Kein weiteres Programm und kein virtueller Netzwerkadapter nötig.
- **Deutsch und Englisch**, Auswahl nach Windows-Sprache oder in den Einstellungen.
- **Diagnose-Export** für Fehlermeldungen: ein Zip mit Protokollen, Version und Windows-Version – ohne Schlüssel und ohne Konfigurationsdateien.

## Länderwahl und Länder-Tipps

- **Land statt Server wählen**: In *Programme* gibt es neben den einzelnen Verbindungen auch Länder, z. B. „🇮🇳 Indien · 2 bereit“. Ratio VPN nimmt einen freien Server dieses Landes und wechselt bei einem Ausfall nur innerhalb des Landes. Ist keiner frei, wird das Programm blockiert (nur Heimnetz) – es läuft nie heimlich über ein anderes Land. Das funktioniert auch bei ausgeschalteter Automatik.
- **Automatik-Regeln mit Land**: Im Regel-Editor lässt sich festlegen, dass nur Server eines Landes vergeben werden. Laufende Kopien behalten ihren Server; ein Programm mit Länderwahl nimmt ihnen nie einen weg.
- **Land wird erkannt**: Die IP-Prüfung fragt `cloudflare.com/cdn-cgi/trace` durch den Tunnel ab und erhält IP und Land in einer Antwort. Verbindungen ohne bekanntes Land werden einmal kurz nacheinander verbunden, geprüft und wieder getrennt. Unter *Verbindungen* lässt sich das Land von Hand korrigieren.
- **Länder-Tipps**: Eine eigene Seite zeigt, wofür welches Land nützlich sein kann (Reisen, Einkaufen & Abos, Streaming & Medien, Freiheit & Zensur, Sicherheit unterwegs) – jeweils mit Begründung, Quelle, Prüfdatum und Warnhinweis, wo ein Dienst VPNs verbietet. Ein Klick auf ein Land schickt ein Programm darüber. Die Tipps liegen in der App und werden nicht aus dem Internet geladen.
- **Tipp-Vorschläge**: Ruft ein Programm eine passende Seite auf (z. B. Firefox `lufthansa.com`, Steam über einen Server im Ausland, Netflix über ein VPN), schlägt Ratio VPN den Tipp von selbst vor: als Karte „Passt gerade zu dir“ im Cockpit und auf „Länder-Tipps“ und, wenn das Fenster nicht aktiv ist, als Meldung im Infobereich. Ein Klick setzt die Länderwahl bzw. „ohne VPN“.
  - Vorgeschlagen wird nur, was etwas ändert, und nur ein Land, für das du einen Server hast. Für Programme ohne VPN gilt die Windows-Einstellung „Land oder Region“ als Heimatland.
  - Höchstens eine Meldung pro Tipp und Tag; „Später“ blendet die Karte für heute aus, „Nicht mehr zeigen“ dauerhaft. Abschaltbar unter Einstellungen → Tipp-Vorschläge.
  - Privatsphäre: Ratio VPN liest dafür die DNS-Ereignisse von Windows und vergleicht die Namen nur im Speicher mit den Tipps. Nichts davon wird gespeichert, protokolliert oder gesendet; gemerkt werden nur weggeklickte Tipps.
  - Grenze: Chrome und Edge lösen Namen meist selbst auf, ebenso jeder Browser mit „Sicheres DNS“ (DoH). Diese Aufrufe sieht Windows nicht, also gibt es dafür keine Vorschläge. Firefox ohne DoH, Steam, Spotify und die meisten anderen Programme sind sichtbar.

Was sich mit jeder Version geändert hat, steht im [CHANGELOG](CHANGELOG.md).

## Jarvis

[Jarvis](https://github.com/ratioAI/Jarvis) ist eine Konsolen-Oberfläche für einen eigenen Spiele-PC. Sein Browser geht nur über Ratio VPN ins Netz:

- **Was Ratio VPN dafür tut:** Jarvis steuert Ratio VPN über eine Named Pipe (`ratiovpn-control`). Er fragt Verbindungen und Status ab, verbindet einen Server eines Landes, schaltet den Kill-Switch und öffnet einen lokalen SOCKS5-Proxy auf `127.0.0.1`, der an ein Land gebunden ist. Der Proxy löst Namen über den DNS-Server des Tunnels auf und schickt jede Verbindung durch den Tunnel. Ist der Tunnel weg, geht nichts hinaus, auch ohne Kill-Switch. Fällt der Server aus, wechselt der Proxy auf einen anderen Server desselben Landes.
- **Einschalten:** Einstellungen → *Jarvis erlauben*. Ohne diesen Schalter beantwortet Ratio VPN nur die Begrüßung (`hello`) von Jarvis. Über die Pipe gehen nur Status, Verbinden, Proxy und Kill-Switch, nie Verbindungen importieren, löschen oder Regeln ändern. Die Pipe prüft nicht, welches Programm fragt: Das kann jedes Programm eines angemeldeten Benutzers.
- **Hintergrundmodus:** Auf dem Konsolen-PC ist „Konsole“ ein Standardkonto, Ratio VPN braucht aber Administratorrechte. `RatioVPN.exe --hintergrund-einrichten` (als Administrator, macht das Setup-Skript von Jarvis) kopiert deine Verbindungen und Regeln nach `%ProgramData%\RatioVPN` (nur SYSTEM und Administratoren, Schlüssel mit DPAPI im Maschinenbereich), schaltet *Jarvis erlauben* ein und legt die Aufgabe „Ratio VPN Hintergrund“ an. Ab dann startet Ratio VPN beim Systemstart als SYSTEM ohne Fenster. Ein offenes Ratio VPN beendet der Befehl vorher. Läuft er ein weiteres Mal, bleiben die Einstellungen in `%ProgramData%\RatioVPN`, denn dort steht alles, was du seitdem geändert hast. Öffnest du Ratio VPN, beendet sich der Hintergrund, die Oberfläche übernimmt mit denselben Einstellungen, und beim Schließen oder Abmelden startet sie den Hintergrund wieder. `--hintergrund-entfernen` löscht die Aufgabe, holt die Einstellungen in dein Profil zurück und stellt *Jarvis erlauben* wieder so wie vor der Einrichtung; der Deinstaller entfernt die Aufgabe ebenfalls. Protokoll des Hintergrunds: `%ProgramData%\RatioVPN\fehler.log`, nur für Administratoren lesbar. Öffne es aus einem Terminal als Administrator (`notepad %ProgramData%\RatioVPN\fehler.log`), nicht im Explorer: Dessen „Fortsetzen“ gibt deinem Konto dauerhaft Zugriff auf den Ordner, und dann nutzt Ratio VPN ihn nicht mehr. Die Oberfläche zeigt dann einen Hinweis; `--hintergrund-einrichten` noch einmal auszuführen behebt es.
- **Grenzen:**
  - Im Hintergrund sieht Ratio VPN die Fenster der angemeldeten Benutzer nicht. Dort gelten Programmregeln, Länderwahl, Automatik-Regeln ohne Fenstertitel, DNS und IP-Prüfung. Fenster-Regeln und Automatik-Regeln mit Fenstertitel greifen nur, solange die Oberfläche läuft. Hat die Automatik ein Programm einer solchen Regel blockiert, bleibt es im Hintergrund blockiert, bis es endet.
  - Solange *Jarvis erlauben* an ist, kann jedes Programm eines angemeldeten Benutzers über die Pipe Verbindungen und Kill-Switch steuern und Proxys öffnen, und jedes Programm auf diesem PC kann einen geöffneten Proxy nutzen. Auf dem Konsolen-PC ist das gewollt; auf einem gemeinsam genutzten PC lässt du den Schalter aus.
  - Der Proxy nimmt nur Server, deren Land in dieser Sitzung bestätigt ist. Nach dem Start dauert das einige Sekunden.
- Das Protokoll der Pipe steht in [docs/console-bridge.md](docs/console-bridge.md).

## So funktioniert es

```
Programm (z. B. Discord.exe)
   │  ausgehendes Paket
   ▼
WinDivert fängt TCP/UDP ab ──► Wem gehört der Port? (Windows-Verbindungstabelle → PID → .exe)
   │                                   │
   │ keine Regel                       │ Regel: "Discord → NL"
   ▼                                   ▼
normal ins Internet          Absenderadresse umschreiben, verschlüsseln (WireGuard)
                              und per UDP an den VPN-Server senden
                                       │
                              Antwort entschlüsseln, Adresse zurückübersetzen
                              und als eingehendes Paket an Discord zurückgeben
```

- **WireGuard läuft komplett in der App** (eigene Implementierung in C#: Noise-Handshake, ChaCha20-Poly1305, Rekeying, Keepalive). Dafür ist kein WireGuard-Programm und kein virtueller Netzwerkadapter nötig.
- **WinDivert** (signierter Treiber, liegt bei) leitet die Pakete um. Deshalb braucht die App Administratorrechte.
- Jede importierte `.conf`-Datei ist eine eigene Verbindung mit eigenem Server und damit eigener öffentlicher IP.

## VPN-Anbieter

Getestet mit **Proton VPN Plus**, das 10 gleichzeitige Verbindungen erlaubt. WireGuard-Dateien gibt es direkt im Konto:

1. Auf account.protonvpn.com anmelden → **Downloads** → **WireGuard-Konfiguration**.
2. Der Datei einen Namen geben (z. B. `DE-1`), Plattform **Windows** wählen, einen Server auswählen und **Create** → **Download** klicken.
3. Für 10 verschiedene Adressen 10 Dateien mit 10 verschiedenen Servern erzeugen. Proton erlaubt 10 gleichzeitige Verbindungen, also können bis zu 10 Dateien gleichzeitig aktiv sein.

Die App funktioniert genauso mit Mullvad, Surfshark, AirVPN oder einem eigenen WireGuard-Server.

## Aus dem Quellcode bauen

Voraussetzung: [.NET SDK 10](https://dotnet.microsoft.com/download/dotnet/10.0) oder neuer, Windows.

```
build.bat
```

Danach liegt alles in `publish-3.0\`: `RatioVPN.exe`, `WinDivert.dll`, `WinDivert64.sys` und die Lizenztexte. Die Dateien müssen zusammenbleiben. Alternativ öffnest du `RatioVPN.sln` in Visual Studio 2022 und startest `RatioVPN.App`. Den Installer baut `iscc installer\RatioVPN.iss` (Inno Setup 6); wie ein Release entsteht, steht in [docs/RELEASE.md](docs/RELEASE.md).

## Benutzung

1. Ratio VPN über das Startmenü starten und die UAC-Abfrage bestätigen.
2. **Verbindungen** → *WireGuard-Dateien importieren* (Mehrfachauswahl oder Drag & Drop). Ein Klick auf den Namen benennt eine Verbindung um.
3. **Programme**: Die Liste zeigt alle offenen Fenster. Im Auswahlfeld rechts wählst du die Verbindung – oder ein Land, dann sucht Ratio VPN selbst einen Server dort aus. Die Änderung wirkt sofort und bleibt gespeichert.
4. Mit *IP prüfen* siehst du die öffentliche IP einer Verbindung.
5. Programme ohne Fenster (z. B. Hintergrund-Clients) fügst du über *+ Programm hinzufügen* hinzu.

6. **Automatik**: Regeln für Programme, die automatisch eine Verbindung bekommen sollen (z. B. jedes Minecraft-Fenster eine eigene).
7. **Cockpit** und **Statistik** zeigen, was gerade läuft und wie zuverlässig die Verbindungen sind.

Einstellungen: Kill-Switch, DNS durch das VPN, Jarvis erlauben, Autostart mit Windows (über die Aufgabenplanung, ohne UAC), Weiterlaufen im Infobereich, Hinweise bei wichtigen Ereignissen, Updates, Sprache, Diagnose-Export.

## Wichtig zu wissen

- **DNS durch das VPN**: Windows fragt Seitennamen über einen Systemdienst ab, Chrome und Edge fragen oft selbst. Ratio VPN schickt beide Arten von Anfragen durch einen verbundenen Tunnel an dessen DNS-Server (ohne `DNS =` in der Datei: 1.1.1.1 durch den Tunnel). So sieht dein Internetanbieter nicht, welche Seiten du aufrufst, und DNS-Sperren greifen nicht.
  - Programme mit VPN-Regel, die selbst Namen auflösen, fragen über ihren eigenen Tunnel (und dessen DNS-Server). So passt die Antwort zum Land des Programms.
  - Das Cockpit zeigt, worüber DNS gerade läuft, z. B. „DNS: über wg-NL-12 (🇳🇱 Niederlande)“.
  - Prüfen kannst du es auf dnsleaktest.com: Dort sollte der DNS-Server des VPN-Anbieters stehen.
  - Lokale Namen (Router wie `fritz.box`, Drucker, Namen im Firmennetz samt Domäne und Suffix-Suchliste) bleiben direkt, ebenso Anfragen an den DNS-Server eines zweiten Adapters (z. B. Firmen-VPN).
  - Solange kein Programm eine VPN-Regel hat, fängt Ratio VPN nur DNS-Pakete ab; der übrige Verkehr läuft ungebremst.
  - Ist kein Tunnel verbunden oder antwortet sein DNS-Server nicht, läuft DNS wie gewohnt direkt.
  - Einstellbar unter Einstellungen: Automatisch, Aus oder ein bestimmter Tunnel. Nutzt du einen eigenen DNS-Filter im Heimnetz (z. B. Pi-hole), schalte es aus.
  - Nicht betroffen: verschlüsseltes DNS (DoH, z. B. „Sicheres DNS“ im Browser). Das kann dein Internetanbieter ohnehin nicht mitlesen.
- **Länderwahl nach dem Start**: Ein gemerktes Land gilt erst, wenn die IP-Prüfung es in dieser Sitzung bestätigt hat (Anbieter verlegen manchmal Server). Programme mit Länderwahl sind deshalb nach dem Start einige Sekunden blockiert („Indien wird geprüft …“). Von Hand gesetzte Länder gelten sofort.
- **IPv6** wird für zugewiesene Programme blockiert. Sie weichen dann auf IPv4 aus, und das läuft durch den Tunnel. So sickert keine echte Adresse durch.
- **Heimnetz** (192.168.x.x usw.) erreichen zugewiesene Programme weiter direkt.
- Beim Umstellen eines laufenden Programms brechen seine bestehenden Verbindungen einmal ab und bauen sich neu auf. Discord und Browser machen das automatisch.
- Manche Spiele mit Kernel-Anti-Cheat mögen Paket-Umleitung nicht. Weise diesen Spielen im Zweifel keine Verbindung zu.
- **Mehrere Fenster desselben Programms:** Läuft ein Programm mehrfach als eigener Prozess (z. B. zwei Minecraft-/Java-Instanzen, „Zulu Platform x64 Architecture“), zeigt die App unter dem Programm jedes Fenster einzeln. Dort wählst du pro Fenster eine eigene Verbindung, „Ohne VPN“ oder „Wie das Programm“. Diese Fenster-Regeln gelten, solange der Prozess läuft. Nach einem Neustart des Programms stellst du sie neu ein.
- Mehrere Fenster, die sich **einen** Prozess teilen (z. B. alle Chrome-Fenster), lassen sich technisch nicht trennen. Für zwei IPs im Browser nimmst du zwei Browser (z. B. Chrome und Firefox).
- Die Schlüssel liegen DPAPI-verschlüsselt in `%APPDATA%\RatioVPN\settings.json`. Fehlerprotokoll: `%APPDATA%\RatioVPN\fehler.log`, Abstürze: `absturz.log`.
- **Umstieg von 2.0:** Installer ausführen und Ratio VPN starten. Die neue Version beendet die alte, übernimmt alle Einstellungen und stellt den Autostart auf sich um. Die alte lose `RatioVPN.exe` kannst du danach löschen.

## Fehlerbehebung

| Meldung | Lösung |
|---|---|
| WinDivert-Treiber nicht gefunden | `WinDivert64.sys` muss neben der `.exe` liegen – Ratio VPN neu installieren |
| Zugriff verweigert | Als Administrator starten (passiert normalerweise automatisch) |
| Treiber blockiert | Antivirus-Ausnahme für den Ordner anlegen. Manche Virenscanner stufen WinDivert vorsorglich als verdächtig ein |
| Verbindung „Fehler“ / Handshake-Zeitüberschreitung | Server offline, Datei abgelaufen oder Gerätelimit beim Anbieter erreicht. Neue Datei erzeugen |
| Programm bekommt kein Internet | Kill-Switch aktiv und Verbindung getrennt? Unter *Verbindungen* auf *Verbinden* klicken |

## Projektaufbau

```
src/RatioVPN.Core/      Plattformunabhängiger Kern
  Countries/            Ländertabelle, Cloudflare-Antwort, Land je Verbindung, Länder-Zuteiler, Länder-Tipps (tips.json)
  Crypto/               BLAKE2s, X25519, ChaCha20-Poly1305, XChaCha20 (ohne Fremdbibliotheken)
  WireGuard/            .conf-Parser, Noise-IKpsk2-Handshake, Tunnel (Timer, Rekey, Replay-Schutz)
  Net/                  IP/TCP/UDP: Prüfsummen, MSS-Clamping, Segmentierung großer Pakete
  Routing/              RoutingEngine: Programm → Tunnel, NAT hin und zurück, Kill-Switch, Port-Regeln
  Bridge/               Anbindung von Jarvis: Pipe-Protokoll, SOCKS5-Proxy, DNS durch den Tunnel
  Windows/              WinDivert-Anbindung, Port→Prozess-Zuordnung
  VpnController.cs      Verbindet alles, speichert Einstellungen
src/RatioVPN.App/       WPF-Oberfläche, Infobereich-Symbol, DPAPI, Autostart, Pipe, Hintergrundmodus
  Update/               Update-Prüfung über GitHub Releases, signiertes latest.json
  L10n/                 Texte Deutsch/Englisch
tests/RatioVPN.Tests/   Testläufer (Krypto-Vektoren, Pakete, Updates, End-to-End gegen echten WireGuard-Server)
tools/                  Vorschau-Werkzeug (PNG der Oberfläche), ReleaseTool (Schlüssel, latest.json)
installer/              Inno-Setup-Skript
lib/WinDivert/          WinDivert 2.2.2 (LGPL v3), x64
```

Tests ausführen: `dotnet run --project tests/RatioVPN.Tests` (mit einer `client.conf` als Argument zusätzlich End-to-End).

## Mitmachen und unterstützen

Fehler und Wünsche bitte als [Issue](https://github.com/ratioAI/ratioVPN/issues) melden – am besten mit dem Diagnose-Export aus den Einstellungen. Ratio VPN bleibt kostenlos; wer das Projekt freiwillig unterstützen möchte, findet den Link in der App unter *Einstellungen → Über*.

## English summary

Ratio VPN is a free, open-source (MIT) split-tunneling VPN client for Windows 10 22H2 / Windows 11 (x64). You choose **per program, and even per window**, which VPN connection it uses; everything else goes online directly. It is compatible with WireGuard® through its own C# implementation, so you only need the `.conf` files from your VPN provider or your own server. No account, no license key, no telemetry.

- **Install:** download `RatioVPN-Setup-<version>.exe` from [Releases](https://github.com/ratioAI/ratioVPN/releases/latest). The UI is available in English and German.
- **Know before you install:** DNS lookups made through the Windows system resolver do **not** go through the tunnel (enable DNS over HTTPS in your browser), and some antivirus products flag the WinDivert driver that Ratio VPN uses for packet redirection.
- **Updates:** the app asks GitHub for a newer release at startup and every 24 hours (can be turned off). Nothing is downloaded or installed without your click; the update description is signed and the installer is checked against its hash.
- **Jarvis:** with *Allow Jarvis* turned on, the [Jarvis](https://github.com/ratioAI/Jarvis) console UI controls Ratio VPN over a named pipe and routes its browser through a local SOCKS5 proxy bound to a country. `--hintergrund-einrichten` runs Ratio VPN as SYSTEM without a window at startup; window and title rules only apply while the UI is open. While the switch is on, any program of a signed-in user can control connections and the kill switch over the pipe, and any program on the PC can use an open proxy.

---
WireGuard® ist eine eingetragene Marke von Jason A. Donenfeld; Ratio VPN ist ein unabhängiges Projekt und nicht mit dem WireGuard-Projekt verbunden. WinDivert © basil00, LGPL v3.
