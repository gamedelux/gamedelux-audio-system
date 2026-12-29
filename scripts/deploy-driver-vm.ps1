#Requires -RunAsAdministrator
<#
  Installiert den GDL-Audiotreiber NUR in der Test-VM (nie auf dem Haupt-PC).
  Ablauf:
   1. Secure Boot der VM aus (nur VM-Einstellung), VM starten.
   2. Anmeldung per PowerShell Direct – Benutzername und Passwort gibst du im Windows-Fenster selbst ein;
      sie werden nirgends gespeichert.
   3. In der VM: Testsignierung an (einmalig, mit Neustart der VM), danach Sicherungspunkt "testmodus".
   4. Treiberpaket, Testzertifikat und devcon in die VM kopieren, Zertifikat in der VM vertrauen,
      Gerät ROOT\GdlVirtualAudio anlegen bzw. aktualisieren, GDL-Geräte auflisten.
  Protokoll: logs\deploy-vm.log
#>
param([string]$VMName = 'GDL-Treiber-Test')
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
Start-Transcript -Path (Join-Path $repo 'logs\deploy-vm.log') -Force | Out-Null

function Wait-VMReady([string]$name, [int]$timeoutSec = 600) {
    $t = [Diagnostics.Stopwatch]::StartNew()
    while ($t.Elapsed.TotalSeconds -lt $timeoutSec) {
        $vm = Get-VM -Name $name
        if ($vm.State -eq 'Running' -and "$($vm.Heartbeat)" -like 'Ok*') { return }
        Start-Sleep -Seconds 5
    }
    throw "VM '$name' meldet sich nicht (Heartbeat) – Zeitüberschreitung"
}
function New-VMSessionRetry([string]$name, [pscredential]$cred, [int]$timeoutSec = 300) {
    $t = [Diagnostics.Stopwatch]::StartNew()
    while ($true) {
        try { return New-PSSession -VMName $name -Credential $cred -ErrorAction Stop }
        catch {
            if ($t.Elapsed.TotalSeconds -gt $timeoutSec) { throw "Keine Verbindung zur VM: $($_.Exception.Message)" }
            Start-Sleep -Seconds 5
        }
    }
}

