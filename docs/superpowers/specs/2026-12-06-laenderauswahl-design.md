# Länderauswahl und Länder-Tipps – Design

Stand: 2026-12-06 · Teil 1 von 3 (danach: DNS durch den Tunnel, dann Fenster-Regeln speichern)

## Absicht

Der Nutzer soll **bewusst ein Land wählen** können, weil es dort einen Vorteil gibt (z. B. Flüge über Indien
oft günstiger). Heute kennt die App keine Länder: Regeln zeigen auf eine feste Verbindung, die Automatik nimmt
irgendeine freie. Ziel: „Chrome → 🇮🇳 Indien (beliebiger Server)“ statt „Chrome → IN-1“, und eine Seite mit
Tipps, welches Land wofür nützlich ist. Ratio VPN soll zeigen, dass es *nützlich* ist, nicht nur technisch gut.

## Ziele

1. **Land der Verbindung automatisch erkennen** über die IP-Prüfung durch den Tunnel; von Hand überschreibbar.
2. **Land als Wahl in der Programmliste**: neben „Ohne VPN“ und den einzelnen Verbindungen eine Gruppe
   „Länder“ mit Anzahl freier Server. Die App wählt einen gesunden Server des Landes und wechselt bei Ausfall
   auf einen anderen **im selben Land**. Funktioniert auch bei ausgeschalteter Automatik.
3. **Land als Wahl in Automatik-Regeln**: „jede Kopie eine eigene Verbindung, aber nur aus Indien“.
4. **Kein Ausweichen auf ein anderes Land.** Kein Server frei → blockieren (nur Heimnetz) und deutlich zeigen:
   „Kein Server in Indien frei“.
5. **Seite „Länder-Tipps“** (Variante A, Nachschlagen): Einsatzzwecke → empfohlene Länder, mit Begründung,
   Prüfdatum, Quelle, ggf. Warnhinweis; Knopf „Programm über <Land> schicken“. Länder ohne eigenen Server
   werden ausgegraut mit Hinweis, wie man einen bekommt.

## Nicht-Ziele

- Variante B (Tipps von selbst vorschlagen, abhängig von besuchten Seiten) – kommt nach Teil 3 (DNS).
- Länder in den Fenster-Regeln einzelner Prozesse (Auswahl unter einem Programm) – bleiben bei einzelnen
  Verbindungen; Teil 4 befasst sich mit Fenster-Regeln.
- Städte/Regionen innerhalb eines Landes, Server-Auswahl nach Latenz.
- Tipps aus dem Internet nachladen (Datenschutz, offline): die Liste liegt in der App.
- Neue NuGet-Abhängigkeiten.

## Anti-Ziele

- Echte IP oder **falsches Land** für ein Programm mit Länderwahl – auch kurz (ein Flugpreis „aus Indien“, der
  in Wahrheit aus Deutschland kommt, ist ein Fehlschlag). Deshalb zählen nur erkannte oder von Hand gesetzte
  Länder, nie ein aus dem Namen geratenes.
- Tipps, die zu Kontosperren führen, ohne Warnung; Tipps ohne Quelle/Datum; Garantieversprechen.
- Bestehende Regeln/Einstellungen gehen verloren, auch nicht bei einem Zwischenstart von 1.0.
- Automatik-Verhalten ohne Länderregeln ändert sich.

## Ansätze

| Ansatz | Bewertung |
|---|---|
| **1. Eigenes Feld `Country`, Auflösung auf einen konkreten Server** (gewählt) | Paketumleitung unverändert, sieht nur konkrete IDs. `TunnelId` hält immer den aktuell gewählten Server → 1.0 nutzt ihn weiter, nichts leakt. Läuft unabhängig vom Automatik-Schalter. |
| 2. Land in der ID kodieren (`TunnelId = "@IN"`) | Weniger Felder, aber Routing und alle ID-Vergleiche müssten es verstehen; 1.0 sähe eine unbekannte ID (Leck-Risiko). Verworfen. |
| 3. Länder nur in der Automatik | Länderwahl hinge am Automatik-Hauptschalter („Automatik aus = Flugbuchung ohne Indien“). Verworfen. |

Der Nutzer hat Ansatz 1 gewählt, außerdem: Land per Cloudflare erkennen, blockieren statt ausweichen,
Tipps als Variante A jetzt, B nach Teil 3, Tipps für Alltag **und** Freiheit/Zensur.

## Entwurf

### Land erkennen

- Die IP-Prüfung (`VpnController.CheckPublicIpAsync`, curl-Kopie durch den Tunnel) fragt statt
  `https://api.ipify.org` künftig `https://www.cloudflare.com/cdn-cgi/trace` ab (Antwort: Zeilen `ip=…`,
  `loc=XX`). Ein Aufruf liefert IP **und** Ländercode (ISO-3166-1 alpha-2). `loc=XX`/`T1` (Tor) o. ä. = unbekannt.
