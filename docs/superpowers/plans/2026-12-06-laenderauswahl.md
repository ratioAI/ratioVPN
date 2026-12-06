# Länderauswahl und Länder-Tipps – Umsetzungsplan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Programme und Automatik-Regeln können statt einer festen Verbindung ein Land wählen; die App erkennt das
Land jeder Verbindung selbst und zeigt eine Seite mit belegten Länder-Tipps.

**Architecture:** Neues Feld `Country` an Regeln; ein `CountryAssigner` löst es jeden Takt vor `AutoPilot.Step` in
einen konkreten Server (`TunnelId`) oder `"!"` auf – Routing bleibt unverändert. Ein `CountryBook` hält das
wirksame Land je Verbindung und ob es in dieser Sitzung bestätigt ist. Die IP-Prüfung fragt Cloudflare
`cdn-cgi/trace` (IP + Land). Tipps liegen als eingebettete `tips.json` in Core.

**Tech Stack:** C# / .NET 8, WPF (App), eigener Testläufer `tests/RatioVPN.Tests/Program.cs` (`Check(name, bool)`).

**Spec:** `docs/superpowers/specs/2026-12-06-laenderauswahl-design.md`

## Global Constraints

- Keine neuen NuGet-Abhängigkeiten.
- Tests nur mit temporären Einstellungsdateien (`Path.GetTempPath()`), nie `%APPDATA%`.
- Routing (`RoutingEngine`) sieht weiterhin nur konkrete Tunnel-IDs, `""` oder `"!"`.
- Nur **bestätigte** Länder (in dieser Sitzung geprüft) oder von Hand gesetzte zählen; nie aus dem Namen geraten.
- Kein Ausweichen auf ein anderes Land; kein Server → `"!"` (blockiert, nur Heimnetz).
- Der Zuteiler nimmt **nie** einen Server, den eine Fensterregel belegt (Automatik oder Nutzer).
- Regeln ohne Land verhalten sich exakt wie bisher; alle bestehenden Tests bleiben grün.
- Neue Felder überleben einen 1.0-Zwischenstart über `settings.v2.json`.
- Texte auf Deutsch, Stil wie bestehende Meldungen.
- Testlauf: `dotnet run --project tests/RatioVPN.Tests` → letzte Zeile meldet 0 Fehler, keine Zeile `FEHLER`.
- App-Build (Linux, nur Kompilieren): `dotnet build src/RatioVPN.App -p:EnableWindowsTargeting=true` ohne Fehler.

## Review Focus

1. Programm mit Land, App-Start: bis zur Bestätigung blockiert, nie kurz über einen unbestätigten Server
   → Test in Task 4 „blockiert bis zur Bestätigung“.
2. Nutzer setzt Override auf ein Land, das die Erkennung widerlegt: Override gilt, kein Hin-und-Her
   → Test in Task 2.
3. Verbindung, die ein Land bedient, wird gelöscht oder deaktiviert: Regel wechselt im Land oder blockiert,
   zeigt nie auf eine gelöschte ID → Test in Task 4.
4. Nutzer wechselt bei einem Programm von Land zurück auf feste Verbindung / „Ohne VPN“: `Country` wird geleert,
   Zuteiler fasst die Regel nicht mehr an → Test in Task 4.
5. Defekte/abweichende Cloudflare-Antwort (HTML-Fehlerseite, leere Antwort, `loc=XX`): kein Land, kein Absturz
   → Test in Task 1.

---

### Task 1: Ländertabelle und Cloudflare-Antwort

**Files:**
- Create: `src/RatioVPN.Core/Countries/CountryNames.cs`
- Create: `src/RatioVPN.Core/Countries/CloudflareTrace.cs`
- Test: `tests/RatioVPN.Tests/Program.cs` (neuer Abschnitt `Console.WriteLine("Länder:")` vor „Autostart-Aufgabe“)

**Interfaces:**
- Produces:
  - `public static class CountryNames { static bool IsValid(string code); static string Name(string code); static string Flag(string code); static IReadOnlyList<string> All { get; } }`
    – Codes ISO-3166-1 alpha-2, Großbuchstaben; `Name` deutsch („IN“ → „Indien“), unbekannt → Code selbst;
    `Flag` = zwei Regional-Indicator-Zeichen (`0x1F1E6 + (c - 'A')`), ungültig → `""`.
  - `public sealed record PublicIpInfo(string Ip, string Country);` (Country `""` = unbekannt)
  - `public static class CloudflareTrace { const string Url = "https://www.cloudflare.com/cdn-cgi/trace"; static PublicIpInfo? Parse(string text); }`

