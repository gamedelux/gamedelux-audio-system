# Changelog

## OBS und Discord ohne eigenen Treiber, Open Source

- **GAS-Plugin für OBS** (im Setup): neue OBS-Quelle „GAS Audio (GameDeLux Audio System)“ holt Stream, VOD, Recording, Chat Mic oder AUX 1–5 direkt aus GAS – über gemeinsamen Speicher, ohne virtuelles Gerät. Verbindet sich von selbst, wenn GAS später startet; OBS 30 und neuer.
- **Chat Mic über VB-CABLE**: Ohne GAS-Treiber legt der Audio-Host Chat Mic automatisch auf „CABLE Input“. Das Setup bietet VB-CABLE an (lädt es von der offiziellen VB-Audio-Seite, prüft die Signatur von VB-Audio). Stille Updates installieren nie einen Treiber.
- Einstellungen ▸ OBS zeigen, ob das Plugin installiert ist, welche Ausgänge OBS gerade abholt und worüber Chat Mic läuft.
- Setup: ohne Treiber-Hinweisfenster; die eigenen virtuellen Geräte gibt es nur noch, wenn das Treiberpaket gebaut wurde (Testmodus).
- **Lizenz GPL-3.0-or-later**, Signierrichtlinie für die SignPath Foundation, Release-Build über GitHub Actions.

## Marker, Speicherplatz, PFL/AFL, Routing-Filter, Soundboard, MIDI, Updater, VST3

- **Marker in der Aufnahme**: Knopf „Marker“ neben REC, Hotkey Strg+Alt+K, MIDI. Sofort gesichert als Marker.txt (Audacity) und Marker.csv, in WAV zusätzlich als Cue-Punkte.
- **Speicherplatz**: Start nur mit genug freiem Platz; Anzeige der Restzeit ab 10 Minuten, Warnungen bei 10 und 2 Minuten; kurz vor voll sichert und beendet der Host die Aufnahme selbst.
- **Solo PFL/AFL** im Control Room umschaltbar (nur Monitor), „Alle Solo aus“.
- **Routing-Matrix**: Suchfeld (zeigt passende Kanäle samt allem, womit sie verbunden sind) und „Nur belegte“.
- **Soundboard Pro** (Knopf „Pads“): Pads mit WAV/MP3/FLAC/M4A/WMA, Name, Farbe, Pegel, Modus (Einmal, Ein/Aus, Schleife, Halten), exklusiv, globaler Hotkey, Datei per Ziehen. Spielt über den Kanal mit Quelle „GAS Soundboard“ – Fader, DSP, Routing, Aufnahme wie jeder Kanal.
- **MIDI-Controller** (Einstellungen ▸ MIDI): Lernen für Fader, Mute, Solo, REC, Pads, Live-Aktionen, Aufnahme; Pickup gegen Pegelsprünge; LED- und Motorfader-Rückmeldung.
- **Updater** (Einstellungen ▸ Über GAS): signierte Updates aus Ordner oder HTTPS, Prüfung von Signatur, Größe und SHA-256, Installation mit einem Klick und Neustart. Veröffentlichen mit release.cmd (Schlüssel bleibt im Windows-Schlüsselspeicher).
- **VST3-Plugins** je Kanal (Zahnrad ▸ Plugins): Einfügen, Reihenfolge, Überbrücken, Plugin-Fenster, Zustand wird in Sitzung/Profil gespeichert; abstürzende Plugins werden abgeschaltet, der Ton läuft weiter. Steinberg VST 3 SDK 3.8.1 (MIT).
- Setup: Treiber-Hinweis blockiert stille Installationen nicht mehr; GAS und Audio-Host werden vor dem Kopieren sauber beendet.

## Einstellungen an einem Ort

- Neues Einstellungsfenster mit Seitenleiste und Karten: Audio, Aufnahme, Live & Hotkeys, OBS, Start & Fenster, Darstellung, Über GAS. Größe passt sich dem Fenster an.
- Live & Hotkeys, OBS-Szenen und Start & Fenster waren eigene Dialoge im Tools-Menü; sie liegen jetzt in den Einstellungen und werden mit einem einzigen „Übernehmen“ gespeichert.
- OBS verbindet sich nur neu, wenn sich an der Verbindung etwas geändert hat; Autostart wird nur bei Änderung neu gesetzt.
- Tools-Menü enthält nur noch Werkzeuge (Ansicht/Reiter, Kanäle anzeigen, Clips, Aufnahme-Aktionen, Fat Channel, Routing, Warnungen, Sends on Fader, Rückgängig) plus Einträge, die die Einstellungen öffnen. „Über“ ist eine Seite der Einstellungen.

