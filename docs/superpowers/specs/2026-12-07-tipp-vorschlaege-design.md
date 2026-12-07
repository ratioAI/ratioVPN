# Länder-Tipps von selbst vorschlagen (Variante B) – Entwurf

Stand: 2026-12-07 · folgt auf Teil 3 (DNS durch den Tunnel), danach Teil 4 (Fenster-Regeln speichern)

## Worum es geht und warum

Teil 1 hat die Seite „Länder-Tipps“ gebracht (24 Tipps, siehe `src/RatioVPN.Core/Countries/tips.json`). Die muss man aber
selbst aufschlagen. Der Nutzer will ein „smartes VPN, welches Nützlichkeit beweist“. Die App soll also im richtigen
Moment von selbst sagen, wann ein anderes Land hilft, und es mit einem Klick umsetzen.

Beispiel: Chrome ruft `lufthansa.com` auf. Eine Windows-Benachrichtigung meldet „Tipp für lufthansa.com: Flüge über die
Länderseite vergleichen – Chrome über 🇨🇴 Kolumbien?“. Ein Klick darauf öffnet die App bei der Vorschlagskarte. Dort setzt
„Chrome über Kolumbien“ die Länderwahl aus Teil 1.

## Entscheidungen des Nutzers

- **Variante B** (Vorschläge abhängig von besuchten Seiten), nach Teil 3.
- **Zustellung:** Windows-Benachrichtigung **und** Karte in der App, mit Grenzen:
  - höchstens eine Meldung pro Tipp und Tag
  - „Nicht mehr zeigen“ pro Tipp
  - ein Hauptschalter in den Einstellungen
- **Weg 1:** alles selbst gebaut, ohne fremde Bibliotheken.
  - Die DNS-Ereignisse von Windows (ETW) liest die App selbst per P/Invoke.
  - Die Meldung ist die Sprechblase des vorhandenen Infobereich-Symbols (`TrayIcon.Notify`).
  - Ein Klick öffnet die App. Die Knöpfe sind in der Vorschlagskarte, nicht in der Meldung.

- **Kein Mitlesen von DNS-Paketen** für die Vorschläge (Entscheidung vom 07.12.). Einzige Quelle sind die
  DNS-Ereignisse von Windows. Folge: Chrome und Edge lösen Namen seit Chrome 109 meist mit einem eigenen Resolver auf
  und tauchen dann in diesen Ereignissen nicht auf. Firefox (ohne DoH), Steam, Spotify, Mail-Programme und die meisten
  anderen Programme nutzen Windows und sind sichtbar. Die README sagt das offen.

## Ziele

- Erkennen, welches Programm (PID → .exe) welchen Namen auflöst. Unabhängig davon, ob Teil 3 aktiv ist oder Programme Regeln haben.
- Passende Tipps finden und nur dann vorschlagen, wenn der Vorschlag etwas ändern würde (siehe Regeln).
- Mit einem Klick umsetzen: Länderwahl setzen bzw. „ohne VPN“.
- Grenzen einhalten: 1×/Tipp/Tag, „Nicht mehr zeigen“, Hauptschalter.

## Nicht-Ziele

- Seiten, die ein Programm selbst auflöst, bleiben unsichtbar: Chrome/Edge mit eigenem Resolver (Standard),
  Firefox mit DoH, jeder Browser mit „Sicheres DNS“. Das gehört in die README.
- Knöpfe direkt in der Windows-Meldung (Weg 2, verworfen).
- Unterwegs im Ausland erkennen, wo man gerade ist. Für Programme ohne VPN gilt das **Heimatland** (siehe unten).
- Ein Verlauf besuchter Seiten.

## Anti-Ziele

- Die App speichert oder verschickt, welche Seiten jemand besucht.
- Die Meldungen nerven: dieselbe Meldung mehrfach, Meldungen ohne Nutzen, Meldungen für etwas, das schon so eingestellt ist.
- Spürbare Last durch das Mitlesen.

