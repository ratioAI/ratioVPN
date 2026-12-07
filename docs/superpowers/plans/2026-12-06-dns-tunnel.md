# DNS durch den Tunnel – Umsetzungsplan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Namensanfragen des Windows-Dienstes Dnscache laufen durch einen verbundenen Tunnel an dessen DNS-Server.
Lokale Namen bleiben direkt, und ohne passenden Tunnel läuft DNS wie bisher.

**Architecture:**
- Das `RoutingEngine` erkennt ausgehende Port-53-Pakete des Dnscache-Prozesses.
  - UDP (v4 und v6) leitet es als neues IPv4-Paket in den DNS-Tunnel weiter. Die Antwort setzt es in der Adressfamilie der Anfrage wieder zusammen.
  - TCP v4 bekommt ein umgeschriebenes Ziel über das normale NAT.
  - TCP v6 wird verworfen.
- Eine kleine Klasse `DnsRoute` wählt im Takt der Automatik den DNS-Tunnel. Sie führt die DNS-Gesundheit, liefert den Status-Text und meldet die Wahl dem Engine.
- Alles Windows-Spezifische steckt hinter `IDnsSystem`: Dnscache-PID, Zwischenspeicher leeren, Adapter-Suffixe.

**Tech Stack:** C#/.NET 8, WPF (MVVM), eigener Testläufer `tests/RatioVPN.Tests/Program.cs` (`Check(name, ok, detail)`).

**Spec:** `docs/superpowers/specs/2026-12-06-dns-tunnel-design.md`

## Global Constraints

- **Testlauf:** `dotnet run --project tests/RatioVPN.Tests`. Die letzte Zeile meldet `… bestanden, 0 fehlgeschlagen`.
- **App-Typprüfung unter Linux:** `dotnet build /tmp/claude-0/s/757285485555/scratchpad/wpfcheck/WpfCheck.csproj`.
  - Nur die bekannten Fehler sind erlaubt: InitializeComponent, 'Root', 'MaxButton', 'Chrome', 'Hero', ForTest.
  - Der echte Windows-Build läuft in der CI.
- **Windows-Pfade unter Linux:** mit `LastIndexOfAny(new[]{'\\','/'})` zerlegen, nicht mit `Path.GetFileName`.
- **Neue Einstellungen:** ins Feld von `AppSettings` und zusätzlich in die `Extras` von `settings.v2.json`, weil 1.0 unbekannte Felder verwirft.
- **Commits:** als `ratioAI` (lokale git-Konfiguration), ohne Co-Authored-By- oder Session-Zeilen.
- **Zeiten aus dem Entwurf:**
  - Weiterleitungseintrag verfällt nach **10 s**.
  - Eine Anfrage gilt nach **3 s** ohne Antwort als unbeantwortet.
  - **3** unbeantwortete hintereinander sperren den Tunnel **2 min** für DNS.
  - Die Adapter-Suffixe werden **einmal pro Minute** aufgefrischt.
- **Ersatz-DNS-Server ohne `DNS =`:** `1.1.1.1`.
- **Statustexte (exakt):**
  - `DNS: über {Name} ({CountryNames.Label(land)})`; bei unbekanntem Land nur `DNS: über {Name}`
  - `DNS: direkt – kein Tunnel verbunden`
  - `DNS: direkt – ausgeschaltet`
  - `DNS: direkt – {Name} ist nicht verbunden`
  - `DNS: direkt – DNS-Server von {Name} antwortet nicht`

## Review Focus

1. **Dnscache startet neu (neue PID):** Die PID wird in jedem Takt frisch geholt. Eine unbekannte PID (`null`) heißt: nichts umleiten. → Test in Task 4.
2. **Der DNS-Tunnel stoppt zwischen zwei Takten:** Das Engine lässt die Anfrage direkt durch, wenn der Tunnel fehlt, nicht läuft oder ausgeschaltet ist. Es wirft keine Ausnahme und verwirft nichts. → Test in Task 3.
3. **Kaputte oder abgeschnittene DNS-Nutzlast oder Namen mit Komprimierungszeiger:** Der Name gilt als unlesbar, und die Anfrage geht direkt. → Tests in Task 1 und Task 3.
4. **Fremde Antwort aus dem Tunnel:** unbekannter Zielport oder Absender nicht DNS-Server:53. Sie wird nicht als DNS-Antwort eingespeist, und das normale NAT-Verhalten bleibt unverändert. → Test in Task 3.
5. **Fest gewählter DNS-Tunnel wird gelöscht:** Der Modus fällt auf „auto“ zurück und wird gespeichert. → Test in Task 5.

