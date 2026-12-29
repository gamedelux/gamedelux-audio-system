# Setzt bei allen GAS-Verknuepfungen das neue Logo (aus der installierten GdlAudioStudio.exe)
# und erneuert den Windows-Symbolcache. Aendert nur Verknuepfungen, die auf GAS zeigen.
$ErrorActionPreference = 'Continue'
$log = Join-Path $PSScriptRoot '..\logs\gas-icon-fix.log'
New-Item -ItemType Directory -Force -Path (Split-Path $log) | Out-Null
"=== GAS-Logo $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') ===" | Set-Content $log -Encoding UTF8
function L($t) { $t | Add-Content $log -Encoding UTF8; Write-Host $t }

$key = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{6F0C2D1E-6B5E-4C1A-9F3D-2D7A8B4E5C10}_is1'
$dir = (Get-ItemProperty $key -ErrorAction SilentlyContinue).InstallLocation
if (-not $dir) { $dir = Join-Path $env:ProgramFiles 'GDL Audio Studio' }
$exe = Join-Path $dir.TrimEnd('\') 'GdlAudioStudio.exe'
if (-not (Test-Path $exe)) { L "FEHLER: $exe nicht gefunden"; exit 1 }
L "Programm: $exe"
$ico = Join-Path $dir.TrimEnd('\') 'Assets\gas.ico'
$iconRef = if (Test-Path $ico) { "$ico,0" } else { "$exe,0" }
L "Logo: $iconRef"

$sh = New-Object -ComObject WScript.Shell
$folders = @(
  [Environment]::GetFolderPath('Desktop'),
  [Environment]::GetFolderPath('CommonDesktopDirectory'),
  [Environment]::GetFolderPath('Programs'),
  [Environment]::GetFolderPath('CommonPrograms'),
  [Environment]::GetFolderPath('Startup'),
  "$env:APPDATA\Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar",
  "$env:USERPROFILE\Desktop", "$env:USERPROFILE\OneDrive\Desktop"
) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -Unique

$n = 0
foreach ($f in $folders) {
  Get-ChildItem -Path $f -Filter *.lnk -Recurse -ErrorAction SilentlyContinue | ForEach-Object {
    try {
      $l = $sh.CreateShortcut($_.FullName)
      if ($l.TargetPath -match 'GdlAudioStudio\.exe$') {
        if ($l.TargetPath -ne $exe) { $l.TargetPath = $exe; $l.WorkingDirectory = Split-Path $exe }
        $l.IconLocation = $iconRef
        $l.Save()
        $n++; L "OK: $($_.FullName)"
      }
    } catch { L "HINWEIS: $($_.FullName) nicht aenderbar ($($_.Exception.Message))" }
  }
}
if ($n -eq 0) {
  $d = Join-Path ([Environment]::GetFolderPath('Desktop')) 'GameDeLux Audio System.lnk'
  $l = $sh.CreateShortcut($d); $l.TargetPath = $exe; $l.WorkingDirectory = Split-Path $exe
  $l.IconLocation = $iconRef; $l.Save(); L "NEU: $d"
}
L "Verknuepfungen angepasst: $n"

# Symbolcache erneuern
& "$env:SystemRoot\System32\ie4uinit.exe" -show 2>$null
Get-ChildItem "$env:LOCALAPPDATA\Microsoft\Windows\Explorer" -Filter 'iconcache*.db' -ErrorAction SilentlyContinue |
  ForEach-Object { try { Remove-Item $_.FullName -Force -ErrorAction Stop } catch {} }
L "Symbolcache erneuert"
L "DONE"
