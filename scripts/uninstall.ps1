#Requires -RunAsAdministrator
<#
.SYNOPSIS
    Disinstalla InteX Sentinel (fino alla 0.19: Int/Ext Monitor).

.DESCRIPTION
    Ferma app e servizio, rimuove il servizio, TUTTE le regole del Firewall create dall'app
    (gruppo "IntExtMonitor": indirizzi e programmi bloccati), l'avvio automatico, il collegamento nel menu Start e i file del programma.
    Con -KeepData conserva le decisioni, le blacklist, le quote e lo storico del traffico in C:\ProgramData\IntExtMonitor.
#>
param(
    [switch]$KeepData,
    # Usato dal programma di disinstallazione, che rimuove i file da sé.
    [switch]$KeepProgramFiles
)

$ErrorActionPreference = 'Stop'
# Moduli e strumenti solo dalle cartelle di Windows: lo script è amministratore (vedi install.ps1).
$env:PSModulePath = Join-Path $PSHOME 'Modules'
$ServiceName = 'IntExtMonitor'

# Utente che usava l'app (dalla riga di comando del servizio, --allowed-sid): il suo avvio automatico va tolto anche se
# a disinstallare è un altro account amministratore.
$UserSid = $null
$imagePath = (Get-ItemProperty -LiteralPath "HKLM:\SYSTEM\CurrentControlSet\Services\$ServiceName" -ErrorAction SilentlyContinue).ImagePath
if ($imagePath -match '--allowed-sid\s+(S-1-(?:5-21|12-1)(?:-\d+){3,6})') { $UserSid = $Matches[1] }

Write-Host "Fermo l'app e il servizio..."
Get-Process -Name 'IntExtMonitor' -ErrorAction SilentlyContinue | Stop-Process -Force
if (Get-Service -Name $ServiceName -ErrorAction SilentlyContinue) {
    Stop-Service -Name $ServiceName -Force -ErrorAction SilentlyContinue
    & (Join-Path ([Environment]::SystemDirectory) 'sc.exe') delete $ServiceName | Out-Null
}

Write-Host "Rimuovo le regole del Firewall create dall'app..."
Get-NetFirewallRule -Group $ServiceName -ErrorAction SilentlyContinue | Remove-NetFirewallRule

Write-Host "Rimuovo avvio automatico, collegamento e file del programma..."
Remove-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name $ServiceName -ErrorAction SilentlyContinue
$dirs = @([Environment]::GetFolderPath('Programs'), [Environment]::GetFolderPath('CommonPrograms'))
if ($UserSid) {
    Remove-ItemProperty -LiteralPath "Registry::HKEY_USERS\$UserSid\Software\Microsoft\Windows\CurrentVersion\Run" -Name $ServiceName -ErrorAction SilentlyContinue
    $profileDir = (Get-ItemProperty -LiteralPath "HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList\$UserSid" -ErrorAction SilentlyContinue).ProfileImagePath
    if ($profileDir) { $dirs += Join-Path $profileDir 'AppData\Roaming\Microsoft\Windows\Start Menu\Programs' }
}
foreach ($dir in $dirs | Select-Object -Unique) {
    foreach ($lnk in 'InteX Sentinel.lnk', 'Int-Ext Monitor.lnk') { Remove-Item (Join-Path $dir $lnk) -ErrorAction SilentlyContinue }
}
Start-Sleep -Seconds 1
# Copia dell'installer dell'ultimo aggiornamento dall'app: non fa parte dei file installati.
Remove-Item (Join-Path ([Environment]::GetFolderPath('ProgramFiles')) 'IntExtMonitor\update') -Recurse -Force -ErrorAction SilentlyContinue
if (-not $KeepProgramFiles) {
    Remove-Item (Join-Path ([Environment]::GetFolderPath('ProgramFiles')) 'IntExtMonitor') -Recurse -Force -ErrorAction SilentlyContinue
}
if (-not $KeepData) {
    Remove-Item (Join-Path ([Environment]::GetFolderPath('CommonApplicationData')) 'IntExtMonitor') -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Host 'Disinstallazione completata.' -ForegroundColor Green
