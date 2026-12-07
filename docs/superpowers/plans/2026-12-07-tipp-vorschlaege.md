# Länder-Tipps von selbst vorschlagen (Variante B) – Umsetzungsplan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Die App erkennt aus den DNS-Ereignissen von Windows, welches Programm welche Seite aufruft, und schlägt den
passenden Länder-Tipp mit einem Klick vor (Karte im Cockpit und auf „Länder-Tipps“, dazu eine Meldung im Infobereich).

**Architecture:** Eine Windows-Klasse `DnsQueryWatcher` liest per ETW die Anfragen (PID, Name) und gibt sie über
`IDnsQuerySource` an den Kern. `TipSuggester` (Kern, unter Linux testbar) gleicht sie mit den Auslösern in `tips.json`
ab, prüft Ausgangsland, Grenzen und Ausschlüsse und liefert Karten und Meldungen. Die App zeigt die Karten an und
setzt einen Vorschlag über `VpnController.AssignProgramCountry`/`AssignProgram` um.

**Tech Stack:** C#/.NET 8, WPF, P/Invoke (advapi32 ETW), eigener Test-Runner (`tests/RatioVPN.Tests`).

**Spec:** `docs/superpowers/specs/2026-12-07-tipp-vorschlaege-design.md`

## Global Constraints

- Keine fremden Bibliotheken (Weg 1). ETW nur per P/Invoke.
- Kein Mitlesen von DNS-Paketen; einzige Quelle sind die ETW-Ereignisse (Anbieter `{1C95126E-7EEA-49A9-A3FE-A378B03DDB4D}`, Ereignis 3006, Sitzung `RatioVPN-DnsWatch`).
- Aufgerufene Namen nur im Speicher; nichts davon in Protokoll, Einstellungen oder Netz. Gespeichert werden nur `Enabled` und `DismissedTips`.
- Alle sichtbaren Texte über `L.T` mit Schlüsseln in `texts-de.json` und `texts-en.json` (gleiche Schlüssel und Platzhalter; Datei sortiert, 2 Leerzeichen, `ensure_ascii` aus, Zeilenende am Schluss).
- Höchstens 1 Meldung pro Tipp und Tag (Ortszeit), höchstens 3 Karten, neueste zuerst.
- Heimatland = `RegionInfo.CurrentRegion.TwoLetterISOName`.
- Commits als ratioAI, ohne Zusatzzeilen.

## Review Focus

1. **Viele Anfragen in kurzer Zeit** (Browser lädt 80 Namen pro Seite): Warteschlange auf 512 begrenzt, gleiche (PID, Name) innerhalb von 5 s nur einmal. Test in Task 3: 600 Ereignisse → höchstens 512 verarbeitet, kein Fehler.
2. **Großschreibung und abschließender Punkt** (`WWW.Lufthansa.COM.`): Treffer trotzdem. Test in Task 1.
3. **Programm mit Länderwahl, Land noch nicht bestätigt** (Regel `"!"` mit `Country`): Ausgangsland ist das gewählte Land, kein „blockiert → still“. Test in Task 3.
4. **Vorschlag umgesetzt, gleicher Browser ruft danach paypal.com auf**: kein Gegenvorschlag am selben Tag. Test in Task 3.
5. **ETW nicht verfügbar** (keine Rechte, Sitzung hängt): Vorschläge still aus, App läuft weiter, Grund im Protokoll. `DnsQueryWatcher.Start()` gibt die Fehlermeldung zurück, statt zu werfen (Task 4; nur unter Windows prüfbar, im Review lesen).

---

### Task 1: Auslöser in `tips.json`

**Files:**
- Modify: `src/RatioVPN.Core/Countries/CountryTips.cs`, `src/RatioVPN.Core/Countries/tips.json`
- Test: `tests/RatioVPN.Tests/SuggestTests.cs` (neu, `static partial class SuggestTests` mit `CheckFn` wie `DnsTests`), Aufruf in `Program.cs` nach den Tipp-Tests

