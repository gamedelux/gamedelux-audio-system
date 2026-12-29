<#
.SYNOPSIS
  Baut Engine (CMake/MSVC), Desktop-Kern, Tests und WinUI-App.
.PARAMETER Configuration
  Debug (Standard) oder Release.
.PARAMETER SkipApp
  WinUI-App nicht bauen (z. B. wenn die WinUI-Workload fehlt).
.EXAMPLE
  .\build.ps1 -Configuration Release
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')] [string]$Configuration = 'Debug',
    [switch]$SkipApp
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'scripts\common.ps1')
Set-Location $PSScriptRoot

try {
    Enter-MsvcEnvironment
    $preset = "windows-msvc-$($Configuration.ToLower())"
    Invoke-Checked "CMake konfigurieren ($preset)" { cmake --preset $preset }
    Invoke-Checked 'Engine bauen' { cmake --build --preset $preset }

    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    Invoke-Checked 'Desktop-Kern bauen' { dotnet build src/desktop/GdlStudio.Core/GdlStudio.Core.csproj -c $Configuration }
    Invoke-Checked 'Desktop-Tests bauen' { dotnet build tests/desktop/GdlStudio.Core.Tests/GdlStudio.Core.Tests.csproj -c $Configuration }
    if (-not $SkipApp) {
        Invoke-Checked 'WinUI-App bauen (x64)' { dotnet build src/desktop/GdlStudio.App/GdlStudio.App.csproj -c $Configuration -p:Platform=x64 }
    }
    Write-Host "Build erfolgreich ($Configuration)." -ForegroundColor Green
    exit 0
}
catch {
    Write-Host $_ -ForegroundColor Red
    exit 1
}