## Aufnahme: Formate und Absturzsicherung
- Dateiformat wählbar (Einstellungen ▸ Aufnahme): WAV 32-Bit Float, WAV 24-Bit, WAV 16-Bit (mit Dither), FLAC 24-Bit (eigener Encoder, verlustfrei), MP3 320 kbit/s und AAC 192 kbit/s (M4A) über die Windows-Encoder.
- Absturzsicher: WAV/FLAC sind während der Aufnahme alle 2 s abspielbar gespeichert, alle 10 s auch physisch auf der Platte. MP3/AAC werden als abgesicherte WAV aufgenommen und nach dem Stopp umgewandelt; die WAV wird erst gelöscht, wenn die Zieldatei fertig ist.
- Nach einem Absturz repariert der Host die Aufnahme beim nächsten Start und GAS meldet „Aufnahme gerettet“.

## Limiter gilt auch für den Send
- Engine: Routen können einen eigenen Limiter nach dem Send-Pegel haben (Attack 0, Release 60 ms).
- Ist der Kanal-Limiter an, bekommt jede Route des Kanals dieselbe Grenze: Auf der Faderebene „dein Pegel“/„Stream-Pegel“ lässt sich der Fader weiter hochziehen, lauter als die Limiter-Grenze wird es aber nicht. Das Meter zeigt das so an.

## Meter und Limiter-Taste
- Kanal-Meter folgen dem Fader auch auf der Faderebene „dein Pegel“/„Stream-Pegel“: angezeigt wird, was vom Kanal auf MAIN bzw. im Stream ankommt (Kanalpegel + Send-Pegel). Vorher blieb das Meter beim Lauter-/Leiserziehen stehen.
- Limiter: Taste „LIM“ oben am Meter schaltet ein/aus (gelb = an, grau = aus), die gesetzte Grenze bleibt erhalten.

## Lautstärke und Speicher
- Limiter am Kanal-Meter: Nur die gelbe Linie lässt sich ziehen bzw. per Mausrad verstellen; ein Klick irgendwo aufs Meter ändert nichts mehr (vorher stand der MAIN-Limiter unbemerkt auf −13 dB, alles war leiser). Doppelklick ohne Limiter schaltet ihn auf −1 dB ein.
- Release-Build: Debugger-Hilfs-APIs aus (DebuggerSupport=false) als Abhilfe für den .NET-10-ComWrappers-Fehler, bei dem die Liste der ManagedObjectWrapperHolder nie geleert wird und der Speicher über Nacht auf mehrere GB wuchs.

## Meter bleiben nicht mehr hängen
- Pegelanzeigen holen ihre Werte im Meter-Takt selbst aus dem Kanal statt über {Binding}: Jede gebundene double-Abfrage erzeugte in WinUI einen COM-Wrapper (ManagedObjectWrapperHolder im Speicherabbild); der Speicher wuchs dadurch um rund 5 MB pro Minute.
- Die Leseschleife der Host-Verbindung beendet sich bei einer fehlerhaften Zeile nicht mehr still; Meter werden ohne Dokumentkopie gelesen.
- Meter-Wächter: Kommen 5 s lang keine Pegel, verbindet GAS neu und startet einen hängenden Audio-Host notfalls neu.
- Speicher-Protokoll zeigt zusätzlich empfangene Meter-Frames und offene Befehle.

## Chat Mic über VB-CABLE
- Host: VB-CABLE wird nie als stumme Sammelstelle für Programme verwendet („CABLE Input“ und „CABLE In 16ch“ landen beide auf „CABLE Output“).
- Host: Ein Programm, das auf einem Gerät geparkt ist, das ein Geräteausgang braucht (z. B. Chat Mic auf „CABLE Input“), wird automatisch auf ein freies Gerät umgelegt.

