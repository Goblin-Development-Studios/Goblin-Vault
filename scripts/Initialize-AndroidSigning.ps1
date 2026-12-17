# Local Windows setup. Creates no APK or bundle and never uploads a private key.
# Run without -Initialize to re-check the existing keys. Never replace an existing directory.
#requires -Version 7.4
[CmdletBinding()]
param(
    [switch]$Initialize,
    [string]$AndroidSdk = "${env:ProgramFiles(x86)}\Android\android-sdk"
)
$ErrorActionPreference = 'Stop'
if (!$IsWindows) { throw 'This script uses the current Windows user profile for password protection.' }
$local = [Environment]::GetFolderPath('LocalApplicationData')
$directory = Join-Path $local 'GoblinVault-Signing'
$legacy = Join-Path $local 'Xamarin/Mono for Android/debug.keystore'
$expected = '4E9FD7225DDED04E9AF5FB87C769AE7E853303DBA8B61C2959426DD3868EE981'
$tools = Get-ChildItem "$AndroidSdk/build-tools" -Directory |
    Where-Object Name -Match '^\d+\.\d+\.\d+$' | Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
$signer = Join-Path $tools.FullName 'lib/apksigner.jar'
$lineage = Join-Path $directory 'beta-to-app.lineage'
$java = Join-Path $env:JAVA_HOME 'bin/java.exe'
$keytool = Join-Path $env:JAVA_HOME 'bin/keytool.exe'
foreach ($item in $java,$keytool,$signer,$legacy) {
    if (!(Test-Path -LiteralPath $item -PathType Leaf)) { throw "Missing $item" }
}
if ($directory.StartsWith((Split-Path $PSScriptRoot -Parent) + '\', [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Signing materials must be outside the source checkout.'
}
function Get-GvFingerprint([string]$File,[string]$Alias,[string]$Variable) {
    $info = & $keytool '-J-Duser.language=en' -list -v -keystore $File -alias $Alias '-storepass:env' $Variable
    if ($LASTEXITCODE -or !($info -match 'Entry type: PrivateKeyEntry') -or
        ($info -join ' ') -notmatch 'SHA256:\s*([0-9a-f:]{95})\b') { throw "Could not verify $Alias private key." }
    return $Matches[1].Replace(':','').ToUpperInvariant()
}
function Get-GvPassword([string]$Name) {
    $wrapped = [IO.File]::ReadAllBytes("$directory/$Name.dpapi")
    $bytes = [Security.Cryptography.ProtectedData]::Unprotect($wrapped, $null, 'CurrentUser')
    try { return [Convert]::ToHexString($bytes) } finally { [Array]::Clear($bytes) }
}
if ($env:GV_SIGN_PASSWORD -or $env:GV_LEGACY_PASSWORD) { throw 'Signing environment variables are already in use.' }
try {
    # The historical APK used the standard Xamarin Android debug certificate.
    $env:GV_LEGACY_PASSWORD = 'android'
    if ((Get-GvFingerprint $legacy androiddebugkey GV_LEGACY_PASSWORD) -ne $expected) {
        throw 'This computer does not have the certificate that signed the beta APKs.'
    }
    if ($Initialize) {
        $acl = [Security.AccessControl.DirectorySecurity]::new()
        $sid = [Security.Principal.WindowsIdentity]::GetCurrent().User
        $acl.SetAccessRuleProtection($true, $false)
        $acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new(
            $sid, 'FullControl', 'ContainerInherit,ObjectInherit', 'None', 'Allow'))
        if (Test-Path -LiteralPath $directory) { throw 'Refusing to replace signing material. Run without -Initialize.' }
        [IO.FileSystemAclExtensions]::Create([IO.DirectoryInfo]::new($directory), $acl)
    }
    $dir = Get-Item -LiteralPath $directory
    if ($dir.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Unexpected link at signing directory.' }
    $permissions = Get-Acl -LiteralPath $directory
    $rules = $permissions.GetAccessRules($true,$true,[Security.Principal.SecurityIdentifier])
    if (!$permissions.AreAccessRulesProtected -or $rules.Count -ne 1 -or
        $rules[0].IdentityReference -ne [Security.Principal.WindowsIdentity]::GetCurrent().User) {
        throw 'Signing folder is not private to this Windows user.'
    }
    $fingerprints = @{}
    foreach ($name in 'app','upload') {
        $store = "$directory/goblin-$name.p12"
        $pem = "$directory/$name-certificate.pem"
        if ($Initialize) {
            $bytes = [Security.Cryptography.RandomNumberGenerator]::GetBytes(32)
            try {
                $protected = [Security.Cryptography.ProtectedData]::Protect($bytes, $null, 'CurrentUser')
                [IO.File]::WriteAllBytes("$directory/$name.dpapi", $protected)
            } finally { [Array]::Clear($bytes) }
        }
        $env:GV_SIGN_PASSWORD = Get-GvPassword $name
        if ($Initialize) {
            $size = if ($name -eq 'app') {4096} else {3072}
            & $keytool -genkeypair -keystore $store -storetype PKCS12 -alias $name -storepass:env GV_SIGN_PASSWORD -keyalg RSA -keysize $size -validity 12000 -dname "CN=Goblin Vault $name, O=Goblin Development Studios, C=CH"
            if ($LASTEXITCODE) { throw "Failed to generate $name key." }
            & $keytool -exportcert -rfc -keystore $store -alias $name -storepass:env GV_SIGN_PASSWORD -file $pem
            if ($LASTEXITCODE) { throw "Failed to export $name public certificate." }
        }
        $fingerprints[$name] = Get-GvFingerprint $store $name GV_SIGN_PASSWORD
        $cert = [Security.Cryptography.X509Certificates.X509Certificate2]::CreateFromPem([IO.File]::ReadAllText($pem))
        try {
            if ($cert.GetCertHashString('SHA256') -ne $fingerprints[$name] -or $fingerprints[$name] -eq $expected) {
                throw "Unexpected $name certificate."
            }
            Write-Output "$name SHA-256 $($fingerprints[$name])"
            if ($name -eq 'app') { Write-Output "app SHA-1 $($cert.GetCertHashString('SHA1'))" }
        } finally { $cert.Dispose() }
    }
    if ($fingerprints.app -eq $fingerprints.upload) { throw 'Upload and app signing keys must be distinct.' }
    $env:GV_SIGN_PASSWORD = Get-GvPassword app
    if ($Initialize) {
        & $java -jar $signer rotate --out $lineage --old-signer --ks $legacy --ks-key-alias androiddebugkey --ks-pass env:GV_LEGACY_PASSWORD --set-installed-data true --set-rollback false --set-auth false --set-permission false --set-shared-uid false --new-signer --ks "$directory/goblin-app.p12" --ks-key-alias app --ks-pass env:GV_SIGN_PASSWORD
        if ($LASTEXITCODE) { throw 'Failed to build signing certificate lineage.' }
    }
    $details = & $java '-Duser.language=en' -jar $signer lineage --in $lineage --print-certs
    if ($LASTEXITCODE) { throw 'Could not read signing history.' }
    $hashes = @($details | ForEach-Object { if ($_ -match 'certificate SHA-256 digest: ([0-9a-f]{64})') { $Matches[1] } })
    if ($hashes.Count -ne 2 -or $hashes[0] -ne $expected -or $hashes[1] -ne $fingerprints.app) {
        throw 'Unexpected signing history.'
    }
    $legacyFlags = ($details -join "`n").Split('Signer #2')[0]
    if ($legacyFlags -notmatch 'Has installed data capability\s*:\s*true' -or
        ($legacyFlags -match 'Has (shared UID|permission|rollback|auth) capability\s*:\s*true')) {
        throw 'Unexpected legacy signer capabilities.'
    }
    Write-Output "Verified beta to app signing history in $directory"
} finally {
    $env:GV_SIGN_PASSWORD = $null
    $env:GV_LEGACY_PASSWORD = $null
}
