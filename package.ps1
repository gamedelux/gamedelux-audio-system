<#
.SYNOPSIS
  Erstellt ein portables Paket (App + Engine-CLI) unter artifacts\.
.DESCRIPTION
  Das Paket ist UNSIGNIERT und enthält KEINEN Treiber. Signierte Installer
  (MSI/EXE-Bootstrapper, separates Treiberpaket) entstehen in Phase 9.
#>
[CmdletBinding()]
param([ValidateSet('x64', 'ARM64')] [string]$Platform = 'x64')
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'scripts\common.ps1')
Set-Location $PSScriptRoot

try {
    & (Join-Path $PSScriptRoot 'build.ps1') -Configuration Release
    if ($LASTEXITCODE -ne 0) { throw 'Build fehlgeschlagen' }

    $rid = if ($Platform -eq 'x64') { 'win-x64' } else { 'win-arm64' }
    $out = Join-Path $PSScriptRoot "artifacts\GdlAudioStudio-$rid"
    if (Test-Path $out) { Remove-Item $out -Recurse -Force }

    Invoke-Checked 'App veröffentlichen' {
        dotnet publish src/desktop/GdlStudio.App/GdlStudio.App.csproj -c Release -r $rid -p:Platform=$Platform --self-contained true -o $out
    }
    Copy-Item build/windows-msvc-release/src/engine/gdl-engine-cli.exe $out
    Copy-Item LICENSES -Destination (Join-Path $out 'LICENSES') -Recurse

    $zip = "$out.zip"
    if (Test-Path $zip) { Remove-Item $zip }
    Compress-Archive -Path "$out\*" -DestinationPath $zip
    Write-Host "Paket: $zip (unsigniert, ohne Treiber)" -ForegroundColor Yellow
    exit 0
}
catch {
    Write-Host $_ -ForegroundColor Red
    exit 1
}
