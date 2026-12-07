# DNS durch den Tunnel – Entwurf

Stand: 2026-12-06 · Teil 3 (vorher: Länderwahl, danach: Länder-Tipps Variante B, dann Fenster-Regeln speichern)

## Worum es geht und warum

Windows fragt Namen (z. B. `netflix.com`) fast immer über den Systemdienst **Dnscache** (läuft in `svchost.exe`) ab.
Die Pakete gehören also nicht dem Programm, das gefragt hat. Ratio VPN lässt sie heute deshalb direkt ins Internet,
meist an den Router bzw. den Internetanbieter. Den DNS-Server aus der WireGuard-Datei (`DNS = …`) liest
`WgConfig` zwar ein, benutzt ihn aber nie. Das README rät nur dazu, im Browser „Sicheres DNS“ einzuschalten.

Folgen heute:
- Der Internetanbieter sieht jede Seite, die ein Programm über das VPN aufruft (DNS-Leck).
- Provider-Sperren per DNS (z. B. die Sperrliste der deutschen Provider) greifen trotz VPN. Das passt nicht zu den
  Tipps unter „Freiheit & Zensur“ aus Teil 1.

Der Nutzer konnte selbst nicht sagen, woran er den Erfolg merken würde. Ich habe Folgendes vorgeschlagen, und er hat zugestimmt:
1. Ein DNS-Leak-Test (z. B. dnsleaktest.com) zeigt den DNS-Server des VPN-Anbieters, nicht mehr den eigenen Anbieter.
2. Per DNS gesperrte Seiten laden.
3. Die App zeigt sichtbar an, worüber DNS gerade läuft:
   - „DNS: über wg-NL-12 (🇳🇱 Niederlande)“
   - „DNS: direkt – kein Tunnel verbunden“
   - „DNS: direkt – ausgeschaltet“

## Ziele

- Namensanfragen des Windows-Dienstes laufen durch **einen** verbundenen Tunnel, an den DNS-Server dieses Tunnels.
- IPv4- und IPv6-Anfragen werden beide abgefangen. Windows fragt oft zuerst den Router über IPv6; das darf nicht vorbei rutschen.
- Lokale Namen (Router, Drucker, NAS) funktionieren weiter.
- Ist kein passender Tunnel verbunden, läuft DNS wie bisher direkt. Der PC verliert nie das Internet, nur weil das VPN wackelt.
- Status in der App sichtbar (Cockpit) und abschaltbar (Einstellungen).

## Nicht-Ziele

- **Pro Programm ein eigener DNS-Weg** (Chrome über Indien fragt den indischen DNS-Server): verworfen, siehe Wege.
- Erkennen, welches Programm welche Seite aufruft (ETW „Microsoft-Windows-DNS-Client“): kommt in Variante B der
  Länder-Tipps, nur zur Anzeige.
- Verschlüsseltes DNS von Windows selbst (DoH über Port 443) und DNS-over-HTTPS im Browser: bleiben unberührt.
  Sie sind ohnehin verschlüsselt.
- Programme, die selbst DNS-Pakete schicken (nicht über Dnscache): Ein Programm mit VPN-Regel und öffentlichem
  DNS-Server geht schon heute durch den Tunnel. Fragt es den Router im LAN, bleibt das wie bisher direkt. Das ist ein
  bekannter Rest und gehört in die README.

## Anti-Ziele (wäre ein Fehlschlag, auch wenn es „funktioniert“)

- Internet am ganzen PC fällt aus oder wird spürbar langsam, wenn ein Tunnel hängt.
- `fritz.box`, Druckernamen oder Namen im Firmennetz gehen nicht mehr.
- Windows-Einstellungen (Adapter-DNS, Registry) werden dauerhaft verändert und bleiben nach einem Absturz kaputt.

## Wege

| Weg | Abwägung |
|---|---|
| **1. Alle Anfragen des Windows-Dienstes durch einen Tunnel** (gewählt) | Klein und verlässlich, keine Systemänderung. Auch Programme ohne VPN fragen über den VPN-Server: für die Privatsphäre eher gut, für die Funktion egal. Preise und Sperren hängen an der IP der Verbindung, nicht am DNS-Server. |
| 2. Jedes Programm fragt über seinen eigenen Tunnel | Die App müsste raten, welches Programm hinter einer Dnscache-Anfrage steckt (ETW, zeitliche Zuordnung). Windows speichert Antworten zwischen und gibt sie allen Programmen, also käme oft trotzdem die „falsche“ Antwort. Fehleranfällig. |
| 3. Windows auf verschlüsseltes DNS umstellen | Ändert Windows-Einstellungen; nach einem Absturz bleiben sie stehen. Der DNS-Anbieter sieht die echte IP. |