---

### Task 1: Fragenamen lesen und lokale Namen erkennen

**Files:**
- Create: `src/RatioVPN.Core/Net/DnsQuery.cs`
- Test: `tests/RatioVPN.Tests/Program.cs` (neuer Abschnitt `Console.WriteLine("DNS-Namen:");` vor dem End-to-End-Teil)

**Interfaces:**
- Produces:
  - `public static class DnsQuery`
  - `static bool TryReadName(ReadOnlySpan<byte> dnsPayload, out string name)`
    - Liest die erste Frage (QDCOUNT ≥ 1) und liefert sie klein geschrieben, ohne Schlusspunkt.
    - false bei weniger als 12 Byte, QDCOUNT 0, einem Label über 63 Byte, einem Kompressionszeiger (Bits `0xC0`), einem Überlauf oder einem Gesamtnamen über 253 Zeichen.
  - `static bool IsLocal(string name, IReadOnlyCollection<string> directSuffixes)`
    - true für einteilige Namen (ohne Punkt; `""` ist die Wurzel und zählt nicht als lokal).
    - true für die Endungen `local`, `lan`, `home`, `home.arpa`, `internal`, `intranet`, `corp`, `fritz.box`, `box`.
    - true für private Rückwärtsanfragen: `10.in-addr.arpa`, `168.192.in-addr.arpa`, `16.172.in-addr.arpa` … `31.172.in-addr.arpa`, `254.169.in-addr.arpa`, sowie `ip6.arpa`-Namen für `fe80::/10` und `fc00::/7`.
      - fe80::/10: Name endet auf `8.e.f.ip6.arpa`, `9.e.f.ip6.arpa`, `a.e.f.ip6.arpa` oder `b.e.f.ip6.arpa`.
      - fc00::/7: Name endet auf `c.f.ip6.arpa` oder `d.f.ip6.arpa`.
    - true, wenn der Name einem Eintrag aus `directSuffixes` gleicht oder auf `"." + Eintrag` endet. Groß/klein egal, Schlusspunkt im Eintrag egal.

- [ ] **Step 1: Failing tests schreiben**
  - Hilfsfunktion `byte[] DnsQ(string name)`: ID 0x1234, Flags 0x0100, QDCOUNT 1, Labels, Typ A, Klasse IN.
  - Checks:
    - `TryReadName(DnsQ("WWW.Example.COM"))` → true und `"www.example.com"`.
    - Payload von 11 Byte → false.
    - QDCOUNT 0 → false.
    - Name mit Zeiger `0xC0 0x0C` → false.
    - Label-Länge 70 → false.
    - Abgeschnitten mitten im Label → false.
    - `IsLocal` true für `drucker`, `fritz.box`, `nas.local`, `x.home.arpa`, `4.3.168.192.in-addr.arpa`, `1.0.20.172.in-addr.arpa`, `1.0.0.0.0.0.0.0.0.0.0.0.0.0.0.0.0.0.0.0.0.0.0.0.0.0.0.0.0.8.e.f.ip6.arpa`, sowie `pc.firma.example` mit Suffix `firma.example.`.
    - `IsLocal` false für `netflix.com`, `1.0.32.172.in-addr.arpa`, `8.8.8.8.in-addr.arpa`, `firma.example.com.evil` mit Suffix `firma.example`, `notfritz.box.com`.
- [ ] **Step 2: Lauf → FEHLER (Typ fehlt)**
- [ ] **Step 3: `DnsQuery` implementieren**
- [ ] **Step 4: Lauf → alles OK**
- [ ] **Step 5: Commit** `feat(dns): Fragenamen lesen, lokale Namen erkennen`

### Task 2: UDP-Pakete bauen (v4, v6, Antwort in der Familie der Anfrage)

**Files:**
- Modify: `src/RatioVPN.Core/Net/IpPacket.cs`
- Test: `tests/RatioVPN.Tests/Program.cs` (Abschnitt „DNS-Namen:“ erweitern oder `"UDP-Pakete bauen:"`)