try {
    $rel = Join-Path $repo 'src\driver\gdlvad\x64\Release'
    $pkg = Join-Path $rel 'package'
    $cer = Join-Path $rel 'package.cer'
    $devcon = 'E:\GDL-Build\packages\Microsoft.Windows.WDK.x64.10.0.28000.3231\c\tools\10.0.28000.0\x64\devcon.exe'
    foreach ($f in (Join-Path $pkg 'gdlvad.sys'), (Join-Path $pkg 'gdlvad.inf'), (Join-Path $pkg 'gdlvad.cat'), $cer, $devcon) {
        if (-not (Test-Path $f)) { throw "Fehlt: $f (zuerst scripts\build-driver.cmd)" }
    }

    # 1. Secure Boot nur in der VM aus
    $fw = Get-VMFirmware -VMName $VMName
    if ("$($fw.SecureBoot)" -eq 'On') {
        Write-Output 'VM: Secure Boot wird ausgeschaltet (VM wird dafür heruntergefahren).'
        # Test-VM: direkt ausschalten statt sanft herunterfahren (das hing beim ersten Versuch).
        $t = [Diagnostics.Stopwatch]::StartNew()
        while ((Get-VM -Name $VMName).State -ne 'Off') {
            try { Stop-VM -Name $VMName -TurnOff -Force -ErrorAction Stop }
            catch { if ($t.Elapsed.TotalSeconds -gt 120) { throw "VM lässt sich nicht ausschalten: $($_.Exception.Message)" }; Start-Sleep -Seconds 5 }
        }
        Set-VMFirmware -VMName $VMName -EnableSecureBoot Off
    }
    if ((Get-VM -Name $VMName).State -ne 'Running') { Write-Output 'VM wird gestartet.'; Start-VM -Name $VMName }
    Wait-VMReady $VMName
    Write-Output 'VM läuft.'

    # 2. Anmeldung (Eingabe durch den Nutzer)
    $cred = Get-Credential -Message ("Anmeldung in der VM '$VMName'.`nMicrosoft-Konto: Benutzername 'MicrosoftAccount\' + E-Mail, dazu das Konto-Passwort (nicht die PIN).`nWird nicht gespeichert.")
    if (-not $cred) { throw 'Anmeldung abgebrochen' }
    $s = New-VMSessionRetry $VMName $cred

    # 3. Testsignierung
    $ts = Invoke-Command -Session $s { [bool]((bcdedit /enum '{current}' | Out-String) -match 'testsigning\s+(Yes|Ja)') }
    if (-not $ts) {
        Write-Output 'VM: Testsignierung wird eingeschaltet, VM startet neu.'
        Invoke-Command -Session $s { bcdedit /set testsigning on | Out-Null }
        Remove-PSSession $s
        Restart-VM -Name $VMName -Force -Wait -For Heartbeat
        Wait-VMReady $VMName
        $s = New-VMSessionRetry $VMName $cred
        $ts = Invoke-Command -Session $s { [bool]((bcdedit /enum '{current}' | Out-String) -match 'testsigning\s+(Yes|Ja)') }
        if (-not $ts) { throw 'Testsignierung in der VM ist nach dem Neustart nicht aktiv' }
        if (-not (Get-VMSnapshot -VMName $VMName -Name 'testmodus' -ErrorAction SilentlyContinue)) {
            Checkpoint-VM -Name $VMName -SnapshotName 'testmodus'
            Write-Output "Sicherungspunkt 'testmodus' angelegt."
        }
    }
    Write-Output 'VM: Testsignierung aktiv.'

    # 4. Dateien kopieren und installieren
    Invoke-Command -Session $s { New-Item -ItemType Directory -Force -Path 'C:\GDL\gdlvad' | Out-Null }
    Copy-Item -ToSession $s -Path (Join-Path $pkg '*') -Destination 'C:\GDL\gdlvad' -Force
    Copy-Item -ToSession $s -Path $cer -Destination 'C:\GDL\package.cer' -Force
    Copy-Item -ToSession $s -Path $devcon -Destination 'C:\GDL\devcon.exe' -Force
    $result = Invoke-Command -Session $s {
        Import-Certificate -FilePath 'C:\GDL\package.cer' -CertStoreLocation Cert:\LocalMachine\Root | Out-Null
        Import-Certificate -FilePath 'C:\GDL\package.cer' -CertStoreLocation Cert:\LocalMachine\TrustedPublisher | Out-Null
        $inf = 'C:\GDL\gdlvad\gdlvad.inf'
        $hwid = 'ROOT\GdlVirtualAudio'
        $found = (& 'C:\GDL\devcon.exe' find $hwid | Out-String)
        if ($found -match 'ROOT\\MEDIA') { $out = & 'C:\GDL\devcon.exe' update $inf $hwid 2>&1 }
        else { $out = & 'C:\GDL\devcon.exe' install $inf $hwid 2>&1 }
        Start-Sleep -Seconds 8
        [pscustomobject]@{
            Devcon    = ($out | Out-String)
            Device    = (Get-PnpDevice -PresentOnly | Where-Object { $_.HardwareID -contains $hwid } | Format-Table Status, Class, FriendlyName, InstanceId -AutoSize | Out-String)
            Endpoints = (Get-PnpDevice -Class AudioEndpoint -PresentOnly | Sort-Object FriendlyName | Format-Table Status, FriendlyName -AutoSize | Out-String)
        }
    }
    Write-Output '--- devcon ---'; Write-Output $result.Devcon
    Write-Output '--- Gerät ---'; Write-Output $result.Device
    Write-Output '--- Audio-Endpunkte in der VM ---'; Write-Output $result.Endpoints
    Remove-PSSession $s
    Write-Output 'DEPLOY FERTIG'
}
catch { Write-Output "FEHLER: $($_.Exception.Message)"; exit 1 }
finally { Stop-Transcript | Out-Null }
