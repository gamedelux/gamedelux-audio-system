<#
.SYNOPSIS
  Führt Engine- und Desktop-Unit-Tests aus. Keine Hardware- oder Treiberzugriffe.
.PARAMETER Configuration
  Debug (Standard) oder Release. Setzt einen vorherigen build.ps1-Lauf voraus.
#>
[CmdletBinding()]
param([ValidateSet('Debug', 'Release')] [string]$Configuration = 'Debug')
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'scripts\common.ps1')
Set-Location $PSScriptRoot

$failed = 0
try {
    Enter-MsvcEnvironment
    $preset = "windows-msvc-$($Configuration.ToLower())"
    Write-Step "Engine-Tests ($preset)"
    ctest --preset $preset --output-on-failure
    if ($LASTEXITCODE -ne 0) { $failed++ }

    Write-Step 'Desktop-Tests'
    dotnet run --project tests/desktop/GdlStudio.Core.Tests -c $Configuration --no-build
    if ($LASTEXITCODE -ne 0) { $failed++ }
}
catch {
    Write-Host $_ -ForegroundColor Red
    exit 1
}

if ($failed -gt 0) { Write-Host "$failed Testsuite(n) fehlgeschlagen." -ForegroundColor Red; exit 1 }
Write-Host 'Alle Tests bestanden.' -ForegroundColor Green
exit 0
