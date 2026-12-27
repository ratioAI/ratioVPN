# Testplan Ratio VPN 3.1 (frische Windows-VM)

Diesen Plan gehst du selbst durch, bevor ein Tag gesetzt wird. Er deckt alles ab, was die automatischen Tests nicht
können: Installer, UAC, Treiber, echte Verbindungen, Updates über GitHub, Hintergrundmodus. Dauer: etwa 90–120 Minuten.

**Vorbereitung**

- Eine VM mit **Windows 11** (aktuell) und – wenn möglich – eine zweite mit **Windows 10 22H2**. Beide frisch, ohne .NET,
  ohne ältere Ratio-VPN-Version. Vor Beginn einen Snapshot anlegen.
- Zwei oder mehr WireGuard-Dateien (`.conf`) deines VPN-Anbieters mit verschiedenen Servern.
- Den Installer: aus dem CI-Lauf (Artefakt `RatioVPN-Setup-ci`) oder aus einem Beta-Release.
- Einen Browser und ein zweites Programm mit Internetzugriff (z. B. Firefox und `curl` in der Eingabeaufforderung).

Trag bei jedem Schritt ✔ oder ✘ ein. Ein ✘ in den Abschnitten 1–6 oder bei 8.1 blockiert das Release. Der Rest von
Abschnitt 8 betrifft nur, wer „Jarvis erlauben“ einschaltet; ein ✘ dort heißt: im Changelog als bekannte Grenze nennen
oder vor dem Release beheben.

## 1 · Installation

| # | Schritt | Erwartet | ✔/✘ |
|---|---|---|---|
| 1.1 | Installer doppelklicken | Unsigniert: SmartScreen „Unbekannter Herausgeber“ → „Weitere Informationen → Trotzdem ausführen“. Signiert: Herausgeber „SignPath Foundation“ in der UAC-Abfrage | |
| 1.2 | Sprache wählen, Lizenz (MIT) bestätigen | Assistent auf Deutsch oder Englisch | |
| 1.3 | Zielordner | Vorschlag `C:\Program Files\Ratio VPN` | |
| 1.4 | Aufgabe „Mit Windows starten“ | Kästchen ist **aus** | |
| 1.5 | Letzte Seite | „Ratio VPN starten“ ist an. Falls ein Spendenlink eingetragen ist: „Ko-fi-Seite öffnen“ ist **aus** | |
| 1.6 | Fertigstellen | UAC-Abfrage, dann startet Ratio VPN | |
| 1.7 | Startmenü | Eintrag „Ratio VPN“ vorhanden | |
| 1.8 | *Apps & Features* | „Ratio VPN“ mit Version und Herausgeber ratioAI | |

## 2 · Erster Start und Ersteinrichtung

| # | Schritt | Erwartet | ✔/✘ |
|---|---|---|---|
| 2.1 | Erster Start | Seite „Willkommen bei Ratio VPN“ mit zwei Schritten, DNS- und Virenscanner-Hinweis. Kein Pop-up, kein Spendenhinweis | |
| 2.2 | „WireGuard-Dateien importieren“, zwei Dateien wählen | „✓ 2 Verbindung(en) importiert“ | |
| 2.3 | „Zu den Programmen“ | Seite Programme, Willkommen ist weg | |
| 2.4 | App beenden (Infobereich → Beenden) und neu starten | Willkommen erscheint **nicht** wieder | |
| 2.5 | Virenscanner (Defender) | Keine Meldung. Falls doch: Wortlaut notieren | |

## 3 · Kernfunktion

| # | Schritt | Erwartet | ✔/✘ |
|---|---|---|---|
| 3.1 | Verbindungen → „IP prüfen“ bei beiden | Zwei verschiedene öffentliche IPs, Status „Verbunden“ | |
| 3.2 | Programme → Firefox Verbindung 1 zuweisen, `https://api.ipify.org` öffnen | IP von Verbindung 1 | |
| 3.3 | In der Eingabeaufforderung `curl https://api.ipify.org` | Deine echte IP (nicht zugewiesen) | |
| 3.4 | Firefox auf Verbindung 2 umstellen, Seite neu laden | IP von Verbindung 2 | |
| 3.5 | Verbindung 2 „Trennen“ (Kill-Switch an), Seite neu laden | Keine Verbindung – **nicht** die echte IP | |
| 3.6 | Verbindung wieder verbinden | Seite lädt, IP von Verbindung 2 | |
| 3.7 | Fenster schließen (X) | App läuft im Infobereich weiter, Symbol mit Statuspunkt | |
| 3.8 | Automatik: Regel „Aus laufendem Programm …“ für ein Programm anlegen, Programm neu starten | Programm bekommt automatisch eine freie Verbindung, Ereignis im Cockpit | |
| 3.9 | Seite Länder-Tipps und die Karten unter Verbindungen ansehen | Flaggen als Bild, Ländername beim Darüberfahren; Erklärungen öffnen sich erst über das Info-Symbol. Die Auswahllisten für Länder zeigen weiterhin Ländercodes vor dem Namen | |

## 4 · Einstellungen, Sprache, Über, Diagnose

