# Installiert den kostenlosen VB-CABLE-Treiber (signiert von VB-Audio) aus dem Download-Ordner.
# Prüft vorher die digitale Signatur; Windows fragt danach nach Admin-Rechten.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$logDir = Join-Path $root 'logs'
New-Item -ItemType Directory -Force -Path $logDir | Out-Null
$log = Join-Path $logDir 'vbcable-install.log'

$zip = Get-ChildItem (Join-Path $env:USERPROFILE 'Downloads\VBCABLE_Driver_Pack*.zip') -ErrorAction SilentlyContinue |
    Sort-Object LastWriteTime -Descending | Select-Object -First 1
if (-not $zip) {
    # Noch nicht geladen: direkt von der offiziellen VB-Audio-Seite holen (die Signatur wird unten geprüft).
    $url = 'https://download.vb-audio.com/Download_CABLE/VBCABLE_Driver_Pack46.zip'
    $target = Join-Path $env:USERPROFILE 'Downloads\VBCABLE_Driver_Pack46.zip'
    "LADE $url" | Out-File $log
    Invoke-WebRequest -Uri $url -OutFile $target -UseBasicParsing
    $zip = Get-Item $target
}

$dest = Join-Path $zip.DirectoryName $zip.BaseName
Expand-Archive -Path $zip.FullName -DestinationPath $dest -Force
$exe = Join-Path $dest 'VBCABLE_Setup_x64.exe'
if (-not (Test-Path $exe)) { "KEIN_SETUP in $dest" | Out-File $log; exit 1 }

$sig = Get-AuthenticodeSignature $exe
"ZIP=$($zip.Name) SIG=$($sig.Status) VON=$($sig.SignerCertificate.Subject)" | Out-File $log -Append
if ($sig.Status -ne 'Valid' -or $sig.SignerCertificate.Subject -notmatch 'Burel|VB-Audio') {
    'ABBRUCH: Signatur nicht gueltig' | Out-File $log -Append
    exit 2
}
Start-Process -FilePath $exe -Verb RunAs -WorkingDirectory $dest
'SETUP_GESTARTET' | Out-File $log -Append