## Start mit Windows, Infobereich, eigenes Symbol
- Werkzeuge ▸ Start & Fenster: „Mit Windows starten“ (Run-Eintrag des Benutzers, Start still im Infobereich) und „Schließen legt GAS in den Infobereich“ (Standard an, Ton läuft weiter).
- Symbol unten rechts: Klick öffnet GAS, Rechtsklick ▸ GAS öffnen / Räuspern einrasten / GAS beenden.
- Nur noch eine GAS-Instanz: ein zweiter Start holt die laufende nach vorn. Skripte beenden GAS sauber über ein Signal (gas-stop.cmd).
- Eigenes App-Symbol für Fenster, Taskleiste und Infobereich.
- vbcable-install.cmd: VB-CABLE von vb-audio.com laden, Signatur prüfen, Setup starten.

## Live-Funktionen fürs Streamen, Kanal-Editor mit Auge
- Kanal-Editor (Layout bearbeiten): Auge am Kanalkopf blendet ein/aus, ausgeblendete Kanäle erscheinen gedimmt und lassen sich zurückholen, „Alle einblenden“. Die Kanalliste wird abgeglichen statt neu gebaut – Verschieben und Ein-/Ausblenden ruckeln nicht mehr.
- Räuspern (halten, Rechtsklick rastet ein): Mic für Stream, VOD, Aufnahme und OBS stumm, Mithören bleibt. Option „auch für Voice“: Chat Mic und das Windows-Mikrofon (Discord) werden mit stumm geschaltet; der Host schaltet es beim Loslassen, Trennen, Beenden und nach einem Absturz wieder ein.
- Piep (halten): 1-kHz-Ton statt der Stimme auf denselben Wegen, nur im Stream (nicht auf MAIN).
- Lautheit des Streams in LUFS (ITU-R BS.1770, Kurzzeit 3 s, Momentan 0,4 s) im Control Room mit Zielmarke −14 LUFS.
- LIVE am Kanalkopf: Kanal ist gerade hörbar im Stream; LIVE! und Warnung in der Statusleiste, wenn STR aus ist, der Kanal aber über eine Gruppe trotzdem im Stream landet.
- Globale Hotkeys (auch im Spiel, Stream-Deck-tauglich): Räuspern, Piep, Mikrofone stumm, Personal↔Stream, Ducking aus/an, nächstes Profil. Einstellbar unter Werkzeuge ▸ Live & Hotkeys.
- OBS-Szenen (obs-websocket 5): je Szene Profil laden und/oder Mic im Stream stumm. Passwort wird mit Windows-DPAPI verschlüsselt gespeichert.

## Control Room: Personal/Stream als Umschalter, getrennte Pegel
- „Personal“ und „Stream (OBS)“ schalten um: MAIN spielt entweder deinen eigenen Mix oder genau das, was an OBS geht (MON/STR am MAIN-Zug genauso).
- Die Kanal-Fader zeigen den Pegel im gewählten Mix: unter Personal, wie laut du einen Kanal hörst; unter Stream, wie laut er im Stream ist. Beide Pegel sind voneinander unabhängig und werden gespeichert. Rahmen am Fader: grün = dein Pegel, rot = Stream-Pegel.
- Mic unter Personal: der Fader stellt die Mithör-Lautstärke ein.
- „Kanal-Fader“ im Control Room schaltet auf den Gesamtpegel des Kanals zurück (wirkt auf alles, auch VOD und Recording).

## Unveröffentlicht

