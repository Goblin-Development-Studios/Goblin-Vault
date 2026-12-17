#requires -Version 7.4
# No network. A portable backup requires a password entered locally by the owner.
[CmdletBinding(DefaultParameterSetName='Local')]
param(
    [Parameter(Mandatory, ParameterSetName='Portable')][string]$PortableDestination
)
$ErrorActionPreference = 'Stop'
& "$PSScriptRoot/Initialize-AndroidSigning.ps1"
$local = [Environment]::GetFolderPath('LocalApplicationData')
$dir = Join-Path $local 'GoblinVault-Signing'
$keytool = Join-Path $env:JAVA_HOME 'bin/keytool.exe'
$portable = $PSCmdlet.ParameterSetName -eq 'Portable'
$dest = if ($portable) { [IO.Path]::GetFullPath($PortableDestination) } else {
    Join-Path $env:USERPROFILE '.goblin-vault-recovery'
}
if ($dest.StartsWith((Split-Path $PSScriptRoot -Parent) + '\', [StringComparison]::OrdinalIgnoreCase) -or
    $dest.StartsWith($dir + '\', [StringComparison]::OrdinalIgnoreCase) -or (Test-Path -LiteralPath $dest)) {
    throw 'Choose a new directory outside the repository and signing folder.'
}
if ($env:GV_BACKUP_PASS -or $env:GV_SOURCE_PASS) { throw 'Signing environment variables are already in use.' }
try {
    if ($portable) {
        $env:GV_BACKUP_PASS = Read-Host 'New offline backup password (20+ ASCII characters)' -MaskInput
        if ($env:GV_BACKUP_PASS -cnotmatch '^[!-~]{20,}$' -or
            $env:GV_BACKUP_PASS -cne (Read-Host 'Repeat backup password' -MaskInput)) { throw 'Invalid or mismatched passwords.' }
    } else {
        $recovery = Join-Path $dir 'local-backup.dpapi'
        if (Test-Path -LiteralPath $recovery) { throw 'Local backup credentials already exist.' }
        $bytes = [Security.Cryptography.RandomNumberGenerator]::GetBytes(32)
        try {
            [IO.File]::WriteAllBytes($recovery, [Security.Cryptography.ProtectedData]::Protect($bytes, $null, 'CurrentUser'))
        } finally { [Array]::Clear($bytes) }
        $env:GV_BACKUP_PASS = [Convert]::ToHexString(
            [Security.Cryptography.ProtectedData]::Unprotect([IO.File]::ReadAllBytes($recovery), $null, 'CurrentUser'))
    }
    if ($portable) {
        New-Item -ItemType Directory -Path $dest | Out-Null
    } else {
        [IO.FileSystemAclExtensions]::Create([IO.DirectoryInfo]::new($dest), (Get-Acl -LiteralPath $dir))
    }
    foreach ($name in 'legacy','app','upload') {
        $alias = $name
        if ($name -eq 'legacy') {
            $source = "$local/Xamarin/Mono for Android/debug.keystore"
            $alias = 'androiddebugkey'
            $env:GV_SOURCE_PASS = 'android'
            $expected = '4E9FD7225DDED04E9AF5FB87C769AE7E853303DBA8B61C2959426DD3868EE981'
        } else {
            $source = "$dir/goblin-$name.p12"
            $env:GV_SOURCE_PASS = [Convert]::ToHexString(
                [Security.Cryptography.ProtectedData]::Unprotect([IO.File]::ReadAllBytes("$dir/$name.dpapi"), $null, 'CurrentUser'))
            $public = [Security.Cryptography.X509Certificates.X509Certificate2]::CreateFromPem([IO.File]::ReadAllText("$dir/$name-certificate.pem"))
            try { $expected = $public.GetCertHashString('SHA256') } finally { $public.Dispose() }
        }
        $target = "$dest/$name.p12"
        & $keytool -importkeystore -srckeystore $source -srcalias $alias -srcstorepass:env GV_SOURCE_PASS -srckeypass:env GV_SOURCE_PASS -destkeystore $target -deststoretype PKCS12 -destalias $alias -deststorepass:env GV_BACKUP_PASS -destkeypass:env GV_BACKUP_PASS -noprompt
        if ($LASTEXITCODE) { throw "Backup of $name failed." }
        $env:GV_SOURCE_PASS = $null
        # Reopen each copy with a different implementation and prove possession of the key.
        $cert = [Security.Cryptography.X509Certificates.X509Certificate2]::new(
            $target, $env:GV_BACKUP_PASS, [Security.Cryptography.X509Certificates.X509KeyStorageFlags]::EphemeralKeySet)
        try {
            if ($cert.GetCertHashString('SHA256') -ne $expected) { throw "Unexpected $name backup fingerprint." }
            $privateKey = [Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPrivateKey($cert)
            $publicKey = [Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPublicKey($cert)
            try {
                $nonce = [Security.Cryptography.RandomNumberGenerator]::GetBytes(32)
                $padding = [Security.Cryptography.RSASignaturePadding]::Pkcs1
                $signature = $privateKey.SignData($nonce, 'SHA256', $padding)
                if (!$publicKey.VerifyData($nonce, $signature, 'SHA256', $padding)) { throw "Invalid $name backup." }
            } finally { $privateKey.Dispose(); $publicKey.Dispose() }
        } finally { $cert.Dispose() }
        Write-Output "Verified $name recovery key"
    }
    foreach ($file in 'app-certificate.pem','upload-certificate.pem','beta-to-app.lineage') {
        Copy-Item -LiteralPath "$dir/$file" -Destination $dest
        if ((Get-FileHash -LiteralPath "$dir/$file").Hash -ne (Get-FileHash -LiteralPath "$dest/$file").Hash) {
            throw "Could not verify $file."
        }
    }
    Write-Output "Verified encrypted $($PSCmdlet.ParameterSetName) backup in $dest"
} finally {
    $env:GV_SOURCE_PASS = $null
    $env:GV_BACKUP_PASS = $null
}
