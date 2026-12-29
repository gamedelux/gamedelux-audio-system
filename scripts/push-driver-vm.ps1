#Requires -RunAsAdministrator
<#
  Kopiert den GDL-Audiotreiber OHNE Anmeldung in die Test-VM (Hyper-V-Gastdienstschnittstelle) nach C:\GDL.
  Installiert wird danach IN der VM per Doppelklick auf C:\GDL\install-gdlvad.cmd.
  Vorher wird ein Sicherungspunkt "vor-gdlvad" angelegt. Protokoll: logs\push-vm.log
#>
param([string]$VMName = 'GDL-Treiber-Test')
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
Start-Transcript -Path (Join-Path $repo 'logs\push-vm.log') -Force | Out-Null
try {
    $rel = Join-Path $repo 'src\driver\gdlvad\x64\Release'
    $files = [ordered]@{
        (Join-Path $rel 'package\gdlvad.sys') = 'C:\GDL\gdlvad\gdlvad.sys'
        (Join-Path $rel 'package\gdlvad.inf') = 'C:\GDL\gdlvad\gdlvad.inf'
        (Join-Path $rel 'package\gdlvad.cat') = 'C:\GDL\gdlvad\gdlvad.cat'
        (Join-Path $rel 'package.cer')        = 'C:\GDL\package.cer'
        (Join-Path $repo 'build\windows-msvc-release\src\installer\devsetup\gdl-devsetup.exe') = 'C:\GDL\gdl-devsetup.exe'
        (Join-Path $PSScriptRoot 'vm\install-gdlvad.cmd') = 'C:\GDL\install-gdlvad.cmd'
        (Join-Path $PSScriptRoot 'vm\setup-test.cmd') = 'C:\GDL\setup-test.cmd'
        # Kabeltest in der VM: CLI samt VC++-Laufzeit (app-lokal, die VM hat keine Redistributable)
        (Join-Path $repo 'build\windows-msvc-release\src\engine\gdl-engine-cli.exe') = 'C:\GDL\gdl-engine-cli.exe'
        (Join-Path $env:WINDIR 'System32\vcruntime140.dll')   = 'C:\GDL\vcruntime140.dll'
        (Join-Path $env:WINDIR 'System32\vcruntime140_1.dll') = 'C:\GDL\vcruntime140_1.dll'
        (Join-Path $env:WINDIR 'System32\msvcp140.dll')       = 'C:\GDL\msvcp140.dll'
    }
    foreach ($src in $files.Keys) { if (-not (Test-Path $src)) { throw "Fehlt: $src" } }
    # Setup mitnehmen, falls gebaut (scripts\build-installer.ps1) – Test der Installation wie beim Nutzer.
    $setup = Join-Path $repo 'artifacts\GameDeLux-Audio-System-Setup.exe'
    if (Test-Path $setup) { $files[$setup] = 'C:\GDL\GameDeLux-Audio-System-Setup.exe' }

    $vm = Get-VM -Name $VMName
    if ($vm.State -ne 'Running') { Write-Output 'VM wird gestartet.'; Start-VM -Name $VMName }
    # Gastdienstschnittstelle (Namen sind sprachabhängig, daher per Muster)
    $gsi = Get-VMIntegrationService -VMName $VMName | Where-Object { $_.Name -match 'Guest Service|Gastdienst' }
    if (-not $gsi) { throw 'Gastdienstschnittstelle nicht gefunden' }
    if (-not $gsi.Enabled) { Enable-VMIntegrationService -VMIntegrationService $gsi; Write-Output "Eingeschaltet: $($gsi.Name)" }

    if (-not (Get-VMSnapshot -VMName $VMName -Name 'vor-gdlvad' -ErrorAction SilentlyContinue)) {
        Checkpoint-VM -Name $VMName -SnapshotName 'vor-gdlvad'
        Write-Output "Sicherungspunkt 'vor-gdlvad' angelegt."
    }

    $t = [Diagnostics.Stopwatch]::StartNew()
    foreach ($src in $files.Keys) {
        while ($true) {
            try {
                Copy-VMFile -Name $VMName -SourcePath $src -DestinationPath $files[$src] -FileSource Host -CreateFullPath -Force -ErrorAction Stop
                Write-Output "Kopiert: $($files[$src])"
                break
            }
            catch {
                # Direkt nach dem Start ist der Gastdienst noch nicht bereit – bis 3 Minuten erneut versuchen.
                if ($t.Elapsed.TotalSeconds -gt 180) { throw "Kopieren in die VM fehlgeschlagen: $($_.Exception.Message)" }
                Start-Sleep -Seconds 5
            }
        }
    }
    Get-VMSnapshot -VMName $VMName | Format-Table Name, CreationTime -AutoSize | Out-String | Write-Output
    Write-Output 'PUSH FERTIG – in der VM C:\GDL\install-gdlvad.cmd doppelklicken.'
}
catch { Write-Output "FEHLER: $($_.Exception.Message)"; exit 1 }
finally { Stop-Transcript | Out-Null }