- [ ] **Step 1: Tests schreiben**

```csharp
var t1 = CloudflareTrace.Parse("fl=1\nh=www.cloudflare.com\nip=103.1.2.3\nts=1\nloc=IN\ntls=TLSv1.3\n");
Check("Trace: IP und Land", t1 is { Ip: "103.1.2.3", Country: "IN" });
Check("Trace: loc=XX/T1 → Land unbekannt", CloudflareTrace.Parse("ip=1.2.3.4\nloc=XX")!.Country == "" && CloudflareTrace.Parse("ip=1.2.3.4\nloc=T1")!.Country == "");
Check("Trace: ohne loc → Land unbekannt", CloudflareTrace.Parse("ip=1.2.3.4")!.Country == "");
Check("Trace: ohne IP / HTML / leer → null", CloudflareTrace.Parse("loc=DE") == null && CloudflareTrace.Parse("<html>error</html>") == null && CloudflareTrace.Parse("") == null);
Check("Trace: \\r\\n und Kleinbuchstaben", CloudflareTrace.Parse("ip=1.2.3.4\r\nloc=de\r\n")!.Country == "DE");
Check("Trace: ungültige IP → null", CloudflareTrace.Parse("ip=keine-ip\nloc=DE") == null);
Check("Ländernamen und Flaggen", CountryNames.Name("IN") == "Indien" && CountryNames.Name("DE") == "Deutschland" && CountryNames.Flag("DE") == "🇩🇪" && CountryNames.Flag("??") == "" && !CountryNames.IsValid("XX"));
```

- [ ] **Step 2: Testlauf → schlägt fehl (Typen fehlen)**
- [ ] **Step 3: Implementieren.** `IsValid`: in der Tabelle enthalten (alle ISO-Länder mit deutschem Namen; `XX`, `T1` nicht). `Parse`: Zeilen `key=value`, IP mit `IPAddress.TryParse`, Land über `IsValid` nach `ToUpperInvariant`.
- [ ] **Step 4: Testlauf → grün**
- [ ] **Step 5: Commit** `feat: Ländertabelle und Auswertung der Cloudflare-Antwort`

### Task 2: Einstellungsfelder, CountryBook, Sicherung in settings.v2.json

**Files:**
- Modify: `src/RatioVPN.Core/Settings/AppSettings.cs` (TunnelEntry, RuleEntry, Extras)
- Modify: `src/RatioVPN.Core/Settings/AutoRules.cs` (AutoRuleEntry)
- Create: `src/RatioVPN.Core/Countries/CountryBook.cs`
- Test: `tests/RatioVPN.Tests/Program.cs` (Abschnitt „Länder:“)

**Interfaces:**
- Produces:
  - `TunnelEntry.DetectedCountry` (string, „“), `TunnelEntry.DetectedCountryAt` (DateTime?), `TunnelEntry.CountryOverride` (string, „“)
  - `RuleEntry.Country` (string, „“), `AutoRuleEntry.Country` (string, „“)
  - `public sealed class CountryBook(Func<AppSettings> settings)`:
    - `string EffectiveCountry(string tunnelId)` – Override, sonst DetectedCountry, sonst „“
    - `bool IsConfirmed(string tunnelId)` – Override gesetzt oder `Confirm` in dieser Sitzung
    - `bool IsUsable(string tunnelId, string country)` – `IsConfirmed && EffectiveCountry == country` (country nicht leer)
    - `bool Confirm(string tunnelId, string detected, DateTime at)` – speichert DetectedCountry/At, markiert bestätigt; `true`, wenn sich das erkannte Land gegenüber dem gespeicherten geändert hat (beide nicht leer)
    - `bool HasConflict(string tunnelId)` – Override und erkanntes Land gesetzt und verschieden
