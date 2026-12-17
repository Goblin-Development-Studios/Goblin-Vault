# Rehearse on the sample-configured Debug APK only. Never use a beta or production key here.
[CmdletBinding()]
param(
    [string] $AndroidSdk = "${env:ProgramFiles(x86)}\Android\android-sdk"
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$inputApk = Join-Path $root 'Goblin Vault/bin/PlayCheck/net10.0-android/com.imperium.goblinvault.apk'
if (!(Test-Path -LiteralPath $inputApk)) { throw 'Build the PlayCheck Debug APK first. See docs/google-play.md.' }
$tools = Get-ChildItem (Join-Path $AndroidSdk 'build-tools') -Directory |
    Where-Object Name -Match '^\d+\.\d+\.\d+$' | Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
$signer = Join-Path $tools.FullName 'apksigner.bat'
$temp = [IO.Directory]::CreateTempSubdirectory('gv-rotation-').FullName
$oldPass = $env:GV_TEST_KEY_PASS
$env:GV_TEST_KEY_PASS = [Guid]::NewGuid().ToString('N')
try {
    $fingerprints = @{}
    foreach ($name in 'legacy','next') {
        $store = Join-Path $temp "$name.p12"
        $certificate = Join-Path $temp "$name.cer"
        & keytool -genkeypair -alias test -keystore $store -storetype PKCS12 -storepass:env GV_TEST_KEY_PASS -keyalg RSA -keysize 2048 -validity 2 -dname "CN=Disposable $name"
        if ($LASTEXITCODE) { throw 'Could not generate a disposable key.' }
        & keytool -exportcert -alias test -keystore $store -storepass:env GV_TEST_KEY_PASS -file $certificate
        if ($LASTEXITCODE) { throw 'Could not read the test fingerprint.' }
        $fingerprints[$name] = (Get-FileHash -LiteralPath $certificate).Hash
    }
    $legacy = @('--ks', "$temp/legacy.p12", '--ks-pass', 'env:GV_TEST_KEY_PASS')
    $next = @('--ks', "$temp/next.p12", '--ks-pass', 'env:GV_TEST_KEY_PASS')
    & $signer rotate --out "$temp/lineage" --old-signer @legacy --set-installed-data true --set-rollback false --set-shared-uid false --set-permission true --set-auth false --new-signer @next
    if ($LASTEXITCODE) { throw 'Failed to create the test signing lineage.' }
    & $signer sign --out "$temp/bridge.apk" --v4-signing-enabled false --rotation-min-sdk-version 28 --lineage "$temp/lineage" @legacy --next-signer @next $inputApk
    if ($LASTEXITCODE) { throw 'Failed to sign the test APK.' }
    foreach ($api in 23, 27, 28, 32, 33, 35, 36) {
        $expected = if ($api -lt 28) { 'legacy' } else { 'next' }
        $result = & $signer verify --min-sdk-version $api --max-sdk-version $api --print-certs --verbose "$temp/bridge.apk"
        if ($LASTEXITCODE) { throw "Signing verification failed on API $api." }
        $digests = @($result | ForEach-Object { if ($_ -match 'certificate SHA-256 digest: ([a-f0-9]+)') { $Matches[1] } })
        if ($digests.Count -ne 1 -or $digests[0] -ne $fingerprints[$expected]) {
            throw "Unexpected signer for API $api. Expected $expected. $result"
        }
        Write-Output "PASS API $api uses the $expected certificate"
    }
} finally {
    $env:GV_TEST_KEY_PASS = $oldPass
    foreach ($file in 'legacy.p12','next.p12','legacy.cer','next.cer','lineage','bridge.apk') {
        $path = Join-Path $temp $file
        if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path -Force }
    }
    [IO.Directory]::Delete($temp, $false)
}
