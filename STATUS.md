# STATUS

Stand: 2026-12-20 · Umbau auf **GameDeLux Audio System – CONSOLE V2** (Masterplan Rev. 2), Phasen A–C

## GAS CONSOLE V2 (2026-12-20)

| Funktion | Stand |
|---|---|
| Rebranding „GameDeLux Audio System“, Setup-/Verknüpfungsnamen | gebaut; Setup ungetestet |
| Treiber: 11 „GAS … IN“, 9 „GAS … OUT“, 9 „GAS INTERN …“ | erzeugt; **VM-Test offen** (erwartet: 29 Endpunkte, 9/9 Kabel) |
| Rollen + UUID, Standard (11 virtuelle Eingänge, 11 Ausgangsrollen), Migration Schema 2 | Unit-Tests; **auf dem PC getestet**: alte Sitzung migriert, `session.schema1.backup.json` angelegt, App startet, Engine verbunden |
| Monitor Personal / Stream Preview | Signaltest in der echten Engine (IPC-Test) + Unit-Tests; am PC noch nicht angehört |
| Sidetone je Mic (Clean/Processed/Follow Fader, nur Monitor) | Signaltest −20 dB vor dem Fader + Unit-Tests; am PC noch nicht angehört |
| Panic als Latch nach der Summe (öffentliche Ausgänge, Monitor läuft) | Signaltest + Unit-Tests; Bedienung am PC ungetestet |
| Reconnect Audio (Host-Befehl `reconnect`) | IPC-Test; am PC ungetestet |
| Kein stiller Wechsel auf Lautsprecher (Watchdog) | Code; ungetestet mit echtem Geräteausfall |
| Oberfläche CONSOLE V2 nach Entwurf: Abschnittsbänder mit Anzahl, Kanalkopf mit Zahnrad, Gain/Pan, EQ/COMP/GATE/DUCK 2×2, XY-Pad, Meter·Fader·Tastenspalte, Control Room, Statuspille | **auf dem PC angesehen** (2026-12-20): läuft, Routing-Fenster öffnet, Einstellungen öffnen, Monitor Personal/Stream umschaltbar, Reconnect „ok“ |
| XY-Pad: X = Pan (gleicher Wert wie der Knopf), Y = Stereobreite (M/S in der Engine) | Signaltest (L/R 0,5/0,1 → Breite 0: 0,3/0,3; Breite 2: 0,7/−0,1) + Unit-Tests; Mono-Mics: Y gesperrt (Tone folgt mit EQ-DSP) |
| GAS ohne VoiceMeeter | **auf dem PC getestet** (2026-12-20 14:22): Monitor direkt auf „Lautsprecher (Razer Kraken V3 X)“, VoiceMeeter 60 s beendet → Host ohne Fehler, Stream-Bus mit Pegel, danach VoiceMeeter wieder gestartet. VoiceMeeter/VB-CABLE werden nie automatisch als Monitor gewählt; Monitor über geschlossenes VoiceMeeter wird gemeldet |
| Themes CONSOLE V2 (Standard) und RELAY | Unit-Test (Kontrast WCAG) |
| Kanal-DSP in der Engine: Gate → EQ (bis 8 Bänder, RBJ-Biquads) → Kompressor (Soft-Knee) → Ducking (Sidechain-Quelle frei wählbar), vor dem Fader, An/Aus weich überblendet, Gain-Reduction im Meter-Ereignis | Signaltests (Hochpass entfernt Gleichanteil, Shelf +6 dB, Kompressor −18 dB/4:1 → −15 dB, GR 9 dB gemeldet, Make-up, Gate zu/offen, Ducking −12 dB, kein Selbst-Ducking, Unsinnswerte begrenzt); **am PC** (2026-12-20 19:58): Kompressor an Mic 1 eingeschaltet, Punkt gezogen (−35 dB, 5,3:1), Gain-Reduction-Balken zeigt echte Absenkung, danach zurückgesetzt und aus |
| DSP-Editor im Kanal: Taste zeigt Editor im Feld unter den Tasten, zweiter Klick an/aus (grün), Doppelklick setzt zurück, EQ-Punkte frei ziehbar (Rad = Q, Rechtsklick = Band an/aus), großer Editor mit Zahlenfeldern | Unit-Test; **am PC**: EQ-Punkt gezogen (Kurve folgt), Doppelklick-Reset, großer Editor öffnet mit allen Bändern |
| Routing-Fenster neu (gezeichnete Matrix, passt sich der Fenstergröße an) | **am PC**: öffnet in unter 3 s (vorher ca. 10 s), alle Quellen/Ziele sichtbar, Farblegende POST/PRE/PRE-DSP |
| Mic-MON = Mithören, Solo nur Monitor, nur noch AUX 1–5, Kanäle ein-/ausblenden | Unit-Tests; **am PC**: Solo (Monitor still, Stream läuft), MON an/aus, XY bei Mic 1, Migration entfernt AUX 6–10 mit Sicherung |
| Ducking mit Tempo: lineare Blende in dB (Attack = runter in, Release = zurück in), Hold nach dem letzten Wort; Stufen Hart/Mittel/Weich/Sehr weich, Zeitverlauf im großen Editor ziehbar | Signaltest (Attack 100 ms → nach 53 ms ≈ halbe Absenkung, Release 200 ms, Hold 500 ms hält unten) + Unit-Test; am PC ungetestet |
| Stimmenverzerrer (VOX) je Kanal: Tonhöhe ±12 Halbtöne, Roboter (Ringmodulation), Funk (Bandpass 400–3000 Hz), Verzerrung, Effekt-Anteil; Effekte Normal/Tief/Monster/Hoch/Roboter/Alien/Funk | Signaltest (300 Hz → +12: 600 Hz, −12: 150 Hz, Pegel bleibt, Roboter 100 Hz → 200/400 Hz ohne 300 Hz, Funk dämpft 100 Hz, Mischung 0 = trocken, aus = unverändert) + Unit-Test; am PC nicht angehört |
| XY-Taste im Kanal (zurück zum XY-Feld), CLIP-Taste in der Statusleiste + F9 + Tools: alle Clip-Anzeigen im Studio zurücksetzen | Unit-Test; am PC ungetestet |
| Abhörausgang heißt MAIN (Migration Schema 5, Standardname „Monitor“ → „MAIN“, eigene Namen bleiben); Control Room „Wer hört was“: pro Mic/Gruppe MAIN und STREAM getrennt schaltbar, Mausrad = Pegel; Mic-Zeile und Mic-MON = Mithören mit Pegel per Mausrad; MAIN-Zug STR = Vorhören des Stream-Mix | Unit-Test; am PC ungetestet |
| DIM/Mono am Monitor, SUB-Abhören | nicht vorhanden |