| # | Schritt | Erwartet | ✔/✘ |
|---|---|---|---|
| 4.1 | Einstellungen → Sprache „English“, App neu starten | Gesamte Oberfläche englisch, auch Infobereich-Menü | |
| 4.2 | Alle sechs Seiten durchklicken | Keine deutschen Reste, nichts abgeschnitten | |
| 4.3 | Sprache „Wie Windows“, neu starten | Sprache der VM | |
| 4.4 | Einstellungen → Über | Version 3.1.0…, MIT, WinDivert LGPL v3, „kompatibel mit WireGuard®“ | |
| 4.5 | „Lizenzen anzeigen“ | Drei Lizenztexte öffnen sich: Ratio VPN, WinDivert, flag-icons | |
| 4.6 | „Ratio VPN unterstützen“ (nur wenn ein Spendenlink eingetragen ist) | Öffnet die Ko-fi-Seite im Browser. Der Link erscheint in der App **nur hier**. Ohne Spendenlink fehlt der Knopf | |
| 4.7 | „Diagnose exportieren“ | Zip mit `info.txt`, `fehler.log` (ggf. `absturz.log`). **Kein** `settings.json`, keine `.conf`, kein Schlüssel im Text | |
| 4.8 | „Mit Windows starten“ einschalten, ab- und anmelden | Ratio VPN läuft minimiert, ohne UAC-Abfrage | |

## 5 · Updates

Voraussetzung: ein Beta-Release `v3.1.0-beta.1` auf GitHub (Tag wie in `docs/RELEASE.md`). Getestet wird der Weg, den
Nutzer gehen: vom veröffentlichten 3.0.0 auf die neue Version.

| # | Schritt | Erwartet | ✔/✘ |
|---|---|---|---|
| 5.1 | 3.0.0 aus dem Release `v3.0.0` installieren, Einstellungen → „Beta-Updates“ einschalten → „Jetzt suchen“ | „Version 3.1.0-beta.1 ist verfügbar“ mit Hinweisen aus dem Changelog | |
| 5.2 | Infobereich-Menü | Eintrag „Update verfügbar: 3.1.0-beta.1“ | |
| 5.3 | „Update laden und installieren“ → Ja | Fortschritt in Prozent, Installer startet, App beendet sich | |
| 5.4 | Installer durchlaufen | Danach läuft 3.1.0-beta.1; Verbindungen, Regeln und Einstellungen sind erhalten, „Jarvis erlauben“ ist aus | |
| 5.4a | Wie 5.3 und 5.4, aber vorher eine Verbindung mit Regel aktiv (`sc query WinDivert` zeigt `RUNNING`) | Keine Meldung „Fehler beim Ersetzen einer vorhandenen Datei“, kein Neustart nötig; danach fängt die neue Version wieder Pakete ab | |
| 5.5 | „Beta-Updates“ aus → „Jetzt suchen“ (solange es kein fertiges 3.1.0 gibt) | „… ist aktuell“ – keine Fehlermeldung | |
| 5.6 | Netzwerk der VM trennen → „Jetzt suchen“ | „GitHub ist gerade nicht erreichbar“ nur in der Statuszeile; keine rote Hinweisleiste, kein Pop-up | |
| 5.7 | App offline starten und 1 Minute warten | Keine Meldung zur Update-Prüfung | |

Manipulationsprobe (vor 3.0.0 erledigt; nur wiederholen, wenn sich Signatur- oder Prüfsummenprüfung geändert haben. Für 3.1
hat sich in `src/RatioVPN.Core/Update` nur das Lesen der Hinweise aus dem Changelog geändert):

| # | Schritt | Erwartet | ✔/✘ |
|---|---|---|---|
| 5.8 | In einem Test-Release `latest.json` nachträglich ändern (ein Zeichen) | „Das Update wurde abgelehnt: Die Signatur … ist ungültig.“ Nichts wird geladen | |
| 5.9 | Im Test-Release den Installer durch eine andere Datei gleichen Namens ersetzen | „… Der Installer passt nicht zur Prüfsumme.“ Nichts wird gestartet | |

## 6 · Umstieg von 2.0 und Deinstallation

| # | Schritt | Erwartet | ✔/✘ |
|---|---|---|---|
| 6.1 | (Snapshot zurück) Lose `RatioVPN.exe` 2.0 starten, zwei Verbindungen und eine Regel anlegen, Autostart an. Dann 3.1 installieren und starten | 2.0 wird beendet, 3.1 zeigt Verbindungen und Regel; keine Ersteinrichtung | |
| 6.2 | Aufgabenplanung → „Ratio VPN“ | Zeigt auf `C:\Program Files\Ratio VPN\RatioVPN.exe` | |
| 6.3 | Deinstallieren, während Ratio VPN läuft | App wird beendet, Frage „Auch deine Einstellungen … löschen?“ (Standard: Nein) | |
| 6.4 | „Nein“ wählen | `%APPDATA%\RatioVPN` bleibt; Programmordner ist weg | |
| 6.5 | Aufgabenplanung und `sc query WinDivert` | Aufgabe „Ratio VPN“ fehlt; Dienst WinDivert existiert nicht mehr | |
| 6.6 | Erneut installieren und deinstallieren, diesmal „Ja“ | `%APPDATA%\RatioVPN` ist gelöscht | |
| 6.7 | Internet ohne Ratio VPN | Funktioniert normal (nichts bleibt blockiert) | |

