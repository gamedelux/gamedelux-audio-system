# ADR 0002 – Echtzeitmodell der Engine

Status: angenommen · Datum: 2026-12-14

## Entscheidung
1. **Unveränderlicher Plan + atomarer Wechsel.** Jeder Graph-Commit (Steuer-Thread) validiert
   das Modell, sortiert topologisch (Kahn, stabil) und baut einen Plan mit vorallokierten
   Puffern. Der Audio-Thread übernimmt ihn per `atomic exchange` an der nächsten Blockgrenze.
   Alte Pläne gehen über einen SPSC-Ring zurück und werden im Steuer-Thread gelöscht.
2. **Parameter-Slots.** Fader, Trim, Pan, Mute, Polarität, Send-Pegel, VCA- und
   Mute-Gruppen-Zustände liegen in festen Slot-Bänken mit atomaren Werten. Slots sind an die
   stabile UUID gebunden und überleben Planwechsel → Umrouten erzeugt keinen Pegelsprung.
   Freigabe gelöschter Slots erst, wenn der Audio-Thread einen Plan ohne sie aktiviert hat.
3. **Glättung.** Lineare Rampen (Standard 5 ms) auf Trim/Polarität/Mute, Fader×Pan je Seite
   und jede Route. Polaritätswechsel läuft durch null statt zu springen.
4. **Keine Allokation, keine Locks, kein I/O in `process()`** – per Test nachgewiesen
   (globaler `operator new`-Zähler um 16 Blöcke inklusive Planwechsel).
5. **Fehlerfälle.** NaN/Inf am Eingang → Stille + Zähler. Fehlender Eingang → Stille statt
   alter Samples. Blöcke größer als `maxBlockFrames` werden intern aufgeteilt.
   Denormals: FTZ/DAZ auf x86/x64.
6. **Mute-Semantik.** Kanal-Mute wirkt auf alle Abgriffe des Kanals (auch Pre-Fader-Sends),
   damit ein stummgeschaltetes Mikrofon nirgends hörbar bleibt. Gruppen-Mute wirkt auf das
   Gruppensignal, nicht auf direkte Sends der Mitglieder. Mute-Gruppen überlagern den
   individuellen Mute, ohne ihn zu verändern.
7. **VCA.** Reine Steuergruppe; effektiver Fader = Kanal-dB + Summe aller VCA-dB
   (multiplikativ linear), begrenzt auf +24 dB effektiv. VCAs enthalten nur Knoten,
   daher sind VCA-Zyklen strukturell ausgeschlossen.
8. **Validierung.** Abgelehnt: Zyklen, Selbstrouten, Routen in Eingänge, identische Routen
   (gleiche Quelle/Ziel/Abgriff), doppelte Ausgangsbindungen, unbekannte Referenzen.
   Warnung: ein Eingang erreicht ein Ziel über mehrere Pfade (Doppelsummierung).

## Offene Punkte
* Solo/PFL/AFL mit Monitorbus und Solo-Safe (Phase 3).
* Latenzkompensation für Insert-DSP (Phase 6).
* Meter-Akkumulatoren: Peak/RMS werden vom einzigen Leser per `exchange` zurückgesetzt; ein
  zeitgleiches Schreiben kann einen Messwert in das nächste Intervall verschieben
  (für Anzeige unkritisch). Für LUFS/True-Peak wird ein eigener SPSC-Messkanal gebaut.