**Interfaces:**
- Produces:
  - `public enum TipAction { Abroad, Country, Home, Direct }`
  - `public sealed record TipTrigger(IReadOnlyList<string> Domains, TipAction Action)`
  - `CountryTip` bekommt den letzten optionalen Parameter `TipTrigger? Trigger = null`
  - `public static (CountryTip Tip, string Domain)? CountryTips.Match(string name)`: Domain = der getroffene Eintrag aus `domains`

- [ ] **Step 1: Tests schreiben** (`SuggestTests.Triggers`)
  - `Match("lufthansa.com")` und `Match("WWW.Lufthansa.COM.")` → Tipp `flug-verkaufsland`, Domain `lufthansa.com`
  - `Match("notlufthansa.com")` → null; `Match("lufthansa.com.evil.net")` → null
  - `Match("api.spotify.com")` → `spotify-wohnsitzland`, Aktion `Home`
  - Jeder Tipp mit Auslöser hat ≥1 Domain und eine gültige Aktion; kein Name kommt in zwei Tipps vor
  - Die zehn Tipps aus der Tabelle der Spec haben Auslöser mit der Aktion der Tabelle; YouTube-, WLAN-, Zensur-, Shop- und Anmelde-Tipps haben keinen
- [ ] **Step 2: Laufen lassen → Kompilierfehler (`Match` fehlt)**
- [ ] **Step 3: Umsetzen.** `Raw` bekommt `RawTrigger? Trigger { Domains, Action }`; Aktion als Text `abroad|country|home|direct` (unbekannt → kein Auslöser). Domains klein, ohne Punkt am Ende. `Match`: Name klein, Punkt am Ende weg, dann für jede Domain `name == d || name.EndsWith("." + d)`; Nachschlagetabelle einmal bauen. Auslöser in `tips.json` nach der Tabelle der Spec eintragen (Namen wie dort, `banking-unterwegs` mit paypal.com, sparkasse.de, comdirect.de, dkb.de, ing.de, n26.com).
- [ ] **Step 4: Alle Tests grün** — `dotnet run --project tests/RatioVPN.Tests` → `… 0 fehlgeschlagen`
- [ ] **Step 5: Commit** „Länder-Tipps: Auslöser (Seitennamen und Aktion) in tips.json“

### Task 2: Einstellungen

**Files:**
- Modify: `src/RatioVPN.Core/Settings/AppSettings.cs`
- Test: `tests/RatioVPN.Tests/SuggestTests.cs` (`SuggestTests.Settings`)

**Interfaces:**
- Produces: `public sealed class SuggestionSettings { public bool Enabled { get; set; } = true; public List<string> DismissedTips { get; set; } = new(); }`, `AppSettings.Suggestions` (nie null, Standard `new()`); Extras-Feld `Suggestions`.

- [ ] **Step 1: Tests** — Standard `Enabled == true`, leere Liste; `Enabled = false` und `DismissedTips = ["orf-on"]` überstehen Speichern/Laden; Wiederherstellung aus `settings.v2.json`, wenn die Hauptdatei von 1.0 stammt (Muster: DnsMode-Test in `DnsTests.Settings`); `"Suggestions": null` in der Datei → Standard.
- [ ] **Step 2: Rot**
- [ ] **Step 3: Umsetzen** wie `DnsMode`: Extras schreiben immer; beim Wiederherstellen übernehmen, wenn `s.Suggestions` noch Standard ist. Nach dem Laden `s.Suggestions ??= new()`.
- [ ] **Step 4: Grün**
- [ ] **Step 5: Commit** „Einstellungen: Tipp-Vorschläge (Schalter, weggeklickte Tipps)“

### Task 3: `TipSuggester` (Kern)

**Files:**
- Create: `src/RatioVPN.Core/Countries/TipSuggester.cs`
- Test: `tests/RatioVPN.Tests/SuggestTests.cs` (`SuggestTests.Suggester`; Aufbau wie die Länder-Tests in `Program.cs` ab Z. 840: `VpnController` mit `FakeLookup`, `FakeCapture`, `AutoPilot` mit fester Uhr, Tunnel mit `DetectedCountry` und `ap.Countries.Confirm`)