Der Nutzer hat mir die Wahl überlassen; Weg 1 ist meine Entscheidung.

## Wie es funktioniert (Weg 1)

### Welche Pakete

- Ausgehend, **UDP oder TCP mit Zielport 53**, Besitzer ist der **Prozess des Dienstes Dnscache**. Die PID ermittelt
  die App über den Dienststeuerungs-Manager (`QueryServiceStatusEx`). Sie wird zwischengespeichert und neu geholt,
  wenn der Dienst neu startet. Andere `svchost`-Prozesse sind nicht betroffen.
- Ziel-IP egal: meist der Router (LAN, auch IPv6 link-local), sonst der DNS-Server des Anbieters.
- Der WinDivert-Filter (`outbound and !loopback and (tcp or udp)`) fängt diese Pakete heute schon. Es kommt nur eine
  Entscheidung im `RoutingEngine` hinzu, vor der LAN-Ausnahme.

### Lokale Namen bleiben direkt

Die App liest den Fragenamen aus dem DNS-Paket (nur Kopfteil und erste Frage, kein vollständiger DNS-Parser). Direkt
bleiben:
- einteilige Namen (`drucker`, `nas`)
- Endungen `.local`, `.lan`, `.home`, `.home.arpa`, `.internal`, `.intranet`, `.corp`, `.fritz.box`, `.box`
- Rückwärtsanfragen für private Netze (`*.10.in-addr.arpa`, `168.192.in-addr.arpa`, `16–31.172.in-addr.arpa`,
  `254.169.in-addr.arpa`, IPv6 `*.ip6.arpa` für `fe80::/10` und `fc00::/7`)
- die DNS-Suffixe der Netzwerkadapter (z. B. Firmennetz `firma.local` oder `corp.example.com`): einmal pro Minute aus
  den Adapterdaten (`NetworkInterface.GetIPProperties().DnsSuffix`) übernommen.
- die Servernamen aller Tunnel (`Endpoint = name:port`). Sonst hinge das Neuverbinden eines Tunnels an genau dem
  Tunnel, der gerade neu verbindet. (meine Entscheidung)

Pakete, die sich nicht lesen lassen, bleiben ebenfalls direkt.

### UDP: Weiterleiten statt Adresse umschreiben

Das ursprüngliche Paket wird verworfen. Die App baut ein neues IPv4-UDP-Paket:
- Absender ist die Tunneladresse mit einem freien Port aus einer eigenen Tabelle.
- Ziel ist der DNS-Server des Tunnels, Port 53.
- Inhalt: die unveränderte DNS-Nutzlast.

Kommt die Antwort aus dem Tunnel (wird vor dem normalen NAT geprüft), baut die App ein Antwortpaket in der
**Adressfamilie der ursprünglichen Anfrage** (v4 oder v6) und speist es als eingehend ein:
- Absender: ursprüngliches Ziel (Router-IP, Port 53)
- Empfänger: ursprünglicher Absender und Port
- auf derselben Schnittstelle wie die Anfrage

So funktionieren auch IPv6-Anfragen an den Router, obwohl der Tunnel nur IPv4 fährt. Einträge verfallen nach
10 Sekunden ohne Antwort.

Dafür braucht `IpPacket` einen Baustein, der ein UDP-Paket für IPv4 bzw. IPv6 samt Prüfsummen zusammensetzt.

### TCP 53 (selten, bei sehr großen Antworten)

- **IPv4:** wie das normale NAT, nur zusätzlich mit umgeschriebenem Ziel (DNS-Server des Tunnels). Der NAT-Eintrag
  merkt sich die ursprüngliche Ziel-IP und setzt sie auf dem Rückweg als Absender ein.
- **IPv6:** verwerfen. Windows weicht dann auf einen anderen Server bzw. IPv4 aus.

### Welcher DNS-Server

- Die erste IPv4-Adresse aus `DNS = …` der Tunneldatei. Namen wie Suchdomänen in derselben Zeile werden übersprungen.
- Fehlt sie, nimmt die App `1.1.1.1` durch den Tunnel. Der Anbieter sieht dann trotzdem nur die VPN-IP. (meine Entscheidung)
- Liegt die Adresse nicht in den `AllowedIPs` des Tunnels (geteilte Konfiguration), ist der Tunnel für DNS ungeeignet.

### Welcher Tunnel („DNS-Tunnel“)

Einstellung **„Namensauflösung (DNS) durch das VPN“** mit den Werten:
- **Automatisch** (Standard, meine Entscheidung)
- **Aus**
- ein bestimmter Tunnel

**Automatisch** wählt unter den Tunneln, die laufen, bereit und eingeschaltet sind (wie die Automatik: `IsReady`, nicht
`IsFailed`) und für DNS geeignet sind:
1. bevorzugt einen, den gerade ein Programm nutzt,
2. dann den zuverlässigsten,
3. dann nach Name.