## Privatsphäre (meine Entscheidung)

- Die Namen werden nur im Speicher mit der Tipp-Liste verglichen und danach verworfen. Nichts davon geht ins Protokoll,
  in die Einstellungen oder ins Netz.
- Gespeichert werden nur die IDs weggeklickter Tipps.
- Eine offene Vorschlagskarte nennt die Seite (z. B. „lufthansa.com“). Sie verschwindet beim Beenden.

## Wege

| Weg | Abwägung |
|---|---|
| **1. Eigene ETW-Anbindung, Meldung über das Infobereich-Symbol** (gewählt) | Keine Abhängigkeit, passt zum Projekt (eigenes WireGuard, eigene Kryptografie). Ein Klick mehr, weil die Knöpfe in der App sind. |
| 2. Microsoft-Bibliotheken (TraceEvent, Toast mit Knöpfen) | Knöpfe direkt in der Meldung, aber erste fremde Abhängigkeiten. Toasts mit Knöpfen brauchen eine App-Kennung und eine Startmenü-Verknüpfung; das ist bei einer einzelnen .exe ohne Installer heikel. |
| 3. Nur die eigene DNS-Umleitung aus Teil 3 | Sieht nicht, welches Programm fragt, und nur bei aktiver Umleitung. Der Ein-Klick-Vorschlag müsste raten. |

## Wie es funktioniert

### 1. Mitlesen (Windows, `DnsQueryWatcher`)

- Echtzeit-ETW-Sitzung namens `RatioVPN-DnsWatch` für den Anbieter **Microsoft-Windows-DNS-Client**
  (`{1C95126E-7EEA-49A9-A3FE-A378B03DDB4D}`), Ereignis **3006** (Anfrage gestartet).
- Die Prozess-ID steht im Ereigniskopf; das ist der Prozess, der die Windows-DNS-API aufgerufen hat.
- Der Name ist das erste Feld der Nutzdaten (UTF-16, nullterminiert).
- Ablauf:
  1. Eine liegengebliebene Sitzung gleichen Namens vorher stoppen.
  2. Die Sitzung läuft in einem eigenen Hintergrund-Thread.
  3. Beim Beenden wird sie gestoppt.
  4. Ein Fehler (keine Rechte, ETW nicht verfügbar) schaltet die Vorschläge still ab; der Grund kommt ins Protokoll.
- Die App läuft bereits als Administrator (`requireAdministrator`), das reicht für ETW.
- Übergabe an den Kern: über eine Schnittstelle `IDnsQuerySource` mit dem Ereignis `(int Pid, string Name)`. Der Kern
  ist damit unter Linux testbar.
- Last begrenzen:
  - Ereignisse landen in einer beschränkten Warteschlange (z. B. 512, Überlauf wird verworfen) und werden im Takt verarbeitet.
  - Doppelte `(pid, name)` innerhalb weniger Sekunden werden übersprungen.

### 2. Tipps mit Auslösern (`tips.json`)

Jeder Tipp bekommt optional ein Feld `trigger` mit zwei Teilen:
- `domains`: Liste von Namen. Ein Treffer ist der Name selbst oder eine Unterdomain davon (`*.name`).
- `action`: eine der folgenden Arten.

| Aktion | Bedeutung | Wann vorschlagen | Knopf |
|---|---|---|---|
| `abroad` | ein anderes Land ausprobieren (Preise) | Ausgangsland des Programms ≠ das vorgeschlagene Land | „{Programm} über {Land}“ |
| `country` | Dienst braucht ein bestimmtes Land | Ausgangsland ∉ Länder des Tipps | „{Programm} über {Land}“ |
| `home` | Dienst im Wohnsitzland nutzen | Programm läuft über einen Tunnel, dessen Land ≠ Heimatland | „{Programm} ohne VPN“ |
| `direct` | Dienst besser ohne VPN | Programm läuft über einen Tunnel | „{Programm} ohne VPN“ |

