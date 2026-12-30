#Requires -RunAsAdministrator
<#
.SYNOPSIS
    Installa (o aggiorna) InteX Sentinel (fino alla 0.19: Int/Ext Monitor) su questo PC.

.DESCRIPTION
    Cosa fa, nell'ordine (serve l'amministratore per i punti 2-6):
      1. Ferma l'eventuale versione già in esecuzione.
      2. Copia IntExtMonitor.exe e le sue librerie (file .dll) in "C:\Program Files\IntExtMonitor".
      3. Crea "C:\ProgramData\IntExtMonitor" (blacklist, decisioni, cronologia) leggibile e modificabile solo da SYSTEM e
         Administrators, con proprietario Administrators, e applica gli stessi permessi ai file già presenti. Alla prima installazione, se la cartella esiste già e non l'ha creata un
         amministratore, viene rinominata (non cancellata) e ne viene creata una nuova.
      4. Registra il servizio Windows "IntExtMonitor" (avvio automatico, account LocalSystem, riavvio in caso di crash).
         Il servizio accetta comandi solo dal tuo utente e solo dall'IntExtMonitor.exe installato, tramite una named pipe protetta.
      5. Ti concede il permesso di avviare quel servizio senza amministratore (serve alla riapertura dell'app) e toglie quello
         di fermarlo, dato fino alla 1.2.7, a te e a ogni altro utente del PC: lo ferma «Esci» dopo il PIN di Windows, oppure un amministratore.
      6. Avvia il servizio.
      7. Fa partire l'app (senza privilegi) a ogni accesso e aggiunge il collegamento nel menu Start.

    "Il tuo utente" è chi usa l'app, anche quando l'installazione chiede la password di un ALTRO account amministratore
    (account standard): è l'utente della sessione di Windows in cui gira l'installazione (o quello indicato con -UserSid
    dall'aggiornamento dall'app). L'avvio automatico va nel suo profilo (HKEY_USERS\<SID>), non in quello dell'amministratore. Dalla 1.0; prima funzionava solo per l'account che
    inseriva la password.

    Non modifica il Firewall di Windows: le regole vengono create dall'app solo quando scegli "Blocca".
#>
param(
    [string]$SourceExe = (Join-Path $PSScriptRoot 'IntExtMonitor.exe'),
    [string]$UserSid = ''
)

$ErrorActionPreference = 'Stop'
# Sicurezza: questo script è amministratore. I moduli di PowerShell si caricano solo dalle cartelle di Windows (non da Documenti,
# dove può scrivere qualunque programma dell'utente) e gli strumenti di Windows si chiamano con il percorso completo.
$env:PSModulePath = Join-Path $PSHOME 'Modules'
$Icacls = Join-Path ([Environment]::SystemDirectory) 'icacls.exe'
$Sc     = Join-Path ([Environment]::SystemDirectory) 'sc.exe'
$CurrentSid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
# Il SID finisce nella riga di comando del servizio e nei permessi (SDDL): deve essere un SID vero, nient'altro.
function Test-UserSid([string]$Sid) { $Sid -match '^S-1-(5-21|12-1)(-\d+){3,6}$' }
if ($UserSid -and -not (Test-UserSid $UserSid) -and $UserSid -ne $CurrentSid) { throw "SID utente non valido: $UserSid" }
$ServiceName = 'IntExtMonitor'   # nome tecnico: non cambia col nome visibile
$DisplayName = 'InteX Sentinel'
# Le due cartelle le dice Windows, non le variabili d'ambiente.
$InstallDir  = Join-Path ([Environment]::GetFolderPath('ProgramFiles')) 'IntExtMonitor'
$DataDir     = Join-Path ([Environment]::GetFolderPath('CommonApplicationData')) 'IntExtMonitor'
$Exe         = Join-Path $InstallDir 'IntExtMonitor.exe'

if (-not (Test-Path $SourceExe)) { throw "Non trovo $SourceExe. Metti install.ps1 nella stessa cartella di IntExtMonitor.exe (con i suoi file .dll e la cartella amd64)." }

Write-Host '1/7 Fermo la versione in esecuzione, se presente...'
# Prima il servizio, aspettando che sia fermo, poi l'app: chiuso di forza, Windows lo riavvierebbe dopo 5 secondi (riavvio dopo un crash).
$existing = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
if ($existing -and $existing.Status -ne 'Stopped') { Stop-Service -Name $ServiceName -Force }
Get-Process -Name 'IntExtMonitor' -ErrorAction SilentlyContinue | Where-Object { $_.Id -ne $PID } | Stop-Process -Force
Start-Sleep -Seconds 1

Write-Host "2/7 Copio l'eseguibile in $InstallDir..."
New-Item -ItemType Directory -Force -Path $InstallDir | Out-Null
if ((Resolve-Path $SourceExe).Path -ne $Exe) {
    Copy-Item -Path $SourceExe -Destination $Exe -Force
    # Librerie native (grafica, SQLite, ETW): stanno accanto all'eseguibile, nella cartella protetta.
    $SourceDir = Split-Path -Parent (Resolve-Path $SourceExe).Path
    Copy-Item -Path (Join-Path $SourceDir '*.dll') -Destination $InstallDir -Force
    if (Test-Path (Join-Path $SourceDir 'amd64')) {
        New-Item -ItemType Directory -Force -Path (Join-Path $InstallDir 'amd64') | Out-Null
        Copy-Item -Path (Join-Path $SourceDir 'amd64\*.dll') -Destination (Join-Path $InstallDir 'amd64') -Force
    }
}
# Cartella del programma modificabile solo da SYSTEM e Administrators (proprietario: Administrators).
# Il servizio accetta comandi solo da questo IntExtMonitor.exe: nessun altro programma deve poterlo sostituire.
& $Icacls $InstallDir /setowner '*S-1-5-32-544' /T /C | Out-Null
& $Icacls $InstallDir /inheritance:r /grant:r '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F' '*S-1-5-32-545:(OI)(CI)RX' | Out-Null

# Chi userà l'app. L'aggiornamento dall'app lo indica; altrimenti lo si chiede a Windows: è l'utente della sessione in cui gira
# l'installazione, anche se la password di amministratore è di un altro account. Risponde IntExtMonitor.exe appena copiato nella
# cartella protetta, senza file intermedi che altri account potrebbero modificare (M6 della revisione del 22/12/2026).
if (-not $UserSid) {
    $found = "$(& $Exe --session-user | Select-Object -First 1)".Trim()
    if (Test-UserSid $found) { $UserSid = $found }
}
# Se Windows non l'ha detto: il proprietario del desktop (explorer.exe) di questa stessa sessione, solo se è uno.
if (-not $UserSid) {
    $session = (Get-Process -Id $PID).SessionId
    $owners = @(Get-CimInstance Win32_Process -Filter "Name='explorer.exe' AND SessionId=$session" -ErrorAction SilentlyContinue |
        ForEach-Object { (Invoke-CimMethod -InputObject $_ -MethodName GetOwnerSid -ErrorAction SilentlyContinue).Sid } | Sort-Object -Unique)
    if ($owners.Count -eq 1 -and (Test-UserSid $owners[0])) { $UserSid = $owners[0] }
}
# Sessione senza utente (es. comando da remoto): resta l'utente per cui l'app era già installata, altrimenti chi installa.
if (-not $UserSid -and $existing) {
    $imagePath = (Get-ItemProperty -LiteralPath "HKLM:\SYSTEM\CurrentControlSet\Services\$ServiceName" -ErrorAction SilentlyContinue).ImagePath
    if ($imagePath -match '--allowed-sid\s+(S-1-(?:5-21|12-1)(?:-\d+){3,6})') { $UserSid = $Matches[1] }
}
if (-not $UserSid) {
    $UserSid = $CurrentSid
    Write-Host "    Utente della sessione non trovato: uso l'account che sta installando." -ForegroundColor Yellow
}
Write-Host "    L'app sarà dell'utente $UserSid."

Write-Host "3/7 Preparo la cartella dati $DataDir..."
# Prima installazione: se la cartella esiste già ma non l'ha creata un amministratore (o è un collegamento verso un'altra
# cartella), l'ha preparata qualcun altro. Non si usa: viene rinominata, senza cancellare nulla, e se ne crea una nuova.
if (-not $existing -and (Test-Path -LiteralPath $DataDir)) {
    $item = Get-Item -LiteralPath $DataDir -Force
    $owner = (Get-Acl -LiteralPath $DataDir).GetOwner([Security.Principal.SecurityIdentifier]).Value
    if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -or (@('S-1-5-18', 'S-1-5-32-544') -notcontains $owner)) {
        $aside = "IntExtMonitor.non-attendibile-$(Get-Date -Format 'yyyyMMdd-HHmmss')"
        Rename-Item -LiteralPath $DataDir -NewName $aside
        Write-Host "    La cartella dati esisteva già e non era stata creata da un amministratore: rinominata in $aside." -ForegroundColor Yellow
    }
}
New-Item -ItemType Directory -Force -Path $DataDir | Out-Null
# Proprietario Administrators: solo il proprietario potrebbe cambiare i permessi impostati qui sotto.
& $Icacls $DataDir /setowner '*S-1-5-32-544' /C | Out-Null
# Solo SYSTEM e Administrators possono leggere e scrivere: nessun altro programma può alterare liste o decisioni, e gli altri
# account del PC non possono leggere la cronologia del traffico. L'app non legge questi file: chiede i dati al servizio.
# Fino alla 1.2.7 il gruppo Users poteva leggere: /remove:g toglie quel permesso dalle cartelle già installate.
& $Icacls $DataDir /inheritance:r /remove:g '*S-1-5-32-545' /grant:r '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F' | Out-Null
# File e sottocartelle già presenti: solo i permessi ereditati dalla cartella, qualunque cosa avessero prima.
if (Get-ChildItem -LiteralPath $DataDir -Force | Select-Object -First 1) {
    & $Icacls (Join-Path $DataDir '*') /reset /T /C /L | Out-Null
}