Speicher (2026-12-21): Die Oberfläche wuchs auf bis zu 8 GB und nahm danach keine Klicks mehr an. Ein Heap-Schnappschuss (`heap-diag.cmd`, dotnet-gcdump) zeigte nur ~8 MB lebende Objekte, der Rest war nicht freigegebener Müll aus WinRT-Objekten. Behoben: Limiter-Anzeige und DSP-Feld erzeugen im Meter-Takt keine neuen Pinsel mehr, Meter melden nur noch sichtbare Änderungen. Speicher-Log jetzt jede Minute mit wartenden Finalizern. **Am PC bestätigt** (2026-12-21 00:31–00:34): vorher ~1 GB nach 5 min, jetzt 32 → 52 MB nach 4 min, keine „LANGSAM“-Meldungen mehr.

Bekannt: Bedienung über Windows-Barrierefreiheit (UI Automation, z. B. Fernsteuerung) kann die Oberfläche bis zu 6 s blockieren (Log „UI-Thread … frei nach“); Meter-Takt entlastet (keine Layout-/Ressourcenarbeit mehr je Takt), Speicher-Diagnose alle 5 min im App-Log.

Tests 2026-12-20 auf dem PC (`run-e2e2.cmd`, 19:56): Build 0 Fehler, `engine_unit` und `ipc_unit` bestanden (IPC 25), Desktop 59/59.

## Pult-Ausbau: AUX 1–10, Reiter, Profile, Schnellknöpfe (2026-12-15)

