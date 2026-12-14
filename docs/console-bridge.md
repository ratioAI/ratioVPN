# Anbindung von Ratio Console

Ratio Console (die Konsolen-Oberfläche für einen eigenen Spiele-PC) steuert Ratio VPN über eine Named Pipe und leitet ihren Browser über einen lokalen SOCKS5-Proxy, der an ein Land gebunden ist. Diese Seite beschreibt das Protokoll so, dass sich ein Client danach bauen lässt.

## Freigabe

- Die Pipe läuft immer mit, solange Ratio VPN läuft (mit Oberfläche oder im Hintergrundmodus). Proxys öffnen sich nur auf Anfrage (`assign`).
- Ohne **„Ratio Console erlauben“** (Einstellungen, standardmäßig aus) beantwortet Ratio VPN nur `hello`; jede andere Anfrage bekommt den Fehler `disabled`. Wird die Freigabe ausgeschaltet, schließen sich alle Proxys sofort.
- `RatioVPN.exe --hintergrund-einrichten` schaltet die Freigabe ein.
- Die Pipe prüft nicht, welches Programm verbindet. Solange die Freigabe an ist, kann jedes Programm eines angemeldeten Benutzers alle Anfragen stellen (also auch den Kill-Switch ausschalten), und jedes Programm auf diesem PC kann einen geöffneten Proxy nutzen. Auf dem Konsolen-PC ist das gewollt.

## Pipe

- Name: `ratiovpn-control` (vollständig `\\.\pipe\ratiovpn-control`), Byte-Modus, bis zu vier Verbindungen gleichzeitig.
- Rechte: SYSTEM und Administratoren Vollzugriff, interaktiv angemeldete Benutzer lesen und schreiben, Anmeldungen über das Netzwerk sind verweigert. Ein Standardkonto wie „Konsole“ darf also verbinden, ein anderer PC nicht.
- Eine Nachricht pro Zeile, JSON in UTF-8, Zeilenende `\n` (ein `\r` davor wird ignoriert). Eine Zeile ohne Zeilenende am Ende der Verbindung zählt nicht.
- Anfragen einer Verbindung werden nacheinander beantwortet; Antworten und Ereignisse kommen in der Reihenfolge, in der sie entstehen.
- Nimmt der Client 10 Sekunden lang keine Zeile ab, trennt Ratio VPN die Verbindung.
- Trennt der Client, gibt Ratio VPN alle Proxys frei, die diese Verbindung angefordert hat.

## Anfragen und Antworten

Anfrage: `{"id":1,"op":"status"}`. `id` ist eine ganze Zahl ab 0 und kommt in der Antwort zurück.

Erfolg: `{"id":1,"ok":true, …}`. Fehler: `{"id":1,"ok":false,"error":"…"}`.

| `op` | Felder der Anfrage | Antwort bei Erfolg |
|---|---|---|
| `hello` | – | `"version":1,"app":"3.0.0","enabled":true` (`enabled` = Freigabe an) |
| `status` | – | `"killSwitch":true,"connections":[…],"proxies":[…]` (siehe unten) |
| `connect` | `"country":"DE"` | nur `ok`. Ein Server des Landes wird verbunden; einer, der schon verbunden ist oder gerade verbindet, genügt. |
| `assign` | `"country":"DE"` | `"port":51234,"tunnel":"ab12cd34","publicIp":"185.1.2.3"`. Öffnet den Proxy des Landes oder teilt einen offenen. Ohne bereiten Server sind `tunnel` und `publicIp` `null`; der Proxy läuft trotzdem und lehnt Verbindungen ab, bis ein Server bereit ist. |
| `release` | `"port":51234` | nur `ok`. Gibt eine Anforderung dieser Verbindung frei; mit der letzten Freigabe schließt der Proxy. |
| `killswitch` | `"on":true` | `"killSwitch":true`. Setzt den Kill-Switch von Ratio VPN (Ratio Console fragt vorher nach). |
| `subscribe` | – | nur `ok`. Ab jetzt kommen Ereignisse über diese Verbindung. |

Mehr Operationen gibt es nicht: kein Import, kein Löschen, keine Regeln.

### `status`

```json
{"id":2,"ok":true,"killSwitch":true,
 "connections":[{"id":"ab12cd34","name":"wg-DE-1","country":"DE","state":"connected","publicIp":"185.1.2.3"}],
 "proxies":[{"port":51234,"country":"DE","tunnel":"ab12cd34","state":"connected"}]}
```