- Extras in `SettingsStore`: `Dictionary<string,string>? RuleCountries` (ExePath → Country), `Dictionary<string,TunnelCountry>? TunnelCountries` (Id → {Detected, At, Override}); beim Speichern geschrieben, beim Wiederherstellen nur eingesetzt, wo das Feld leer ist **und** die Regel bzw. der Tunnel noch existiert. Wiederherstellen läuft auch, wenn `AutoRules` nicht null ist, aber die Felder fehlen (1.0 hat gespeichert ⇒ `AutoRules == null` – bestehender Pfad genügt; dort ergänzen).

- [ ] **Step 1: Tests schreiben**

```csharp
// temporäre settings.json, Tunnel A (DetectedCountry "IN"), Tunnel B (Override "IN", erkannt "DE")
Check("Wirksames Land: Override vor Erkennung", book.EffectiveCountry(b) == "IN" && book.HasConflict(b));
Check("Gemerktes Land ist ohne Bestätigung nicht nutzbar", !book.IsUsable(a, "IN") && book.IsUsable(b, "IN"));
book.Confirm(a, "IN", now);
Check("Nach Bestätigung nutzbar", book.IsUsable(a, "IN"));
Check("Landwechsel wird erkannt", book.Confirm(a, "DE", now) && !book.IsUsable(a, "IN"));
Check("Unbekannt (\"\") nimmt nie teil", !book.Confirm(a, "", now) && !book.IsUsable(a, ""));
// 1.0-Zwischenstart: JSON ohne die neuen Felder und ohne AutoRules überschreiben, neu laden
Check("Länderfelder überleben 1.0-Zwischenstart", loaded.Rules[0].Country == "IN" && loaded.Tunnels.First(t => t.Id == b).CountryOverride == "IN" && loaded.Tunnels.First(t => t.Id == a).DetectedCountry == "DE");
```

- [ ] **Step 2: Testlauf → schlägt fehl**
- [ ] **Step 3: Implementieren** (Felder, `CountryBook` mit `HashSet<string>` der bestätigten IDs, Extras).
- [ ] **Step 4: Testlauf → grün (inkl. aller alten Tests)**
- [ ] **Step 5: Commit** `feat: Länderfelder in den Einstellungen, CountryBook`

### Task 3: IP-Prüfung liefert Land; Prüfreihenfolge; einmalige Erkennung unbekannter Verbindungen

**Files:**
- Modify: `src/RatioVPN.Core/VpnController.cs` (`CheckPublicIpAsync`, neue Methoden)
- Modify: `src/RatioVPN.Core/IpCheckScheduler.cs`
- Modify: `src/RatioVPN.Core/AutoPilot.cs` (`ReportPublicIp`, `Countries`-Eigenschaft, `Raise` → `internal`)
- Modify: `src/RatioVPN.App/ViewModels/MainViewModel.cs:410-418` (neue Signaturen)
- Test: `tests/RatioVPN.Tests/Program.cs` (bestehenden Abschnitt „Öffentliche IPs prüfen“ auf `PublicIpInfo` umstellen, neue Checks)

**Interfaces:**
- Consumes: `PublicIpInfo`, `CloudflareTrace`, `CountryBook`
- Produces:
  - `Task<PublicIpInfo> VpnController.CheckPublicIpAsync(string tunnelId, CancellationToken ct = default)` – curl-Aufruf auf `CloudflareTrace.Url`; Parse null → `InvalidOperationException("Keine Antwort über diese Verbindung.")`; Ausgabelängen-Grenze auf 2000 Zeichen anheben.
  - `AutoPilot.Countries` (`CountryBook`, im Konstruktor aus `() => _c.Settings` erzeugt)
  - `void AutoPilot.ReportPublicIp(string tunnelId, string ip, string country)` – wie bisher plus `Countries.Confirm`; bei Landwechsel wichtige Meldung `"{Name}: Land hat sich geändert ({alt} → {neu})"` (`AutoPilotEventKind.Info`); speichert.
  - `IpCheckScheduler`-Konstruktor: Prüffunktion `Func<string, CancellationToken, Task<PublicIpInfo>>`; neuer optionaler Parameter `Func<IReadOnlyCollection<string>>? wantedCountries` (Länder, die Regeln gerade wollen).
  - `Tick()`-Reihenfolge: zuerst verbundene Verbindungen, deren gemerktes/Override-Land in `wantedCountries()` liegt; dann übrige.
  - Einmalige Erkennung in `Tick()`: Gibt es eine aktivierte, **nicht laufende** Verbindung ohne bekanntes Land (`EffectiveCountry == ""`) und läuft gerade keine Erkennung, wird **genau eine** gestartet (`WgTunnel.Start()`), nach `Connected` geprüft und danach gestoppt, sofern `bool VpnController.IsTunnelInUse(string id)` (neu: in `Rules`/`WindowRules` referenziert) false ist und die Automatik nicht eingeschaltet ist. Fehlschlag/Zeitlimit 30 s → stoppen, `RetryAfter` gilt.

