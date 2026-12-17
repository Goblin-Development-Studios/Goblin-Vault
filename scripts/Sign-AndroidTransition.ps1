# Sign an explicitly requested migration release locally. Does not upload or install anything.
#requires -Version 7.4
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$AlignedApk,
    [Parameter(Mandatory)][ValidatePattern('^[0-9a-fA-F]{64}$')][string]$InputSHA256,
    [Parameter(Mandatory)][ValidatePattern('^[0-9a-fA-F]{64}$')][string]$AppSigningSHA256,
    [Parameter(Mandatory)][int]$PreviousVersionCode,
    [switch]$Release,
    [string]$AndroidSdk = "${env:ProgramFiles(x86)}\Android\android-sdk"
)
$ErrorActionPreference = 'Stop'
if (!$Release) { throw 'Only use -Release for a requested transition build.' }
$root = Split-Path $PSScriptRoot -Parent
$props = ([xml](Get-Content -LiteralPath "$root/Goblin Vault/Goblin Vault.csproj" -Raw)).Project.PropertyGroup[0]
$code = [int]$props.ApplicationVersion
if ($code -le [Math]::Max(44,$PreviousVersionCode)) { throw 'The bridge must be newer than every distributed build.' }
$local = [Environment]::GetFolderPath('LocalApplicationData')
$dir = Join-Path $local 'GoblinVault-Signing'
$legacy = Join-Path $local 'Xamarin/Mono for Android/debug.keystore'
$oldHash = '4E9FD7225DDED04E9AF5FB87C769AE7E853303DBA8B61C2959426DD3868EE981'
$java = Join-Path $env:JAVA_HOME 'bin/java.exe'
$tools = Get-ChildItem "$AndroidSdk/build-tools" -Directory |
    Where-Object Name -Match '^\d+\.\d+\.\d+$' | Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
$signer = Join-Path $tools.FullName 'lib/apksigner.jar'
$AlignedApk = (Resolve-Path -LiteralPath $AlignedApk).Path
if ((Get-FileHash -LiteralPath $AlignedApk).Hash -ne $InputSHA256) { throw 'Input APK changed.' }
$manifest = & "$($tools.FullName)/aapt.exe" dump badging $AlignedApk
if ($LASTEXITCODE -or !$manifest -or !$manifest[0].StartsWith(
    "package: name='com.imperium.goblinvault' versionCode='$code' versionName='$($props.ApplicationDisplayVersion)' ") -or
    ($manifest -match '^application-debuggable|^application-testOnly|android\.permission\.REQUEST_INSTALL_PACKAGES')) {
    throw 'Unexpected package, version, test flag or installer permission.'
}
& "$PSScriptRoot/Test-AndroidDistribution.ps1" -Package $AlignedApk
$permissions = & "$($tools.FullName)/aapt.exe" dump permissions $AlignedApk
$declared = @($permissions -match '^permission: ')
if ($LASTEXITCODE -or $declared.Count -ne 1 -or
    $declared[0] -ne 'permission: com.imperium.goblinvault.DYNAMIC_RECEIVER_NOT_EXPORTED_PERMISSION') {
    throw 'Review the signature permissions before granting continuity to the beta signer.'
}
& "$($tools.FullName)/zipalign.exe" -c -P 16 4 $AlignedApk
if ($LASTEXITCODE) { throw 'Check the alignment of the input APK.' }
& "$PSScriptRoot/Initialize-AndroidSigning.ps1" -AndroidSdk $AndroidSdk
$cert = [Security.Cryptography.X509Certificates.X509Certificate2]::CreateFromPem(
    [IO.File]::ReadAllText("$dir/app-certificate.pem"))
try {
    if ($cert.GetCertHashString('SHA256') -ne $AppSigningSHA256) { throw 'Wrong destination certificate.' }
} finally { $cert.Dispose() }
$outDir = New-Item -ItemType Directory -Path "$root/artifacts/play" -Force
$output = Join-Path $outDir.FullName "goblin_vault_$($props.ApplicationDisplayVersion)_${code}_transition.apk"
if (Test-Path -LiteralPath $output) { throw 'Refusing to replace the existing bridge.' }
$staging = "$output.$([Guid]::NewGuid()).tmp"
$transition = "$staging.lineage"
try {
    try {
        $env:GV_LEGACY_PASSWORD = 'android'
        # Android checks permission ownership before replacing the old APK. Keep
        # the original lineage intact and grant continuity only in this bridge.
        & $java -jar $signer lineage --in "$dir/beta-to-app.lineage" --out $transition `
            --signer --ks $legacy --ks-key-alias androiddebugkey --ks-pass env:GV_LEGACY_PASSWORD --set-permission true
        if ($LASTEXITCODE) { throw 'Could not prepare permission continuity.' }
        $env:GV_SIGN_PASSWORD = [Convert]::ToHexString([Security.Cryptography.ProtectedData]::Unprotect(
            [IO.File]::ReadAllBytes("$dir/app.dpapi"), $null, 'CurrentUser'))
        & $java -jar $signer sign --out $staging --v4-signing-enabled false --rotation-min-sdk-version 28 `
            --lineage $transition --ks $legacy --ks-key-alias androiddebugkey --ks-pass env:GV_LEGACY_PASSWORD `
            --next-signer --ks "$dir/goblin-app.p12" --ks-key-alias app --ks-pass env:GV_SIGN_PASSWORD $AlignedApk
        if ($LASTEXITCODE) { throw 'Signing failed.' }
    } finally {
        $env:GV_LEGACY_PASSWORD = $null
        $env:GV_SIGN_PASSWORD = $null
    }
    $details = & $java '-Duser.language=en' -jar $signer lineage --in $staging --print-certs
    $old = ($details -join "`n").Split('Signer #2')[0]
    if ($LASTEXITCODE -or $old -notmatch $oldHash -or
        $old -notmatch 'Has installed data capability\s*:\s*true' -or
        $old -notmatch 'Has permission capability\s*:\s*true' -or
        $old -match 'Has (shared UID|rollback|auth) capability\s*:\s*true') {
        throw 'Unexpected signer capabilities in the signed APK.'
    }
    foreach ($api in 23,27,28,32,33,35,36) {
        $expected = if ($api -lt 28) { $oldHash } else { $AppSigningSHA256 }
        $result = & $java -jar $signer verify --min-sdk-version $api --max-sdk-version $api --print-certs $staging
        if ($LASTEXITCODE) { throw "Could not verify Android API $api." }
        $hashes = @($result | ForEach-Object { if ($_ -match 'certificate SHA-256 digest: ([0-9a-f]{64})') { $Matches[1] } })
        if ($hashes.Count -ne 1 -or $hashes[0] -ne $expected) { throw "Wrong signer on API $api." }
        Write-Output "Verified API $api signer $expected"
    }
    [IO.File]::Move($staging, $output, $false)
    Get-FileHash -LiteralPath $output
} finally {
    if (Test-Path -LiteralPath $staging) { Remove-Item -LiteralPath $staging }
    if (Test-Path -LiteralPath $transition) { Remove-Item -LiteralPath $transition }
}