**Interfaces:**
- Produces in `IpPacket`:
  - `static byte[] BuildUdpV4(uint src, uint dst, ushort srcPort, ushort dstPort, ReadOnlySpan<byte> payload)`
    - TTL 64, Header-Prüfsumme und UDP-Prüfsumme gesetzt.
  - `static byte[] BuildUdpReply(ReadOnlySpan<byte> request, ReadOnlySpan<byte> payload)`
    - Baut zur Anfrage `request` (IPv4 oder IPv6 mit UDP) ein Antwortpaket in derselben Familie.
    - Absender = Ziel-IP und -Port der Anfrage, Empfänger = Quell-IP und -Port der Anfrage.
    - v6: Hop Limit 64, Next Header 17, UDP-Prüfsumme mit v6-Pseudoheader (nie 0; 0 → 0xFFFF).
  - `static bool VerifyUdpChecksumV6(ReadOnlySpan<byte> p)` (für Tests und Sicherheit)

- [ ] **Step 1: Failing tests**
  - `BuildUdpV4(Ip("10.2.0.2"), Ip("10.2.0.1"), 50000, 53, "abc")`:
    - `TryParse` liefert Version 4, Protocol 17, Ports 50000→53.
    - `VerifyChecksumsV4` ist true.
    - Nutzlast ab Byte 28 ist `"abc"`.
  - v4-Anfrage (Test-Helfer `BuildUdp`, `192.168.1.50:51000` → `192.168.1.1:53`) und `BuildUdpReply(req, "xyz")`:
    - Src `192.168.1.1:53`, Dst `192.168.1.50:51000`.
    - `VerifyChecksumsV4` ist true.
  - v6-Anfrage von `fe80::1:51001` an `fe80::2:53` (Helfer `BuildUdpV6Test`) und `BuildUdpReply`:
    - Byte 0 ist `0x60`.
    - Src-Adresse (Bytes 8–23) = `fe80::2`, Dst-Adresse (Bytes 24–39) = `fe80::1`.
    - Ports 53→51001.
    - `VerifyUdpChecksumV6` ist true.
- [ ] **Step 2: Lauf → FEHLER**
- [ ] **Step 3: Implementieren** (v4-Prüfsummen über das vorhandene `FixChecksumsV4`)
- [ ] **Step 4: Lauf → OK**
- [ ] **Step 5: Commit** `feat(net): UDP-Pakete und Antworten bauen (IPv4/IPv6)`

### Task 3: DNS-Weiterleitung im RoutingEngine

**Files:**
- Create: `src/RatioVPN.Core/Routing/DnsForwarder.cs` (interne Hilfsklasse des Engines: Weiterleitungstabelle, Zähler, Gesundheit)
- Modify: `src/RatioVPN.Core/Routing/RoutingEngine.cs`
- Test: `tests/RatioVPN.Tests/Program.cs`, neuer Abschnitt `"DNS durch den Tunnel (Engine):"`. Ohne echten Server: Test-Tunnel wie in den bisherigen Engine-Tests; ausgehende Tunnelpakete abgreifen (siehe unten).

**Interfaces:**
- Consumes: `DnsQuery.TryReadName`, `DnsQuery.IsLocal` (Task 1); `IpPacket.BuildUdpV4`, `IpPacket.BuildUdpReply` (Task 2).
- Produces in `RoutingEngine`:
  - `int DnsServicePid { get; set; }`: 0 = unbekannt, dann wird nichts umgeleitet.
  - `void SetDnsRoute(string? tunnelId, uint dnsServerV4)`: `null` = aus.
  - `string? DnsRouteTunnel { get; }`
  - `void SetDnsDirectNames(IReadOnlyCollection<string> suffixes)`: Adapter-Suffixe und Tunnel-Servernamen.
  - `long DnsForwarded { get; }`: weitergeleitete Anfragen seit Start (UDP und TCP-SYN).
  - `int DnsUnansweredStreak(string tunnelId)`
    - Wertet vorher abgelaufene Einträge aus: über 3 s ohne Antwort zählt +1, und jeder Eintrag zählt nur einmal.
    - Jede passende Antwort setzt den Zähler des Tunnels auf 0.
  - `void ResetDnsHealth(string tunnelId)`
  - `internal Action<WgTunnel, byte[]>? TunnelSendHook` (nur für Tests)
    - Wird vor `tunnel.SendPacket` mit einer Kopie des Pakets aufgerufen.
    - Ist es gesetzt, sendet das Engine nicht über die Tunnel-Socket. Dafür `InternalsVisibleTo` prüfen bzw. ergänzen.
  - Antworten aus dem Tunnel simulieren die Tests mit dem vorhandenen `WgTunnel.RaisePacketReceivedForTest(buf, len)`.