### GAS CONSOLE V2
- MAIN mit eigenem Mix und Stream gleichzeitig summiert nicht mehr doppelt: es werden nur die Quellen ergänzt, die im Stream sind und auf MAIN fehlen (jede genau einmal, Mithören bleibt).
- MON/STR am Kanal legen keinen zweiten Weg an, wenn der Kanal schon über eine Gruppe am selben Ziel ankommt (sonst doppelt so laut); Hinweis nennt die Gruppe.
- Profile löschen (Profil ▸ Löschen, mit Bestätigung); die Datei wandert wiederherstellbar in den Unterordner „Gelöscht“.
- Control Room wieder im ursprünglichen Look. MON und STR am MAIN-Zug (und Personal/Stream oben) sind unabhängig: eigener Mix und Stream-Mix lassen sich einzeln oder zusammen auf MAIN legen, nichts schaltet das andere aus.
- Der Abhörausgang heißt jetzt MAIN. Control Room neu: „Wer hört was“ – pro Mikrofon und Gruppe getrennt einstellen, was MAIN (du) und was der STREAM bekommt, ohne umzuschalten; Mausrad = Pegel. Mithören am Mic (Zeile im Control Room oder MON am Kanal) mit Pegel per Mausrad. STR am MAIN-Zug = kurz den Stream-Mix vorhören.
- Ducking-Tempo einstellbar: wie schnell es runtergeht, wie lange es nach dem letzten Wort unten bleibt (Hold, neu) und wie langsam es wieder hochblendet; Stufen Hart/Mittel/Weich/Sehr weich (Klick auf die untere Zeile im Kanal schaltet weiter), Zeitverlauf im großen Editor zum Ziehen. Blenden laufen jetzt linear in dB über die eingestellte Zeit.
- Stimmenverzerrer (VOX-Taste): Tonhöhe, Roboter, Funk, Verzerrung, Effekt-Anteil; Effekte per Rechtsklick oder Klick auf die untere Zeile; auch im Fat Channel.
- XY-Taste im Kanal führt zurück zum XY-Feld (Pan/Breite bzw. Pan/Klang), auch im Rechtsklick-Menü.
- Alle Clip-Anzeigen im Studio auf einmal zurücksetzen: CLIP-Taste unten rechts (zeigt Anzahl), F9, Tools-Menü.
- Echte Kanal-DSP in der Engine: Gate, EQ (bis 8 Bänder), Kompressor, Ducking mit wählbarer Quelle; IPC `setDsp`, Gain-Reduction im Meter-Ereignis.
- DSP-Editor direkt im Kanal (EQ/COMP/GATE/DUCK): Klick zeigt, zweiter Klick schaltet (grün = an), Doppelklick setzt zurück, Punkte frei ziehen; großer Editor mit Zahlenfeldern.
- Routing-Fenster neu: eine gezeichnete Matrix, passt sich der Fenstergröße an, öffnet sofort; Mausrad = Pegel.
- Fader mit Farblinie und Pegelweg, kräftigere Aktiv-Farben; Statusleiste zeigt echten DSP-Stand.
- Nur noch AUX 1–5 (Migration mit Sicherung), Kanäle ein-/ausblenden, Mic-MON = Mithören, Solo wirkt nur auf den Monitor.
- Neuer Name „GameDeLux Audio System“ (GAS); Geräte heißen „GAS … IN“ / „GAS … OUT“.
- Feste Rollen mit stabiler ID: Mic 1/2, System, Voice, Game, Media, Stream In, Browser, AUX 1–5 IN; Monitor, Speakers, Stream, Recording, Chat Mic, VOD, AUX 1–5 OUT. Jeder Kanal frei umbenennbar (Doppelklick/F2), Rolle bleibt.
- Migration älterer Sitzungen (Schema 2) mit unveränderter Sicherung `session.schema1.backup.json`; nichts wird gelöscht.
- Control Room: Monitor und Stream fest rechts, Umschalter PERSONAL / STREAM (OBS).
- Sidetone je Mikrofon (nur Monitor, Pegel, Abgriff), PANIC-Latch, Reconnect-Audio-Knopf.
- Oberfläche CONSOLE V2: Abschnitte Hardware/Virtual Inputs/Subgroups, MON/STR/SUB-Knöpfe, EQ/COMP/GATE-Knöpfe, Layout-Modus mit Speichern/Abbrechen (Ziehen nur dort), Fat Channel und Routing als eigene Fenster, Statusleiste, Über-Dialog.
- Themes CONSOLE V2 (neuer Standard) und RELAY.
- Kanalzug im CONSOLE-V2-Entwurf: Zahnrad-Menü, 2×2-DSP-Tasten, XY-Pad über dem Fader (Pan + echte Stereobreite), Tastenspalte neben dem Fader (MON/STR/SUB, MUTE/SOLO/REC), Name in Bereichsfarbe.
- Engine: Stereobreite je Kanal (M/S, 0–200 %, geglättet), IPC `setWidth`, im Profil gespeichert.
- GAS läuft ohne VoiceMeeter: VoiceMeeter-/VB-CABLE-Geräte nie automatisch als Monitor, Status „Monitor über geschlossenes VoiceMeeter“, Hinweis in den Einstellungen.

