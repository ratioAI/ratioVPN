# Changelog

Alle nennenswerten Änderungen an Ratio VPN. Versionen folgen [SemVer](https://semver.org/lang/de/).
Die Zeilen nach „EN:“ sind die englische Kurzfassung; beide erscheinen in der App als Update-Hinweis.

## [Unreleased]

- Anbindung von Ratio Console: Named Pipe `ratiovpn-control` für Status, Verbinden, einen Proxy je Land, Kill-Switch und Ereignisse. Sie wirkt nur mit dem neuen Schalter „Ratio Console erlauben“ (standardmäßig aus).
- Lokaler SOCKS5-Proxy auf 127.0.0.1, an ein Land gebunden: Namen über den DNS-Server des Tunnels, jede Verbindung über eine Port-Regel durch den Tunnel, ohne verbundenen Tunnel geht nichts hinaus. Fällt der Server aus, wechselt der Proxy innerhalb des Landes.
- Hintergrundmodus für den Konsolen-PC: `--hintergrund-einrichten` legt die Aufgabe „Ratio VPN Hintergrund“ an (als SYSTEM beim Systemstart, ohne Fenster), die Einstellungen liegen dann in `%ProgramData%\RatioVPN`. Die Oberfläche übernimmt beim Öffnen und gibt beim Schließen und Abmelden zurück; `--hintergrund-entfernen` macht alles rückgängig.
- Der Deinstaller entfernt auch die Aufgabe „Ratio VPN Hintergrund“; nach einem Update startet der Hintergrund wieder, auch wenn es abgebrochen wird.

EN: Ratio Console bridge: named pipe `ratiovpn-control` for status, connecting, a proxy per country, kill switch and events. It only works with the new switch “Allow Ratio Console” (off by default).
EN: Local SOCKS5 proxy on 127.0.0.1 bound to a country: names resolved through the tunnel's DNS server, every connection goes through the tunnel via a port rule, nothing leaves without a connected tunnel. If the server fails, the proxy switches within the country.
EN: Background mode for the console PC: `--hintergrund-einrichten` creates the task “Ratio VPN Hintergrund” (SYSTEM, at startup, no window) and moves the settings to `%ProgramData%\RatioVPN`. The UI takes over when opened and hands back when closed or on sign-out; `--hintergrund-entfernen` undoes everything.
EN: The uninstaller also removes the “Ratio VPN Hintergrund” task; after an update the background starts again, even if the update is cancelled.

### Details

- Im Hintergrundmodus greifen Fenster-Regeln und Automatik-Regeln mit Fenstertitel nicht: SYSTEM sieht die Fenster der angemeldeten Benutzer nicht. Blockaden der Automatik für solche Regeln bleiben dort, bis das Programm endet.
- Solange „Ratio Console erlauben“ an ist, kann jedes Programm eines angemeldeten Benutzers über die Pipe Verbindungen und Kill-Switch steuern, und jedes Programm auf dem PC kann einen geöffneten Proxy nutzen.
- Automatik, Länderwahl, DNS-Wahl und IP-Prüfung laufen jetzt in einem eigenen Takt ohne Fenster, den Oberfläche und Hintergrund gemeinsam nutzen.
- Das Protokoll der Pipe steht in `docs/console-bridge.md`.

## [3.0.0] – 2026-12-11

- Ratio VPN ist jetzt für alle da: kostenlos, alle Funktionen, kein Konto, keine Telemetrie.
- Installer mit sauberer Deinstallation; .NET muss nicht mehr installiert sein.
- Updates über GitHub Releases: signierte Update-Beschreibung, geprüfter Installer, nichts ohne Klick.
- Oberfläche auf Deutsch und Englisch.
- Ersteinrichtung beim ersten Start, Diagnose-Export, Absturzprotokoll mit Version.
- Abschnitt „Über“ mit Lizenzen.
- Länderwahl: ein Land statt eines Servers wählen (Programme und Automatik-Regeln); neue Seite „Länder-Tipps“ mit Quellen.
- Tipp-Vorschläge: ruft ein Programm eine passende Seite auf, schlägt Ratio VPN den Länder-Tipp mit einem Klick vor (höchstens einmal pro Tipp und Tag, abschaltbar; Namen bleiben nur im Speicher).
- DNS durch das VPN: Namensanfragen von Windows und von Browsern mit eigener Namensauflösung (Chrome, Edge) laufen durch einen verbundenen Tunnel; Programme mit VPN-Regel fragen über ihren eigenen Tunnel; lokale Namen bleiben direkt.

EN: Ratio VPN is now for everyone: free, all features, no account, no telemetry.
EN: Installer with clean uninstall; .NET no longer needs to be installed.
EN: Updates via GitHub Releases: signed update description, verified installer, nothing without a click.
EN: UI in English and German; first-run setup, diagnostics export, crash log with version.
EN: “About” section with licenses.
EN: Country selection: pick a country instead of a server (programs and autopilot rules); new “Country tips” page with sources.
EN: Tip suggestions: when a program opens a matching site, Ratio VPN suggests the country tip with one click (at most once per tip and day, can be turned off; names stay in memory only).
EN: DNS through the VPN: name lookups from Windows and from browsers with their own resolver (Chrome, Edge) go through a connected tunnel; programs with a VPN rule use their own tunnel; local names stay direct.

### Details

- Einstellungen von 2.0 werden vollständig übernommen (`settings.json`, `settings.v2.json`); der Autostart stellt sich auf die installierte Version um.
- Update-Prüfung beim Start und alle 24 Stunden, abschaltbar; Beta-Updates wahlweise. Offline oder GitHub-Ratenlimit führen zu keiner Meldung.
- Abgelehnt werden: manipuliertes `latest.json`, Installer mit falschem SHA-256, Downloads außerhalb des Repos und – bei signierter App – Installer eines anderen Herausgebers.
- Mindestversion: Windows 10 22H2 (Build 19045). Mica-Hintergrund weiterhin nur ab Windows 11 22H2.
- Im Produkt heißt es durchgehend „kompatibel mit WireGuard®“.
- Gebaut mit .NET 10; für .NET 8 gibt es seit November 2026 keine Sicherheitsupdates mehr.

## [2.0.0] – 2026-11-24

- **Cockpit**: Startseite mit Gesamtstatus und einer Live-Kachel je geschütztem Programm (Verbindung, Latenz, öffentliche IP, Laufzeit, Verkehrskurve) und den letzten Ereignissen.
- **Automatik für jedes Programm**: Regeln mit Programmdatei und/oder Fenstertitel; pro Regel wählbar, ob jede Kopie eine eigene oder alle Kopien eine gemeinsame Verbindung bekommen.
- **Schlauere Automatik**: erkennt Internet-Ausfälle, nutzt unzuverlässige Server als Reserve zuletzt, meldet Kicks und erkennt Verbindungen mit derselben öffentlichen IP.
- **Statistik**: Ausfälle pro Tag, Ranking der Verbindungen, Wechsel, Kicks und Datenmenge.
- **Schneller**: ohne Regeln wird nichts umgeleitet; Paketweg ohne Speicheranforderung pro Paket (≈ 60 % schneller).
- **Neue Oberfläche**: Navigation links, eigener Fensterrahmen, Mica ab Windows 11 22H2, Symbol im Infobereich mit Statusfarbe.

EN: Cockpit, autopilot rules for any program, statistics, faster packet path and a new UI.

## [1.0.0]

- Erste Version: Split-Tunneling pro Programm und pro Fenster mit eigener WireGuard-kompatibler Implementierung.

EN: First version.