**Interfaces:**
- Consumes: `CountryTips.Match`, `TipAction`, `AppSettings.Suggestions`, `VpnController.AssignProgramCountry/AssignProgram/Settings/Tunnels`, `AutoPilot.Countries` (`EffectiveCountry`, `IsConfirmed`), `AutoPilot.Raise`.
- Produces:
  - `public interface IDnsQuerySource { event Action<int, string>? Query; }`
  - `public sealed record Suggestion(string TipId, string Title, string ExePath, string ProgramName, string Domain, TipAction Action, string? Country, DateTime Time)` (Country null bei Home/Direct)
  - `public sealed class TipSuggester` mit
    - `TipSuggester(VpnController c, AutoPilot ap, IProcessLookup lookup, IDnsQuerySource source, Func<DateTime> clock, string homeCountry, int ownPid)`
    - `IReadOnlyList<Suggestion> Step()`: verarbeitet die Warteschlange, gibt die **neu zu meldenden** Vorschläge zurück
    - `IReadOnlyList<Suggestion> Cards` (neueste zuerst, ≤3, ohne „Später“-Tipps von heute)
    - `event Action? CardsChanged`
    - `void Apply(Suggestion s)`, `void Later(string tipId)`, `void Dismiss(string tipId)`, `void ResetDismissed()`

- [ ] **Step 1: Tests** (Uhr `now`, Heimatland `DE`, Tunnel `co1` (CO, bestätigt), `gb1` (GB, bestätigt), `de1` (DE, bestätigt); `chrome.exe` PID 500)
  - Firefox direkt ruft `lufthansa.com` → Vorschlag `flug-verkaufsland`, Country `CO`, Meldung 1×; zweiter Aufruf → keine neue Meldung, eine Karte
  - Nächster Tag → wieder eine Meldung
  - Programm über `co1` (fester Tunnel) ruft `lufthansa.com` → Vorschlag `DE` (erstes Land mit Server ≠ CO)
  - Ohne Tunnel in CO/DE/AT → nichts (weder Karte noch Meldung)
  - `bbc.co.uk` direkt → Country `GB`; mit Länderwahl `GB` → still; Länderwahl `GB` mit Regel `"!"` (unbestätigt) → still
  - `netflix.com` direkt → still; über `gb1` → Vorschlag Direct
  - `spotify.com` über `gb1` → Home; über `de1` → still; direkt → still
  - Regel `"!"` ohne Land (blockiert) → still; fester Tunnel ohne bestätigtes Land → still
  - Ausschlüsse: eigene PID, PID 4, `C:\Windows\System32\svchost.exe`, PID ohne .exe, PID mit Fenster-Regel → still
  - Hauptschalter aus → still; `Dismiss("flug-verkaufsland")` → still und in `DismissedTips`; `ResetDismissed()` → wieder
  - `Later`: Karte weg, weitere Treffer heute zeigen sie nicht; morgen wieder
  - 4 verschiedene Tipps → 3 Karten, neueste zuerst; gleicher Tipp zweimal → ersetzt, nicht doppelt
  - `Apply` Abroad → `CountryFor(exe) == "CO"`; `Apply` Direct → keine Regel mehr; Karte weg; Ereignis „Tipp umgesetzt: …“ in `ap`-Verlauf; danach ruft dasselbe Programm `paypal.com` → still (bis morgen)
  - 600 Ereignisse auf einmal → kein Fehler, höchstens 512 verarbeitet; dieselbe (PID, Name) zweimal in 5 s → einmal geprüft