| Funktion | Stand |
|---|---|
| Treiber AUX 1–10, GDL VOD, „GDL Intern …“ | getestet in der VM (2026-12-16): alle Geräte OK, 4/4 Kabel −20,0 dBFS. Einspeisungen haben neue interne Kennungen, sonst behält Windows alte Gerätenamen |
| AUX Input 1–10, AUX-Busse 1–10, Migration alter Profile | getestet (Unit-Tests) |
| Geräteausgänge `device:Name` im Host | IPC getestet (20/20); auf dem PC ungetestet |
| Eigene Reiter, Kanäle verschieben, Schnellknöpfe | getestet (Unit-Tests) und auf dem PC angesehen: Reiter anlegen/füllen, AUX-Ausgangsmenü, Sub-Knöpfe unter dem Fader (Anzahl einstellbar) |
| Profile speichern/laden/exportieren/importieren | Logik getestet; Dateidialoge auf dem PC ungetestet |
| Unterer Bereich ziehbar/einklappbar | ungetestet |

Tests: Desktop 43/43, IPC 20/20, Engine grün; Windows-Build 0 Fehler. Setup-Installation in der VM getestet (2026-12-16): Setup still „Vollständig“, Programm startet, Engine verbunden, Kanäle auf GDL-Geräten. Behoben: fehlende *.xbf/.pri im Setup. Offen: Ist der Windows-Standard ein GDL-Gerät (VM ohne Audiogerät), nimmt der Host jetzt das erste echte Gerät oder meldet klar, dass keins da ist – ungetestet.

