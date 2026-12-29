# Windows-Standardgeraete fuer GAS setzen und "Geraet abhoeren" pruefen/abschalten.
#   Wiedergabe (Standard + Kommunikation): Voicemeeter Input  -> GAS-Kanal "System"
#   Aufnahme   (Standard + Kommunikation): CABLE Output       -> GAS Chat-Mic (bearbeitete Stimme)
$ErrorActionPreference = 'Continue'
$log = Join-Path $PSScriptRoot '..\logs\audio-fix.log'
"=== Audio-Fix $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') ===" | Set-Content $log -Encoding UTF8
function L($t) { $t | Add-Content $log -Encoding UTF8; Write-Host $t }

Add-Type -TypeDefinition @'
using System; using System.Runtime.InteropServices;
[Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IPolicyConfig {
  int GetMixFormat(); int GetDeviceFormat(); int ResetDeviceFormat(); int SetDeviceFormat();
  int GetProcessingPeriod(); int SetProcessingPeriod(); int GetShareMode(); int SetShareMode();
  int GetPropertyValue(); int SetPropertyValue();
  [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
  int SetEndpointVisibility();
}
[ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")] class CPolicyConfigClient {}
public static class GasAudio {
  public static int SetDefault(string id) {
    var pc = (IPolicyConfig)new CPolicyConfigClient(); int hr = 0;
    for (int r = 0; r < 3; r++) { int h = pc.SetDefaultEndpoint(id, r); if (h != 0) hr = h; }
    return hr;
  }
}
'@

function FindEndpoint($flow, $name) {
  $base = "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\$flow"
  foreach ($k in Get-ChildItem $base -ErrorAction SilentlyContinue) {
    $st = (Get-ItemProperty $k.PSPath -ErrorAction SilentlyContinue).DeviceState
    if ($st -ne 1) { continue }
    $p = Get-ItemProperty "$($k.PSPath)\Properties" -ErrorAction SilentlyContinue
    $n = $p.'{a45c254e-df1c-4efd-8020-67d146a850e0},2'   # Geraetename
    $i = $p.'{b3f8fa53-0004-438e-9003-51a46e139bfc},6'   # Treibername
    if ("$n ($i)" -like $name) { return [pscustomobject]@{ Key=$k; Name="$n ($i)"; Id = ($(if ($flow -eq 'Render') {'{0.0.0.00000000}.'} else {'{0.0.1.00000000}.'}) + $k.PSChildName) } }
  }
}

$play = FindEndpoint 'Render' 'Voicemeeter Input (*'
$rec  = FindEndpoint 'Capture' 'CABLE Output (*'
if ($play) { $hr = [GasAudio]::SetDefault($play.Id); L ("Wiedergabe-Standard -> $($play.Name): " + $(if ($hr -eq 0) {'OK'} else {"FEHLER 0x{0:X8}" -f $hr})) } else { L 'FEHLER: Voicemeeter Input nicht gefunden' }
if ($rec)  { $hr = [GasAudio]::SetDefault($rec.Id);  L ("Aufnahme-Standard  -> $($rec.Name): "  + $(if ($hr -eq 0) {'OK'} else {"FEHLER 0x{0:X8}" -f $hr})) } else { L 'FEHLER: CABLE Output nicht gefunden' }

# "Dieses Geraet abhoeren" pruefen - spielt Windows eine Aufnahmequelle direkt auf den Kopfhoerer?
L '--- Geraet abhoeren ---'
$listenKey = '{24dbb0fc-9311-4b3d-9cf0-18ff155639d4},1'
foreach ($k in Get-ChildItem 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Capture') {
  $p = Get-ItemProperty "$($k.PSPath)\Properties" -ErrorAction SilentlyContinue
  if (-not $p) { continue }
  $n = $p.'{a45c254e-df1c-4efd-8020-67d146a850e0},2'; $i = $p.'{b3f8fa53-0004-438e-9003-51a46e139bfc},6'
  $v = $p.$listenKey
  if ($v -is [byte[]] -and $v.Length -ge 9 -and $v[8] -ne 0) { L "AN: $n ($i)  <- spielt direkt auf den Kopfhoerer" }
}
L 'Pruefung fertig'
L 'DONE'