- [ ] **Step 2: Rot**
- [ ] **Step 3: Umsetzen.**
  - Ereignis (`Query`, beliebiger Thread) → `ConcurrentQueue`, verwerfen bei ≥512 Einträgen. Abschalten (Hauptschalter aus) → Ereignisse gar nicht erst einreihen.
  - Ausgangsland: Regel mit `Country` → das Land; Regel mit Tunnel-ID → `EffectiveCountry`, nur wenn `IsConfirmed`, sonst null; Regel `"!"` ohne Land → null; keine Regel oder `""` → Heimatland. „Über einen Tunnel“ = Regel mit Tunnel-ID oder mit Land.
  - Server im Land: irgendein Tunnel mit `EffectiveCountry == land` (wie `TipsViewModel.Refresh`).
  - Programmname: `DisplayName` der Regel, sonst Dateiname ohne Endung mit großem Anfangsbuchstaben.
  - Pro Tag (Ortszeit `DateOnly`) im Speicher: gemeldete Tipps, „Später“-Tipps, Programme mit umgesetztem Tipp.
  - `Apply`: Text `L.T("suggest.applied", …)` über `ap.Raise(…, important: false, AutoPilotEventKind.Info)`.
- [ ] **Step 4: Grün**
- [ ] **Step 5: Commit** „Länder-Tipps: Vorschläge aus aufgerufenen Seiten (Kern)“

### Task 4: ETW-Anbindung (Windows)

**Files:**
- Create: `src/RatioVPN.Core/Windows/DnsQueryWatcher.cs`, `src/RatioVPN.Core/Dns/DnsEventPayload.cs`
- Test: `tests/RatioVPN.Tests/SuggestTests.cs` (`SuggestTests.Payload`)

**Interfaces:**
- Produces:
  - `public static string? DnsEventPayload.ReadQueryName(ReadOnlySpan<byte> userData)`: erstes Feld UTF-16LE bis zur Null; null bei leer, ungerader Länge ohne Null oder >255 Zeichen
  - `public sealed class DnsQueryWatcher : IDnsQuerySource, IDisposable` mit `string? Start()` (null = läuft, sonst Fehlertext)

- [ ] **Step 1: Test** — Beispielblock `"lufthansa.com\0"` (UTF-16LE) + 8 Byte Folgedaten → `"lufthansa.com"`; leerer Block → null; Block ohne Null → null
- [ ] **Step 2: Rot**
- [ ] **Step 3: Umsetzen.** `ReadQueryName` wie oben. Watcher: `ControlTrace(STOP)` für eine liegengebliebene Sitzung, `StartTrace` (Echtzeit, `EVENT_TRACE_REAL_TIME_MODE`), `EnableTraceEx2` (Level 4, alle Schlüsselwörter), `OpenTrace` mit `PROCESS_TRACE_MODE_REAL_TIME | PROCESS_TRACE_MODE_EVENT_RECORD`, `ProcessTrace` in eigenem Hintergrund-Thread; im Rückruf nur Anbieter-GUID und `Id == 3006` prüfen, `ProcessId` aus dem Kopf, Name per `ReadQueryName`, dann `Query`. `Dispose` stoppt die Sitzung und schließt die Handles. Jeder Fehler → Rückgabetext, nie eine Ausnahme nach außen.
- [ ] **Step 4: Grün** (Linux-Tests); Windows-Teil kompiliert in CI
- [ ] **Step 5: Commit** „Länder-Tipps: DNS-Ereignisse von Windows lesen (ETW)“

### Task 5: App – Karten, Meldung, Einstellungen

**Files:**
- Modify: `src/RatioVPN.App/ViewModels/MainViewModel.cs` (Erzeugen, `Step` im Takt nach `Dns.Step()`, Karten-Sammlung), `src/RatioVPN.App/App.xaml.cs` (Watcher starten/stoppen, Meldung), `src/RatioVPN.App/TrayIcon.cs` (Klick auf Meldung), `src/RatioVPN.App/Pages/CockpitPage.xaml`, `src/RatioVPN.App/Pages/TipsPage.xaml`, `src/RatioVPN.App/Pages/SettingsPage.xaml`, neue Datei `src/RatioVPN.App/ViewModels/SuggestionItem.cs`, `src/RatioVPN.Core/L10n/texts-*.json`, `tools/RatioVPN.Preview/DemoData.cs`
- Test: L10n-Gleichheitstest läuft schon; dazu in `SuggestTests.Texts`: Meldungs- und Kartentexte für Abroad und Direct in DE und EN