## Ausbau Phase 2 – Einstellungen, Gerätewahl, Selbstheilung (2026-12-15, Ziel-PC)
| Prüfung | Ergebnis |
|---|---|
| Build MSVC + .NET, Engine- und IPC-Tests | **GETESTET** – 0 Fehler, `engine_unit` und `ipc_unit` bestanden (IPC jetzt 17 Tests inkl. `listDevices`/`setDevices`/Audiozustand) |
| Desktop-Tests | **GETESTET** – 31/31 auf dem Ziel-PC (neu: Einstellungen speichern/laden/beschädigt, Sitzung Roundtrip/Ablehnung, Einstellungsdialog, Audiozustand) |
| Zentrierter Start | **GETESTET** – Fenster öffnet mittig im Arbeitsbereich, Größe max. 1680×1000 bzw. 92 % des Bildschirms |
| Host-Autostart aus der App | **GETESTET** – ohne laufenden Host startet die App `gdl-host.exe` unsichtbar und verbindet sich („Engine: verbunden“, Mic-1-Pegel live) |
| Einstellungsdialog (Zahnrad) | **GETESTET** – Geräteliste live vom Host (9 Wiedergabe, 10 Aufnahme), Theme, Meter-Ballistik, Startoptionen |
| Gerätewechsel zur Laufzeit (`setDevices`) | **GETESTET** – Puffer 10 → 20 ms übernommen, Host öffnet Geräte neu, Pegel laufen weiter, „Audiogeräte gewechselt“ |
| Puffer unter Treiber-Untergrenze | **GETESTET** – Voicemeeter VAIO bleibt bei 1056 Frames (22 ms); das ist die Untergrenze des Treibers, Hinweis im Dialog |
| Schließen beendet selbst gestarteten Host | **GETESTET** – nach dem Schließen läuft kein `gdl-host.exe` mehr |
| Einstellungen/Sitzung gespeichert | **GETESTET** – `%LOCALAPPDATA%\GDL Audio Studio\settings.json`, `session.json`, `host.log` (UTF-8); zwei Fehler dabei gefunden und behoben (siehe CHANGELOG) |
| Wiederherstellen einer geänderten Sitzung nach Neustart | **UNGETESTET** – Speichern belegt, Laden nur per Unit-Test geprüft |
| Mikrofon abziehen und wieder einstecken (USB „Anua Mic CM 900“) | **GETESTET** – 1. Lauf **fehlgeschlagen**: Host öffnete beim Verlust sofort neu, fand das Mikro nicht, lief mit stillem Eingang weiter und versuchte es nie wieder. Behoben: Mikrofon ist eigener Zustand, wird alle 2 s allein neu geöffnet, Ausgabe läuft ohne Unterbrechung weiter. 2. Lauf: Status „Mikrofon nicht verfügbar, warte auf das Gerät …“ nach dem Abziehen, Pegel nach dem Einstecken innerhalb weniger Sekunden zurück, Status wieder normal |
| Ausgabegerät verloren (Watchdog) | **UNGETESTET auf Hardware** – öffnet jede Sekunde neu, nach 5 Fehlversuchen Wechsel auf Windows-Standard; Status „Audiogerät fehlt, wird wiederhergestellt“ |
| Kein automatischer Wechsel auf ein anderes Mikrofon | bewusst: sonst wäre beim Streamen unbemerkt ein anderes Mikro offen |
| Einstellungsdialog ließ sich einmal nicht mehr öffnen | **UNGEKLÄRT** – einmalig nach Escape in der Geräteliste; danach nicht wieder aufgetreten. Klick ist jetzt gegen Doppelöffnen und Ausnahmen abgesichert, Ablauf wird in `app.log` protokolliert |
| Neuverbindung der App nach Host-Absturz | **UNGETESTET** – App versucht alle 2 s neu zu verbinden und startet den Host beim 3. Versuch neu |
| Geräteauswahl eines anderen Ausgangs als Windows-Standard | **UNGETESTET** – bewusst nicht ausgelöst (hörbare Änderung am Hauptsystem) |
| Graue Schatten auf Kanalzügen behoben | **GETESTET** – nach dem Fix keine Artefakte mit laufenden Pegeln und nach Bank-Wechseln (Sichtprüfung) |
| Bank-Auswahl als Tab-Leiste | **GETESTET** – Alle/Subgroups umgeschaltet, Kanalzüge nutzen die volle Breite |
| Eigener Treiber gdlvad in der Test-VM | **GETESTET (VM)** – Build mit WDK 10.0.28000.3231 (NuGet) + VS-Komponente, testsigniert; in der VM installiert: Gerät „GDL Audio Studio Virtual Audio“ OK, 11 Endpunkte. Aufnahmegeräte heißen korrekt (GDL Stream, GDL Chat Mic, GDL Recording); Wiedergabegeräte hießen „Lautsprecher“, weil Windows Namen für Lautsprecher-Pins fest vergibt → auf Line-Pins umgestellt; zweiter Lauf (2026-12-15 16:17): alle 11 Geräte mit richtigem Namen, Status OK (GDL Game, GDL Chat, GDL Music, GDL Browser, GDL Media, GDL Soundboard, GDL AUX 1/2, GDL Stream, GDL Chat Mic, GDL Recording) |
| GDL-Geräte im Mischpult (Loopback) | **UNGETESTET** – Host greift „GDL Game … GDL AUX 2“ per WASAPI-Loopback ab und legt sie auf die gleichnamigen Kanäle; fehlende Geräte werden alle 2 s gesucht. Auf dem Haupt-PC (ohne Treiber) bleiben diese Kanäle still |
| Freie Quellenwahl je Eingangskanal (Menü an der Quellenzeile) | **GETESTET (PC, 15.12.)** – Menü zeigt Programme mit Ton (Discord erkannt), Auswahl wird übernommen, Rückgängig stellt zurück. Umfang: Programm (Process Loopback, ohne Treiber), Mikrofon nach Namen, Wiedergabegerät abgreifen, keine Quelle. Host belegt dafür bis zu 24 Eingänge bei Bedarf und gibt sie wieder frei; IPC- und Core-Tests grün |
| Programm abgreifen (Spotify, Discord, TeamSpeak …) | **TEILWEISE GETESTET** – Process Loopback auf Discord.exe öffnet auf dem PC fehlerfrei („Quelle verbunden“), freigegebene Quelle wird getrennt; Pegel mit laufendem Ton noch nicht geprüft. Programm spielt zusätzlich weiter auf seinem eigenen Ausgabegerät (doppelt hörbar, solange es dorthin geht, wo man zuhört). Saubere Trennung erst mit GDL-Treiber oder freiem Voicemeeter-Eingang |
| Mikrofon nach USB-Anschlusswechsel | **GETESTET (Unit)** – Auna bekam am PC eine neue Geräte-ID; Einstellungen und Host finden es jetzt über den Namen wieder |
| Treiber: virtuelle Kabel (GDL Stream/Chat Mic/Recording Feed → GDL Stream/Chat Mic/Recording) | **GETESTET (VM, 15.12. 21:52)** – `cabletest`: 1 kHz −20 dBFS in jede Einspeisung, am Aufnahmegerät exakt −20,0 dBFS, alle 3 OK; 14 Endpunkte OK |
| Setup `GDL-Audio-Studio-Setup.exe` (Inno Setup 7.1.1 via NuGet) | **GEBAUT (PC, 15.12. 22:04, 60,8 MB)**, Installation in der VM **UNGETESTET** – App eigenständig (.NET + Windows App SDK), Host/CLI/Einrichtung mit statischer MSVC-Laufzeit; Treiber-Komponente nur bei Microsoft-Signatur oder Testmodus |
| `gdl-devsetup.exe` (ersetzt devcon: Gerät anlegen, Treiber installieren/entfernen) | **UNGETESTET** – in der VM über `install-gdlvad.cmd` |
| Host speist Master Stream, Chat Mic, Recording in die Feed-Geräte ein | **UNGETESTET** – ohne Treiber (Haupt-PC) bleiben die Einspeisungen inaktiv, keine Fehler; Desktop-Tests grün |
| Programm einem Kanal zuweisen (Spotify, Minecraft …) | **GETESTET (PC, Host-Protokoll)** – GDL legt das Programm per Windows-App-Geräteauswahl auf ein eigenes stilles Gerät (Spotify → Voicemeeter In 5, javaw → In 2) und greift dieses ab; Hilfsprozesse ohne Audio werden übersprungen. Hörprobe durch den Nutzer steht aus. Process Loopback lieferte bei Spotify Stille und ist nur noch Rückfall |
| Rückkopplungsschutz | **GETESTET (Unit)** – GDL-Geräte erscheinen nicht als Ausgabe; der Host verweigert ein GDL-Gerät als Ausgabe |
| Aufnahmegeräte mit Signal aus GDL Studio speisen | **OFFEN** – liefern noch Stille (Datenweg Host → Treiber fehlt) |
| Microsoft-Signatur für den Haupt-PC | **OFFEN** – EV-Zertifikat nötig (SSL.com bietet „Sole Proprietor EV“ für Privatpersonen) |
| `hoststatus` bei geöffneter App | erwartungsgemäß „kein Host erreichbar“: die Pipe ist Einzelinstanz und von der App belegt |

