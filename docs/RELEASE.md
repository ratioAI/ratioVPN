# Ein Release von Ratio VPN veröffentlichen

Ein Release entsteht durch einen Git-Tag. Der Workflow `.github/workflows/release.yml` baut, prüft und veröffentlicht
alles; von Hand lädst du nichts hoch.

## Einmalig einrichten

Diese Punkte kann nur der Inhaber des Repos erledigen. Solange der Update-Schlüssel (Punkt 2) fehlt, bricht der
Release-Workflow im Schritt „Voraussetzungen prüfen“ mit einer klaren Meldung ab.

1. **Spendenlink eintragen** (freiwillig, geht auch nach dem ersten Release)

   Ohne Spendenlink erscheint das Release trotzdem; dann fehlen der Knopf „Ratio VPN unterstützen“, das Abzeichen in
   der README und das Kästchen auf der letzten Installer-Seite. Der Link kommt mit dem nächsten Release nach.

   ```
   dotnet run --project tools/RatioVPN.ReleaseTool -- set-support https://ko-fi.com/DEINNAME
   ```

   Trägt die Adresse in `src/RatioVPN.Core/ProjectLinks.cs` und als Abzeichen in die README ein. Committen.
   Der Link erscheint danach an genau drei Stellen: Einstellungen → Über, README, letzte Installer-Seite (Kästchen aus).

2. **Update-Schlüssel erzeugen**

   ```
   dotnet run --project tools/RatioVPN.ReleaseTool -- keygen
   ```

   - Der **öffentliche** Schlüssel wird in `src/RatioVPN.Core/Update/UpdateKey.cs` eingetragen → committen.
   - Der **private** Schlüssel liegt in `update-signing-key.private.txt` (steht in `.gitignore`). Seinen Inhalt als
     GitHub-Secret **`UPDATE_SIGNING_KEY`** anlegen (*Settings → Secrets and variables → Actions → New repository
     secret*), zusätzlich offline sichern (Passwort-Manager) und die Datei danach löschen.
   - Der Schlüssel wird nie gewechselt. Mit einem neuen Schlüssel nehmen bereits installierte Apps keine Updates mehr
     an; Nutzer müssten einmal von Hand neu installieren.

3. **Zwei-Faktor-Anmeldung** für das GitHub-Konto einschalten (Voraussetzung für SignPath).

4. **Prüfen:** `dotnet run --project tools/RatioVPN.ReleaseTool -- check` meldet „Alles eingetragen.“ (ohne
   Spendenlink zusätzlich einen Hinweis).

## Release veröffentlichen

1. `CHANGELOG.md`: Abschnitt `## [X.Y.Z] – Datum` mit deutschen Punkten und `EN:`-Zeilen. Daraus entstehen die
   Update-Hinweise in der App.
2. `<Version>` in `src/RatioVPN.App/RatioVPN.App.csproj` und `src/RatioVPN.Core/RatioVPN.Core.csproj` anpassen (ohne
   Beta-Zusatz; den setzt der Workflow aus dem Tag).
3. `docs/TESTPLAN.md` in einer frischen VM durchgehen (Installer aus dem CI-Artefakt `RatioVPN-Setup-ci`).
4. Tag setzen und pushen:

   ```
   git tag v3.0.0-beta.1      # Beta → wird ein Pre-Release
   git tag v3.0.0             # fertige Version
   git push origin v3.0.0
   ```

Der Workflow: Tests → Voraussetzungen → App bauen (eigenständig, win-x64) → optional SignPath (exe) → Installer →
optional SignPath (Installer) → `latest.json` schreiben, mit `UPDATE_SIGNING_KEY` signieren und gegenprüfen →
GitHub Release mit `RatioVPN-Setup-X.Y.Z.exe`, `latest.json`, `latest.json.sig`, `SHA256SUMS.txt`.

Tags mit Bindestrich (`-beta.1`) werden als Pre-Release veröffentlicht. Die App bietet sie nur an, wenn in den
Einstellungen „Beta-Updates“ eingeschaltet ist.

## Wie das Update funktioniert

- Die App fragt `https://api.github.com/repos/ratioAI/ratioVPN/releases/latest` ab (mit Beta: die letzten 20 Releases).
- Ist die Version neuer, lädt sie `latest.json` und `latest.json.sig` aus dem Release und prüft die Signatur
  (ECDSA P-256 über die exakten Bytes) mit dem eingebauten öffentlichen Schlüssel.
- `latest.json`: `{ version, installer, sha256, notes_de, notes_en, minVersion }`. Die Version muss zum Tag passen.
- Erst nach Klick lädt die App den Installer, prüft den SHA-256 und – falls die laufende exe signiert ist – dass der
  Installer gültig und vom selben Herausgeber signiert ist. Dann startet sie den Installer und beendet sich.
- `minVersion` (optional, `--min` beim ReleaseTool): ältere Apps bekommen nur den Hinweis, von Hand zu laden.

Ein Release zurückziehen: im GitHub-Release als Entwurf markieren oder löschen. Apps, die es schon installiert haben,
bleiben auf der Version; ein Zurückstufen gibt es nicht – veröffentliche stattdessen eine höhere Version.

## Code-Signatur über die SignPath Foundation

Bis zur Zusage erscheinen Releases unsigniert; die Release-Notizen sagen das ausdrücklich und nennen den SHA-256.

1. Bewerben unter <https://signpath.org/apply>, sobald ein Release und dieser Workflow im Repo sind. Verlangt werden
   u. a. eine OSI-Lizenz (MIT), automatische Builds auf GitHub, Zwei-Faktor-Anmeldung und die Datei
   [`CODE_SIGNING_POLICY.md`](../CODE_SIGNING_POLICY.md).
2. Nach der Zusage in SignPath ein Projekt mit zwei Artefakt-Konfigurationen anlegen:
   - `app`: Zip-Archiv mit `RatioVPN.exe` (Authenticode),
   - `installer`: Zip-Archiv mit `RatioVPN-Setup-*.exe` (Authenticode).
   GitHub lädt Artefakte immer als Zip hoch, deshalb „Zip mit PE-Datei darin“.
3. Im Repo anlegen:
   - Secret `SIGNPATH_API_TOKEN`,
   - Variablen `SIGNPATH_ORGANIZATION_ID`, `SIGNPATH_PROJECT_SLUG`, `SIGNPATH_SIGNING_POLICY_SLUG`,
   - Variable `SIGNPATH_ENABLED` = `true`.
4. Ein Beta-Release taggen und prüfen: Eigenschaften des Installers → Digitale Signaturen → „SignPath Foundation“.

Die Schritte im Workflow sind nach der offiziellen Action `signpath/github-action-submit-signing-request` aufgebaut,
konnten aber ohne Zugang nicht ausgeführt werden. Beim ersten signierten Lauf die Ausgabeordner (`signed-app`,
`signed-installer`) prüfen und die Kopierschritte bei Bedarf anpassen.

Wichtig für Updates: Wechselt eine installierte **unsignierte** Version auf eine signierte, funktioniert das ohne
Zutun. Ab der ersten signierten Version nimmt die App nur noch Installer desselben Herausgebers an.