- Rückgabe wird ein kleines Ergebnis `(Ip, Country)`; `IpCheckScheduler` reicht beides an die Automatik
  (`ReportPublicIp` bekommt das Land dazu).
- `TunnelEntry` bekommt `DetectedCountry` (+ `DetectedCountryAt`) und `CountryOverride` („“ = nicht gesetzt).
  Wirksames Land = Override, sonst erkannt, sonst unbekannt. Unbekannte Verbindungen nehmen an keiner
  Länderwahl teil.
- Ändert sich das erkannte Land einer Verbindung (Anbieter hat Server verlegt), wird eine Meldung erzeugt und
  der Zuteiler zieht beim nächsten Schritt Regeln dieses Landes ab.
- **Gemerktes Land ist erst nach Bestätigung gültig** (Entscheidung des Nutzers): Nach dem Start gilt eine
  Verbindung für die Länderwahl erst, wenn die Prüfung *in dieser Sitzung* das Land bestätigt hat oder ein Override
  gesetzt ist. Programme mit Länderwahl sind bis dahin blockiert (wenige Sekunden). Verbindungen, die eine
  Länderwahl bedienen könnten, werden zuerst geprüft. Anzeige: „Indien wird geprüft …“.
- Prüfung schlägt fehl (Zeitlimit, Fehler): Land bleibt gemerkt, aber unbestätigt; erneuter Versuch nach
  `RetryAfter`. Antwort `XX`/`T1`/unbekannt: Land gilt als unbekannt, Verbindung verlässt die Länderwahl.
- Override widerspricht der Erkennung: Override gilt, die Seite *Verbindungen* zeigt den Widerspruch an.
- **Einmalige Erkennung unbekannter Verbindungen** (Entscheidung des Bauenden, vom Nutzer bestätigt):
  Verbindungen ohne bekanntes Land (z. B. alle nach dem Update) werden nacheinander – nie mehrere gleichzeitig –
  kurz verbunden, geprüft und wieder getrennt, falls sie sonst nicht gebraucht werden. Schont das
  Verbindungslimit beim Anbieter. Die Seite *Verbindungen* zeigt Flagge + Land (oder „Land unbekannt“) und ein
  Feld zum Überschreiben.

### Gespeicherte Daten (abwärtskompatibel)

- `RuleEntry.Country` („“ = feste Verbindung wie bisher). `TunnelId` hält weiterhin den aktuell zugeteilten
  Server bzw. `"!"` (blockiert), damit Routing und 1.0 unverändert funktionieren.
- `AutoRuleEntry.Country` („“ = alle Länder wie bisher).
- 1.0 verwirft unbekannte Felder beim Speichern. Deshalb wandern `RuleEntry.Country` (je ExePath),
  `TunnelEntry.DetectedCountry/CountryOverride` (je Tunnel-ID) zusätzlich in `settings.v2.json` und werden wie die
  übrigen 2.0-Teile wiederhergestellt. `AutoRuleEntry` liegt dort ohnehin vollständig.
- Ländernamen/Flaggen: kleine feste Tabelle in Core (Code → deutscher Name), Flagge als Regional-Indicator-Emoji.

### Länder-Zuteiler (neu, Core)

`CountryAssigner` läuft jeden Schritt **vor** `AutoPilot.Step` (im selben Takt, unabhängig vom
Automatik-Schalter) und kümmert sich nur um Programm-Regeln mit `Country`:

- Bleibt beim aktuellen Server, wenn er existiert, aktiviert ist, das wirksame Land passt und er nicht
  ausgefallen ist (`AutoPilot.IsFailed`).