- [ ] **Step 1: Bestehende Tests auf `PublicIpInfo` umstellen; neue Tests**

```csharp
// FakeCheck liefert new PublicIpInfo("5.5.5.5", "IN") usw.
Check("Prüfung speichert erkanntes Land und bestätigt es", c.Settings.Tunnels.First(t => t.Id == t4[0].Id).DetectedCountry == "IN" && ap.Countries.IsConfirmed(t4[0].Id));
Check("Landwechsel wird gemeldet", events.Any(e => e.Important && e.Message.Contains("Land hat sich geändert")));
Check("Gewünschte Länder werden zuerst geprüft", firstChecked == tunnelMitLandIN); // maxParallel: 1, wantedCountries: ["IN"]
Check("Unbekannte, nicht laufende Verbindung wird einmal kurz verbunden und danach getrennt", detected.DetectedCountry == "NL" && !detectedTunnel.IsRunning);
Check("Immer nur eine Erkennung gleichzeitig", maxConcurrentDetections == 1);
Check("Benutzte Verbindung bleibt nach der Erkennung verbunden", usedTunnel.IsRunning);
```

- [ ] **Step 2: Testlauf → schlägt fehl**
- [ ] **Step 3: Implementieren** (Erkennung im Test: `ForceStateForTest(TunnelState.Connected)` nach `Start()` simulieren; Scheduler wartet über aufeinanderfolgende `Tick()`-Aufrufe, nicht blockierend).
- [ ] **Step 4: Testlauf → grün; App-Build grün**
- [ ] **Step 5: Commit** `feat: IP-Prüfung erkennt das Land der Verbindung`

### Task 4: CountryAssigner für Programm-Regeln

**Files:**
- Create: `src/RatioVPN.Core/Countries/CountryAssigner.cs`
- Modify: `src/RatioVPN.Core/VpnController.cs` (`AssignProgramCountry`, `SetProgramTunnelInternal`)
- Modify: `src/RatioVPN.App/ViewModels/MainViewModel.cs` (`RunAutoPilot`: `CountryAssigner.Step()` vor `AutoPilot.Step`)
- Test: `tests/RatioVPN.Tests/Program.cs` (neuer Abschnitt „Länderwahl für Programme:“)

**Interfaces:**
- Consumes: `AutoPilot.IsReady/IsFailed/InternetDown/FailuresLast24h/Countries`, `AutoPilot.Raise` (internal), `AutoPilot.FreshFor`
- Produces:
  - `void VpnController.AssignProgramCountry(string exePath, string displayName, string country)` – legt/ersetzt Regel mit `Country = country`, `TunnelId = "!"` (blockiert bis zur ersten Zuteilung). `AssignProgram(...)` (bestehend) setzt `Country = ""`.
  - `internal void VpnController.SetProgramTunnel(string exePath, string tunnelId)` – ändert nur `TunnelId` der vorhandenen Regel, startet den Tunnel wie `AssignProgram`, `ApplyRules`, speichert.
  - `public sealed class CountryAssigner(VpnController c, AutoPilot ap)` mit `void Step()` und `string? StatusFor(string exePath)` (z. B. `"über IN-1"`, `"Indien wird geprüft …"`, `"blockiert – kein Server in Indien frei (belegt von …)"`).
