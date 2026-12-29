# Gemeinsame Hilfsfunktionen für bootstrap/build/test/package.
Set-StrictMode -Version Latest

$script:RepoRoot = Split-Path -Parent $PSScriptRoot

function Write-Step([string]$Text) { Write-Host "==> $Text" -ForegroundColor Cyan }
function Write-Ok([string]$Text) { Write-Host "  [OK]     $Text" -ForegroundColor Green }
function Write-Missing([string]$Text) { Write-Host "  [FEHLT]  $Text" -ForegroundColor Red }
function Write-Optional([string]$Text) { Write-Host "  [OPTION] $Text" -ForegroundColor Yellow }

function Get-VsWhere {
    $path = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    if (Test-Path $path) { return $path }
    return $null
}

function Get-VsInstallPath {
    $vswhere = Get-VsWhere
    if (-not $vswhere) { return $null }
    $path = & $vswhere -latest -prerelease -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
    if ($LASTEXITCODE -ne 0 -or -not $path) { return $null }
    return $path
}

# Lädt die MSVC-Umgebung (x64) in die aktuelle Sitzung, falls cl.exe noch nicht verfügbar ist.
function Enter-MsvcEnvironment {
    if (Get-Command cl.exe -ErrorAction SilentlyContinue) { return }
    $vs = Get-VsInstallPath
    if (-not $vs) { throw 'Visual Studio mit C++-Desktop-Workload nicht gefunden. Erst .\bootstrap.ps1 ausführen.' }
    $devShell = Join-Path $vs 'Common7\Tools\Microsoft.VisualStudio.DevShell.dll'
    Import-Module $devShell
    Enter-VsDevShell -VsInstallPath $vs -SkipAutomaticLocation -DevCmdArguments '-arch=x64 -host_arch=x64' | Out-Null
}

function Invoke-Checked([string]$What, [scriptblock]$Command) {
    Write-Step $What
    & $Command
    if ($LASTEXITCODE -ne 0) { throw "$What fehlgeschlagen (Exitcode $LASTEXITCODE)" }
}