Write-Host '4/7 Registro il servizio Windows...'
$binPath = "`"$Exe`" --service --allowed-sid $UserSid"
if ($existing) {
    # DisplayName: dalla 0.20 il servizio si mostra come InteX Sentinel (il nome tecnico resta $ServiceName).
    & $Sc config $ServiceName binPath= $binPath start= auto DisplayName= $DisplayName | Out-Null
} else {
    New-Service -Name $ServiceName -BinaryPathName $binPath -DisplayName $DisplayName `
        -Description 'Monitora le connessioni di rete e le confronta con blacklist pubbliche.' -StartupType Automatic | Out-Null
}
# Riavvio automatico se il servizio va in crash (non dopo un'uscita normale).
& $Sc failure $ServiceName reset= 86400 actions= restart/5000/restart/60000// | Out-Null

Write-Host '5/7 Ti concedo di avviare il servizio...'
# Avviare (0x10), leggerne lo stato (0x4) e i permessi (0x20000). Fino alla 1.2.7 anche fermarlo (0x20): qualunque programma
# avviato da te poteva spegnere il monitoraggio. Ora lo fa solo «Esci», con il PIN di Windows, o un amministratore.
$descriptor = New-Object Security.AccessControl.RawSecurityDescriptor ((& $Sc sdshow $ServiceName) -join '').Trim()
$user = New-Object Security.Principal.SecurityIdentifier $UserSid
$acl = $descriptor.DiscretionaryAcl
for ($i = $acl.Count - 1; $i -ge 0; $i--) {
    if ($acl[$i].AceQualifier -ne 'AccessAllowed') { continue }
    if ($acl[$i].SecurityIdentifier -eq $user) { $acl.RemoveAce($i) }
    # Installazioni precedenti per un altro utente del PC: anche a lui resta tutto tranne il permesso di fermarlo.
    elseif (Test-UserSid $acl[$i].SecurityIdentifier.Value) { $acl[$i].AccessMask = $acl[$i].AccessMask -band (-bnot 0x20) }
}
$acl.InsertAce($acl.Count, (New-Object Security.AccessControl.CommonAce 'None', 'AccessAllowed', 0x20014, $user, $false, $null))
& $Sc sdset $ServiceName $descriptor.GetSddlForm('All') | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'Permessi del servizio non impostati.' }

