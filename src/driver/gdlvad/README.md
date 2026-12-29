# gdlvad – virtueller Audiotreiber von GDL Audio Studio

Kernel-Audiotreiber (PortCls/WaveRT, KMDF), der die GDL-Geräte in Windows anlegt:

| Art | Geräte |
|---|---|
| Wiedergabe (Programme spielen darauf ab) | GDL Game, GDL Chat, GDL Music, GDL Browser, GDL Media, GDL Soundboard, GDL AUX 1, GDL AUX 2 |
| Aufnahme (GDL Studio liefert seine Busse aus) | GDL Stream, GDL Chat Mic, GDL Recording |

Grundlage ist Microsofts `audio/simpleaudiosample` aus
[Windows-driver-samples](https://github.com/microsoft/Windows-driver-samples)
(Stand bc620750, Lizenz MS-PL, siehe `LICENSE-MS-PL.txt`).

## Änderungen gegenüber dem Beispiel
- Geräteliste, Namens-GUIDs und INF werden von `tools/gen_gdlvad.py` erzeugt
  (`Source/Filters/gdl_endpoints.h`, `Source/Main/gdlvad.inx`). Nicht von Hand ändern.
- Gerätenamen über eigene Topologie-Pins mit Namens-GUID und `MediaCategories` in der INF.
- Aufnahmegeräte liefern Stille statt Testton (`DisableToneGenerator` wird jetzt ausgewertet,
  Standard 1); es werden keine Audiodaten auf die Platte geschrieben.
- Kein Energiesparen für die virtuellen Geräte; Hersteller- und Dateiangaben GAMEDELUX.

## Noch nicht umgesetzt
- Datenweg: Was auf „GDL Game“ abgespielt wird, holt GDL Studio vorerst per WASAPI-Loopback ab;
  die Aufnahmegeräte liefern noch Stille. Die Einspeisung aus GDL Studio folgt.

## Bauen und testen
- Bauen: `scripts/build-driver.cmd` (WDK per NuGet, Version siehe `packages.config`).
- Testen **nur in der VM** (docs/treiber-testumgebung.md). Nie auf dem Haupt-PC installieren,
  solange der Treiber nicht von Microsoft signiert ist.