**Ausgangsland eines Programms:**
- mit Länderwahl: das gewählte Land
- über einen festen Tunnel: dessen bestätigtes Land
- ohne VPN: das **Heimatland**
- blockiert oder unbekannt: kein Vorschlag

**Vorgeschlagenes Land** bei `abroad`/`country`: das erste Land aus `countries` des Tipps, für das der Nutzer einen
Server hat und das nicht das aktuelle Ausgangsland ist. Gibt es keines, wird nichts vorgeschlagen, weder als Meldung noch
als Karte. Die Seite „Länder-Tipps“ zeigt fehlende Server ohnehin schon. (meine Entscheidung)

**Heimatland** (meine Entscheidung): die Region von Windows (`RegionInfo.CurrentRegion`), z. B. `DE`. Keine eigene
Einstellung; die Grenze unterwegs steht in den Nicht-Zielen.

**Auslöser im ersten Stand** (meine Entscheidung). Je Name gibt es höchstens einen Tipp. Tipps ohne klaren Seitenbezug
bekommen keinen Auslöser: lokale Suche, EU-Shops, Freiheit und Zensur, WLAN, Anmeldungen, YouTube (zu häufig).

| Tipp | Aktion | Namen (Beispiele, Liste ist Sache des Bauenden) |
|---|---|---|
| flug-verkaufsland | abroad | lufthansa.com, eurowings.com, ryanair.com, easyjet.com, avianca.com, latamairlines.com, skyscanner.de, skyscanner.net, kayak.de, momondo.de |
| hotel-preise-pruefen | abroad | booking.com, hotels.com, agoda.com, expedia.de, trivago.de |
| steam-heimatregion | home | store.steampowered.com, steamcommunity.com |
| spotify-wohnsitzland | home | spotify.com |
| ard-zdf-mediathek | country | ardmediathek.de, zdf.de |
| orf-on | country | on.orf.at, tvthek.orf.at |
| play-srf | country | play.srf.ch |
| bbc-iplayer | country | bbc.co.uk |
| netflix-ausnehmen | direct | netflix.com |
| banking-unterwegs | home | paypal.com, sparkasse.de, comdirect.de, dkb.de, ing.de, n26.com |

### 3. Entscheiden (`TipSuggester`, Kern)

Pro Ereignis:
1. Name gegen die Auslöser prüfen.
2. PID → .exe über das vorhandene `IProcessLookup.GetExePath`.
3. Verworfen werden:
   - die eigene App
   - Systemprozesse (PID ≤ 4)
   - `svchost.exe`
   - Programme ohne .exe-Pfad
   - Prozesse mit einer **Fenster-Regel** (von Hand oder von der Automatik). Die Fenster-Regel hat im Routing Vorrang;
     ein Programm-Vorschlag würde nichts ändern oder die Automatik stören. (meine Entscheidung)
   - Programme, für die heute schon ein Tipp umgesetzt wurde. Sonst kehren sich `abroad` (lufthansa → Kolumbien) und
     `home`/`direct` (paypal → ohne VPN) beim selben Browser gegenseitig um. Gilt nur im Speicher, bis zum nächsten Tag.
     (meine Entscheidung)
4. Grenzen prüfen:
   - Hauptschalter aus → nichts
   - Tipp weggeklickt → nichts
   - derselbe Tipp heute (Ortszeit) schon gemeldet → keine neue Meldung; eine vorhandene Karte wird nur aufgefrischt
5. Regel der Aktion prüfen (Tabelle oben). Ändert der Vorschlag nichts → nichts.
6. Ergebnis `Suggestion(TipId, Title, ExePath, ProgramName, Domain, Action, Country?, Time)`.
   - Die Karte bekommt es immer.
   - Eine Meldung gibt es nur, wenn der Tipp heute noch nicht gemeldet wurde.