- Verhalten in `Decide`, **vor** `ResolvePort` und vor jeder LAN-Ausnahme:
  - Bedingung: `info.HasPorts && info.DstPort == 53`, eine DNS-Route ist gesetzt, und die Besitzer-PID (`_lookup.GetPid(..., requireFresh: true)`) ist `== DnsServicePid != 0`.
  - Tunnel fehlt, `!IsRunning` oder ausgeschaltet → `Pass`.
  - **UDP:**
    - Name unlesbar oder `IsLocal` → `Pass`.
    - Sonst einen freien Port wählen: 49152–65535, nicht in der Tabelle, nicht in `_nat` dieses Tunnels.
    - Eintrag merken: Anfrage-Kopie für die Antwort, Schnittstelle (ifIdx/subIfIdx), Zeit.
    - `BuildUdpV4(tunnel.AddressV4Raw, server, port, 53, payload)` senden, Zähler erhöhen → `Tunneled`.
  - **TCP v6:** `Drop`.
  - **TCP v4:**
    - Ziel auf `server` umschreiben.
    - Weiter wie der normale Tunnel-Pfad: NAT-Eintrag mit zusätzlichem Feld `OrigDstV4` = ursprüngliches Ziel. Kein Namens-Check, weil TCP-Segmente keinen sicheren Fragenamen tragen.
    - SYN zählt in `DnsForwarded`.
- Verhalten in `OnTunnelPacket`, **vor** dem NAT:
  - UDP von `server:53` an einen Port in der Weiterleitungstabelle dieses Tunnels → `BuildUdpReply(anfrage, payload)` einspeisen, Eintrag entfernen, Streak auf 0.
  - Sonst unverändert weiter.
  - Im NAT-Rückweg: bei `OrigDstV4 != 0` den Absender auf `OrigDstV4` setzen.
- Einträge über 10 s werden im `Cleanup` bzw. beim Auswerten entfernt.

- [ ] **Step 1: Failing tests** (Tunnel `dns1`, Konfiguration mit `DNS = 10.2.0.1`, `AllowedIPs = 0.0.0.0/0`, Adresse `10.2.0.2`; `DnsServicePid = 900`; `lookup.Ports[(Udp, 51000)] = 900`; `SetDnsRoute("dns1", Ip("10.2.0.1"))`; Tunnel gestartet, damit `IsRunning` true ist; `TunnelSendHook` sammelt Pakete)
  - v4-Anfrage `192.168.1.50:51000 → 192.168.1.1:53` für `netflix.com` → `Tunneled`.
    - Im Hook: Src `10.2.0.2`, Dst `10.2.0.1:53`, gleiche Nutzlast.
    - `DnsForwarded == 1`.
  - Antwort-Paket `10.2.0.1:53 → 10.2.0.2:{port aus Hook}` über `RaisePacketReceivedForTest`:
    - Injector bekommt `192.168.1.1:53 → 192.168.1.50:51000` auf ifIdx 7 / subIfIdx 3 mit gültigen Prüfsummen.
  - v6-Anfrage `fe80::1:51001 → fe80::2:53` (PID 900) → `Tunneled`.
    - Im Hook ist es ein v4-Paket.
    - Die Antwort kommt als v6 mit `fe80::2:53 → fe80::1:51001` zurück.
  - `fritz.box` → `Pass`. Name mit Zeiger → `Pass`. Suffix aus `SetDnsDirectNames(["firma.example"])` → `Pass`.
  - Andere PID (`lookup.Ports[(Udp, 51002)] = 901`) an Port 53 → `Pass`. Zusätzlich mit Programm-Regel für PID 901 → wie bisher, LAN-Ziel `Pass`.
  - `DnsServicePid = 0` → `Pass`. `SetDnsRoute(null, 0)` → `Pass`.
  - Tunnel `SetTunnelEnabled(false)` → `Pass`. Tunnel gestoppt → `Pass`. *(Review Focus 2)*
  - TCP v4 SYN PID 900 → `Tunneled`, im Hook Dst `10.2.0.1:53`.
    - Antwort SYN/ACK `10.2.0.1:53 → 10.2.0.2:{lanport}` wird mit Src `192.168.1.1` eingespeist.
  - TCP v6 PID 900 → `Drop`.
  - Fremde UDP-Antwort `10.2.0.1:53 → 10.2.0.2:{unbekannter Port}` → nichts eingespeist. *(Review Focus 4)*
  - Gesundheit:
    - Drei Anfragen ohne Antwort; Uhr weiterdrehen über `internal Func<long> Ticks` im Engine (Standard `Environment.TickCount64`).
    - Nach +3,1 s ergibt `DnsUnansweredStreak("dns1")` 3. Erneuter Aufruf ergibt weiter 3 (keine Doppelzählung).
    - Eine Antwort auf eine neue Anfrage setzt den Zähler auf 0.
