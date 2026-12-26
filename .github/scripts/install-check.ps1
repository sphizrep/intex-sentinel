<#
.SYNOPSIS
    Prova vera dell'installer sul PC usa e getta della CI (solo build di prova, mai su main).
.DESCRIPTION
    1. Installa l'ultima versione pubblicata, poi l'installer appena compilato sopra di essa (aggiornamento).
       Se il repository non ha ancora versioni pubblicate installa solo quello appena compilato.
    2. Prova la copia protetta degli aggiornamenti e il riconoscimento dell'utente avviando l'app da un altro account.
    3. Disinstalla (anche le regole del Firewall) e installa di nuovo da zero (prima installazione).
    Dopo ogni installazione controlla servizio, collegamento con l'app, utente registrato e permessi delle cartelle.
#>
param([Parameter(Mandatory)][string]$Setup)

$ErrorActionPreference = 'Stop'
$exe  = Join-Path $env:ProgramFiles 'IntExtMonitor\IntExtMonitor.exe'
$data = Join-Path $env:ProgramData 'IntExtMonitor'
$me   = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
$logs = New-Item -ItemType Directory -Force (Join-Path $env:RUNNER_TEMP 'install-check')

# Una prova non riuscita non nasconde l'esito delle successive: si segna e alla fine la build si ferma comunque.
$failures = [Collections.Generic.List[string]]::new()
function Step([string]$Name, [scriptblock]$Body) {
    Write-Host "$(Get-Date -Format HH:mm:ss) ${Name}"
    try { & $Body }
    catch { $failures.Add($Name); Write-Host "::error::${Name}: $_" }
}

function Invoke-Program([string]$File, [string[]]$Arguments, [string]$What) {
    $p = Start-Process -FilePath $File -ArgumentList $Arguments -PassThru
    if (-not $p.WaitForExit(180000)) { Stop-Process -Id $p.Id -Force; throw "${What}: non finisce entro 3 minuti." }
    if ($p.ExitCode -ne 0) { throw "${What}: codice $($p.ExitCode)." }
}

function Install([string]$File, [string]$Name) {
    $log = Join-Path $logs "$Name.log"
    try { Invoke-Program $File @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=`"$log`"") $Name }
    catch { if (Test-Path $log) { Get-Content $log -Tail 60 | Write-Host }; throw }
}

function Get-UserRules([string]$Path) {
    # Users, Authenticated Users, Everyone: nessuno di loro deve avere permessi.
    $broad = 'S-1-5-32-545', 'S-1-5-11', 'S-1-1-0'
    (Get-Acl -LiteralPath $Path).GetAccessRules($true, $true, [Security.Principal.SecurityIdentifier]) |
        Where-Object { $_.IdentityReference.Value -in $broad -and $_.AccessControlType -eq 'Allow' }
}

