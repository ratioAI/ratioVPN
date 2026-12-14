# Pipe-Protokoll zwischen Ratio Console und Ratio VPN

Ratio Console steuert Ratio VPN über die Named Pipe `\\.\pipe\ratiovpn-control`. Jede Nachricht ist ein JSON-Objekt
in einer eigenen Zeile, kodiert als UTF-8 und mit `\n` abgeschlossen. Eine Zeile darf höchstens 64 KiB lang sein.

## Anfragen und Antworten

Eine Anfrage trägt eine Nummer `id` (ganze Zahl ab 0) und eine Operation `op`. Die Antwort trägt dieselbe `id`. Antworten
können in anderer Reihenfolge ankommen, als die Anfragen gestellt wurden.

```
→ {"id":1,"op":"status"}
← {"id":1,"ok":true,"killSwitch":true,"connections":[…],"proxies":[…]}
← {"id":2,"ok":false,"error":"no-server"}
```

| `op` | Felder der Anfrage | Felder der Antwort |
|---|---|---|
| `hello` | – | `version` (1), `app` (Version von Ratio VPN), `enabled` |
| `status` | – | `killSwitch`, `connections`, `proxies` |
| `connect` | `country` | – (verbindet einen Server dieses Landes) |
| `assign` | `country` | `port`, `tunnel`, `publicIp` |
| `release` | `port` | – |
| `killswitch` | `on` (`true`/`false`) | `killSwitch` |
| `subscribe` | – | – (ab jetzt kommen Ereignisse) |

- `country` ist ein Ländercode aus zwei Großbuchstaben (ISO 3166-1, z. B. `DE`).
- `connections`: `[{"id","name","country","state","publicIp"}]`, `state` ist `connected`, `connecting`, `down` oder `off`.
  Eine Verbindung ohne bestätigtes Land hat `"country":""`.
- `proxies`: `[{"port","country","tunnel","state"}]`, `state` ist `connected` oder `down`.
- `assign` öffnet den SOCKS5-Proxy des Landes auf `127.0.0.1:<port>` oder teilt einen schon offenen. Jedes `assign`
  braucht später ein `release` mit demselben Port; der letzte Nutzer schließt den Proxy. Trennt die Konsole die
  Pipe, gibt Ratio VPN alle Proxys dieser Verbindung frei.

## Fehler

| `error` | Bedeutung |
|---|---|
| `bad-request` | Zeile kein JSON-Objekt, `id` fehlt, falscher Typ oder ungültiger Wert |
| `unknown-op` | unbekannte Operation |
| `too-long` | Zeile länger als 64 KiB (ohne `id`) |
| `disabled` | „Ratio Console erlauben“ ist aus; nur `hello` funktioniert |
| `no-server` | das Land hat keine Verbindung in Ratio VPN |
| `failed` | unerwarteter Fehler in Ratio VPN (steht in dessen Protokoll) |

Nach einem Fehler bleibt die Verbindung offen.

## Ereignisse

Nach `subscribe` schickt Ratio VPN Ereignisse ohne `id`. Felder ohne Wert fehlen.

| `event` | Felder | Bedeutung |
|---|---|---|
| `down` | `country` | kein Server des Landes ist mehr verbunden |
| `up` | `country`, `tunnel` | ein Server des Landes ist wieder verbunden |
| `failover` | `country`, `tunnel` | ein anderer Server desselben Landes hat übernommen |
| `ip` | `country`, `tunnel`, `publicIp` | neue öffentliche IP |
| `killswitch` | `on` | der Kill-Switch wurde umgeschaltet |

## Verhalten der Konsole

- Ohne Pipe versucht die Konsole alle 2 s neu zu verbinden. Danach: `hello`, `subscribe`, dann jede Sekunde `status`.
- Eine Anfrage ohne Antwort nach 5 s gilt als fehlgeschlagen. Eine Zeile über 64 KiB beendet die Verbindung.
- Die Konsole nimmt die Pipe nur an, wenn sie SYSTEM oder den Administratoren gehört. Eine Pipe, die ein Programm
  des Kontos „Konsole“ angelegt hat, wird ignoriert.
- Der Browser zeigt Seiten nur, wenn der letzte Status höchstens 2 s alt ist und der zugeteilte Proxy des gewählten
  Landes einen bereiten Server hat (`proxies[].state` `connected`, `tunnel` gesetzt). Ohne Proxy des Landes gilt es
  als verbunden, sobald ein Server `connected` meldet. `down`, Fehler und eine getrennte Pipe sperren sofort.
- Fehlt der zugeteilte Port in einem Status, der nach der Zuteilung angefragt wurde, fordert die Konsole einen neuen an.

## Rechte und Freigabe

- Pipe-Rechte: SYSTEM und Administratoren Vollzugriff, interaktive Benutzer Lesen und Schreiben, Netzwerk verweigert.
- Pipe und Proxy sind in Ratio VPN aus, bis dort „Ratio Console erlauben“ eingeschaltet ist.
  `RatioVPN.exe --hintergrund-einrichten` schaltet es ein.
- Erlaubt sind nur die Operationen oben. Verbindungen importieren, löschen oder Regeln ändern geht über die Pipe nicht.
- Solange die Freigabe an ist, kann jedes Programm auf dem PC den Proxy nutzen. Auf dem Konsolen-PC ist das gewollt.
