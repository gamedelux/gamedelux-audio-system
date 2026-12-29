#Requires -RunAsAdministrator
<#
  Fügt der installierten Visual-Studio-Instanz die Komponenten für den Treiber-Build hinzu:
  "Windows Driver Kit" und die Spectre-gesicherten MSVC-Bibliotheken (x64/x86).
  Kein Treiber wird installiert – nur Werkzeuge für Visual Studio. Protokoll: logs\vs-wdk.log
#>
$ErrorActionPreference = 'Stop'
$log = Join-Path $PSScriptRoot '..\logs\vs-wdk.log'
Start-Transcript -Path $log -Force | Out-Null
try {
    $c = Get-PSDrive -Name C
    Write-Output ("Frei auf C: {0:N1} GB" -f ($c.Free / 1GB))
    if ($c.Free -lt 3GB) { throw 'Zu wenig Platz auf C: (mindestens 3 GB nötig) – bitte zuerst den Papierkorb leeren.' }
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    $inst = & $vswhere -prerelease -latest -format json | ConvertFrom-Json | Select-Object -First 1
    if (-not $inst) { throw 'Keine Visual-Studio-Installation gefunden' }
    Write-Output "Visual Studio: $($inst.displayName) $($inst.installationVersion) in $($inst.installationPath)"
    $setup = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\setup.exe'
    $components = @(
        'Component.Microsoft.Windows.DriverKit',
        'Microsoft.VisualStudio.Component.VC.Runtimes.x86.x64.Spectre'
    )
    # PowerShell 5.1 setzt bei Start-Process keine Anführungszeichen – Pfad mit Leerzeichen selbst quoten.
    $argList = @('modify', '--installPath', ('"' + $inst.installationPath + '"'), '--passive', '--norestart')
    foreach ($id in $components) { $argList += @('--add', $id) }
    Write-Output "Starte: setup.exe $($argList -join ' ')"
    $p = Start-Process -FilePath $setup -ArgumentList $argList -Wait -PassThru
    Write-Output "Exitcode: $($p.ExitCode)  (0 = ok, 3010 = ok, Neustart empfohlen)"
    $ddlog = Get-ChildItem -Path $env:TEMP -Filter 'dd_setup_*.log' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if ($ddlog) { Write-Output "Installer-Protokoll: $($ddlog.FullName)"; Get-Content $ddlog.FullName -Tail 25 | Write-Output }
    foreach ($id in $components) {
        $ok = & $vswhere -prerelease -latest -requires $id -property installationPath
        Write-Output ("{0}: {1}" -f $id, $(if ($ok) { 'installiert' } else { 'FEHLT' }))
    }
    $c = Get-PSDrive -Name C
    Write-Output ("Frei auf C: danach {0:N1} GB" -f ($c.Free / 1GB))
}
catch { Write-Output "FEHLER: $($_.Exception.Message)"; exit 1 }
finally { Stop-Transcript | Out-Null }