- [ ] **Step 2: Lauf → FEHLER**
- [ ] **Step 3: Implementieren**
  - Die Weiterleitung kommt in `DnsForwarder` (`ConcurrentDictionary<(WgTunnel, ushort), Pending>`).
  - `RoutingEngine.Decide` und `OnTunnelPacket` rufen dort hinein.
  - `NatEntry` bekommt `OrigDstV4`.
  - Die interne Zeitquelle `Ticks` ersetzt in neuem Code direkte `Environment.TickCount64`-Aufrufe.
- [ ] **Step 4: Lauf → OK, alte Engine-Tests weiter OK**
- [ ] **Step 5: Commit** `feat(routing): DNS-Anfragen von Windows durch den Tunnel leiten`

### Task 4: DNS-Tunnel wählen (`DnsRoute`), Windows-Anbindung, Umleitung einschalten

**Files:**
- Create: `src/RatioVPN.Core/Dns/DnsRoute.cs`
- Create: `src/RatioVPN.Core/Dns/IDnsSystem.cs`
- Create: `src/RatioVPN.Core/Windows/WindowsDnsSystem.cs`
- Modify: `src/RatioVPN.Core/VpnController.cs` (Umleitung auch wegen DNS einschalten)
- Modify: `src/RatioVPN.Core/Settings/AppSettings.cs` (`DnsMode`)
- Test: `tests/RatioVPN.Tests/Program.cs`, Abschnitt `"DNS-Tunnel wählen:"`

**Interfaces:**
- Consumes: Engine-API aus Task 3; `AutoPilot.IsReady`, `AutoPilot.IsFailed`, `AutoPilot.FailuresLast24h`; `VpnController.Tunnels`, `IsTunnelInUse`, `Settings`; `CountryBook.EffectiveCountry` über `AutoPilot.Countries`; `CountryNames.Label`.
- Produces:
  - `public interface IDnsSystem`:
    - `int? DnscachePid()`
    - `void FlushCache()`
    - `IReadOnlyCollection<string> AdapterSuffixes()`
  - `WindowsDnsSystem : IDnsSystem`:
    - PID: `OpenSCManager` + `OpenService("Dnscache")` + `QueryServiceStatusEx(SC_STATUS_PROCESS_INFO)`.
    - Zwischenspeicher: `DnsFlushResolverCache` aus `dnsapi.dll`.
    - Suffixe: `NetworkInterface.GetAllNetworkInterfaces()` → `GetIPProperties().DnsSuffix`, nicht leer.
    - Alle Fehler werden geschluckt und ergeben `null` bzw. eine leere Liste.
  - `AppSettings.DnsMode : string`: `"auto"` (Standard), `"off"` oder eine Tunnel-ID.
  - `public sealed class DnsRoute(VpnController c, AutoPilot ap, IDnsSystem sys, Func<DateTime>? clock = null)`:
    - `void Step()`
    - `string StatusText { get; }`
    - `string? TunnelId { get; }`
    - `long Forwarded => c.Engine.DnsForwarded`
    - `static uint? ServerFor(WgConfig cfg)`
      - Erste IPv4-Adresse aus `cfg.Dns` (Einträge, die `IPAddress.TryParse` als IPv4 liest), sonst `1.1.1.1`.
      - `null`, wenn `!cfg.AllowedIps.ContainsV4(server)`.
  - `VpnController`:
    - `void SetDnsRoute(string? tunnelId, uint server)` → setzt `Engine.SetDnsRoute` und ruft `ApplyRules()` neu auf.
    - `ApplyRules` will die Umleitung auch, wenn `Engine.DnsRouteTunnel != null`.