- `connections[].state`: `connected` (verbunden und antwortet), `connecting`, `down` (eingeschaltet, aber ausgefallen oder nicht verbunden) oder `off` (getrennt).
- `connections[].country`: Ländercode (von Hand gesetzt oder erkannt), `""` ohne Land. `publicIp` ist `null`, solange keine IP bekannt ist.
- `proxies[].tunnel`: Server, den neue Verbindungen des Proxys nehmen, oder `null`; `state` ist dann `down`, sonst `connected`.

### Server je Land

- Der Proxy nimmt nur Server, deren Land in dieser Sitzung bestätigt ist (von Hand gesetzt oder von der IP-Prüfung erkannt). Nach dem Start von Ratio VPN dauert das einige Sekunden.
- Bevorzugt werden Server ohne Programmregel, dann solche mit wenig Ausfällen in den letzten 24 Stunden, dann nach Name.
- Der gewählte Server bleibt, bis er ausfällt. Dann nimmt der Proxy den nächsten bereiten Server desselben Landes (`failover`); bestehende Verbindungen über den alten Server brechen ab.

## Fehler

| `error` | Bedeutung |
|---|---|
| `bad-request` | Kein JSON, kein Objekt, Schlüssel doppelt, zu tief verschachtelt (mehr als 4 Ebenen), `id` fehlt oder ist keine ganze Zahl ab 0, `op` ist kein Text, ein Feld fehlt oder hat den falschen Typ (`country` muss `^[A-Z]{2}$` sein, `port` 1–65535, `on` true/false). Auch `release` für einen Port, den diese Verbindung nicht angefordert hat. |
| `unknown-op` | `op` ist unbekannt. |
| `too-long` | Die Zeile hatte mehr als 64 KiB (65 536 Byte UTF-8 ohne Zeilenende); sie wurde verworfen. |
| `disabled` | „Ratio Console erlauben“ ist aus (alles außer `hello`). |
| `no-server` | Für das Land gibt es keine Verbindung (`connect`, `assign`). |
| `failed` | Unerwarteter Fehler in Ratio VPN; Einzelheiten stehen im Protokoll. |

Konnte Ratio VPN die `id` nicht lesen (`bad-request`, `too-long`), steht in der Antwort `"id":null`. Nach jedem Fehler bleibt die Verbindung offen.

## Ereignisse

Ereignisse haben keine `id` und kommen erst nach `subscribe`. Felder ohne Wert fehlen.

| Ereignis | Beispiel | Wann |
|---|---|---|
| `down` | `{"event":"down","country":"DE"}` | Kein Server des Landes ist mehr bereit. |
| `up` | `{"event":"up","country":"DE","tunnel":"ab12cd34"}` | Ein Land hat wieder (oder erstmals) einen bereiten Server. |
| `failover` | `{"event":"failover","country":"DE","tunnel":"ef56gh78"}` | Der Proxy des Landes wechselt auf einen anderen Server. |
| `ip` | `{"event":"ip","country":"DE","tunnel":"ef56gh78","publicIp":"185.1.2.4"}` | Neue öffentliche IP für den aktuellen Server des Landes, z. B. nach `up` oder `failover`. |
| `killswitch` | `{"event":"killswitch","on":false}` | Der Kill-Switch wurde umgeschaltet (auch in Ratio VPN selbst). |

Ereignisse gibt es für jedes Land mit Verbindungen, auch ohne offenen Proxy.

## Proxy