- Algorithmus je Regel mit `Country != ""` (Reihenfolge der Regeln stabil):
  1. `InternetDown` → nichts ändern.
  2. Aktueller Server behalten, wenn `Countries.IsUsable(cur, country)`, aktiviert, nicht `IsFailed`, nicht von einer Fensterregel belegt.
  3. Kandidaten: alle Tunnel mit `IsUsable(id, country)` und `IsReady(id)`, nicht von einer Fensterregel belegt (`Settings.WindowRules.Any(w => w.TunnelId == id)`; gleiche öffentliche IP zählt mit, wie `MarkUsed`). War der alte Server ausgefallen: nur `SinceLastReceive < AutoPilot.FreshFor`; keine frischen → alten behalten (Programm bleibt ohne Internet, keine echte IP).
  4. Reihenfolge: schon von einer anderen Länderregel desselben Landes genutzt zuerst, dann `FailuresLast24h` (0 / ≤2 / mehr), dann Name.
  5. Kein Kandidat → `"!"`. Bestätigte, aber nicht laufende Server des Landes werden gestartet.
  6. Meldungen nur bei Zustandswechsel (je ExePath merken): `"{Programm}: {Land} → {Server}"` (Assigned), `"{Programm}: {alt} ausgefallen → {neu} ({Land})"` (Switched, wichtig), `"{Programm}: kein Server in {Land} frei – blockiert"` (Blocked, wichtig; mit „belegt von …“, wenn Fensterregeln die Server halten).

- [ ] **Step 1: Tests schreiben** (Muster wie Abschnitt „Automatik (jedes Fenster …)“: drei importierte Tunnel IN-1, IN-2 (Land IN), DE-1 (DE), `ForceStateForTest`)

```csharp
c.AssignProgramCountry(@"C:\Chrome\chrome.exe", "Chrome", "IN");
assigner.Step();
Check("Blockiert bis zur Bestätigung in dieser Sitzung", c.TunnelFor(chrome) == "!");
ap.ReportPublicIp(in1.Id, "1.1.1.1", "IN"); ap.ReportPublicIp(in2.Id, "2.2.2.2", "IN"); ap.ReportPublicIp(de1.Id, "3.3.3.3", "DE");
assigner.Step();
Check("Programm bekommt Server des Landes", c.TunnelFor(chrome) == in1.Id);
c.AssignProgramCountry(@"C:\Firefox\firefox.exe", "Firefox", "IN"); assigner.Step();
Check("Zwei Programme gleichen Landes teilen sich einen Server", c.TunnelFor(firefox) == in1.Id);
Fail(in1); assigner.Step();
Check("Ausfall → Wechsel innerhalb des Landes", c.TunnelFor(chrome) == in2.Id && c.TunnelFor(firefox) == in2.Id);
Fail(in2); assigner.Step();
Check("Kein Ausweichen auf ein anderes Land", c.TunnelFor(chrome) != de1.Id);
Ready(in1); Ready(in2); c.AssignWindow(me, javaw, "Minecraft", in1.Id, auto: true); c.AssignWindow(other, javaw, "Minecraft", in2.Id, auto: true);
c.AssignProgramCountry(@"C:\Chrome\chrome.exe", "Chrome", "IN"); assigner.Step();
Check("Nimmt nie einen von Fenstern belegten Server → blockiert mit Hinweis", c.TunnelFor(chrome) == "!" && assigner.StatusFor(chrome)!.Contains("belegt"));
Check("Fensterregeln unverändert", c.WindowRuleFor(me) == in1.Id && c.WindowRuleFor(other) == in2.Id);
// Internet weg: alle Tunnel unresponsive → keine Änderung
Check("Keine Wechsel bei Internet weg", unchanged);
ap.ReportPublicIp(in1.Id, "1.1.1.1", "DE"); assigner.Step();
Check("Server wechselt das Land → Regel wird abgezogen", c.TunnelFor(chrome) != in1.Id);
c.RemoveTunnel(in2.Id); assigner.Step();
Check("Gelöschte Verbindung → nie auf gelöschte ID", c.TunnelFor(chrome) != in2.Id);
c.AssignProgram(chrome, "Chrome", de1.Id); assigner.Step();
Check("Zurück auf feste Verbindung → Land geleert, Zuteiler fasst nichts an", c.Settings.Rules.First(r => r.ExePath == chrome).Country == "" && c.TunnelFor(chrome) == de1.Id);
Check("Funktioniert bei ausgeschalteter Automatik", /* Settings.AutoPilot.Enabled = false; erneut zuteilen */ ok);
```

- [ ] **Step 2: Testlauf → schlägt fehl**
- [ ] **Step 3: Implementieren**
- [ ] **Step 4: Testlauf → grün**
- [ ] **Step 5: Commit** `feat: Länderwahl für Programme mit Wechsel innerhalb des Landes`