### Geändert
- Kein automatischer Wechsel auf das Windows-Standardgerät mehr, wenn der Monitor ausfällt (keine stille Ausgabe über Lautsprecher).
- Unterer Bereich (Fat Channel/Matrix/Warnungen) entfällt; Warnungen in der Statusleiste.

### Hinzugefügt (Pult-Ausbau)
- Treiber: AUX 1–10 als Wiedergabegeräte, neues Aufnahmegerät „GDL VOD“; interne Einspeisungen heißen jetzt „GDL Intern …“ (20 Wiedergabe-, 4 Aufnahmegeräte).
- AUX Input 1–10 als frei belegbare Eingänge; ältere Profile werden ergänzt, ohne Bestehendes zu ändern.
- AUX 1–10 als Ausgangsbusse; Ausgang je Bus frei wählbar (beliebiges Wiedergabegerät, „device:Name“). Host: 12 frei belegbare Geräteausgänge mit Rückkopplungsschutz (keine GDL-Geräte, keine abgegriffenen Geräte).
- VOD-Master speist „GDL VOD“.
- Eigene Reiter: anlegen, umbenennen, Kanäle wählen, verschieben, löschen (mit Undo); gespeichert im Profil.
- Kanäle verschieben per Ziehen am Kanalkopf oder Rechtsklick (nach links/rechts); in eigenen Reitern nur deren Reihenfolge.
- Schnellknöpfe am Kanal: Eingang → Subgroup S1…S7, Subgroup/AUX/FX → Ausgänge (HP, SPK, STR, REC, MIC, VOD).
- Profile: speichern, speichern unter, laden, exportieren, importieren, auf Standard zurücksetzen; aktive Einrichtung lädt beim Start automatisch.
- Unterer Bereich in der Höhe ziehbar und einklappbar (wird gemerkt).

### Hinzugefügt (Quellen)
- Jeder Eingangskanal bekommt seine Quelle per Menü (Pfeil an der Quellenzeile unter dem Namen): Hauptmikrofon, ein Programm (z. B. Spotify, Discord, TeamSpeak, Browser – Ton des Programms samt Unterprozessen, ohne Treiber), ein anderes Mikrofon oder der Ton eines Wiedergabegeräts. Nichts ist fest vorgegeben; Rückgängig funktioniert.
- Host: `listSources` (Programme mit Ton, Geräte); Quellen werden bei Bedarf geöffnet, beendete Programme beim Neustart automatisch wieder abgegriffen, fehlende Geräte alle 2 s gesucht.
- Rückkopplungsschutz: das eigene Ausgabegerät und GDL Studio selbst lassen sich nicht abgreifen.

### Behoben
- Mikrofon wurde nach dem Umstecken in einen anderen USB-Anschluss nicht mehr gefunden (neue Geräte-ID). Der Name wird mitgespeichert und dient als Rückfall.