## Phase 2 – Ergebnisse
| Prüfung | Ergebnis |
|---|---|
| IPC-Kern (JSON, Befehle) Linux ASan/UBSan | **GETESTET** – 16/16, darunter 20 000 Fuzz-Eingaben, 3 000 Zufallsbefehle, Vertragstest mit C#-JSON |
| IPC-Kern auf Ziel-PC (MSVC) | **GETESTET** – `ipc_unit` bestanden |
| C#-Client (Protokoll, Pipe-Rundlauf mit Test-Host, Reihenfolge von 50 Befehlen, Trennung) | **GETESTET** – 25/25 Desktop-Tests auf dem Ziel-PC nach Gebietsschema-Fix (vorher 24/25: Test erwartete „22.0“, deutsches Windows zeigt korrekt „22,0“) |
| Build Host/CLI/App MSVC + .NET | **GETESTET** – 0 Fehler |
| App startet im Engine-Modus mit laufendem Host | **GETESTET** – „Engine: verbunden · 48 kHz · 1056 Frames (22,0 ms)“, kein Demo-Banner |
| Echte Pegel in der Oberfläche | **GETESTET** – Mic 1 (Windows-Standard-Aufnahmegerät „Voicemeeter Out B1“) zeigt Pegel; Stream/Recording/Chat Mic/VOD zeigen Pegel, Headphones nicht (konservatives Routing live bestätigt) |
| Befehl UI → Host → Engine → Meter → UI | **GETESTET** – Mute auf Mic 1 lässt Kanal- und Master-Pegel auf null fallen, Aufheben stellt sie wieder her |
| UI-Neustart bei laufendem Host | **GETESTET** – App beendet, neu gebaut, neu gestartet: verbindet sich wieder, Pegel sofort da, Host lief weiter |
| `gdl-engine-cli hoststatus` | **OFFEN** – im ersten Lauf zu früh (Host öffnete noch Geräte); Wartelogik ergänzt, Lauf mit neuem Binary steht aus |
| Pipe-Zugriff fremder Benutzer | **OFFEN** – DACL nur aktueller Benutzer implementiert, Negativtest mit zweitem Konto steht aus |
| Automatisches Wiederverbinden nach Hotplug | ersetzt durch Watchdog im Host (siehe oben) |

