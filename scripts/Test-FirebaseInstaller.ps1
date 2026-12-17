param(
    [Parameter(Mandatory)][string]$Apk,
    [string]$Aapt = 'aapt'
)

$ErrorActionPreference = 'Stop'
# Check the compiled manifest, including resource IDs, after .NET merges the SDK's AAR.
$manifest = & $Aapt dump xmltree $Apk AndroidManifest.xml
if ($LASTEXITCODE) { throw 'Cannot read the APK manifest.' }
$resources = & $Aapt dump --values resources $Apk
if ($LASTEXITCODE) { throw 'Cannot read the APK resources.' }
$theme = $resources | Select-String 'spec resource (0x[0-9a-f]+) [^:]+:style/Theme\.AppCompat\.Light\.NoActionBar:' | Select-Object -First 1
if (!$theme) { throw 'Missing AppCompat installer theme.' }
$id = $theme.Matches[0].Groups[1].Value
$installer = $resources | Select-String 'spec resource (0x[0-9a-f]+) [^:]+:style/VaultInstallerTheme:' | Select-Object -First 1
if (!$installer) { throw 'Missing installer theme.' }
$installerId = $installer.Matches[0].Groups[1].Value
$values = $resources | Select-String "resource $installerId .*:style/VaultInstallerTheme: <bag>" -Context 0,5 | Select-Object -First 1
if (!$values -or $values.Context.PostContext[0] -notmatch "Parent=$id\(" -or
    !($values.Context.PostContext -match 'Key=0x01010058\): \(boolean\) true')) {
    throw 'Installer must use a translucent window derived from AppCompat.'
}
$activities = ($manifest -join "`n") -split '(?m)^\s*E: activity \('
foreach ($name in 'InstallActivity', 'SignInResultActivity') {
    $class = [regex]::Escape("com.google.firebase.appdistribution.impl.$name")
    $matchesForClass = @($activities | Where-Object { $_ -match "android:name\(0x[0-9a-f]+\)=`"$class`"" })
    if ($matchesForClass.Count -ne 1) { throw "Expected exactly one Firebase $name." }
    $attributes = ($matchesForClass[0] -split '(?m)^\s*E: ')[0]
    $expected = if ($name -eq 'InstallActivity') { $installerId } else { $id }
    if ($attributes -notmatch "android:theme\(0x[0-9a-f]+\)=@$expected\b") {
        throw "Firebase $name has no explicit AppCompat installer theme."
    }
    if ($name -eq 'InstallActivity' -and
        ($attributes -notmatch 'android:exported\(.*?\)=\(type 0x12\)0x0\b' -or
         $attributes -notmatch 'android:launchMode\(.*?\)=\(type 0x10\)0x2\b')) {
        throw 'InstallActivity must remain private and singleTask.'
    }
}
Write-Output 'PASS Firebase installer and sign-in activities use the packaged AppCompat theme.'
