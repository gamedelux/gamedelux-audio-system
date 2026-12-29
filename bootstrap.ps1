<#
.SYNOPSIS
  Prüft die Entwicklungsumgebung für GDL Audio Studio. Installiert nichts automatisch.
.DESCRIPTION
  Erforderlich: Windows 10 2004+/Windows 11 x64, Visual Studio 2022/2026 mit
  "Desktopentwicklung mit C++" und "WinUI-Anwendungsentwicklung", Windows SDK,
  CMake >= 3.25, Ninja, .NET SDK 10.x, Git.
  Optional: Windows Driver Kit (nur für src/driver, nur in der Test-VM verwenden).
  Exitcode 0 = alle Pflichtkomponenten vorhanden, 1 = etwas fehlt.
#>
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'scripts\common.ps1')

$missing = 0
Write-Step 'Umgebung prüfen'

$os = [Environment]::OSVersion.Version
if ($env:OS -eq 'Windows_NT') {
    if ($os.Build -ge 19041) { Write-Ok "Windows Build $($os.Build)" } else { Write-Missing "Windows Build $($os.Build) (mind. 19041)"; $missing++ }
    if ($os.Build -lt 22000) { Write-Optional 'Zielplattform ist Windows 11; Windows 10 wird nicht aktiv getestet.' }
} else {
    Write-Missing 'Kein Windows: Engine-Kern und Desktop-Kern sind baubar, die App und WASAPI nicht.'
    $missing++
}
if ([Environment]::Is64BitOperatingSystem) { Write-Ok '64-Bit-System' } else { Write-Missing '64-Bit-System'; $missing++ }

$vs = Get-VsInstallPath
if ($vs) { Write-Ok "Visual Studio mit MSVC: $vs" } else { Write-Missing 'Visual Studio mit Workload "Desktopentwicklung mit C++" (winget install Microsoft.VisualStudio.2022.Community)'; $missing++ }

$vswhere = Get-VsWhere
if ($vswhere) {
    $winui = & $vswhere -latest -prerelease -products * -requires Microsoft.VisualStudio.ComponentGroup.WindowsAppSDK.Cs -property installationPath
    # Die App baut auch nur mit dem .NET SDK (Windows App SDK kommt per NuGet); die Workload
    # liefert Vorlagen und Designer-Unterstützung in Visual Studio.
    if ($winui) { Write-Ok 'WinUI-/Windows-App-SDK-Workload' } else { Write-Optional 'Workload "WinUI-Anwendungsentwicklung" fehlt – Build per dotnet funktioniert trotzdem.' }
}

$sdkRoot = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\Include'
$sdks = if (Test-Path $sdkRoot) { Get-ChildItem $sdkRoot -Directory | Where-Object Name -match '^10\.' | Sort-Object Name } else { @() }
if ($sdks) { Write-Ok "Windows SDK $($sdks[-1].Name)" } else { Write-Missing 'Windows 10/11 SDK'; $missing++ }

$wdk = if ($sdks) { $sdks | Where-Object { Test-Path (Join-Path $_.FullName 'km') } } else { @() }
if ($wdk) { Write-Ok "Windows Driver Kit (km-Header) $($wdk[-1].Name)" } else { Write-Optional 'Windows Driver Kit nicht gefunden – nur für den Treiber-Spike in der Test-VM nötig.' }

function Test-Tool([string]$Name, [string]$VersionArg, [string]$Pattern, [version]$Min, [string]$Hint) {
    $cmd = Get-Command $Name -ErrorAction SilentlyContinue
    if (-not $cmd) { Write-Missing "$Name ($Hint)"; return 1 }
    $out = (& $Name $VersionArg 2>&1 | Out-String)
    if ($out -match $Pattern) {
        $v = [version]$Matches[1]
        if ($v -ge $Min) { Write-Ok "$Name $v"; return 0 }
        Write-Missing "$Name $v (mind. $Min; $Hint)"; return 1
    }
    Write-Ok "$Name (Version nicht erkannt)"; return 0
}

$missing += Test-Tool 'cmake' '--version' 'cmake version (\d+\.\d+\.\d+)' '3.25.0' 'in Visual Studio enthalten oder winget install Kitware.CMake'
$missing += Test-Tool 'git' '--version' 'git version (\d+\.\d+\.\d+)' '2.30.0' 'winget install Git.Git'
$missing += Test-Tool 'dotnet' '--version' '^(\d+\.\d+\.\d+)' '10.0.100' 'winget install Microsoft.DotNet.SDK.10'

# Ninja liegt in Visual Studio unter CMake\Ninja; in der Developer-Shell automatisch im PATH.
if (Get-Command ninja -ErrorAction SilentlyContinue) { Write-Ok 'ninja' }
elseif ($vs -and (Test-Path (Join-Path $vs 'Common7\IDE\CommonExtensions\Microsoft\CMake\Ninja\ninja.exe'))) { Write-Ok 'ninja (Visual-Studio-Kopie, wird von build.ps1 genutzt)' }
else { Write-Missing 'ninja (Visual-Studio-Komponente "C++-CMake-Tools" oder winget install Ninja-build.Ninja)'; $missing++ }

Write-Host ''
Write-Host 'Hinweis: Dieses Skript verändert keine Audiotreiber, Signaturrichtlinien oder Secure Boot.' -ForegroundColor DarkGray
if ($missing -gt 0) {
    Write-Host "$missing Pflichtkomponente(n) fehlen." -ForegroundColor Red
    exit 1
}
Write-Host 'Umgebung vollständig.' -ForegroundColor Green
exit 0