**Interfaces:**
- Consumes: `TipSuggester`, `Suggestion`, `IDnsQuerySource`, `DnsQueryWatcher`.
- Produces:
  - `ShellOptions` bekommt `IDnsQuerySource? DnsQueries = null` (Preview/Tests: Fake; null → keine Vorschläge)
  - `MainViewModel.Suggestions` (`ObservableCollection<SuggestionItem>`), `HasSuggestions`, `SuggestionsEnabled` (Einstellung, speichert), `ResetDismissedTipsCommand`, `event Action<string, string>? SuggestionNotify`
  - `SuggestionItem`: `Title`, `Visits` („{Programm} ruft {domain} auf“), `Why` (gekürzt auf 160 Zeichen mit „…“), `ApplyLabel`, `ApplyCommand`, `LaterCommand`, `NeverCommand`
  - Statische Hilfen im Kern, damit testbar: `TipSuggester.NotifyTitle(Suggestion)`, `TipSuggester.NotifyText(Suggestion)`, `TipSuggester.ActionLabel(Suggestion)`
- L10n-Schlüssel (DE): `suggest.cardTitle` „Passt gerade zu dir“, `suggest.visits` „{0} ruft {1} auf“, `suggest.via` „{0} über {1}“, `suggest.direct` „{0} ohne VPN“, `suggest.later` „Später“, `suggest.never` „Nicht mehr zeigen“, `suggest.notifyTitle` „Tipp für {0}“, `suggest.notifyText` „{0} – {1}?“, `suggest.applied` „Tipp umgesetzt: {0}“, `settings.suggestTitle` „Tipp-Vorschläge“, `settings.suggestToggle` „Passende Länder-Tipps vorschlagen“, `settings.suggestPrivacy` „Ratio VPN vergleicht die Namen aufgerufener Seiten nur im Speicher mit den Tipps. Nichts wird gespeichert oder gesendet.“, `settings.suggestReset` „Weggeklickte Tipps wieder zeigen“, `settings.suggestUnavailable` „Vorschläge sind nicht verfügbar: {0}“ (EN entsprechend)

- [ ] **Step 1: Test `SuggestTests.Texts`** — DE: Titel „Tipp für lufthansa.com“, Text „Flüge über die Länderseite vergleichen – Chrome über 🇨🇴 Kolumbien?“; Direct: „… – Chrome ohne VPN?“; EN mit englischem Tipp-Titel
- [ ] **Step 2: Rot**
- [ ] **Step 3: Umsetzen.**
  - Meldung nur, wenn das Hauptfenster nicht aktiv ist (`!_window.IsActive`); Klick auf die Sprechblase → `ShowWindow()` und `CurrentPage = Page.Cockpit` (`TrayIcon.Notify(title, text, Action? onClick = null)` merkt sich den Klick für `BalloonTipClicked`).
  - Karten oben im Cockpit und oben auf „Länder-Tipps“ (gleiche `DataTemplate` als Ressource), Stil wie die bestehenden Karten.
  - Einstellungen: Karte nach der DNS-Karte mit Schalter, Datenschutzsatz und Knopf; bei Watcher-Fehler den Hinweis `settings.suggestUnavailable`.
  - Preview: Fake-Quelle mit einem Vorschlag, damit die Karte im Vorschaubild erscheint.
- [ ] **Step 4: Grün**, WPF-Typprüfung (`WpfCheck.csproj`) ohne neue Fehler
- [ ] **Step 5: Commit** „Länder-Tipps: Vorschlagskarten, Meldung und Schalter in der App“

### Task 6: Doku, Abschlussprüfung, PR

**Files:** `README.md` (Abschnitt „Länder-Tipps“: Vorschläge, Privatsphäre, Grenze Chrome/Edge mit eigenem Resolver und „Sicheres DNS“), `CHANGELOG.md` (DE- und EN-Zeile)

- [ ] **Step 1:** Texte schreiben
- [ ] **Step 2:** Gesamte Tests grün, Abschluss-Review des Zweigs, Funde mit Test beheben
- [ ] **Step 3:** Commit, Push, PR (nach PR #4 oder darauf aufbauend), CI grün
