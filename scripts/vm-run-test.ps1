#Requires -RunAsAdministrator
<#
  Testet die neueste GAS-Version IN der Test-VM, gesteuert vom Haupt-PC aus (PowerShell Direct).
  Benutzername und Passwort der VM gibst du im Windows-Anmeldefenster selbst ein; sie werden nirgends gespeichert.
  Ablauf in der VM: Entwickler-Treiber entfernen, Setup "Vollständig" still installieren, Treiber und Kabel prüfen,
  GAS als angemeldeter Benutzer starten, zweiten Start prüfen (nur eine Instanz), Logs einsammeln.
  Ergebnis: logs\vm-test-ergebnis.txt
#>
param([string]$VMName = 'GDL-Treiber-Test')
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$out = Join-Path $repo 'logs\vm-test-ergebnis.txt'
"=== VM-Test $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') ===" | Out-File $out -Encoding utf8
function Log([string]$t) { $t | Out-File $out -Append -Encoding utf8; Write-Output $t }

try {
    $vm = Get-VM -Name $VMName
    if ($vm.State -ne 'Running') { throw "VM '$VMName' läuft nicht" }
    $s = $null
    for ($i = 1; $i -le 3 -and -not $s; $i++) {
        $cred = Get-Credential -Message ("Anmeldung in der Test-VM '$VMName' (Versuch $i von 3).`n" +
            "Lokales Konto: .\Benutzername   –   Microsoft-Konto: die E-Mail-Adresse, mit der du dich in der VM anmeldest.")
        if (-not $cred) { throw 'Anmeldung abgebrochen' }
        try { $s = New-PSSession -VMName $VMName -Credential $cred -ErrorAction Stop }
        catch { Log "Anmeldung $i fehlgeschlagen: $($_.Exception.Message)" }
    }
    if (-not $s) { throw 'Anmeldung an der VM dreimal fehlgeschlagen' }
    Log 'OK: Verbindung zur VM'

    $result = Invoke-Command -Session $s -ScriptBlock {
        $lines = [System.Collections.Generic.List[string]]::new()
        function L([string]$t) { $lines.Add($t) }
        Get-Process GdlAudioStudio, gdl-host -ErrorAction SilentlyContinue | Stop-Process -Force
        L '--- 1) Entwickler-Treiber entfernen ---'
        if (Test-Path 'C:\GDL\gdl-devsetup.exe') { (& 'C:\GDL\gdl-devsetup.exe' remove 2>&1) | ForEach-Object { L "$_" } }

        L '--- 2) Setup still installieren (Vollständig) ---'
        $p = Start-Process -FilePath 'C:\GDL\GameDeLux-Audio-System-Setup.exe' -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/TYPE=full', '/TASKS="desktopicon"', '/LOG="C:\GDL\setup.log"' -Wait -PassThru
        L "Setup-Exitcode: $($p.ExitCode)"
        $dirs = @("$env:ProgramFiles\GameDeLux Audio System", "$env:ProgramFiles\GDL Audio Studio")
        $app = $dirs | Where-Object { Test-Path (Join-Path $_ 'GdlAudioStudio.exe') } | Select-Object -First 1
        if ($app) { L "OK: Programm installiert in $app" } else { L 'FEHLER: GdlAudioStudio.exe nicht gefunden'; return $lines }
        if (Test-Path (Join-Path $app 'Assets\gas.ico')) { L 'OK: App-Symbol installiert' } else { L 'FEHLER: Assets\gas.ico fehlt' }
        $ver = (Get-Item (Join-Path $app 'GdlAudioStudio.exe')).VersionInfo.FileVersion
        L "Version: $ver, Datei vom $((Get-Item (Join-Path $app 'GdlAudioStudio.exe')).LastWriteTime)"

        L '--- 3) Treiber und Kabel ---'
        $dev = Join-Path $app 'driver\gdl-devsetup.exe'
        if (Test-Path $dev) { (& $dev status 2>&1) | ForEach-Object { L "$_" } } else { L 'HINWEIS: kein Treiber-Werkzeug im Setup' }
        Start-Sleep -Seconds 5
        $cli = Join-Path $app 'gdl-engine-cli.exe'
        if (Test-Path $cli) { (& $cli cabletest 2>&1) | ForEach-Object { L "$_" }; L "Kabeltest-Exitcode: $LASTEXITCODE" }

        L '--- 4) GAS als angemeldeter Benutzer starten ---'
        $user = (Get-CimInstance Win32_ComputerSystem).UserName
        if (-not $user) { L 'FEHLER: In der VM ist niemand angemeldet'; return $lines }
        L "Angemeldet: $user"
        $profileDir = (Get-CimInstance Win32_UserProfile | Where-Object { $_.SID -eq (New-Object Security.Principal.NTAccount($user)).Translate([Security.Principal.SecurityIdentifier]).Value }).LocalPath
        $data = Join-Path $profileDir 'AppData\Local\GDL Audio Studio'
        $appLog = Join-Path $data 'app.log'
        $before = if (Test-Path $appLog) { (Get-Content $appLog).Count } else { 0 }
        $exe = Join-Path $app 'GdlAudioStudio.exe'
        $action = New-ScheduledTaskAction -Execute $exe
        $principal = New-ScheduledTaskPrincipal -UserId $user -LogonType Interactive -RunLevel Limited
        Register-ScheduledTask -TaskName 'GAS-Test' -Action $action -Principal $principal -Force | Out-Null
        Start-ScheduledTask -TaskName 'GAS-Test'
        Start-Sleep -Seconds 25
        $procs = @(Get-Process GdlAudioStudio -ErrorAction SilentlyContinue)
        if ($procs.Count -ge 1) { L "OK: Oberfläche läuft ($($procs.Count) Prozess)" } else { L 'FEHLER: Oberfläche läuft nicht' }
        if (Get-Process gdl-host -ErrorAction SilentlyContinue) { L 'OK: Audio-Host läuft' } else { L 'FEHLER: Audio-Host läuft nicht' }

        L '--- 5) Zweiter Start (nur eine Instanz) ---'
        Start-ScheduledTask -TaskName 'GAS-Test'
        Start-Sleep -Seconds 10
        $procs2 = @(Get-Process GdlAudioStudio -ErrorAction SilentlyContinue)
        if ($procs2.Count -eq 1) { L 'OK: weiterhin genau eine GAS-Instanz' } else { L "FEHLER: $($procs2.Count) GAS-Prozesse" }
        Unregister-ScheduledTask -TaskName 'GAS-Test' -Confirm:$false

        L '--- host.log ---'
        if (Test-Path (Join-Path $data 'host.log')) { Get-Content (Join-Path $data 'host.log') | ForEach-Object { L $_ } }
        L '--- app.log (dieser Lauf) ---'
        if (Test-Path $appLog) { Get-Content $appLog | Select-Object -Skip $before | Where-Object { $_ -notmatch 'Speicher:' } | ForEach-Object { L $_ } }
        $lines
    }
    $result | ForEach-Object { Log "$_" }
    Remove-PSSession $s
    Log 'FERTIG'
}
catch { Log "FEHLER: $($_.Exception.Message)"; exit 1 }
