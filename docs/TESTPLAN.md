# Testplan Ratio VPN 3.0 (frische Windows-VM)

Diesen Plan gehst du selbst durch, bevor ein Tag gesetzt wird. Er deckt alles ab, was die automatischen Tests nicht
können: Installer, UAC, Treiber, echte Verbindungen, Updates über GitHub. Dauer: etwa 60–90 Minuten.

**Vorbereitung**

- Eine VM mit **Windows 11** (aktuell) und – wenn möglich – eine zweite mit **Windows 10 22H2**. Beide frisch, ohne .NET,
  ohne ältere Ratio-VPN-Version. Vor Beginn einen Snapshot anlegen.
- Zwei oder mehr WireGuard-Dateien (`.conf`) deines VPN-Anbieters mit verschiedenen Servern.
- Den Installer: aus dem CI-Lauf (Artefakt `RatioVPN-Setup-ci`) oder aus einem Beta-Release.
- Einen Browser und ein zweites Programm mit Internetzugriff (z. B. Firefox und `curl` in der Eingabeaufforderung).

Trag bei jedem Schritt ✔ oder ✘ ein. Ein ✘ in den Abschnitten 1–6 blockiert das Release.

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
| 3.9 | Cockpit ansehen, dann im Browser `https://dnsleaktest.com` → Standardtest | Cockpit zeigt „DNS: über …“; der Test nennt den DNS-Server des VPN-Anbieters, nicht deinen Internetanbieter | |
| 3.10 | Im Browser die Routerseite öffnen (z. B. `fritz.box`) | Lädt weiterhin (lokale Namen bleiben direkt) | |
| 3.11 | Alle Verbindungen trennen, eine beliebige Seite öffnen | Seite lädt, Cockpit zeigt „DNS: direkt – kein Tunnel verbunden“ | |
| 3.12 | Einstellungen → „Namensauflösung (DNS) durch das VPN“ auf „Aus“, Verbindungen wieder verbinden, Leak-Test wiederholen | Cockpit zeigt „DNS: direkt – ausgeschaltet“; der Test nennt wieder deinen Internetanbieter | |

## 4 · Einstellungen, Sprache, Über, Diagnose

| # | Schritt | Erwartet | ✔/✘ |
|---|---|---|---|
| 4.1 | Einstellungen → Sprache „English“, App neu starten | Gesamte Oberfläche englisch, auch Infobereich-Menü | |
| 4.2 | Alle sechs Seiten durchklicken | Keine deutschen Reste, nichts abgeschnitten | |
| 4.3 | Sprache „Wie Windows“, neu starten | Sprache der VM | |
| 4.4 | Einstellungen → Über | Version 3.0.0…, MIT, WinDivert LGPL v3, „kompatibel mit WireGuard®“ | |
| 4.5 | „Lizenzen anzeigen“ | Beide Lizenztexte öffnen sich | |
| 4.6 | „Ratio VPN unterstützen“ | Öffnet die Ko-fi-Seite im Browser. Der Link erscheint in der App **nur hier** | |
| 4.7 | „Diagnose exportieren“ | Zip mit `info.txt`, `fehler.log` (ggf. `absturz.log`). **Kein** `settings.json`, keine `.conf`, kein Schlüssel im Text | |
| 4.8 | „Mit Windows starten“ einschalten, ab- und anmelden | Ratio VPN läuft minimiert, ohne UAC-Abfrage | |

## 5 · Updates

Voraussetzung: Update-Schlüssel eingetragen, zwei Beta-Releases auf GitHub (`v3.0.0-beta.1`, `v3.0.0-beta.2`).

| # | Schritt | Erwartet | ✔/✘ |
|---|---|---|---|
| 5.1 | beta.1 installieren, Einstellungen → „Beta-Updates“ einschalten → „Jetzt suchen“ | „Version 3.0.0-beta.2 ist verfügbar“ mit Hinweisen aus dem Changelog | |
| 5.2 | Infobereich-Menü | Eintrag „Update verfügbar: 3.0.0-beta.2“ | |
| 5.3 | „Update laden und installieren“ → Ja | Fortschritt in Prozent, Installer startet, App beendet sich | |
| 5.4 | Installer durchlaufen | Danach läuft beta.2; Verbindungen, Regeln und Einstellungen sind erhalten | |
| 5.5 | „Beta-Updates“ aus → „Jetzt suchen“ (solange es kein fertiges 3.0.0 gibt) | „… ist aktuell“ oder „noch keine Version veröffentlicht“ – keine Fehlermeldung | |
| 5.6 | Netzwerk der VM trennen → „Jetzt suchen“ | „GitHub ist gerade nicht erreichbar“ nur in der Statuszeile; keine rote Hinweisleiste, kein Pop-up | |
| 5.7 | App offline starten und 1 Minute warten | Keine Meldung zur Update-Prüfung | |

Manipulationsprobe (einmal vor 3.0.0, an einem Test-Fork oder mit lokal ersetzten Dateien):

| # | Schritt | Erwartet | ✔/✘ |
|---|---|---|---|
| 5.8 | In einem Test-Release `latest.json` nachträglich ändern (ein Zeichen) | „Das Update wurde abgelehnt: Die Signatur … ist ungültig.“ Nichts wird geladen | |
| 5.9 | Im Test-Release den Installer durch eine andere Datei gleichen Namens ersetzen | „… Der Installer passt nicht zur Prüfsumme.“ Nichts wird gestartet | |

## 6 · Umstieg von 2.0 und Deinstallation

| # | Schritt | Erwartet | ✔/✘ |
|---|---|---|---|
| 6.1 | (Snapshot zurück) Lose `RatioVPN.exe` 2.0 starten, zwei Verbindungen und eine Regel anlegen, Autostart an. Dann 3.0 installieren und starten | 2.0 wird beendet, 3.0 zeigt Verbindungen und Regel; keine Ersteinrichtung | |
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

## Ergebnis

- Datum, getesteter Build (Commit oder Tag), Windows-Versionen:
- Offene ✘ mit kurzer Beschreibung:
