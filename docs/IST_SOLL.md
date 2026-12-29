# GAS – Ist/Soll-Matrix (Bestandsaufnahme Phase A)

Grundlage: GAS-Masterplan Console V2 (Revision 2), Stand des Repositorys vom 2026-12-20 vor dem Umbau.

Statuswerte:
- **vorhanden** – im Code, über die Engine wirksam
- **UI-only** – nur gespeichert oder angezeigt, ohne Audiowirkung
- **fehlt** – noch nicht im Code
- **implementiert** – in diesem Umbau gebaut, noch nicht real getestet
- **getestet** – mit Nachweis (Unit-Test, Host-Log, VM- oder PC-Test)

## Architektur (Ist)

| Bereich | Ist | Bewertung |
|---|---|---|
| Engine | C++20, unveränderlicher Plan, atomare Slot-Bank, SPSC-Ringe, Gain-Rampen, NaN/Inf-Schutz | wird beibehalten |
| Graph | Input, Subgroup, Aux, Fx, Master; Routen mit Tap PreDsp, PreFader, PostFader; VCA ohne Summe; Zyklus- und Parallelpfad-Prüfung | wird beibehalten |
| Host | `gdl-host.exe`, WASAPI shared 48 kHz, Named Pipe, Watchdog, dynamischer Quellen-Pool, App-Routing, Geräteausgänge | wird beibehalten |
| IPC | zeilenweises JSON v1 (`applyGraph`, `setFader` …, `listSources`, `setDevices`) | wird erweitert |
| UI | WinUI 3 / C#, MVVM; `GdlStudio.Core` testbar ohne UI | wird umgebaut |
| Treiber | SysVAD-basiert, testsigniert, nur in der VM installiert; Kabel Einspeisung → Aufnahmegerät im Kernel | wird erweitert |
| Installer | Inno Setup, Komponente Treiber nur bei Signatur oder Testmodus | wird beibehalten |

## Funktionen je Kapitel

| Kap. | Funktion | Ist | Soll |
|---|---|---|---|
| 2 | Stabile Kanal-ID (UUID) | vorhanden | bleibt |
| 2 | Technische Rolle getrennt vom Namen | fehlt (Master-Einspeisung wird über den **Namen** zugeordnet) | Role-ID, Migration |
| 2 | Chat → Voice, Headphones → Monitor | fehlt | Migration nur bei Standardnamen |
| 2 | Profil-Migration versioniert mit Backup | teilweise (Ergänzung fehlender AUX-Kanäle, keine Schema-Version, kein Backup) | Schema 2, Backup vor Migration |
| 3 | Monitor: Personal Mix / Stream Preview | fehlt | Umschalter im Control Room |
| 3 | DIM, Mono-Check, Solo Clear | fehlt | Phase B/C |
| 3 | Sends on Fader | vorhanden | bleibt |
| 3 | Kein stiller Wechsel auf andere Geräte bei Monitor-Verlust | **verletzt**: Watchdog wechselt nach 5 Versuchen auf den Windows-Standard | Phase B |
| 4 | Sidetone je Mic (Monitor-only) | fehlt | Phase B |
| 5 | Fat Channel EQ/Dynamics | UI-only (Parameter gespeichert, Engine verarbeitet sie nicht) | Phase D |
| 5 | Fat Channel als Popup statt fester Bereich | fehlt (fester unterer Bereich) | Phase C |
| 6 | Ducking | fehlt | Phase D |
| 7 | Routing-Matrix als eigenes Fenster | teilweise (eingebettet + Popout mit Dock-back) | nur eigenes Fenster |
| 7 | Sticky Header, Sektionen, Hover | vorhanden | bleibt |
| 7 | Zoom, Filter, Suche, Auto-Fit | fehlt | Phase C |
| 9 | Echtzeit-Callback ohne Locks/Allokation | vorhanden (Engine) | bleibt |
| 10 | Solo nur Monitor | UI-only (Solo-Status wird nicht an die Engine übertragen) | Phase B |
| 10 | Mute, Pan, Trim, Polarität, VCA | vorhanden | bleibt |
| 10 | Record-Arm-Taste | UI-only | bleibt sichtbar, als UI-only gekennzeichnet |
| 11 | Layout-Bearbeitungsmodus | fehlt (Kanäle per Ziehen jederzeit verschiebbar) | Phase C |
| 11 | Eigene Reiter je Profil | vorhanden | bleibt |
| 12 | CONSOLE-V2-Kopfzeile, Bereichsköpfe, Control Room | fehlt | Phase C |
| 12 | MON/STR/SUB1/SUB2 am Fader | teilweise (SUB-Knöpfe vorhanden, MON/STR fehlen) | Phase C |
| 12.3 | Pop-out-Fenster für Werkzeuge | teilweise (nur Routing-Popout) | Phase C/E |
| 13 | Rebranding GameDeLux Audio System | fehlt | Phase A |
| 13 | Geräte GAS [Name] IN/OUT | fehlt (Treiber heißt GDL …) | Treiber-Umbau |
| 14.2 | 11 virtuelle Standard-Inputs | teilweise (System, Game, Chat, Music, Browser, Media, Soundboard, AUX 1–10; Stream In fehlt, Voice heißt Chat) | Migration |
| 14.3 | 11 Output-Rollen inkl. AUX OUT 1–5 | teilweise (Headphones, Speakers, Stream, Recording, Chat Mic, VOD; AUX OUT 1–5 fehlen) | Migration + Treiber |
| 14.4 | Kanalmanager | fehlt | Phase C |
| 14.5 | Umbenennen aller Kanäle | teilweise (über Fat Channel, nicht inline) | Doppelklick/F2 |
| 15 | Reconnect Audio | teilweise (automatischer Watchdog, kein Knopf) | Knopf + IPC-Befehl |
| 16 | Panic | fehlt | Phase B |
| 16 | Hotkeys, Action Registry | fehlt | Phase E |
| 17 | XY-Pad (Pan + Width/Tone) | fehlt; Width/Tone in der Engine fehlen | Phase D |
| 19 | Theme Editor, RELAY | teilweise (Themes vorhanden, kein Editor, kein RELAY) | Phase C/E |
| 20 | Tray, Single-Instance, Autostart | teilweise (Autostart im Installer; kein Tray) | Phase E |
| 21 | Soundboard Pro | fehlt (nur Soundboard-Eingang) | Phase E |
| 22 | Control Deck | fehlt | Phase F |
| 23 | OBS, Automation, Recorder | fehlt | Phase F |
| 24 | Hardware, Overlay, Analyse, Remote | fehlt | Phase G |
| 25 | Installer, Update-Center, Release | teilweise (Installer gebaut und in der VM getestet; kein Updater, keine Pipeline) | Phase H |

