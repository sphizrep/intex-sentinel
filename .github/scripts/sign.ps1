<#
.SYNOPSIS
    Firma i file indicati con il certificato personale di InteX Sentinel (secret SIGNING_PFX_BASE64 e SIGNING_PFX_PASSWORD).

.DESCRIPTION
    - Senza secret e senza impronta fissata nel codice: non firma e prosegue (firma non ancora configurata).
    - Senza secret ma con impronta fissata: si ferma con errore, perché l'app non firmata verrebbe rifiutata dal servizio.
    - Con i secret: controlla che il certificato sia quello atteso, firma (SHA-256, senza timestamp: nessun servizio esterno)
      e verifica che ogni file porti la firma giusta.
#>
param(
    [Parameter(Mandatory)][string[]]$Files,
    # IntExtMonitor.exe appena firmato: verifica ogni file con lo stesso codice del servizio (--verify-signature).
    [string]$Verifier
)
$ErrorActionPreference = 'Stop'

$source = Get-Content (Join-Path $PSScriptRoot '..\..\src\IntExt.Core\Security\CodeSigning.cs') -Raw
$pinned = ([regex]::Match($source, 'PinnedThumbprint\s*=\s*"([^"]*)"').Groups[1].Value -replace '[^0-9A-Fa-f]', '').ToUpperInvariant()

if ([string]::IsNullOrEmpty($env:PFX_BASE64)) {
    if ($pinned) { throw "Impronta fissata nel codice ($pinned) ma secret SIGNING_PFX_BASE64 assente: l'app non firmata non funzionerebbe." }
    Write-Host 'Firma non configurata: file non firmati.'
    exit 0
}

$pfx = Join-Path $env:RUNNER_TEMP 'intext-signing.pfx'
try {
    [IO.File]::WriteAllBytes($pfx, [Convert]::FromBase64String($env:PFX_BASE64))
    $cert = [Security.Cryptography.X509Certificates.X509Certificate2]::new($pfx, $env:PFX_PASSWORD)
    $thumb = $cert.Thumbprint.ToUpperInvariant()
    if ($pinned -and $thumb -ne $pinned) { throw "Il certificato dei secret ($thumb) non è quello fissato nel codice ($pinned)." }
    # L'app riconosce la firma dall'impronta SHA-256: se le due impronte nel codice non fossero dello stesso certificato, ci si ferma qui.
    $pinned256 = ([regex]::Match($source, 'PinnedSha256\s*=\s*"([^"]*)"').Groups[1].Value -replace '[^0-9A-Fa-f]', '').ToUpperInvariant()
    $thumb256 = $cert.GetCertHashString([Security.Cryptography.HashAlgorithmName]::SHA256).ToUpperInvariant()
    if ($pinned256 -and $thumb256 -ne $pinned256) { throw "L'impronta SHA-256 del certificato ($thumb256) non è quella fissata nel codice ($pinned256)." }
    if (-not $pinned) { Write-Warning "Impronta del certificato: $thumb (non ancora fissata in CodeSigning.cs)." }

    $signtool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\signtool.exe" |
        Sort-Object FullName -Descending | Select-Object -First 1
    if (-not $signtool) { throw 'signtool.exe non trovato.' }

    foreach ($file in $Files) {
        & $signtool.FullName sign /fd SHA256 /f $pfx /p $env:PFX_PASSWORD /d 'InteX Sentinel' $file
        if ($LASTEXITCODE -ne 0) { throw "Firma di $file non riuscita." }
        # Il certificato non è tra le radici di Windows: lo stato è "UnknownError", conta chi ha firmato.
        $signature = Get-AuthenticodeSignature $file
        if ($signature.SignerCertificate.Thumbprint -ne $cert.Thumbprint) { throw "$file non risulta firmato dal certificato atteso." }
        Write-Host "Firmato: $file ($thumb)"
        if ($Verifier) {
            $out = Join-Path $env:RUNNER_TEMP 'verify.txt'
            $p = Start-Process -FilePath (Resolve-Path $Verifier).Path -ArgumentList '--verify-signature', "`"$((Resolve-Path $file).Path)`"" `
                -Wait -PassThru -NoNewWindow -RedirectStandardOutput $out
            Get-Content $out -ErrorAction SilentlyContinue | Write-Host
            if ($p.ExitCode -ne 0) { throw "Il codice del servizio rifiuta la firma di $file (codice $($p.ExitCode))." }
            Write-Host "Verificato con il codice del servizio: $file"
        }
    }
}
finally {
    Remove-Item $pfx -Force -ErrorAction SilentlyContinue
}
