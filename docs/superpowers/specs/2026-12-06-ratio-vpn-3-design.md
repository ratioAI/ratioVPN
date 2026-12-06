# Ratio VPN 3.0 – Design

Stand: 06.12.2026 · Grundlage: `main` (Commit 4bef4da, Version 2.0.0) · Auftrag: „Ratio VPN 3.0 – kostenlos mit Ko-fi: Plan und Prompt“

## Absicht

Ratio VPN 3.0 wird für alle Windows-Nutzer veröffentlicht: komplett kostenlos, alle Funktionen für alle, Open Source
unter MIT. Unterstützung nur über freiwillige Ko-fi-Spenden. Version 2.0 ist technisch fertig; es fehlt alles rund um
die Auslieferung an Fremde: Installer, Updates, Signatur, Englisch, Härtung für fremde PCs, Doku.

## Entschieden (aus dem Auftrag, nicht verhandelbar)

1. Keine Lizenz, kein Konto, keine Telemetrie, kein eigener Server. Neu gesendet wird nur die Update-Prüfung.
2. Ko-fi an genau drei Stellen: Einstellungen → „Über“, README-Abzeichen, letzte Installer-Seite (Kästchen, Standard AUS).
   Nie Pop-ups, Start-Hinweise, Erinnerungen, Spender-Funktionen.
3. Updates über GitHub Releases dieses Repos, `latest.json` + `latest.json.sig` (ECDSA P-256), öffentlicher Schlüssel in
   der App, Download erst nach Klick, nie still.
4. Installer mit Inno Setup, App self-contained win-x64.
5. 2.0-Installationen (lose exe): Umstieg wie bisher (alte Instanz beenden, Einstellungen und Autostart übernehmen).
6. Signatur über SignPath Foundation, im Workflow über `SIGNPATH_ENABLED` schaltbar.
7. Nie „WireGuard“ als Namensbestandteil, nur „kompatibel mit WireGuard®“.

## Rahmenbedingungen

- Feste Regeln aus 2.0 gelten weiter: keine neuen NuGet-Pakete in Core/App/Tests, Tests nur mit temporären Pfaden,
  Einstellungen abwärtskompatibel (`settings.json`, `settings.v2.json` von 2.0 laden ohne Verlust), Testlauf endet mit
  „N bestanden, 0 fehlgeschlagen“.
- Die Arbeit entsteht in einer Linux-Sitzung ohne Windows. Folge: **alles Prüfbare liegt in `RatioVPN.Core`** (läuft und
  wird getestet unter Linux); die WPF-Schicht bleibt dünn und wird über GitHub Actions (Windows) gebaut. Was nur auf
  einem echten Windows prüfbar ist (Installer, UAC, SmartScreen, Treiber), steht in `docs/TESTPLAN.md`.
- Der private Update-Schlüssel entsteht **nicht** in dieser Sitzung. Bis der Nutzer ihn mit dem ReleaseTool erzeugt und
  den öffentlichen Teil eingetragen hat, ist die Update-Prüfung abgeschaltet („nicht eingerichtet“) und der
  Release-Workflow bricht mit klarer Meldung ab.
- Der Ko-fi-Link ist noch nicht bekannt (`[KOFI_URL]`). Er steht an **einer** Stelle im Code
  (`ProjectLinks.KofiUrl`); solange dort der Platzhalter steht, zeigt die App den Knopf nicht und der Release-Workflow
  bricht ab. Ein Test prüft, dass „ko-fi“ nur in den erlaubten Dateien vorkommt.

## Design

### A – Über und Ko-fi
- `Core/ProjectLinks.cs`: Repo-, Release-, Ko-fi-Adresse, `KofiConfigured`.
- Einstellungen: Karte „Über“ (Version, „kompatibel mit WireGuard®“, MIT, WinDivert LGPL v3, Knöpfe „Lizenzen anzeigen“,
  „Projektseite“, „Ratio VPN unterstützen“). Lizenztexte liegen als `LICENSE.txt`, `LICENSE-WinDivert.txt` neben der exe
  (und im Installer) und werden mit dem Standardprogramm geöffnet.
- Preview: zusätzliche Bilder `about` (Einstellungen ans Ende gescrollt) und `welcome` (Ersteinrichtung), `--lang=en`.

### B – Updates und Installer
- `Core/Update/SemVer.cs`: Vergleich inkl. Vorabversionen (`3.0.0-beta.1 < 3.0.0-beta.2 < 3.0.0`).
- `Core/Update/UpdateManifest.cs`: `{ version, installer, sha256, notes_de, notes_en, minVersion }`, strenge Prüfung
  (Dateiname ohne Pfadanteile, 64 Hex-Zeichen).