Höchstens **3** offene Karten, die neueste zuerst. Die Karte desselben Tipps wird ersetzt.

### 4. Umsetzen

- `abroad`/`country` → `VpnController.AssignProgramCountry(exe, name, land)` (Teil 1, bestätigt und gesichert).
- `home`/`direct` → `VpnController.AssignProgram(exe, name, null)`, also ohne VPN.
- Danach verschwindet die Karte, und ins Ereignisprotokoll der App kommt ein Eintrag
  „Tipp umgesetzt: Chrome über 🇨🇴 Kolumbien“.
- Bestehende Verbindungen des Programms brechen dabei einmal ab und bauen sich neu auf. Das ist wie bei jeder Umstellung
  und steht schon in der README.

### 5. Anzeige

- **Meldung** (Sprechblase des Infobereich-Symbols), nur wenn das Fenster nicht aktiv ist:
  - Titel: „Tipp für {domain}“
  - Text: „{Tipp-Titel} – {Programm} über {Land}?“ bzw. „… – {Programm} ohne VPN?“
  - Klick: App öffnen, Seite „Cockpit“.
- **Karte „Passt gerade zu dir“** im Cockpit (oben) und auf der Seite „Länder-Tipps“ (oben), mit
  - Tipp-Titel, „{Programm} ruft {domain} auf“ und der kurzen Begründung (`why`, gekürzt)
  - Knopf „{Programm} über {Land}“ bzw. „{Programm} ohne VPN“
  - „Später“: Karte für den Rest des Tages ausblenden. Weitere Treffer am selben Tag zeigen sie nicht wieder. (meine Entscheidung)
  - „Nicht mehr zeigen“ (Tipp dauerhaft weggeklickt)
- **Einstellungen:** Schalter „Passende Länder-Tipps vorschlagen“ (Standard an) mit einem Satz zur Privatsphäre:
  „Ratio VPN vergleicht die Namen aufgerufener Seiten nur im Speicher mit den Tipps. Nichts wird gespeichert oder gesendet.“
  Dazu ein Knopf „Weggeklickte Tipps wieder zeigen“.

### 6. Speichern

`AppSettings.Suggestions` mit `Enabled` (Standard `true`) und `DismissedTips` (Liste von Tipp-IDs). Beides auch in den
v2-Extras, wie die übrigen 2.0-Felder.

## Tests (Linux, wie bisher)

`TipSuggester` mit gefälschter `IDnsQuerySource`, gefälschtem Prozess-Lookup und Controller/AutoPilot wie in den
Länder-Tests. Zu prüfen:
- Treffer auf Unterdomains, nicht auf `notlufthansa.com`.
- Jede Aktion mit Fällen „schlägt vor“ und „ändert nichts → still“: direkt, Länderwahl, fester Tunnel mit bestätigtem Land.
- Kein Server im Land → nichts.
- Grenzen:
  - 1× pro Tag (Uhr drehen, nächster Tag erneut)
  - weggeklickt
  - Hauptschalter
  - höchstens 3 Karten
- Verworfene Prozesse (eigene App, `svchost.exe`, unbekannte PID).
- Umsetzen setzt die richtige Regel.
- Speichern und Laden der Einstellungen.
- `tips.json`: jeder Auslöser hat eine gültige Aktion, und kein Name kommt in zwei Tipps vor.

Der ETW-Teil (`DnsQueryWatcher`) ist reiner Windows-Code. Getestet wird nur das Auslesen des Namens aus einem Beispiel-Nutzdatenblock.

## Dem Bauenden überlassen

- Genaue ETW-Aufrufe (`StartTrace`/`EnableTraceEx2`/`OpenTrace`/`ProcessTrace`) und Puffergrößen.
- Die vollständige Namensliste je Tipp, im Rahmen der Tabelle.
- Klassennamen, Platzierung und Texte der Karte im bestehenden Stil.
