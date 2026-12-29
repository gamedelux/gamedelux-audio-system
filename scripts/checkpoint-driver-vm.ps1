#Requires -RunAsAdministrator
# Legt einen Sicherungspunkt der Treiber-Test-VM an (Standard: "sauber") und listet alle Sicherungspunkte.
param([string]$Name = 'GDL-Treiber-Test', [string]$Checkpoint = 'sauber')
$ErrorActionPreference = 'Stop'
Start-Transcript -Path (Join-Path $PSScriptRoot '..\logs\checkpoint-vm.log') -Force | Out-Null
try {
    if (Get-VMSnapshot -VMName $Name -Name $Checkpoint -ErrorAction SilentlyContinue) {
        Write-Output "Sicherungspunkt '$Checkpoint' existiert bereits – nichts geändert."
    } else {
        Checkpoint-VM -Name $Name -SnapshotName $Checkpoint
        Write-Output "Sicherungspunkt '$Checkpoint' angelegt."
    }
    Get-VMSnapshot -VMName $Name | Format-Table Name, CreationTime -AutoSize | Out-String | Write-Output
    Get-VM -Name $Name | Format-List Name, State, Uptime | Out-String | Write-Output
}
catch { Write-Output "FEHLER: $($_.Exception.Message)"; exit 1 }
finally { Stop-Transcript | Out-Null }