## 7 · Windows 10 22H2

| # | Schritt | Erwartet | ✔/✘ |
|---|---|---|---|
| 7.1 | Abschnitte 1–3 auf Windows 10 22H2 wiederholen | Wie oben | |
| 7.2 | Aussehen | Einfarbiger dunkler Hintergrund (kein Mica), alle Symbole sichtbar (Segoe MDL2), nichts abgeschnitten | |
| 7.3 | Installer auf einem älteren Windows 10 (falls zur Hand) | Meldung, dass Windows 10 22H2 nötig ist | |

## 8 · Jarvis-Anbindung und Hintergrundmodus (neu in 3.1)

Vorbereitung: 3.1 neu installieren (nach Abschnitt 6 ist es deinstalliert) und zwei WireGuard-Dateien aus
**verschiedenen Ländern** importieren wie in 2.2. Ein Standardkonto ohne Adminrechte anlegen. Am einfachsten prüft
Jarvis auf demselben PC die Anbindung ([ratioAI/Jarvis](https://github.com/ratioAI/Jarvis), Release `v0.1.0`). Ohne
Jarvis geht es mit diesem Pipe-Client in PowerShell; das Fenster offen lassen, denn mit der Verbindung schließt auch der
Proxy:

```
$p = [IO.Pipes.NamedPipeClientStream]::new('.', 'ratiovpn-control', 'InOut'); $p.Connect(3000)
$w = [IO.StreamWriter]::new($p); $w.AutoFlush = $true; $r = [IO.StreamReader]::new($p)
$w.WriteLine('{"id":1,"op":"status"}'); $r.ReadLine()
$w.WriteLine('{"id":2,"op":"assign","country":"DE"}'); $r.ReadLine()   # Ländercode einer importierten Verbindung
curl.exe --socks5-hostname 127.0.0.1:<port aus der Antwort> https://api.ipify.org
```

| # | Schritt | Erwartet | ✔/✘ |
|---|---|---|---|
| 8.1 | Einstellungen nach Installation oder Update | „Jarvis erlauben“ ist **aus**; ohne den Schalter beantwortet die Pipe nur `hello`, es öffnet sich kein Port (`netstat -ano` zeigt nichts Neues auf 127.0.0.1) | |
| 8.2 | Als Administrator `RatioVPN.exe --hintergrund-einrichten` | Meldung „Eingerichtet“; Aufgabe „Ratio VPN Hintergrund“ (SYSTEM, beim Systemstart); `%ProgramData%\RatioVPN` nur für SYSTEM und Administratoren lesbar; „Jarvis erlauben“ ist an | |
| 8.3 | Neustart, am Standardkonto anmelden, ohne Ratio VPN zu öffnen | `RatioVPN.exe` läuft als SYSTEM ohne Fenster; die importierten Verbindungen sind verbunden | |
| 8.4 | Am Standardkonto die Pipe öffnen (Jarvis oder der Pipe-Client oben) | Verbindung zu `ratiovpn-control` klappt ohne Adminrechte, `status` liefert die Verbindungen | |
| 8.5 | Als Administrator die Oberfläche öffnen, dann über das Infobereich-Symbol → Beenden | Die Oberfläche übernimmt (Hintergrund beendet sich), nach dem Beenden läuft der Hintergrund wieder. Das X allein versteckt nur in den Infobereich | |
| 8.6 | Proxy über Jarvis oder den Pipe-Client mit `curl` nutzen; mit Jarvis zusätzlich ipleak.net im Browser | IP des VPN-Landes; bei ipleak.net auch nur DNS-Server des VPN, nicht die eigenen | |
| 8.7 | Oberfläche öffnen (sie übernimmt die Pipe, Jarvis verbindet sich neu, der Pipe-Client muss sich neu verbinden und `assign` neu senden), dann **alle** Verbindungen dieses Landes trennen | Über den Proxy geht nichts mehr hinaus; Jarvis sperrt den Browser in unter 2 Sekunden | |
| 8.8 | „Jarvis erlauben“ ausschalten | Offene Proxys schließen sich, die Pipe beantwortet nur noch `hello` | |
| 8.9 | Als Administrator `RatioVPN.exe --hintergrund-entfernen` | Aufgabe weg, Verbindungen und Regeln wieder im Benutzerprofil, „Jarvis erlauben“ wie vor 8.2 | |
| 8.10 | Hintergrund wieder einrichten (wie 8.2), dann deinstallieren und „Ja“ wählen | Der Hintergrund beendet sich, Aufgabe „Ratio VPN Hintergrund“ fehlt, die Frage nennt auch `%ProgramData%\RatioVPN`; beide Einstellungsordner sind gelöscht | |

## Ergebnis

- Datum, getesteter Build (Commit oder Tag), Windows-Versionen:
- Offene ✘ mit kurzer Beschreibung:
