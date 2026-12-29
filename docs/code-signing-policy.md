# Code signing policy

Die Windows-Setups von GameDeLux Audio System werden aus diesem Repository automatisch mit GitHub Actions
gebaut und nur nach manueller Freigabe signiert.

Free code signing provided by [SignPath.io](https://about.signpath.io/), certificate by [SignPath Foundation](https://signpath.org/).

Status: Aufnahme in das Programm der SignPath Foundation beantragt. Bis zur Zusage sind die Setups unsigniert.

## Was signiert wird

- `GameDeLux-Audio-System-Setup.exe` sowie die eigenen Programmdateien darin
  (`GdlAudioStudio.exe`, `gdl-host.exe`, `gdl-engine-cli.exe`, `gas-obs.dll`).
- Fremde Programmdateien werden nicht mit diesem Zertifikat signiert. VB-CABLE ist nicht im Setup
  enthalten: Das Setup lädt es auf Wunsch von der offiziellen VB-Audio-Seite und prüft dessen eigene
  Signatur.

## Rollen

| Rolle | Aufgabe | Mitglieder |
|---|---|---|
| Autoren (Committer) | dürfen Quellcode ohne weitere Prüfung ändern | Shaduckster |
| Prüfer (Reviewer) | prüfen jede Änderung von außen (Pull Requests) | Shaduckster |
| Freigabe (Approver) | geben jede Signierung frei | Shaduckster |

Alle Mitglieder nutzen Zwei-Faktor-Anmeldung für GitHub und SignPath.

## Datenschutz

Dieses Programm überträgt keine Informationen an andere vernetzte Systeme, außer wenn der Benutzer oder
das Setup es ausdrücklich verlangt:

- **Update-Prüfung:** nur wenn in GAS eine Update-Quelle eingetragen ist; abgerufen wird nur die dort
  angegebene Adresse.
- **OBS-Steuerung:** nur wenn eingeschaltet; Verbindung zu der eingetragenen obs-websocket-Adresse
  (üblicherweise der eigene PC).
- **VB-CABLE:** nur wenn die Setup-Komponente gewählt ist; das Setup lädt die Datei von
  download.vb-audio.com. Es gilt die Datenschutzerklärung von VB-Audio (vb-audio.com).

Aufnahmen, Profile und Einstellungen bleiben auf dem eigenen PC.

## Deinstallieren

Windows-Einstellungen ▸ Apps ▸ Installierte Apps ▸ „GameDeLux Audio System“ ▸ Deinstallieren. Das
entfernt auch das GAS-Plugin für OBS. VB-CABLE wird über das eigene Setup von VB-Audio entfernt.