- Sonst Wahl: Server des Landes, die bereit sind (`IsReady`) und deren Land bestätigt ist; **nie einer, den eine
  Fensterregel (Automatik oder Nutzer) belegt** – laufende Kopien behalten ihren Server (Entscheidung des Nutzers).
  Bevorzugt einer, den schon eine andere Länder-Programmregel desselben Landes nutzt (Programme eines Landes teilen
  sich einen Server – spart Verbindungen beim Anbieterlimit), dann nach Zuverlässigkeit (`ReliabilityTier`) und Name.
  Sind alle Server des Landes belegt, nennt die Meldung, von wem („belegt von Minecraft #1, #2“). Beim Wechsel wegen Ausfall nur „frische“ Server
  (wie die Automatik: `SinceLastReceive < FreshFor`), sonst prüfen und vorerst beim alten bleiben.
- Gibt es keinen: `TunnelId = "!"` (blockiert, nur Heimnetz), Meldung „Chrome: kein Server in Indien bereit –
  blockiert“. Wird später einer bereit, wird zugeteilt und gemeldet.
- Server des Landes, die nicht laufen, werden gestartet (wie `AssignProgram` heute), damit eine Reserve bereitsteht.
- Wechsel/Blockaden erzeugen Ereignisse im bestehenden Ereignisstrom (Cockpit, Statistik, Infobereich-Hinweis).
- Während „Internet weg“ (`AutoPilot.InternetDown`) keine Wechsel – wie die Automatik.

Weil die Automatik Programm-Regeln bereits als belegt zählt (`MarkUsed`), weicht sie den vom Zuteiler gewählten
Servern automatisch aus.

### Automatik-Regeln mit Land

- In `AutoPilot.Step` werden die Kandidaten einer Einheit auf das Land ihrer Regel gefiltert. Schritt 1
  („behält ihre Verbindung“) gilt nur, wenn das Land der aktuellen Verbindung zur Regel passt (sonst neu zuteilen,
  z. B. nachdem der Nutzer das Land der Regel geändert hat).
- Kein Server des Landes frei → wie heute blockieren; die Meldung nennt das Land.
- Regeln ohne Land verhalten sich exakt wie bisher (Anti-Ziel).

### Oberfläche

- **Programme**: Auswahlliste bekommt die Gruppe „Länder“ (Flagge, Name, „2 bereit“), darunter wie bisher die
  einzelnen Verbindungen. Ist ein Land gewählt, zeigt die Zeile darunter den zugeteilten Server oder
  „blockiert – kein Server in Indien bereit“.
- **Automatik → Regel-Editor**: Auswahl „Land: Alle Länder / 🇮🇳 Indien / …“.
- **Verbindungen**: Flagge + Land je Verbindung, Override-Auswahl.
- **Länder-Tipps** (neue Seite in der Navigation): Kategorien (Reisen, Einkaufen & Abos, Streaming & Medien,
  Freiheit & Zensur, Sicherheit unterwegs …). Je Tipp: Titel, Länder (in Reihenfolge), kurze Begründung,
  „geprüft am“, Quelle(n) als Link, optional Warnhinweis (z. B. „verstößt gegen die Nutzungsbedingungen von X,
  Konto kann gesperrt werden“). Länder mit eigenem Server sind hervorgehoben; Knopf
  „Programm über <Land> schicken…“ öffnet eine Auswahl der Programme und setzt dort die Länderwahl.
  Fußzeile: „Hinweise, keine Garantie. Preise und Angebote ändern sich.“
- Optik wird wie bisher mit dem Vorschau-Werkzeug (`tools/RatioVPN.Preview`, Demo-Daten) geprüft.

### Tipps-Inhalt

- Datei `src/RatioVPN.Core/Countries/tips.json` als eingebettete Ressource; Schema je Tipp:
  `id, category, title, countries[], why, caution?, sources[], checked`.
- Inhalt wird recherchiert (Web, mehrere Quellen je Tipp), Alltag und Freiheit/Zensur. Aufnahme nur mit
  nachvollziehbarer Quelle; was Nutzungsbedingungen verletzt, bekommt `caution` oder fliegt raus; nichts
  Illegales. Lieber 20 belastbare Tipps als 80 vage.
- Test: Datei lädt, jeder Tipp hat Quelle, Datum, gültige Ländercodes.

## Tests (ohne Treiber, temporäre Einstellungen)

- Parser für die Cloudflare-Antwort (normal, `XX`, fehlende Zeilen, Müll).
- Wirksames Land (Override > erkannt > unbekannt); Unbekannt nimmt nie teil.
- Zuteiler: bleibt beim gesunden Server; wechselt bei Ausfall nur innerhalb des Landes; blockiert statt
  auszuweichen; zwei Programme gleichen Landes teilen sich einen Server; nimmt nie einen von Fenstern belegten
  Server; blockiert bis zur Bestätigung in dieser Sitzung; `XX` nimmt die Verbindung aus der Länderwahl;
  keine Wechsel bei „Internet weg“; Länderwechsel einer Verbindung zieht Regeln ab.
- Automatik: Land filtert Kandidaten; Regel ohne Land unverändert (bestehende Tests bleiben grün);
  Land der Regel geändert → neu zuteilen.
- Einstellungen: Felder überleben einen simulierten 1.0-Zwischenstart (Speichern ohne die Felder).
- Tipps-Datei gültig.

## Rahmenbedingungen

Wie im 2.0-Design: alte App nie stören, Tests nur mit temporären Dateien, Ausgabe in `publish-2.0`, CI
(Linux: Core + Tests, Windows: App bauen) muss grün bleiben.

## Dem Bauenden überlassen

Klassen-/Dateinamen im Detail, genaue Texte der Meldungen, Layout der Tipps-Seite im Rahmen des bestehenden
Gestaltungssystems, Aufteilung der Ländertabelle.