### Task 5: Automatik-Regeln mit Land

**Files:**
- Modify: `src/RatioVPN.Core/AutoPilot.cs:286-345` (Schritt 1 und Kandidaten in `Step`)
- Test: `tests/RatioVPN.Tests/Program.cs` (neuer Abschnitt „Automatik mit Land:“)

**Interfaces:**
- Consumes: `AutoRuleEntry.Country`, `Countries.IsUsable`
- Produces: keine neuen öffentlichen Namen. Für `Unit` mit `Rule.Country != ""`: Schritt 1 nur, wenn `Countries.IsUsable(Current, country)`; Kandidaten zusätzlich gefiltert; `anyStarting` nur über Tunnel des Landes; Blockade-Meldung `"{Label}: kein Server in {Land} frei – blockiert, bis einer frei wird"`.

- [ ] **Step 1: Tests schreiben**

```csharp
Check("Regel mit Land vergibt nur Server dieses Landes", new[] { r1, r2 }.All(id => id == in1.Id || id == in2.Id));
Check("Dritte Kopie, Land voll → blockiert statt anderes Land", c.WindowRuleFor(third) == "!");
rule.Country = "DE"; ap.Step(windows);
Check("Land der Regel geändert → neu zugeteilt", c.WindowRuleFor(me) == de1.Id);
Check("Unbestätigtes Land zählt nicht", /* frischer AutoPilot ohne ReportPublicIp */ c.WindowRuleFor(me) == "!");
```

- [ ] **Step 2: Testlauf → schlägt fehl**
- [ ] **Step 3: Implementieren**
- [ ] **Step 4: Testlauf → grün, alle alten Automatik-Tests unverändert grün**
- [ ] **Step 5: Commit** `feat: Automatik-Regeln mit Land`

### Task 6: Oberfläche – Länder in Programmen, Regel-Editor, Verbindungen

**Files:**
- Modify: `src/RatioVPN.App/ViewModels/Common.cs` (`TunnelOption`: `IsCountry`, `IsHeader`)
- Modify: `src/RatioVPN.App/ViewModels/MainViewModel.cs` (`RefreshOptions`, `Assign`, Statuszeile)
- Modify: `src/RatioVPN.App/ViewModels/ProgramItem.cs` (Statuszeile `CountryStatus`)
- Modify: `src/RatioVPN.App/ViewModels/RulesViewModel.cs`, `src/RatioVPN.App/Pages/AutomatikPage.xaml` (Auswahl „Land“)
- Modify: `src/RatioVPN.App/ViewModels/TunnelItem.cs`, `src/RatioVPN.App/Pages/TunnelsPage.xaml` (Flagge + Land, Override-Auswahl, Widerspruch-Hinweis)
- Modify: `src/RatioVPN.App/Pages/ProgramsPage.xaml`
- Modify: `tools/RatioVPN.Preview` (Demo-Daten mit Ländern)

**Interfaces:**
- Consumes: `CountryAssigner.StatusFor`, `VpnController.AssignProgramCountry`, `CountryNames`, `AutoPilot.Countries`
- Produces: Auswahlwert für Länder in `ProgramItem.TunnelId` ist `"@" + Code` (nur in der App); `MainViewModel.Assign` übersetzt ihn in `AssignProgramCountry`. `Options` erhält oben die Gruppe „Länder“ (nur Länder mit mindestens einem Server bekannten Landes; Text `"🇮🇳 Indien · 2 bereit"`), dann „Einzelne Verbindungen“. `WindowOptions` bleibt ohne Länder. Override-Auswahl: „Automatisch (erkannt: Indien)“ + alle Länder.

- [ ] **Step 1: Umsetzen**
- [ ] **Step 2: App-Build grün; Testlauf grün**
- [ ] **Step 3: Vorschau-Werkzeug um Länder-Demo ergänzen (rendert nur unter Windows; CI baut)**
- [ ] **Step 4: Commit** `ui: Länderwahl in Programmen, Automatik und Verbindungen`

### Task 7: Länder-Tipps – Inhalt und Laden

**Files:**
- Create: `src/RatioVPN.Core/Countries/tips.json` (EmbeddedResource in `RatioVPN.Core.csproj`)
- Create: `src/RatioVPN.Core/Countries/CountryTips.cs`
- Test: `tests/RatioVPN.Tests/Program.cs` (Abschnitt „Länder:“)