### Hinzugefügt (Ausbau Phase 2)
- Einstellungsdialog (Zahnrad oben rechts): Ausgabegerät, Mikrofon, Puffer, Theme, Meter-Rücklauf, Peak-Hold, Startoptionen.
- Einstellungen und Sitzung werden atomar in `%LOCALAPPDATA%\GDL Audio Studio\` gespeichert; beschädigte Dateien landen als `.bak`, die App startet dann mit Standardwerten.
- Sitzung wird beim Start wiederhergestellt (Kanäle, Routing, Pegel, VCA, EQ, Dynamics), ungültige Sitzungen werden verworfen.
- Fenster startet mittig auf dem Bildschirm und passt sich kleinen Bildschirmen an.
- App startet `gdl-host.exe` bei Bedarf selbst und beendet ihn beim Schließen (abschaltbar).
- App verbindet sich nach Verbindungsverlust automatisch neu.
- Host: `listDevices`, `setDevices` (Gerätewechsel zur Laufzeit), Watchdog öffnet verlorene Geräte neu, Fallback auf Windows-Standard; Audiozustand in den Meter-Ereignissen.

### Geändert
- Bank-Auswahl (Alle, Inputs, Subgroups, AUX, FX, VCA) als kompakte Tab-Leiste über den Kanalzügen statt einer 190 px breiten Seitenleiste; Meldungen stehen rechts in derselben Leiste. Platzhalter „Quellen“ entfernt.

### Behoben
- Graue „Schatten“ auf Kanalzügen und Fadern: Das LED-Raster der Meter nutzte einen Farbverlauf mit `SpreadMethod=Repeat`, der in WinUI darüberliegende Elemente zufällig transparent macht. Raster jetzt ohne Repeat, pro Höhe zwischengespeichert.
- Abgezogenes Mikrofon kam nach dem Einstecken nicht zurück (Host gab nach dem ersten Fehlversuch auf). Mikrofon wird jetzt getrennt von der Ausgabe alle 2 s neu geöffnet; Statusanzeige „Mikrofon nicht verfügbar“.
- Host-Protokoll riss ab, wenn die App beendet wurde, die den Host gestartet hatte: Host schreibt jetzt selbst nach `host.log` (`--log`), mit Zeitstempel und im Betrieb lesbar.
- App protokolliert in `app.log`; unbehandelte Ausnahmen werden aufgezeichnet, der Einstellungsdialog kann nicht doppelt geöffnet werden.
- Unveränderte Sitzung wurde nie gespeichert.
- Umlaute in `host.log` (Host schreibt UTF-8, App las OEM-Codepage).
- Host: Gerätewahl und Neuöffnen gegen gleichzeitigen Zugriff aus Pipe- und Watchdog-Thread geschützt; `hello` liefert nach Wiederherstellung die aktuellen Gerätenamen.

### Hinzugefügt (Phase 2)
- `gdl-host`: Engine-Host in der Benutzersitzung, render-getaktet, Mikrofon über Ring mit Vorlauf.
- Named Pipe `GdlAudioStudio.<SID>` mit DACL nur für den aktuellen Benutzer, keine Remote-Clients.
- Versioniertes JSON-Protokoll (docs/ipc-protokoll.md) mit eigenem, locale-unabhängigem JSON-Parser.
- C#-Client mit geordneter Sendewarteschlange; Oberfläche im Engine-Modus mit echten Pegeln.
- `gdl-engine-cli hoststatus`.

### Behoben (erster Lauf auf Windows 11)
- MSVC-Build: `propkeydef.h` vor `functiondiscoverykeys_devpkey.h`, `ks.h` vor `ksmedia.h`.
- Visual Studio Insiders wird erkannt (`vswhere -prerelease`); WinUI-Workload nur noch optional.
- PowerShell-Skripte mit UTF-8-BOM für Windows PowerShell 5.1.
- Pegelmeter: Eigenschaft `Clip` → `IsClipped` (verdeckte `UIElement.Clip`).
- Theme-Auswahl leer: Theme-Liste als `List<T>`.
- Fat Channel: EQ-Graph und Bandtabelle nebeneinander, Graph hat wieder Höhe.
- Session-Liste: indirekte Anzeigenamen (Systemklänge) werden aufgelöst.
- Container-Animationen der Listen deaktiviert.

### Hinzugefügt
- Engine-Kern: Routing-Graph mit stabilen UUIDs, Validierung (Zyklen, Duplikate, Doppelpfade,
  Bindungen), atomarer Planwechsel an Blockgrenzen, Subgroups, AUX/FX-Sends mit drei Abgriffspunkten,
  VCA mit additiven dB-Offsets, Mute-Gruppen, Parameterglättung, Peak/RMS-Meter, NaN-Schutz.
- WASAPI-Backend: Geräte-Enumeration, Hotplug-/Standardgeräte-Ereignisse, ereignisgesteuerte
  Capture/Render/Loopback-Streams mit MMCSS, Audio-Session-Erkennung.
- `gdl-engine-cli`: devices, sessions, watch, tone, passthrough, record (Float-WAV).
- Desktop-Kern: Faderkennlinie, Meter-Ballistik, EQ-/Kompressor-Kennlinien, fünf Themes mit
  Kontrastprüfung, Standardsitzung mit konservativem Routing, Routing-Matrix, Sends-on-Fader, Undo/Redo.
- WinUI-3-Oberfläche im Demo-Modus.
- Build-Skripte, CMake-Presets, CI, ADRs 0001–0007, Lizenzinventar, Testanleitungen.