Bekannte Grenzen: Host bindet genau ein Aufnahmegerät (`capture:default`) und einen Ausgang (`render:default`);
Geräteauswahl und Autostart sind umgesetzt (oben); Tray und Meter über Shared Memory folgen.

## Phase 1 – Stand
Aktive Phase damals: **1** (Repository, Toolchain, UI-Shell, kleinster WASAPI-Pfad)

## Ergebnisse auf dem Ziel-PC (Windows 11 Build 26200, 2026-12-15)
Werkzeuge: Visual Studio 18 Insiders (MSVC 14.51), Windows SDK 10.0.28000.0, CMake 4.3.4, Ninja,
.NET SDK 10.0.400-preview. Ausgeführt über `run-checks.cmd`, `run-app.cmd`, `run-record.cmd` (Protokolle in `logs\`).

| Prüfung | Ergebnis |
|---|---|
| `bootstrap.ps1` | **GETESTET** – alle Pflichtkomponenten vorhanden (WinUI-Workload optional) |
| Engine-Build MSVC Release `/W4 /WX` | **GETESTET** – 0 Warnungen, 0 Fehler (nach zwei Header-Korrekturen für das Windows SDK) |
| Engine-Unit-Tests (MSVC) | **GETESTET** – 29/29 bestanden |
| Desktop-Tests | **GETESTET** – 19/19 bestanden |
| WinUI-App-Build | **GETESTET** – 0 Warnungen, 0 Fehler, auch ohne WinUI-Workload (nur .NET SDK + NuGet) |
| App-Start und Sichtprüfung | **GETESTET** – Kanalzüge, Fader, LED-Meter, Banks, Master-Sektion, Matrix, Fat Channel mit EQ-Kurve, Theme-Wechsel (Midnight Blue → Crystal Light), Mute, Auswahl, EQ-Eingabe +6 dB, Undo; maximiert und im Fenster |
| `gdl-engine-cli devices --all` | **GETESTET** – 9 Wiedergabe-, 10 Aufnahmegeräte inkl. Standard-/Kommunikationsgerät, Mix-Format 48 kHz/2 ch |
| `gdl-engine-cli sessions` | **GETESTET** – 13 Sessions mit PID und Programmpfad (Chrome, Discord, Voicemeeter, Systemklänge) |
| `record --loopback` (passiv) | **GETESTET** – 4,99 s echtes System-Audio durch die Engine; WAV float32/48 kHz/Stereo korrekt; Peak -13 dBFS; max. Callback 68 µs; 1 Startdiskontinuität; 0 Überläufe |
| `tone` 1 kHz -30 dBFS, 2 s, Standardgerät (Voicemeeter Input) | **GETESTET** – Peak -30,0 / RMS -33,0 dBFS (Sollwert), 0 Glitches, max. Callback 107 µs |
| `passthrough` Razer-Mikrofon → Mono-Kanal (-12 dB) → Master → Standardgerät, 8 s | **GETESTET** – Master exakt 15 dB unter Eingang (-12 dB + -3 dB Pan-Gesetz), 0 Ausgangs-Glitches, max. Callback 80 µs, 0 Underruns (vor Fix: 3 beim Start) |
| Ausgabe direkt auf Razer-Lautsprecher | **GETESTET (erwarteter Fehler)** – Gerät exklusiv von Voicemeeter belegt; Meldung jetzt lesbar statt nur `0x8889000A` |
| Ende-zu-Ende-Latenz per Loopback-Messung | **OFFEN** |

Gefundene und behobene Fehler: MSVC verlangt `propkeydef.h` vor `functiondiscoverykeys_devpkey.h` und `ks.h` vor
`ksmedia.h`; `vswhere` fand Visual Studio Insiders erst mit `-prerelease`; PowerShell 5.1 brauchte UTF-8-BOM;
`LevelMeter.Clip` verdeckte `UIElement.Clip`; Theme-Liste war für WinUI nicht als ItemsSource projizierbar; EQ-Graph
hatte im unteren Panel keine Höhe; Systemklang-Sessions zeigten unaufgelöste Ressourcen-Namen; WASAPI-Fehlercodes
waren ohne Klartext; Passthrough erzeugte beim Start Underruns (Vorlaufphase ergänzt).

Offene Beobachtung: Auf Bildschirmaufnahmen wirkten einzelne Kanalzüge zeitweise blasser (wechselnd). Container-Animationen
sind deaktiviert; ob auf dem Monitor tatsächlich Flackern sichtbar ist, muss noch bestätigt werden.

## Ursprüngliche Ergebnisse (Linux-Arbeitsumgebung, 2026-12-14)

Kennzeichnung: **GETESTET** = ausgeführt mit Ergebnis unten · **KOMPILIERT** = baut fehlerfrei,
nicht ausgeführt · **GESCHRIEBEN** = Code/Skript vorhanden, weder gebaut noch ausgeführt ·
**OFFEN** = nicht begonnen.

## Build- und Testumgebung dieser Runde
Linux-Arbeitsumgebung (Ubuntu 24.04, x86-64), kein Windows, kein WDK, keine Audiohardware.
Werkzeuge: GCC 13.3, Clang, CMake 3.28, Ninja, MinGW-w64 GCC 13 (Cross-Compile nach Windows x64),
.NET SDK 10.0.116. NuGet war in dieser Umgebung gesperrt; Wine stürzt hier schon bei einem leeren
Testprogramm ab (Umgebungsgrenze), daher liefen Windows-Binärdateien nicht.

## Ergebnisse

| Komponente | Zustand | Nachweis |
|---|---|---|
| Engine-Kern (Graph, Validierung, Mix, VCA, Subgroups, AUX, Mute-Gruppen, Meter, Planwechsel) | **GETESTET** | 29/29 Tests grün mit AddressSanitizer + UBSan, `-Werror -Wconversion` |
| Echtzeit-Regel „keine Allokation im Callback“ | **GETESTET** | Zähler um 16 `process()`-Blöcke inkl. Planwechsel: 0 Allokationen |
| Testwirksamkeit | **GETESTET** | Mutationsprobe (VCA ignoriert, Mute ohne Pre-Sends): 9 Tests schlugen an |
| Engine-Last Referenzszenario (16 In/8 Grp/8 Busse/4 Out, ohne DSP) | **GETESTET** (Cloud-Xeon 2,3 GHz, Linux) | 256 Frames: Ø 36 µs = 0,68 % des Budgets, p99 53 µs; 128 Frames: Ø 18,5 µs; 512 Frames: Ø 70,6 µs |
| WASAPI-Backend (Enumeration, Hotplug-Watcher, Capture/Render/Loopback, MMCSS, Sessions) | **KOMPILIERT** | MinGW-w64 Cross-Build für Windows x64, 0 Warnungen bei `-Werror`; **nicht auf Hardware gelaufen** |
| `gdl-engine-cli` (devices, sessions, watch, tone, passthrough, record) | **KOMPILIERT** | `gdl-engine-cli.exe` gebaut; **nicht ausgeführt** |
| Engine-Tests als Windows-Binärdatei | **KOMPILIERT** | `gdl_engine_tests.exe` gebaut, nicht ausgeführt |
| MSVC-Build der Engine | **GESCHRIEBEN** | Presets/Flags vorhanden (`/W4 /WX`), nicht ausgeführt |
| Desktop-Kern (MVVM, Faderkennlinie, Meter-Ballistik, EQ-/Dynamics-Mathematik, 5 Themes, Standardsitzung, Routing-Regeln, Matrix, Sends-on-Fader, Undo/Redo, Fat Channel) | **GETESTET** | 19/19 Tests grün, 0 Warnungen (`TreatWarningsAsErrors`) |
| Default-Routing konservativ (Mic ↛ Kopfhörer, Musik ↛ VOD, Chat ↛ Chat Mic, System ↛ Stream) | **GETESTET** | eigener Test über Pfaderreichbarkeit |
| Theme-Kontrast WCAG (Text ≥ 7:1, Sekundär ≥ 4,5:1, Akzent ≥ 3:1) in allen 5 Themes | **GETESTET** | eigener Test |
| WinUI-3-Oberfläche (Kanalzüge mit Fader/Meter/Knobs, Banks, Master-Sektion, Matrix, Fat Channel, Theme-Wechsel, Demo-Banner) | **GESCHRIEBEN** | XAML wohlgeformt (xmllint); C# ohne Syntaxfehler, verbleibende Compilerfehler ausschließlich fehlende WinUI-Typen. **Erster echter Build und Sichtprüfung auf Windows ausstehend.** |
| PowerShell-Skripte bootstrap/build/test/package | **GESCHRIEBEN** | nicht ausgeführt (kein PowerShell/Windows hier) |
| CI (GitHub Actions) | **GESCHRIEBEN** | Linux-Job entspricht exakt den hier ausgeführten Befehlen; Windows-Job ungetestet |
| Host-Prozess, IPC, Engine-Modus der UI | **OFFEN** | Phase 2 |
| Virtueller Treiber | **OFFEN** | Phase 4; Spike nur in VM (ADR 0007). Auf dem Haupt-PC wurde nichts installiert |
| Solo/PFL/AFL, FX-Return, DSP in der Engine, OBS, Soundboard, MIDI, VST3, Installer | **OFFEN** | siehe docs/roadmap.md |

## Bekannte Einschränkungen (bewusst)
* UI läuft nur im gekennzeichneten **Demo-Modus** (synthetische, routing-abhängige Pegel), bis Host + IPC stehen.
* Fat Channel speichert EQ/Dynamics, die Engine verarbeitet sie noch nicht – in der UI ausgewiesen.
* Clock-Drift zwischen zwei Geräten wird im CLI-Passthrough vorerst grob über Ring-Füllstand
  korrigiert (hörbar, wenn es greift); adaptives Resampling folgt (ADR 0006).
* Solo-Taster setzen nur den Zustand; Monitorbus/PFL folgt in Phase 3.
* Topbar ohne Szenen-/Profil-Auswahl und ohne Einstellungen-Seite, Quellenbibliothek leer bis Engine-Verbindung –
  absichtlich keine funktionslosen Platzhalter.
* `TreatWarningsAsErrors` ist nur im WinUI-Projekt bis zum ersten verifizierten Build aus.

## Offene Risiken
1. **WinUI-Erstbuild**: Code ist gegen bekannte WinUI-3-APIs geschrieben, aber ungeprüft gegen Windows App SDK 2.4.0.
2. **Treibersignierung**: Kosten, Dauer und Voraussetzungen des Attestation Signing noch nicht geklärt.
3. **WASAPI auf echter Hardware**: AUTOCONVERTPCM mit Loopback, Bluetooth-Profile, USB-Abziehen ungetestet.
4. **Anti-Cheat-Kompatibilität** virtueller Treiber mit Spielen ungeklärt.

## Nächste Schritte
1. Auf dem Windows-PC: `docs/windows-testanleitung.md` durchgehen (bootstrap → build → test →
   CLI devices/tone/record/passthrough → App starten) und Ausgaben zurückmelden.
2. Build-Fehler der WinUI-App beheben, Sichtprüfung bei 1080p/1440p/4K und 125–200 % DPI.
3. Phase 2: Host-Prozess + Named-Pipe-IPC, UI im Engine-Modus mit echten Metern.
4. Parallel: Hyper-V-VM für den Treiber-Spike einrichten (nur nach Freigabe).
