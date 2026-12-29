<#
.SYNOPSIS
  Baut das Setup "GameDeLux-Audio-System-Setup.exe" (App, Host, Engine-CLI, virtuelle Audiogeräte).
.DESCRIPTION
  1. C++-Teile (Host, CLI, gdl-devsetup) im Release-Profil bauen (statische MSVC-Laufzeit).
  2. App eigenständig veröffentlichen (.NET und Windows App SDK eingebettet – nichts nachzuinstallieren).
  3. Treiberpaket aus src\driver\gdlvad\x64\Release\package übernehmen (vorher scripts\build-driver.cmd).
  4. Inno Setup (NuGet-Paket Tools.InnoSetup, Pakete auf E:) aufrufen.
  -NoDriver: Setup ohne die eigenen virtuellen Geräte (Release über GitHub Actions; GAS braucht sie nicht).
  -DriverSigned: nur setzen, wenn das Treiberpaket von Microsoft signiert ist. Ohne den Schalter bietet
  das Setup den Treiber nur auf Systemen im Testmodus an (Test-VM).
  Ergebnis: artifacts\GameDeLux-Audio-System-Setup.exe, Protokoll: logs\installer.log
#>
[CmdletBinding()]
param([switch]$DriverSigned, [switch]$NoRestart, [switch]$NoDriver)
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$log = Join-Path $repo 'logs\installer.log'
New-Item -ItemType Directory -Force -Path (Split-Path $log) | Out-Null
Start-Transcript -Path $log -Force | Out-Null
try {
    Set-Location $repo
    $base = if (Test-Path 'E:\') { 'E:\GDL-Build' } else { Join-Path $env:LOCALAPPDATA 'GDL-Build' }
    $pkgs = Join-Path $base 'packages'
    $tools = Join-Path $base 'tools'
    New-Item -ItemType Directory -Force -Path $pkgs, $tools | Out-Null
    $stage = Join-Path $base 'installer-stage'
    if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
    New-Item -ItemType Directory -Force -Path "$stage\bin", "$stage\driver" | Out-Null

    # Laufende GDL-Instanz sperrt gdl-host.exe: beenden und am Ende wieder starten.
    $wasRunning = [bool](Get-Process -Name GdlAudioStudio -ErrorAction SilentlyContinue)
    Get-Process -Name GdlAudioStudio, gdl-host -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Seconds 2

    Write-Output '== C++ (Host, CLI, Geräte-Einrichtung) =='
    & (Join-Path $repo 'build.ps1') -Configuration Release -SkipApp
    if ($LASTEXITCODE -ne 0) { throw 'C++-Build fehlgeschlagen' }
    $bin = Join-Path $repo 'build\windows-msvc-release\src'
    Copy-Item "$bin\host\gdl-host.exe", "$bin\engine\gdl-engine-cli.exe", "$bin\installer\devsetup\gdl-devsetup.exe" "$stage\bin"
    # GAS-OBS-Plugin (Ausgänge ohne Treiber in OBS)
    New-Item -ItemType Directory -Force -Path "$stage\obs" | Out-Null
    Copy-Item "$bin\obs\gas-obs.dll" "$stage\obs"

    Write-Output '== App (eigenständig) =='
    dotnet publish src/desktop/GdlStudio.App/GdlStudio.App.csproj -c Release -r win-x64 -p:Platform=x64 --self-contained true -o "$stage\app"
    if ($LASTEXITCODE -ne 0) { throw 'App-Veröffentlichung fehlgeschlagen' }
    # dotnet publish lässt bei einer unverpackten WinUI-App die kompilierte Oberfläche weg
    # (*.xbf, GdlAudioStudio.pri) – ohne sie scheitert der Start mit "XAML parsing failed".
    # Sie liegen in der Build-Ausgabe des Publish-Laufs (win-x64) und werden 1:1 übernommen.
    $appBuild = Join-Path $repo 'src\desktop\GdlStudio.App\bin\x64\Release\net10.0-windows10.0.22621.0\win-x64'
    if (-not (Test-Path $appBuild)) { throw "Build-Ausgabe fehlt: $appBuild" }
    $ui = Get-ChildItem $appBuild -Recurse -File | Where-Object { $_.Extension -eq '.xbf' -or $_.Name -eq 'GdlAudioStudio.pri' }
    foreach ($f in $ui) {
        $rel = $f.FullName.Substring($appBuild.Length).TrimStart('\')
        $dst = Join-Path "$stage\app" $rel
        New-Item -ItemType Directory -Force -Path (Split-Path $dst) | Out-Null
        Copy-Item $f.FullName $dst -Force
    }
    foreach ($need in 'GdlAudioStudio.pri', 'App.xbf', 'MainWindow.xbf', 'Controls\ChannelStrip.xbf') {
        if (-not (Test-Path (Join-Path "$stage\app" $need))) { throw "Oberflächendatei fehlt im Setup: $need" }
    }
    Write-Output ("Oberflächendateien übernommen: {0}" -f $ui.Count)
    Copy-Item (Join-Path $repo 'LICENSES') "$stage\LICENSES" -Recurse

    Write-Output '== Treiberpaket =='
    $pkg = Join-Path $repo 'src\driver\gdlvad\x64\Release\package'
    if ($NoDriver) {
        Write-Output 'Ohne eigene virtuelle Geräte (-NoDriver)'
    } else {
        foreach ($f in 'gdlvad.sys', 'gdlvad.inf', 'gdlvad.cat') {
            if (-not (Test-Path "$pkg\$f")) { throw "Treiberdatei fehlt: $pkg\$f – zuerst scripts\build-driver.cmd (oder -NoDriver)" }
            Copy-Item "$pkg\$f" "$stage\driver"
        }
    }

    Write-Output '== Inno Setup =='
    $nuget = Join-Path $tools 'nuget.exe'
    if (-not (Test-Path $nuget)) {
        Invoke-WebRequest -UseBasicParsing -Uri 'https://dist.nuget.org/win-x86-commandline/latest/nuget.exe' -OutFile $nuget
    }
    & $nuget install Tools.InnoSetup -OutputDirectory $pkgs -NonInteractive | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Inno Setup (NuGet) nicht ladbar' }
    $iscc = Get-ChildItem -Path $pkgs -Recurse -Filter ISCC.exe | Sort-Object FullName -Descending | Select-Object -First 1
    if (-not $iscc) { throw 'ISCC.exe nicht gefunden' }
    Write-Output "ISCC: $($iscc.FullName)"
    $out = Join-Path $repo 'artifacts'
    New-Item -ItemType Directory -Force -Path $out | Out-Null
    $signed = if ($DriverSigned) { '1' } else { '0' }
    & $iscc.FullName "/DStage=$stage" "/DDriverSigned=$signed" "/DOutputDir=$out" (Join-Path $repo 'src\installer\gdl-audio-studio.iss')
    if ($LASTEXITCODE -ne 0) { throw "Inno Setup fehlgeschlagen ($LASTEXITCODE)" }
    $setup = Join-Path $out 'GameDeLux-Audio-System-Setup.exe'
    Write-Output ("SETUP OK: {0} ({1:N1} MB)" -f $setup, ((Get-Item $setup).Length / 1MB))
    if ($wasRunning -and -not $NoRestart) {
        $exe = Get-ChildItem -Path (Join-Path $repo 'src\desktop\GdlStudio.App\bin\x64\Release') -Recurse -Filter GdlAudioStudio.exe | Select-Object -First 1
        if ($exe) { Start-Process $exe.FullName; Write-Output 'GDL Audio Studio wieder gestartet.' }
    }
    exit 0
}
catch {
    Write-Output "FEHLER: $_"
    exit 1
}
finally {
    Stop-Transcript | Out-Null
}