- `Step()` in dieser Reihenfolge:
  1. `Engine.DnsServicePid = sys.DnscachePid() ?? 0` in jedem Takt. *(Review Focus 1)*
  2. Direkte Namen = Adapter-Suffixe + Endpoint-Hosts aller Tunnel, die keine IP sind.
     - Suffixe höchstens einmal pro Minute neu holen.
     - Endpoint-Hosts in jedem Takt aus `Tunnels[].Config.EndpointHost`.
  3. Gesundheit: Für den aktuellen Tunnel bei `DnsUnansweredStreak ≥ 3` → `bad[id] = now + 2 min`, `ResetDnsHealth(id)`.
  4. Kandidaten:
     - `ap.IsReady(id)` (verbunden, eingeschaltet, nicht hängend), `ServerFor` nicht null, nicht `bad`;
     - bei festem Modus nur dieser Tunnel.
  5. Wahl:
     - `"off"` → keiner.
     - Aktueller Tunnel noch Kandidat → behalten.
     - Sonst sortieren: `IsTunnelInUse` zuerst, dann `FailuresLast24h` aufsteigend, dann Name.
  6. Bei Änderung von `TunnelId` (auch auf oder von null): `c.SetDnsRoute(...)`, dann `sys.FlushCache()`. Ebenso beim ersten `Step()`.
  7. `StatusText` nach den exakten Texten aus Global Constraints:
     - Kein Kandidat und der fest gewählte Tunnel bzw. der zuletzt genutzte ist `bad` → `antwortet nicht`.
     - Fester Tunnel nicht bereit → `ist nicht verbunden`.
     - Sonst → `kein Tunnel verbunden`.

- [ ] **Step 1: Failing tests**
  - Gefälschtes `IDnsSystem` zählt `FlushCache`-Aufrufe und liefert PID 900.
  - Controller und AutoPilot wie in den Länder-Tests aufbauen, mit zwei Tunneln A und B; bereit per `t.ForceStateForTest(TunnelState.Connected)`, ausgefallen per `TunnelState.Error`.
  - Checks:
    - `ServerFor`: `DNS = 10.2.0.1, 2001:db8::1, example.com` → `10.2.0.1`.
    - `ServerFor`: ohne `DNS` → `1.1.1.1`.
    - `ServerFor`: `DNS = 10.2.0.1` mit `AllowedIPs = 192.168.0.0/16` → `null`.
    - Auto: B in Benutzung, A nicht → B gewählt, `Engine.DnsRouteTunnel == B`, `FlushCache` 1×.
    - Erneuter `Step()` ohne Änderung → `FlushCache` bleibt 1.
    - Sobald A in Benutzung ist, bleibt B gewählt (kein Springen).
    - B ausgeschaltet → A gewählt, `FlushCache` 2×.
    - `"off"` → `DnsRouteTunnel == null`, Text `DNS: direkt – ausgeschaltet`.
    - Fester Modus `B`, B nicht verbunden → `null`, Text `DNS: direkt – B ist nicht verbunden`.
    - Streak:
      - Drei unbeantwortete Anfragen auf A, Uhr +3,1 s, `Step()` → A ist `bad`, B (falls bereit) gewählt.
      - Ohne B → Text `DNS: direkt – DNS-Server von A antwortet nicht`.
      - Nach Uhr +2 min → A wieder wählbar.
    - Kein Tunnel → `DNS: direkt – kein Tunnel verbunden`.
    - Land bekannt (A bestätigt `NL`) → `DNS: über A (🇳🇱 Niederlande)`.
    - `DnscachePid` liefert `null` → `Engine.DnsServicePid == 0`.
    - Endpoint-Host `nl.example.net` landet in den direkten Namen. Prüfung: eine Anfrage für `nl.example.net` geht direkt (`Pass`).
    - `ApplyRules` will die Umleitung bei gesetzter DNS-Route auch ohne Regeln: `FakeCapture.IsRunning` ist true.
- [ ] **Step 2: Lauf → FEHLER**
- [ ] **Step 3: Implementieren**
- [ ] **Step 4: Lauf → OK**
- [ ] **Step 5: Commit** `feat(dns): DNS-Tunnel automatisch wählen, Gesundheit, Windows-Anbindung`

### Task 5: Einstellung speichern und laden, Tunnel löschen

