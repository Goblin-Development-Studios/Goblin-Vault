# PowerShell 7, JDK 21 and the .NET Android workload. Never uploads to Google.
[CmdletBinding(DefaultParameterSetName='Rehearsal')]
param(
    [Parameter(Mandatory, ParameterSetName='Release')][switch] $Release,
    [Parameter(Mandatory, ParameterSetName='Release')][string] $UploadKey,
    [Parameter(Mandatory, ParameterSetName='Release')][string] $UploadSHA256,
    [Parameter(Mandatory, ParameterSetName='Release')][string] $AppSigningSHA256,
    [string] $BundleTool,
    [Parameter(ParameterSetName='Release')][switch] $Standalone
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$project = Join-Path $root 'Goblin Vault/Goblin Vault.csproj'
$configuration = if ($Release) { 'Release' } else { 'Debug' }
$client = if ($Release) { 'firebase-android.local.json' } else { 'firebase-client.example.json' }
$appDir = Split-Path $project -Parent
$id = 'com.imperium.goblinvault'
# The Release linker needs the SDK's separate intermediate paths for each ABI.
# A global IntermediateOutputPath makes ARM64 and x64 write the same assemblies.
$path = if ($Release) { "$configuration/net10.0-android" } else { "PlayBundle/$configuration/net10.0-android" }
# Play automatic protection requires API 24. Preserve API 23 for manual APK installs.
$outputArgs = @()
if (!$Standalone) { $outputArgs += '-p:SupportedOSPlatformVersion=24.0' }
if (!$Release) {
    $outputArgs += @("-p:IntermediateOutputPath=obj/$path/", "-p:OutputPath=bin/$path/")
}
$unsigned = Join-Path $appDir "bin/$path/$id.aab"
$legacy = '4E9FD7225DDED04E9AF5FB87C769AE7E853303DBA8B61C2959426DD3868EE981'
if (!$BundleTool) {
    $packs = Join-Path (Split-Path (Get-Command dotnet).Source -Parent) 'packs/Microsoft.Android.Sdk.Windows'
    $pack = Get-ChildItem $packs -Directory | Where-Object {
        $_.Name -match '^\d+\.\d+\.\d+$' -and (Test-Path -LiteralPath "$($_.FullName)/tools/bundletool.jar")
    } | Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
    if (!$pack) { throw 'Specify -BundleTool with the path to bundletool.jar.' }
    $BundleTool = Join-Path $pack.FullName 'tools/bundletool.jar'
}
if (!(Test-Path -LiteralPath $BundleTool -PathType Leaf)) { throw 'Specify -BundleTool with the path to bundletool.jar.' }
if ($Release) {
    $UploadSHA256 = $UploadSHA256.Replace(':','')
    $AppSigningSHA256 = $AppSigningSHA256.Replace(':','')
    foreach ($hash in $UploadSHA256,$AppSigningSHA256) {
        if ($hash -notmatch '^[a-f0-9]{64}$' -or $hash -eq $legacy) { throw 'Invalid or legacy signing fingerprint.' }
    }
    if ($UploadSHA256 -eq $AppSigningSHA256) { throw 'Use distinct upload and app-signing keys.' }
    $UploadKey = (Resolve-Path -LiteralPath $UploadKey).Path
    if ($UploadKey.StartsWith("$root\", [StringComparison]::OrdinalIgnoreCase)) { throw 'Keep the upload key outside the repository.' }
    $signingDir = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'GoblinVault-Signing'
    $localUpload = $IsWindows -and $UploadKey -eq (Join-Path $signingDir 'goblin-upload.p12')
    if ($localUpload) {
        foreach ($name in 'app','upload') {
            $expected = if ($name -eq 'app') { $AppSigningSHA256 } else { $UploadSHA256 }
            $cert = [Security.Cryptography.X509Certificates.X509Certificate2]::CreateFromPem(
                [IO.File]::ReadAllText("$signingDir/$name-certificate.pem"))
            try {
                if ($cert.GetCertHashString('SHA256') -ne $expected) { throw "Wrong $name certificate." }
            } finally { $cert.Dispose() }
        }
    }
    $firebase = Get-Content -LiteralPath (Join-Path $appDir $client) -Raw | ConvertFrom-Json
    if (!$firebase.apiKey -or !$firebase.androidAppId) { throw 'The Android Firebase client is incomplete.' }
}

& dotnet build $project -f net10.0-android -c $configuration -t:Package --no-restore "-p:FirebaseClientFile=$client" -p:EmbedAssembliesIntoApk=true -p:AndroidPackageFormats=aab -p:AndroidPackageFormat=aab @outputArgs -v:q
if ($LASTEXITCODE -or !(Test-Path -LiteralPath $unsigned)) { throw 'Android bundle build failed. Check workload and restore.' }
$manifestText = & java -jar $BundleTool dump manifest "--bundle=$unsigned" --module=base
if ($LASTEXITCODE) { throw 'Cannot read the bundle manifest.' }
$manifest = ([xml]($manifestText -join [Environment]::NewLine)).manifest
$properties = ([xml](Get-Content -LiteralPath $project -Raw)).Project.PropertyGroup[0]
if ($manifest.package -ne $id -or $manifest.versionCode -ne $properties.ApplicationVersion -or
    $manifest.versionName -ne $properties.ApplicationDisplayVersion -or ($Release -and $manifest.application.debuggable -eq 'true')) {
    throw 'Unexpected package, version or debug flag.'
}
if ($manifest.'uses-permission'.name -contains 'android.permission.REQUEST_INSTALL_PACKAGES') { throw 'Unexpected sideload permission.' }
if (!$Standalone -and [int]$manifest.'uses-sdk'.minSdkVersion -lt 24) { throw 'Play automatic protection requires Android API 24 or later.' }
& "$PSScriptRoot/Test-AndroidDistribution.ps1" -Package $unsigned
Write-Output "Verified $id $($manifest.versionName) ($($manifest.versionCode))"

$temp = [IO.Directory]::CreateTempSubdirectory('gv-upload-').FullName
$previous = $env:GV_TEST_UPLOAD_PASS
try {
    $passArgs = @()
    if (!$Release) {
        $UploadKey = Join-Path $temp 'test.p12'
        $env:GV_TEST_UPLOAD_PASS = [Guid]::NewGuid().ToString('N')
        $passArgs = @('-storepass:env','GV_TEST_UPLOAD_PASS')
        & keytool -genkeypair -alias upload -keystore $UploadKey -storetype PKCS12 @passArgs -keyalg RSA -keysize 2048 -validity 2 -dname 'CN=Disposable upload test'
        if ($LASTEXITCODE) { throw 'Could not generate the rehearsal key.' }
        & keytool -exportcert -alias upload -keystore $UploadKey @passArgs -file "$temp/test.cer"
        if ($LASTEXITCODE) { throw 'Could not read the rehearsal certificate.' }
        $UploadSHA256 = (Get-FileHash -LiteralPath "$temp/test.cer").Hash
    }
    # Only jarsigner needs the local upload password. External keystores still prompt.
    $signed = Join-Path $temp 'signed.aab'
    if ($Release -and $localUpload) {
        if ($env:GV_UPLOAD_PASSWORD) { throw 'GV_UPLOAD_PASSWORD already set.' }
        try {
            $env:GV_UPLOAD_PASSWORD = [Convert]::ToHexString([Security.Cryptography.ProtectedData]::Unprotect(
                [IO.File]::ReadAllBytes("$signingDir/upload.dpapi"), $null, 'CurrentUser'))
            & jarsigner -keystore $UploadKey -storepass:env GV_UPLOAD_PASSWORD -signedjar $signed $unsigned upload
        } finally { $env:GV_UPLOAD_PASSWORD = $null }
    } else {
        & jarsigner -keystore $UploadKey @passArgs -signedjar $signed $unsigned upload
    }
    if ($LASTEXITCODE) { throw 'Bundle signing failed.' }
    $verification = & jarsigner '-J-Duser.language=en' -verify $signed
    if ($LASTEXITCODE -or !($verification -match 'jar verified\.') -or ($verification -match 'unsigned entries')) { throw 'Invalid or incomplete bundle signature.' }
    $cert = & keytool '-J-Duser.language=en' -printcert -jarfile $signed
    if ($LASTEXITCODE -or !(($cert -join ' ').Replace(':','') -match "SHA256\s+$UploadSHA256\b")) { throw 'Unexpected upload certificate.' }
    & java -jar $BundleTool validate "--bundle=$signed" | Out-Null
    if ($LASTEXITCODE) { throw 'Bundle validation failed.' }
    Write-Output "PASS $configuration bundle structure and upload signature"
    if ($Release) {
        $output = New-Item -ItemType Directory -Force -Path (Join-Path $root 'artifacts/play')
        $suffix = if ($Standalone) { '_standalone' } else { '' }
        $dest = Join-Path $output.FullName "goblin_vault_$($manifest.versionName)_$($manifest.versionCode)$suffix.aab"
        [IO.File]::Copy($signed, $dest, $false)
        Get-FileHash -LiteralPath $dest
    }
} finally {
    $env:GV_TEST_UPLOAD_PASS = $previous
    foreach ($name in 'test.p12','test.cer','signed.aab') {
        $file = Join-Path $temp $name
        if (Test-Path -LiteralPath $file) { Remove-Item -LiteralPath $file -Force }
    }
    [IO.Directory]::Delete($temp, $false)
}