## Kanalzug-Inventar (vor dem Umbau)

Alle Elemente bleiben erhalten. Neue Funktionen kommen dazu, ohne bestehende Aktionen umzudeuten.

| Element | Aktion | Engine-Wirkung |
|---|---|---|
| Kopf (Antippen) | wählt Kanal, öffnet Fat Channel | – |
| Kopf (Ziehen) | verschiebt Kanal | nur Anzeige |
| Kopf (Rechtsklick) | Nach links/rechts, In Reiter anzeigen, Sub-Knöpfe, Aus Reiter entfernen | nur Anzeige |
| Quellen-/Ausgangszeile | Quelle bzw. Ausgabegerät wählen | ja (Bindung) |
| Gain-Knob | Trim | ja |
| Send-Regler AUX/FX | Send-Pegel | ja |
| Pan-Knob | Pan/Balance | ja |
| S | Solo | UI-only |
| M | Mute | ja |
| ⏺ | Record-Arm | UI-only |
| Fader, Meter, dB-Feld | Pegel | ja |
| SUB n / HP SPK STR REC MIC VOD | Route ein/aus | ja |
| Mitglieder (Subgroup/VCA) | Mitgliederliste | ja |

## Hauptfenster-Inventar (vor dem Umbau)

| Element | Aktion |
|---|---|
| Engine-Status | Verbindung, Rate, Puffer |
| Warnungen | Anzahl, öffnet Liste |
| Profil-Menü | Speichern, Laden, Export, Import, Standard |
| Rückgängig, Wiederholen | Undo/Redo |
| Einstellungen | Geräte, Puffer, Meter, Sub-Knöpfe |
| Theme-Auswahl | Darstellung |
| Reiter + „+“ | Bänke und eigene Reiter |
| Master-Bus-Auswahl, Sends on Fader | Sends auf gewählten Bus |
| Unterer Bereich | Fat Channel, Routing-Matrix (eingebettet/Popout), Warnungen |

## Blocker

| Blocker | Folge |
|---|---|
| Treiber nur testsigniert | GAS-Geräte nur in der Test-VM; auf echten PCs erst nach Attestation-Signierung (EV-Zertifikat) |
| Kein Testgerät mit OBS in der VM | OBS-Aufnahme der AUX OUT nur auf dem PC prüfbar, sobald der Treiber signiert ist |
| DSP fehlt in der Engine | EQ, Dynamics, Width/Tone, Ducking, Sidetone-Taps „Processed“ erst nach Phase D echt |