- `Core/Update/UpdateSigner.cs`: ECDSA P-256/SHA-256 über die exakten Bytes; Signaturdatei = Base64 (IEEE-P1363).
- `Core/Update/UpdateService.cs`: `CheckAsync` (GitHub-API → Release → `latest.json`+`.sig` laden, prüfen, vergleichen),
  `DownloadAsync` (Installer laden, SHA-256, Authenticode-Regel). HTTP hinter `IUpdateTransport`, damit Tests ohne Netz
  laufen. Ergebnisarten: `UpToDate`, `Available`, `NeedsManual` (unter `minVersion`), `Unavailable` (offline,
  Ratenlimit, nicht eingerichtet – **still**, nur Protokoll), `Rejected` (Signatur/Hash falsch – sichtbar gemeldet).
  Download-Adressen müssen unter `https://github.com/ratioAI/ratioVPN/releases/download/` liegen.
  Beta: aus → `releases/latest`; an → `releases?per_page=20`, höchste Version.
- Authenticode: `SignaturePolicy.Check(laufendeExe, installer)` – ist die laufende exe signiert, muss der Installer gültig
  und vom selben Herausgeber signiert sein. Windows-Teil (`WinVerifyTrust`) in `Core/Windows/Authenticode.cs`.
- App: Prüfung beim Start (nach 10 s) und alle 24 h; „Update verfügbar“ im Infobereich-Menü und als Karte in den
  Einstellungen; Klick lädt, prüft, startet den Installer und beendet die App. Schalter „Automatisch nach Updates suchen“
  und „Beta-Updates“.
- `installer/RatioVPN.iss`: Program Files\Ratio VPN, Startmenü, Aufgabe „Mit Windows starten“ (ruft
  `RatioVPN.exe --autostart=on`), letzte Seite mit „Ratio VPN starten“ und „Ko-fi-Seite öffnen“ (AUS). Deinstallation:
  App beenden (Exit-Ereignis, sonst taskkill), Autostart-Aufgabe und WinDivert-Dienst entfernen, Frage nach
  `%APPDATA%\RatioVPN`.
- `tools/RatioVPN.ReleaseTool`: `keygen`, `manifest`, `sign`, `verify`, `check` (Schlüssel und Ko-fi-Link eingetragen?).

### C – Release-Ablauf
- `.github/workflows/release.yml` bei Tag `v3.*`: testen, `check`, self-contained veröffentlichen, optional SignPath
  (exe), Installer bauen, optional SignPath (Installer), `latest.json` schreiben und signieren, `gh release create`
  (`-beta` → Pre-Release). `ci.yml` baut zusätzlich den unsignierten Installer und die Vorschaubilder als Artefakte.
- `docs/RELEASE.md`, `CODE_SIGNING_POLICY.md`.

### D – Englisch
- `Core/L10n`: `Texts.de.json`, `Texts.en.json` als eingebettete Ressourcen, `T.Get(key, args…)`. Sprache: Einstellung
  (`""` = Windows-Sprache; Deutsch bei `de*`, sonst Englisch). XAML über Markup-Erweiterung `{l:T key}`.
  Sprachwechsel wirkt nach Neustart (Hinweis in den Einstellungen) – kein Umbau aller Bindungen.
- Test: gleiche Schlüssel in beiden Sprachen, gleiche Platzhalter, kein leerer Text, jeder im Code/XAML benutzte
  Schlüssel existiert, keine unbenutzten Schlüssel.
- Zustände, die bisher über deutsche Texte verglichen wurden (Infobereich-Status), werden Aufzählungen.

### E – Härtung für fremde PCs
- Ersteinrichtung: Überlagerung beim ersten Start ohne Verbindungen (Schritte: WireGuard-Dateien importieren, erstes
  Programm zuweisen; DNS-Hinweis mit DoH-Tipp, Virenscanner-Hinweis). `Ui.FirstRunDone`; bestehende Nutzer sehen sie nie.
- „Diagnose exportieren“: `Core/Diagnostics/DiagnosticsExport.cs` → Zip mit `info.txt` (Version, Windows-Version,
  Sprache, Zähler) und den `*.log`-Dateien, in denen Webhook-Adressen und schlüsselartige Zeichenketten geschwärzt
  sind. Nie `settings*.json`, nie `.conf`.
- Absturzprotokoll `absturz.log` mit Version und Windows-Version (`CrashReport.Format`).
- Windows 10 22H2: Mica nur ab Build 22621 (besteht), Symbolschrift fällt auf Segoe MDL2 zurück (besteht); Mindest-
  version im Installer 10.0.19045.

### F – Doku
README (Deutsch, mit englischer Kurzfassung), `CHANGELOG.md`, `docs/TESTPLAN.md`, `docs/RELEASE.md`.

## Nicht Teil
Lizenzen, Bezahlung, Konten, eigener Server, Telemetrie, Obfuskierung, Kernel-Code, macOS/Linux.

## Fertig, wenn
Wie im Auftrag; zusätzlich: App, Preview und Installer bauen in GitHub Actions grün.
