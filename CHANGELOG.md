# Changelog

Alle nennenswerten Änderungen an Ratio VPN. Versionen folgen [SemVer](https://semver.org/lang/de/).
Die Zeilen nach „EN:“ sind die englische Kurzfassung; beide erscheinen in der App als Update-Hinweis.

## [3.0.0] – 2026-12-10

- Ratio VPN ist jetzt für alle da: kostenlos, alle Funktionen, kein Konto, keine Telemetrie.
- Installer mit sauberer Deinstallation; .NET muss nicht mehr installiert sein.
- Updates über GitHub Releases: signierte Update-Beschreibung, geprüfter Installer, nichts ohne Klick.
- Oberfläche auf Deutsch und Englisch.
- Ersteinrichtung beim ersten Start, Diagnose-Export, Absturzprotokoll mit Version.
- Abschnitt „Über“ mit Lizenzen und einem freiwilligen Link zum Unterstützen.
- Länderwahl: ein Land statt eines Servers wählen (Programme und Automatik-Regeln); neue Seite „Länder-Tipps“ mit Quellen.
- Tipp-Vorschläge: ruft ein Programm eine passende Seite auf, schlägt Ratio VPN den Länder-Tipp mit einem Klick vor (höchstens einmal pro Tipp und Tag, abschaltbar; Namen bleiben nur im Speicher).
- DNS durch das VPN: Namensanfragen von Windows und von Browsern mit eigener Namensauflösung (Chrome, Edge) laufen durch einen verbundenen Tunnel; Programme mit VPN-Regel fragen über ihren eigenen Tunnel; lokale Namen bleiben direkt.

EN: Ratio VPN is now for everyone: free, all features, no account, no telemetry.
EN: Installer with clean uninstall; .NET no longer needs to be installed.
EN: Updates via GitHub Releases: signed update description, verified installer, nothing without a click.
EN: UI in English and German; first-run setup, diagnostics export, crash log with version.
EN: “About” section with licenses and an optional link to support the project.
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