Der gewählte Tunnel bleibt, solange er bereit, nicht ausgefallen und für DNS gesund ist (siehe Ausfall); sonst wird
sofort neu gewählt. Ein ruhiger Tunnel ohne frischen Empfang ist kein Grund zu wechseln, damit DNS nicht hin und her
springt. (meine Entscheidung) Automatisch startet die App dafür
**keinen** Tunnel. Kein Tunnel verbunden heißt DNS direkt.

**Ein bestimmter Tunnel:** Ist er nicht verbunden, läuft DNS direkt, mit Hinweis im Status. Die App startet ihn nicht extra.

Die Auswahl läuft im selben Takt wie Automatik und Länderwahl, im Kern (`VpnController` / eigene kleine Klasse),
nicht pro Paket. Das `RoutingEngine` bekommt nur „DNS-Tunnel = X oder keiner“.

### Ausfall

**Eigene DNS-Gesundheit pro Tunnel** (meine Entscheidung): Bleiben **3 weitergeleitete Anfragen hintereinander**
jeweils **3 Sekunden** ohne Antwort, gilt der Tunnel für **2 Minuten** als ungeeignet für DNS. Das deckt falsche
`DNS = …`-Adressen oder einen ausgefallenen Resolver des Anbieters ab, obwohl der Tunnel selbst läuft. Danach darf
er wieder gewählt werden. Jede Antwort setzt den Zähler zurück. Im Status steht dann z. B. „DNS: direkt – DNS-Server
von wg-NL-12 antwortet nicht“.

Wird der DNS-Tunnel ungeeignet (getrennt, ausgeschaltet, gelöscht, ausgefallen, DNS antwortet nicht), fällt DNS sofort auf direkt bzw. einen
anderen Tunnel zurück. Windows wiederholt unbeantwortete Anfragen selbst; es gibt also höchstens kurz einen Hänger,
nie einen Ausfall. Bewusst hingenommen: Bei Ausfall gehen Namen kurz direkt raus. Das ist kein IP-Leck; Programme mit
Kill-Switch bleiben blockiert.

### Zwischenspeicher von Windows

Beim Wechsel des DNS-Wegs (an/aus, anderer Tunnel, Start) leert die App den Windows-DNS-Zwischenspeicher
(`DnsFlushResolverCache` aus `dnsapi.dll`). Sonst liefert Windows noch alte, vom Anbieter gesperrte Antworten.

### Anzeige

- **Cockpit:** eine Zeile „DNS: über wg-NL-12 (🇳🇱 Niederlande)“ / „DNS: direkt – kein Tunnel verbunden“ /
  „DNS: direkt – ausgeschaltet“, dazu die Zahl der weitergeleiteten Anfragen seit Start.
- **Einstellungen:** Auswahl wie oben mit einem Satz Erklärung, dazu ein Hinweis auf eigene DNS-Filter
  (Pi-hole, AdGuard Home): „Nutzt du einen eigenen DNS-Filter im Heimnetz, schalte das aus.“
- **README:** den alten DNS-Hinweis ersetzen.

### Einstellungen speichern

Neues Feld für den Modus bzw. die Tunnel-ID. Wie bei der Länderwahl in den v2-Extras speichern, damit 1.0 nichts
verliert und nichts falsch liest.

## Tests (Linux-Testlauf, wie bisher)

Im `RoutingEngine` mit gefälschtem Prozess-Lookup, gefälschter Dnscache-PID und Test-Tunnel prüfen:
- v4-Anfrage an den Router geht neu gebaut an den Tunnel-DNS; die Antwort kommt mit Router-Adresse zurück.
- v6-Anfrage geht als v4 in den Tunnel; die Antwort kommt als v6 zurück.
- Lokale Namen, Rückwärtsanfragen privater Netze und Adapter-Suffixe bleiben direkt.
- Andere PIDs, Modus „Aus“ und kein DNS-Tunnel ergeben direkt.
- TCP v4 mit umgeschriebenem Ziel und Rückweg; TCP v6 wird verworfen.
- Abgelaufene Einträge verfallen.

Dazu Tests für die Tunnelauswahl (Bevorzugung, Wechsel bei Ausfall, fester Tunnel getrennt ergibt direkt), für die
Status-Texte und für Speichern und Laden.

## Dem Bauenden überlassen

- Genaue Klassennamen und Aufteilung, Portbereich der Weiterleitungstabelle.
- Wie der Dnscache-PID-Lookup und der Cache-Leerer hinter Schnittstellen versteckt werden (für Tests).
- Texte und Platzierung im Cockpit bzw. in den Einstellungen im bestehenden Stil.