**Files:**
- Modify: `src/RatioVPN.Core/Settings/AppSettings.cs` (`Extras.DnsMode`; beim Wiederherstellen übernehmen, wenn das Feld fehlt bzw. Standard ist)
- Modify: `src/RatioVPN.Core/VpnController.cs` (`RemoveTunnel`: `DnsMode == id` → `"auto"`; `public void SetDnsMode(string mode)` speichert)
- Test: `tests/RatioVPN.Tests/Program.cs`, Abschnitt `"DNS-Tunnel wählen:"`

**Interfaces:**
- Produces:
  - `VpnController.SetDnsMode(string mode)`: akzeptiert `"auto"`, `"off"` oder eine vorhandene Tunnel-ID, sonst `"auto"`; speichert.
  - `DnsRoute` liest `c.Settings.DnsMode`.

- [ ] **Step 1: Failing tests**
  - `SetDnsMode("off")`, speichern, neu laden → `"off"`.
  - Ein von „1.0“ überschriebenes `settings.json` ohne `DnsMode` (Feld per `JsonNode` entfernen, `AutoRules` = null) mit vorhandener v2-Datei → `"off"` wiederhergestellt.
  - `SetDnsMode(B)`, dann `RemoveTunnel(B)` → `"auto"` und gespeichert. *(Review Focus 5)*
  - `SetDnsMode("gibtsnicht")` → `"auto"`.
- [ ] **Step 2: Lauf → FEHLER**
- [ ] **Step 3: Implementieren**
- [ ] **Step 4: Lauf → OK**
- [ ] **Step 5: Commit** `feat(dns): DNS-Einstellung speichern`

### Task 6: Oberfläche, Vorschau, README

**Files:**
- Modify: `src/RatioVPN.App/ViewModels/MainViewModel.cs`
  - `Dns = new DnsRoute(Controller, AutoPilot, new WindowsDnsSystem())`
  - `Dns.Step()` in `RunAutoPilot` direkt nach `AutoPilot.Step(...)`
  - `DnsChoices` (Liste `(Value, Label)`: `"auto"` → „Automatisch“, `"off"` → „Aus“, je Tunnel `id` → Name) und `DnsMode`-Property (get/set über `Controller.SetDnsMode`)
  - beim Neuaufbau der Tunnel-Liste aktualisieren
- Modify: `src/RatioVPN.App/ViewModels/CockpitViewModel.cs`: `DnsStatus` (= `Dns.StatusText`) und `DnsCount` (`"{n:N0} Anfragen über das VPN"`), im vorhandenen Aktualisierungstakt
- Modify: `src/RatioVPN.App/Pages/CockpitPage.xaml`: eine Zeile mit beiden Werten im vorhandenen Stil
- Modify: `src/RatioVPN.App/Pages/SettingsPage.xaml`: Zeile „Namensauflösung (DNS) durch das VPN“ mit ComboBox (`DnsChoices`, `DnsMode`) und Erklärtext, exakt:
  - „Windows fragt Seitennamen über einen Systemdienst ab. Ratio VPN schickt diese Anfragen durch einen verbundenen Tunnel, damit dein Internetanbieter sie nicht sieht und DNS-Sperren nicht greifen. Lokale Namen (Router, Drucker) bleiben direkt.“
  - „Nutzt du einen eigenen DNS-Filter im Heimnetz (z. B. Pi-hole), schalte das aus.“
- Modify: `tools/RatioVPN.Preview` (Demo-Daten mit `DnsMode`; der Vorschau-Status zeigt „DNS: über wg-NL-12 (🇳🇱 Niederlande)“)
- Modify: `README.md`: alten DNS-Hinweis (Zeile ~100) ersetzen
  - was jetzt passiert
  - wie man es prüft (dnsleaktest.com)
  - die Pi-hole-Ausnahme
  - Rest: Programme mit eigenem DNS an den Router bleiben direkt; verschlüsseltes DNS bleibt unberührt

- [ ] **Step 1: Ändern**
- [ ] **Step 2: Typprüfung** mit WpfCheck → nur die bekannten Fehler. Den Testlauf ebenfalls → 0 Fehler.
- [ ] **Step 3: Commit** `feat(app): DNS-Status im Cockpit, Einstellung, README`

### Task 7: Abschluss

- [ ] Ein unabhängiger Prüfer liest den ganzen Branch gegen Entwurf und Plan. Befunde abarbeiten, Testlauf und Typprüfung erneut.
- [ ] Push auf `ccr-e6cfd3e7-aaekep`, PR gegen `main`, CI abwarten.
