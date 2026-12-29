<#
  Baut den GDL-Audiotreiber (src/driver/gdlvad) mit WDK per NuGet.
  - Pakete landen außerhalb von OneDrive: E:\GDL-Build\packages, falls E: existiert, sonst %LOCALAPPDATA%.
  - Installiert NICHTS am System. Testsignierung nur für die VM (Zertifikat im Benutzer-Speicher "PrivateCertStore").
  Protokoll: logs\driver-build.log
#>
param([ValidateSet('Release', 'Debug')][string]$Configuration = 'Release')
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$drv = Join-Path $repo 'src\driver\gdlvad'
$log = Join-Path $repo 'logs\driver-build.log'
New-Item -ItemType Directory -Force -Path (Split-Path $log) | Out-Null
Start-Transcript -Path $log -Force | Out-Null
try {
    $base = if (Test-Path 'E:\') { 'E:\GDL-Build' } else { Join-Path $env:LOCALAPPDATA 'GDL-Build' }
    $pkgs = Join-Path $base 'packages'
    $tools = Join-Path $base 'tools'
    New-Item -ItemType Directory -Force -Path $pkgs, $tools | Out-Null
    $env:GDL_WDK_PACKAGES = $pkgs
    # NuGet lädt sonst über %TEMP% und den globalen Cache auf C: – dort ist kaum Platz.
    foreach ($d in 'tmp', 'nuget-cache', 'nuget-http') { New-Item -ItemType Directory -Force -Path (Join-Path $base $d) | Out-Null }
    $env:TEMP = $env:TMP = Join-Path $base 'tmp'
    $env:NUGET_PACKAGES = Join-Path $base 'nuget-cache'
    $env:NUGET_HTTP_CACHE_PATH = Join-Path $base 'nuget-http'
    $c = Get-PSDrive -Name C
    Write-Output ("Frei auf C: {0:N1} GB" -f ($c.Free / 1GB))
    Write-Output "Paketordner: $pkgs"

    # nuget.exe (offizielle Quelle von Microsoft/NuGet)
    $nuget = Join-Path $tools 'nuget.exe'
    if (-not (Test-Path $nuget)) {
        Write-Output 'Lade nuget.exe ...'
        Invoke-WebRequest -UseBasicParsing -Uri 'https://dist.nuget.org/win-x86-commandline/latest/nuget.exe' -OutFile $nuget
    }
    & $nuget restore (Join-Path $drv 'packages.config') -PackagesDirectory $pkgs -NonInteractive
    if ($LASTEXITCODE -ne 0) { throw "nuget restore fehlgeschlagen ($LASTEXITCODE)" }

    # Die WDK-Werkzeuge (stampinf, inf2cat, signtool) liegen im NuGet-Paket nur unter x64/ARM64.
    $wdkBin = Join-Path $pkgs 'Microsoft.Windows.WDK.x64.10.0.28000.3231\c\bin\10.0.28000.0\x64'
    if (Test-Path $wdkBin) { $env:PATH = "$wdkBin;$env:PATH" }
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    $msbuild = & $vswhere -prerelease -latest -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
    if (-not $msbuild) { throw 'MSBuild nicht gefunden' }
    Write-Output "MSBuild: $msbuild"

    # Spectre-Bibliotheken sind für den Test-Treiber nicht nötig (vor einer Veröffentlichung einschalten).
    & $msbuild (Join-Path $drv 'gdlvad.sln') -m -nologo -v:minimal "-p:Configuration=$Configuration" -p:Platform=x64 -p:PreferredToolArchitecture=x64 -p:ApiValidator_Enable=false `
        -p:SpectreMitigation=false -p:Driver_SpectreMitigation=false `
        "-flp:LogFile=$(Join-Path $repo 'logs\driver-msbuild.log');Verbosity=normal;Encoding=UTF-8" `
        "-flp1:LogFile=$(Join-Path $repo 'logs\driver-errors.log');ErrorsOnly;Encoding=UTF-8"
    if ($LASTEXITCODE -ne 0) { throw "Build fehlgeschlagen ($LASTEXITCODE)" }

    $out = Get-ChildItem -Path $drv -Recurse -Include gdlvad.sys, gdlvad.inf, gdlvad.cat -File |
        Where-Object { $_.FullName -match '\\package\\' } | Select-Object FullName, Length, LastWriteTime
    $out | Format-Table -AutoSize | Out-String | Write-Output
    if (-not ($out | Where-Object { $_.FullName -like '*gdlvad.sys' })) { throw 'Treiberpaket nicht gefunden' }
    Write-Output 'BUILD OK'
}
catch { Write-Output "FEHLER: $($_.Exception.Message)"; exit 1 }
finally { Stop-Transcript | Out-Null }
