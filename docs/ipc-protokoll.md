# IPC-Protokoll Oberfläche ↔ Host

Transport: Named Pipe `\\.\pipe\GdlAudioStudio.<Benutzer-SID>`, eine Verbindung zur Zeit.
DACL `D:P(A;;GA;;;<SID>)` – nur der angemeldete Benutzer, `PIPE_REJECT_REMOTE_CLIENTS`.
Format: UTF-8, eine JSON-Nachricht pro Zeile (`\n`), maximal 1 MiB, Verschachtelung ≤ 64.
Liest die Oberfläche länger als 1 s nicht, trennt der Host die Verbindung, statt zu blockieren.
Audio läuft unabhängig davon weiter.

## Anfrage / Antwort
```json
{"v":1,"id":7,"cmd":"setFader","node":"<uuid>","db":-6}
{"v":1,"id":7,"ok":true,"rev":12}
{"v":1,"id":8,"ok":false,"error":{"code":"UNKNOWN_NODE","message":"…"}}
```
`v` ist Pflicht (aktuell 1). `id` wird unverändert zurückgegeben. `rev` steigt bei jeder Änderung.
dB-Werte: Zahl oder `null` für -∞.

| Befehl | Felder | Wirkung |
|---|---|---|
| `hello` / `ping` | – | Protokoll, Samplerate, Puffer, Gerätenamen |
| `getSnapshot` | – | Knoten-/Routenanzahl, Blöcke, NaN-Zähler, Host-Statistik (Underruns, Glitches) |
| `applyGraph` | `nodes`, `routes`, `vcas`, optional `baseRev` | ersetzt den Graphen atomar; Validierung durch die Engine |
| `setFader` / `setTrim` | `node`, `db` | Kanal-, Bus- oder VCA-Pegel |
| `setPan` | `node`, `pan` (-1…1) | Panorama/Balance |
| `setMute` | `node`, `mute` | Mute (Kanal, Bus oder VCA) |
| `setPolarity` | `node`, `invert` | Phasenumkehr |
| `setRouteGain` / `setRoutePan` | `route`, `db` / `pan` | Send-Pegel/-Pan |
| `subscribeMeters` | optional `enabled` | Meter-Ereignisse mit ~30 Hz ein/aus |

Knoten in `applyGraph`: `id`, `kind` (`input|subgroup|aux|fx|master`), `name`, `channels`, `trimDb`,
`faderDb`, `pan`, `mute`, `polarity`, optional `input` (`capture:default`) bzw. `output` (`render:default`).
Unbekannte Gerätebindungen ergeben Stille, keinen Fehler. Routen: `id`, `source`, `target`,
`tap` (`pre-dsp|pre-fader|post-fader`), `gainDb`, `pan`, `enabled`. VCAs: `id`, `name`, `gainDb`, `mute`, `members`.

## Fehlercodes
`PARSE_ERROR`, `BAD_REQUEST`, `PROTOCOL_VERSION`, `UNKNOWN_COMMAND`, `UNKNOWN_NODE`, `UNKNOWN_ROUTE`,
`VALIDATION_FAILED` (mit `issues`), `STALE_REVISION`, `TOO_LARGE`.

## Ereignisse
```json
{"v":1,"event":"meters","seq":42,"blocks":9001,"m":[{"n":"<uuid>","l":0.31,"r":0.29,"c":0}]}
```
`l`/`r`: Spitzenpegel (linear) seit dem letzten Ereignis, `c`: Clip-Zähler.

## Tests
`tests/ipc` (C++: JSON, Befehle, Fehlerfälle, 20 000 Fuzz-Eingaben, Vertragstest mit dem von C# erzeugten
`applyGraph`), `tests/desktop` (C#: Nachrichtenaufbau, Pipe-Rundlauf mit Test-Host, Befehlsreihenfolge).
Auf dem Ziel-PC: `gdl-engine-cli hoststatus`.


## Aufnahmeformate und Absturzsicherung

`startRecording` nimmt zusätzlich `"format"`: `wav32f` (Standard), `wav24`, `wav16`, `flac`, `mp3`, `aac`.
Unbekannte Formate → `BAD_REQUEST`; fehlt der Windows-Encoder für MP3/AAC → `RECORD_FAILED`.

- WAV/FLAC werden alle 2 s in einen abspielbaren Zustand gebracht (Header, Puffer leeren, alle 10 s auch auf die Platte).
- MP3/AAC: Aufnahme als 24-Bit-WAV, nach `stopRecording` im Hintergrund umgewandelt (`"converting": true` in der Antwort).
  Die WAV wird erst gelöscht, wenn die Zieldatei fertig ist.
- Im Aufnahmeordner liegt während der Aufnahme `GAS-Aufnahme-laeuft.txt`, beim Host `aufnahme-aktiv.txt` in
  `%LOCALAPPDATA%\GDL Audio Studio`. Sind sie beim Host-Start noch da, repariert der Host die Aufnahme.

Meter-Ereignis: `"conv"` = Anzahl Dateien in der Umwandlung; einmalig `"recovered": {"dir","files","seconds","error"}`
nach einer Rettung.

## Marker und Speicherplatz

- `addMarker` (`"label"` optional) → `{"index","seconds","label"}`. Marker landen sofort in `Marker.txt`
  (Audacity-Labels) und `Marker.csv` im Aufnahmeordner, WAV-Dateien bekommen beim Abschluss `cue `/`LIST adtl`-Chunks.
- Start verweigert (`RECORD_FAILED`, „Zu wenig Speicherplatz …“), wenn nicht 200 MB Reserve plus 2 Minuten frei sind.
- Meter-Ereignis: `"recLeft"` = geschätzte Restlaufzeit in Sekunden (-1 = unbekannt). Ist die Reserve erreicht, sichert und
  beendet der Host die Aufnahme selbst und meldet einmalig `"recStop": {…wie stopRecording…, "reason":"disk"}`.

## Soundboard

Eingang `"player:soundboard"` = eingebauter Player. Befehle (alle mit `"pad"`):
`sbLoad {"path"}`, `sbPress {"path"?, "gainDb", "mode": once|toggle|loop|hold, "exclusive"}` → `{"playing"}`,
`sbRelease`, `sbStop`, `sbGain {"gainDb"}`, `sbUnload`, `sbStopAll` (ohne `pad`). Fehler: `NO_SOUNDBOARD`, `SOUND_FAILED`.
Meter-Ereignis: `"sb": [{"p":pad,"t":Position s,"d":Länge s}]` für spielende Pads.

## VST3

`vstScan {"rescan"?, "dir"?}` → `{"plugins":[{path,uid,name,vendor,version,category}], "errors":[…]}`;
`vstAdd {"node","slot","path","uid","state"?,"bypass"?,"index"?}` → `{"insert":{…}}`; `vstRemove`, `vstBypass {"bypass"}`,
`vstMove {"index"}`, `vstEditor {"title"}` (nur Windows), `vstList {"node"}`, `vstListAll`, `vstStates` → Base64-Zustände,
`vstClear`. Plugins laufen nach dem eingebauten DSP, vor dem Fader. Ein Absturz im Audio-Thread wird (MSVC-Build) abgefangen,
das Plugin abgeschaltet und einmalig im Meter-Ereignis gemeldet: `"vstFault":[{"node","slot"}]`. Fehler: `NO_VST`, `VST_FAILED`.