- SOCKS5 nach RFC 1928 auf `127.0.0.1`, nur `CONNECT`, ohne Anmeldung. Ziele als Hostname oder IPv4-Adresse; IPv6 lehnt der Proxy ab.
- Hostnamen löst der Proxy über den DNS-Server des Tunnels auf (ohne `DNS =` in der Datei: 1.1.1.1 durch den Tunnel), Zwischenspeicher höchstens 5 Minuten.
- Jede Verbindung des Proxys läuft über eine Port-Regel durch den Tunnel. Ist der Tunnel nicht verbunden, geht kein Paket hinaus, auch bei ausgeschaltetem Kill-Switch. Nach dem Schließen bleibt die Regel 4 Minuten stehen.
- Ziele auf diesem PC (127.0.0.0/8, eigene Adressen) sowie 0.0.0.0/8, Multicast und Broadcast lehnt der Proxy ab.
- Antwort-Codes: `0x01` kein Server bereit, `0x02` Ziel nicht erlaubt oder Port-Regel nicht möglich, `0x03` Netz nicht erreichbar, `0x04` Name unbekannt oder Ziel nicht erreichbar, `0x05` Verbindung abgelehnt, `0x07` anderer Befehl als `CONNECT`, `0x08` IPv6. Bietet der Client keine Anmeldung „ohne“ an, wählt der Proxy die Methode `0xFF` und trennt.
- Chromium (WebView2, Edge) startet man mit `--proxy-server=socks5://127.0.0.1:<port>`; dann gibt es die Hostnamen an den Proxy weiter und löst sie nicht selbst auf.

## Hintergrundmodus

Ratio Console läuft unter einem Standardkonto, Ratio VPN braucht Administratorrechte. Deshalb kann Ratio VPN ohne Fenster als SYSTEM laufen:

- `RatioVPN.exe --hintergrund-einrichten` (als Administrator) kopiert Verbindungen und Regeln des aufrufenden Benutzers nach `%ProgramData%\RatioVPN` (Zugriff nur SYSTEM und Administratoren, Schlüssel neu mit DPAPI im Maschinenbereich), schaltet „Ratio Console erlauben“ ein und legt die Aufgabe „Ratio VPN Hintergrund“ an: als SYSTEM beim Systemstart, ohne Zeitlimit. Lässt sich Ratio VPN nicht starten, versucht es die Aufgabenplanung jede Minute erneut (dreimal). Kommt danach die Paketumleitung nicht hoch (beim Systemstart sind Treiber und Filterdienst manchmal noch nicht bereit), versucht es der Hintergrund selbst jede Minute erneut, bis zu zehnmal, und endet dann mit Exit-Code 1.
- `RatioVPN.exe --hintergrund` ist das, was die Aufgabe startet.
- Ein zweites `--hintergrund-einrichten` lässt die Einstellungen in `%ProgramData%\RatioVPN`, wie sie sind (dort hat seit der ersten Einrichtung alles gespeichert), schaltet nur „Ratio Console erlauben“ wieder ein und legt die Aufgabe neu an. Liegen dort Einstellungen ohne Markierung, sichert es sie als `settings.vorher-<Zeitpunkt>.json`, bevor es sie ersetzt.
- Beide Befehle beenden vorher ein laufendes Ratio VPN (Hintergrund oder Oberfläche), damit nichts mehr an den alten Ort schreibt.
- `RatioVPN.exe --hintergrund-entfernen` löscht die Aufgabe, schreibt die Einstellungen ins Profil des aufrufenden Benutzers zurück und stellt „Ratio Console erlauben“ so ein wie vor der Einrichtung. Einstellungen, Sicherungen und Markierung im Maschinenordner löscht es.
- Beide Befehle schreiben ihr Ergebnis auf die Standardausgabe und ins Protokoll; Exit-Code 0 heißt erledigt, 1 fehlgeschlagen.
- Hat jemand die Rechte des Ordners erweitert (etwa mit „Fortsetzen“ im Explorer), nutzt Ratio VPN ihn nicht mehr: Die Oberfläche arbeitet mit dem Benutzerprofil und zeigt einen Hinweis, der Hintergrund startet nicht und schreibt den Grund ins Protokoll. Ein erneutes `--hintergrund-einrichten` setzt die Rechte zurück.
- Startet jemand die Oberfläche, beendet sich der Hintergrund und die Oberfläche übernimmt samt Pipe; beim Schließen, beim Abmelden und nach einem Absturz startet sie die Aufgabe wieder. Bricht jemand ein Update ab, startet der Installer sie. Für einen Client heißt das: die Pipe ist kurz weg, dann wieder da.
- Grenze: Als SYSTEM sieht Ratio VPN die Fenster der angemeldeten Benutzer nicht. Im Hintergrund gelten Programmregeln, Länderwahl, Automatik-Regeln ohne Fenstertitel, DNS und IP-Prüfung; Fenster-Regeln und Automatik-Regeln mit Fenstertitel greifen nicht. Blockaden, die die Automatik für eine Regel mit Fenstertitel gesetzt hat, bleiben bis zum Ende des Programms.
