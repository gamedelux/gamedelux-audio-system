#Requires -RunAsAdministrator
<#
  Legt die Test-VM für den GDL-Audiotreiber an (Hyper-V, Generation 2).
  Alles liegt auf E:\GDL-VM – auf C: ist zu wenig Platz.
  Voraussetzung: Windows-11-ISO unter E:\GDL-VM\Win11.iso (offizieller Download von microsoft.com).
  Treiber werden NUR in dieser VM getestet; der Haupt-PC bleibt unverändert (Secure Boot an, keine Testsignierung).
#>
param(
    [string]$Root = 'E:\GDL-VM',
    [string]$Name = 'GDL-Treiber-Test',
    [string]$Iso = 'E:\GDL-VM\Win11.iso',
    [int]$Cpu = 4,
    [long]$DiskGB = 80
)
$ErrorActionPreference = 'Stop'
$log = Join-Path $PSScriptRoot '..\logs\create-vm.log'
Start-Transcript -Path $log -Force | Out-Null
try {
    if (-not (Get-Command New-VM -ErrorAction SilentlyContinue)) { throw 'Hyper-V-Module fehlen – PC nach dem Einschalten von Hyper-V neu gestartet?' }
    if (-not (Test-Path -LiteralPath $Iso)) {
        # Explorer blendet Endungen aus – "Win11.iso" heißt dann oft "Win11.iso.iso". Jede ISO im Ordner zählt.
        $found = Get-ChildItem -LiteralPath $Root -Filter *.iso -File -ErrorAction SilentlyContinue | Sort-Object Length -Descending | Select-Object -First 1
        if (-not $found) {
            Write-Output "Inhalt von ${Root}:"
            Get-ChildItem -LiteralPath $Root -Force -ErrorAction SilentlyContinue | Format-Table Name, Length -AutoSize | Out-String | Write-Output
            throw "Keine Windows-ISO in $Root gefunden"
        }
        $Iso = $found.FullName
    }
    Write-Output "ISO: $Iso"
    if (Get-VM -Name $Name -ErrorAction SilentlyContinue) { throw "VM '$Name' existiert bereits – nichts geändert." }
    New-Item -ItemType Directory -Force -Path $Root | Out-Null
    $vhd = Join-Path $Root "$Name.vhdx"
    New-VM -Name $Name -Generation 2 -MemoryStartupBytes 8GB -NewVHDPath $vhd -NewVHDSizeBytes ($DiskGB * 1GB) -Path $Root -SwitchName 'Default Switch' | Out-Null
    Set-VM -Name $Name -ProcessorCount $Cpu -DynamicMemory -MemoryMinimumBytes 4GB -MemoryMaximumBytes 12GB -AutomaticCheckpointsEnabled $false -CheckpointType Standard
    # Windows 11 braucht TPM 2.0 und Secure Boot – beides virtuell, nur in der VM.
    Set-VMKeyProtector -VMName $Name -NewLocalKeyProtector
    Enable-VMTPM -VMName $Name
    Set-VMFirmware -VMName $Name -EnableSecureBoot On -SecureBootTemplate MicrosoftWindows
    $dvd = Add-VMDvdDrive -VMName $Name -Path $Iso -Passthru
    Set-VMFirmware -VMName $Name -FirstBootDevice $dvd
    Get-VM -Name $Name | Format-List Name, State, Generation, ProcessorCount, MemoryStartup, Path
    Write-Output 'VM angelegt. Nächster Schritt: VM starten und Windows installieren, danach Checkpoint "sauber" anlegen.'
}
catch {
    Write-Output "FEHLER: $($_.Exception.Message)"
    exit 1
}
finally { Stop-Transcript | Out-Null }