Write-Host '6/7 Avvio il servizio...'
Start-Service -Name $ServiceName

Write-Host "7/7 Avvio automatico dell'app e collegamento nel menu Start..."
# Avvio automatico nel profilo di chi usa l'app: HKCU se è lo stesso account che installa, altrimenti HKEY_USERS\<SID>
# (il profilo è caricato perché quella persona ha avviato l'installazione).
$runKey = 'Software\Microsoft\Windows\CurrentVersion\Run'
$userRun = if ($UserSid -eq $CurrentSid) { "HKCU:\$runKey" } else { "Registry::HKEY_USERS\$UserSid\$runKey" }
if (Test-Path -LiteralPath (Split-Path -Parent $userRun)) {
    if (-not (Test-Path -LiteralPath $userRun)) { New-Item -Path $userRun -Force | Out-Null }
    Set-ItemProperty -LiteralPath $userRun -Name $ServiceName -Value "`"$Exe`" --tray"
} else {
    Write-Host "    Profilo dell'utente $UserSid non caricato: l'avvio automatico si attiva aprendo l'app dal menu Start." -ForegroundColor Yellow
}
if ($UserSid -ne $CurrentSid) {
    # Una versione precedente installata da questo account amministratore aveva messo l'avvio automatico qui: va tolto.
    Remove-ItemProperty -Path "HKCU:\$runKey" -Name $ServiceName -ErrorAction SilentlyContinue
}
# Collegamento nel menu Start di tutti gli utenti del PC (il programma è uno solo per tutto il PC). I collegamenti personali
# delle versioni precedenti (anche col vecchio nome, fino alla 0.19) vengono tolti, per non averne due.
$personal = @([Environment]::GetFolderPath('Programs'))
$profileDir = (Get-ItemProperty -LiteralPath "HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList\$UserSid" -ErrorAction SilentlyContinue).ProfileImagePath
if ($profileDir) { $personal += Join-Path $profileDir 'AppData\Roaming\Microsoft\Windows\Start Menu\Programs' }
foreach ($dir in $personal | Select-Object -Unique) {
    foreach ($lnk in "$DisplayName.lnk", 'Int-Ext Monitor.lnk') { Remove-Item (Join-Path $dir $lnk) -ErrorAction SilentlyContinue }
}
$shortcutPath = Join-Path ([Environment]::GetFolderPath('CommonPrograms')) "$DisplayName.lnk"
$shell = New-Object -ComObject WScript.Shell
$shortcut = $shell.CreateShortcut($shortcutPath)
$shortcut.TargetPath = $Exe
$shortcut.WorkingDirectory = $InstallDir
$shortcut.Save()

Write-Host ''
Write-Host 'Installazione completata.' -ForegroundColor Green
Write-Host "Apri '$DisplayName' dal menu Start (non da questa finestra, che ha i permessi di amministratore)."