**Interfaces:**
- Produces:
  - `public sealed record CountryTip(string Id, string Category, string Title, IReadOnlyList<string> Countries, string Why, string? Caution, IReadOnlyList<string> Sources, DateOnly Checked);`
  - `public static class CountryTips { static IReadOnlyList<CountryTip> All { get; } static IReadOnlyList<string> Categories { get; } }`
  - Kategorien (feste Reihenfolge): „Reisen“, „Einkaufen & Abos“, „Streaming & Medien“, „Freiheit & Zensur“, „Sicherheit unterwegs“.
- Inhalt: Websuche, je Tipp mindestens eine nachvollziehbare Quelle (bevorzugt Verbraucherschutz, Fachpresse, NGOs wie RSF/Freedom House). ToS-widrige Tipps nur mit `caution`; nichts Illegales; Ziel ~20 belastbare Tipps, beide Bereiche (Alltag und Freiheit/Zensur). `checked` = Recherchedatum.

- [ ] **Step 1: Tests schreiben**

```csharp
Check("Tipps laden", CountryTips.All.Count >= 12);
Check("Jeder Tipp hat Quelle, Datum, gültige Länder, bekannte Kategorie", CountryTips.All.All(t => t.Sources.Count > 0 && t.Sources.All(s => s.StartsWith("https://")) && t.Countries.Count > 0 && t.Countries.All(CountryNames.IsValid) && CountryTips.Categories.Contains(t.Category) && t.Checked.Year >= 2025));
Check("Ids eindeutig", CountryTips.All.Select(t => t.Id).Distinct().Count() == CountryTips.All.Count);
Check("Beide Bereiche abgedeckt", CountryTips.All.Any(t => t.Category == "Freiheit & Zensur") && CountryTips.All.Any(t => t.Category == "Reisen"));
```

- [ ] **Step 2: Testlauf → schlägt fehl**
- [ ] **Step 3: Recherche durchführen, `tips.json` schreiben, Loader implementieren**
- [ ] **Step 4: Testlauf → grün**
- [ ] **Step 5: Commit** `feat: Länder-Tipps mit Quellen`

### Task 8: Seite „Länder-Tipps“

**Files:**
- Create: `src/RatioVPN.App/Pages/TipsPage.xaml(.cs)`, `src/RatioVPN.App/ViewModels/TipsViewModel.cs`
- Modify: `src/RatioVPN.App/ViewModels/MainViewModel.cs` (`Page.Tips`, Titel „Länder-Tipps“, Untertitel „Welches Land wofür nützlich ist“), `src/RatioVPN.App/MainWindow.xaml` (Navigation)
- Modify: `tools/RatioVPN.Preview`

**Interfaces:**
- Consumes: `CountryTips`, `CountryNames`, `AutoPilot.Countries`, `VpnController.AssignProgramCountry`, Programmliste aus `MainViewModel.Programs`
- Produces: Kategorien als Abschnitte; je Tipp Titel, Länder-Chips (hervorgehoben, wenn ein Server bestätigten/gemerkten Landes existiert, sonst ausgegraut mit Tooltip „Kein Server in {Land} – beim Anbieter eine WireGuard-Datei für {Land} erzeugen und importieren“), Begründung, Warnhinweis (Warnfarbe), „geprüft am {dd.MM.yyyy}“, Quellen als Links (öffnen im Standardbrowser). Knopf „Programm über {Land} schicken…“ → Auswahl aus Programmliste → `AssignProgramCountry`, danach Wechsel zur Seite *Programme*. Fußzeile: „Hinweise, keine Garantie. Preise und Angebote ändern sich.“

- [ ] **Step 1: Umsetzen**
- [ ] **Step 2: App-Build grün; Testlauf grün**
- [ ] **Step 3: Commit** `ui: Seite Länder-Tipps`

### Task 9: Dokumentation

**Files:**
- Modify: `README.md` (Abschnitt „Neu: Länderwahl und Länder-Tipps“, Benutzung Punkt 3 ergänzen, „Wichtig zu wissen“: Länderprüfung über Cloudflare, Blockade bis zur Bestätigung)

- [ ] **Step 1: README ergänzen**
- [ ] **Step 2: Commit** `docs: Länderwahl im README`
