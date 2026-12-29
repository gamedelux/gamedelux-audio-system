# ADR 0005 – Testläufer ohne Fremdabhängigkeiten

Status: angenommen · Datum: 2026-12-14

## Kontext
Builds sollen offline und reproduzierbar laufen. Paketquellen (NuGet, GitHub-Downloads über
FetchContent) sind nicht in jeder Umgebung erreichbar.

## Entscheidung
* C++: `tests/engine/test_harness.hpp` (Registrierung, `CHECK`, `CHECK_NEAR`), ausgeführt über CTest.
* C#: `tests/desktop/GdlStudio.Core.Tests` als Konsolenprogramm mit `[Test]`-Attribut und Reflection.
* Beide liefern Exitcode ≠ 0 bei Fehlschlag und sind CI-tauglich.
* Mutationsprobe: absichtlich eingebaute Fehler (VCA ignoriert, Mute wirkt nicht auf Pre-Sends)
  ließen 9 Engine-Tests fehlschlagen → Tests erkennen Regressionen.

## Konsequenzen
Kein Test-Explorer-Komfort in Visual Studio. Ein Wechsel zu xUnit/Catch2 ist später möglich,
ohne Testlogik umzuschreiben.