function Assert-Installed([string]$Version, [string]$Step) {
    $service = Get-Service IntExtMonitor
    $service.WaitForStatus('Running', [TimeSpan]::FromSeconds(60))
    Start-Sleep -Seconds 5
    $service.Refresh()
    if ($service.Status -ne 'Running') { throw "${Step}: il servizio si è fermato ($($service.Status))." }
    $found = (Get-Item $exe).VersionInfo.ProductVersion
    if (-not $found.StartsWith($Version)) { throw "${Step}: installata la versione $found, attesa $Version." }

    $path = (Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Services\IntExtMonitor').ImagePath
    if ($path -notlike "*--allowed-sid $me") { throw "${Step}: il servizio non è registrato per l'utente $me ($path)." }
    $session = "$(& $exe --session-user | Select-Object -First 1)".Trim()
    Write-Host "${Step}: --session-user risponde '$session', utente della CI $me."
    if ($session -and $session -ne $me) { throw "${Step}: --session-user non è l'utente della sessione." }

    # L'app installata e il servizio si riconoscono (qui non sono firmati: contano cartella, utente e sessione).
    & $exe --service-check | Write-Host
    if ($LASTEXITCODE -ne 0) { throw "${Step}: il servizio non accetta l'app installata." }

    # L'utente può avviare il servizio ma non fermarlo (0x20): per quello c'è «Esci» con la conferma.
    $acl = (New-Object Security.AccessControl.RawSecurityDescriptor ((& sc.exe sdshow IntExtMonitor) -join '').Trim()).DiscretionaryAcl
    $mine = @($acl | Where-Object { $_.SecurityIdentifier.Value -eq $me })
    if ($mine.Count -ne 1 -or $mine[0].AccessMask -ne 0x20014) { throw "${Step}: permessi dell'utente sul servizio inattesi ($($mine.AccessMask -join ', '))." }

    # Nemmeno un altro utente del PC, a cui una versione precedente l'aveva dato, può fermarlo.
    $stop = @($acl | Where-Object { $_.SecurityIdentifier.Value -like 'S-1-5-21-*' -and ($_.AccessMask -band 0x20) })
    if ($stop) { throw "${Step}: possono ancora fermare il servizio: $($stop.SecurityIdentifier.Value -join ', ')." }

    $open = @(Get-Item $data -Force) + @(Get-ChildItem $data -Recurse -Force) | Where-Object { Get-UserRules $_.FullName }
    if ($open) { throw "${Step}: leggibili dagli utenti normali: $($open.FullName -join ', ')" }
    $writable = Get-UserRules (Split-Path $exe) | Where-Object { $_.FileSystemRights -band [Security.AccessControl.FileSystemRights]::Write }
    if ($writable) { throw "${Step}: la cartella del programma è modificabile dagli utenti normali." }
    Write-Host "${Step}: ok ($found, $(@(Get-ChildItem $data -Recurse -File -Force).Count) file di dati protetti)."
}

$version = ([regex]::Match((Split-Path $Setup -Leaf), '\d+\.\d+\.\d+')).Value

# Prima l'elenco: così «nessuna versione pubblicata» non si confonde con un errore di GitHub.
$releases = @(gh release list --repo $env:GITHUB_REPOSITORY --exclude-drafts --exclude-pre-releases --limit 1 --json tagName --jq '.[].tagName')
if ($LASTEXITCODE -ne 0) { throw 'Elenco delle versioni pubblicate non riuscito.' }
if ($releases) {
    $tag = gh release view --repo $env:GITHUB_REPOSITORY --json tagName --jq .tagName
    if ($LASTEXITCODE -ne 0) { throw 'Ultima versione pubblicata non trovata.' }
    gh release download $tag --repo $env:GITHUB_REPOSITORY --pattern '*.exe' --pattern '*.sha256' --dir $logs
    if ($LASTEXITCODE -ne 0) { throw "Download di $tag non riuscito." }
    $old = Get-ChildItem $logs -Filter *.exe | Select-Object -First 1
    $published = ((Get-Content "$($old.FullName).sha256" -Raw).Trim() -split '\s+')[0]
    if ((Get-FileHash $old.FullName -Algorithm SHA256).Hash -ne $published) { throw "L'installer di $tag non corrisponde al suo hash." }

    Install $old.FullName 'pubblicata'
    (Get-Service IntExtMonitor).WaitForStatus('Running', [TimeSpan]::FromSeconds(60))
    Write-Host "Pubblicata ${tag}: installata; gli utenti normali leggono la cartella dati: $([bool](Get-UserRules $data))."
} else { Write-Host '::warning::Nessuna versione pubblicata: aggiornamento e copia protetta degli aggiornamenti non provati.' }

# Un altro utente (inventato) con il permesso di fermare il servizio, come lo lasciava una vecchia installazione.
if ($releases) {
    $sddl = ((& sc.exe sdshow IntExtMonitor) -join '').Trim() -replace '^D:', 'D:(A;;LCRPWP;;;S-1-5-21-1111111111-2222222222-3333333333-1001)'
    & sc.exe sdset IntExtMonitor $sddl | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Permessi di prova sul servizio non impostati.' }
}
Install $Setup 'aggiornamento'
Assert-Installed $version 'Aggiornamento'

if ($releases) {
    Step 'Copia protetta' {
        # Copia protetta degli aggiornamenti. Questa build di prova non è firmata: il servizio installato deve rifiutare ogni comando
        # che non sia di sola lettura, anche con un installer buono.
        $refused = "$(& $exe --service-check $old.FullName | Select-Object -Last 1)".Trim()
        if ($LASTEXITCODE -ne 2 -or $refused -notlike '*IntExtMonitor.exe non è firmato*') { throw "Copia protetta: un servizio non firmato doveva rifiutare il comando ($refused)." }
        Write-Host "Servizio non firmato: $refused"
        # La copia si prova quindi con lo stesso codice del servizio, nella cartella vera: l'installer pubblicato (firmato) passa,
        # quello di prova (non firmato) no.
        $env:INTEX_STAGE_SIGNED = $old.FullName
        $env:INTEX_STAGE_UNSIGNED = $Setup
        $env:INTEX_STAGE_ROOT = Join-Path (Split-Path $exe) 'update'
        # Dalla DLL già compilata e con un tempo massimo: passando dal progetto, i processi di MSBuild restano aperti e la prova non finisce.
        $tests = Get-ChildItem tests/IntExt.Windows.Tests/bin/Release -Recurse -Filter IntExt.Windows.Tests.dll | Select-Object -First 1
        $out = Join-Path $logs 'copia.txt'
        $run = Start-Process dotnet -ArgumentList 'test', "`"$($tests.FullName)`"", '--filter', 'FullyQualifiedName~Real_installers_are_staged_only_when_signed' -NoNewWindow -RedirectStandardOutput $out -PassThru
        $null = $run.Handle  # senza, ExitCode resta vuoto
        $done = $run.WaitForExit(120000)
        Get-Content $out | Write-Host
        if (-not $done) { Stop-Process -Id $run.Id -Force; throw 'Copia protetta: la prova con gli installer veri non finisce entro 2 minuti.' }
        if ($run.ExitCode -ne 0) { throw 'Copia protetta: prova con gli installer veri non riuscita.' }
        $staged = @(Get-ChildItem $env:INTEX_STAGE_ROOT -Recurse -File)
        if ($staged.Count -ne 1 -or (Get-FileHash $staged[0].FullName).Hash -ne $published) { throw "Copia protetta: contenuto inatteso ($($staged.FullName -join ', '))." }
        if (Get-UserRules $staged[0].FullName | Where-Object { $_.FileSystemRights -band [Security.AccessControl.FileSystemRights]::Write }) { throw 'Copia protetta: modificabile dagli utenti normali.' }
        Write-Host "Copia protetta: ok ($($staged[0].FullName))."
    }
}

Step 'Altro account' {
    # Password di un altro account nella sessione di chi usa il PC: --session-user deve dire comunque l'utente della sessione.
    if ("$(& $exe --session-user | Select-Object -First 1)".Trim()) {
        $password = ConvertTo-SecureString ([guid]::NewGuid().ToString() + 'aA1!') -AsPlainText -Force
        New-LocalUser -Name 'altroaccount' -Password $password | Out-Null
        $out = Join-Path $logs 'session-user.txt'
        $other = Start-Process $exe '--session-user' -Credential ([pscredential]::new("$env:COMPUTERNAME\altroaccount", $password)) `
            -WorkingDirectory $env:SystemRoot -RedirectStandardOutput $out -PassThru
        $null = $other.Handle
        if (-not $other.WaitForExit(60000)) { Stop-Process -Id $other.Id -Force; throw 'Avviato da un altro account, --session-user non finisce entro un minuto.' }
        $answer = "$(Get-Content $out -Raw)".Trim()
        Write-Host "Avviato da un altro account: --session-user risponde '$answer' (codice $($other.ExitCode))."
        if ($answer -ne $me) { throw "Avviato da un altro account, --session-user non trova l'utente della sessione." }
    } else { Write-Host '::warning::La sessione della CI non ha un utente: il caso «password di un altro amministratore» non è stato provato.' }
}

Step 'Disinstallazione e prima installazione' {
    # Una regola come quelle dell'app: la disinstallazione deve toglierla (usa i moduli di PowerShell di Windows).
    New-NetFirewallRule -DisplayName 'IntExtMonitor - prova' -Name 'IntExtMonitorProva' -Group 'IntExtMonitor' -Direction Outbound -Action Block -RemoteAddress 203.0.113.7 | Out-Null
    $uninstaller = Join-Path (Split-Path $exe) 'unins000.exe'
    Invoke-Program $uninstaller @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART') 'Disinstallazione'
    # Il disinstallatore prosegue da una sua copia: si aspetta che il servizio e il programma non ci siano più.
    $until = (Get-Date).AddSeconds(90)
    while (((Get-Service IntExtMonitor -ErrorAction SilentlyContinue) -or (Test-Path $exe)) -and (Get-Date) -lt $until) { Start-Sleep -Seconds 1 }
    if ((Get-Service IntExtMonitor -ErrorAction SilentlyContinue) -or (Test-Path $exe)) { throw 'Disinstallazione: servizio o programma ancora presenti.' }
    if (Get-NetFirewallRule -Name 'IntExtMonitorProva' -ErrorAction SilentlyContinue) { throw 'Disinstallazione: le regole del Firewall sono rimaste.' }

    if (Test-Path $data) { Remove-Item $data -Recurse -Force }
    Install $Setup 'prima-installazione'
    Assert-Installed $version 'Prima installazione'
}

if ($failures) { throw "Prove non riuscite: $($failures -join ', ')" }
