# ADR 0004 – Demo-Modus der Oberfläche

Status: angenommen · Datum: 2026-12-14

## Entscheidung
Solange keine Engine-Verbindung (Host + IPC) besteht, startet die Oberfläche im
**Demo-Modus**:
* dauerhaftes orangefarbenes Banner „DEMO-MODUS · keine Engine verbunden · Pegel synthetisch“,
* Engine-Status „nicht verbunden“, Samplerate/Buffer als „—“,
* Pegel kommen aus `DemoMeterSource`, die dem Routing folgt (Mute/Fader/Pfade wirken), damit
  die Bedienlogik prüfbar ist,
* im Engine-Modus wird `DemoMeterSource` nicht instanziiert; Pegel kommen ausschließlich aus
  Engine-Metern.

Fat Channel speichert EQ/Dynamics bereits im Sitzungsmodell, zeigt aber sichtbar an, dass die
Engine diese DSP noch nicht verarbeitet (`DspActiveInEngine = false`, per Test abgesichert).
