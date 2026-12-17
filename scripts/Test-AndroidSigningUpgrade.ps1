# Run only against the isolated Android 9+ migration emulator.
[CmdletBinding()]
param(
    [string] $AndroidSdk = "${env:ProgramFiles(x86)}\Android\android-sdk",
    [ValidatePattern('^emulator-[0-9]+$')][string] $Serial = 'emulator-5584'
)
$ErrorActionPreference = 'Stop'
$adb = Join-Path $AndroidSdk 'platform-tools/adb.exe'
$tools = Get-ChildItem "$AndroidSdk/build-tools" -Directory |
    Where-Object Name -Match '^\d+\.\d+\.\d+$' | Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
$android = "$AndroidSdk/platforms/android-36/android.jar"
$signer = "$($tools.FullName)/lib/apksigner.jar"
if ((& $adb -s $Serial emu avd name | Select-Object -First 1) -ne 'GvMigration35' -or
    (& $adb -s $Serial shell getprop ro.boot.qemu) -ne '1' -or
    (& $adb -s $Serial shell getprop sys.boot_completed) -ne '1') { throw 'Expected the running GvMigration35 emulator.' }

function Invoke-ProbeTool {
    param([string] $Tool)
    & $Tool @args
    if ($LASTEXITCODE) { throw "$Tool failed ($LASTEXITCODE)." }
}

$pkg = 'com.imperium.signingtest.t' + [Guid]::NewGuid().ToString('N').Substring(0,10)
$temp = [IO.Directory]::CreateTempSubdirectory('gv-signing-probe-').FullName
$installed = $false
$previous = $env:GV_PROBE_PASS
try {
    $env:GV_PROBE_PASS = [Guid]::NewGuid().ToString('N')
    $source = Join-Path $PSScriptRoot 'android-signing-test/StorageProbe.java'
    Invoke-ProbeTool javac --release 11 -classpath $android -d $temp $source
    Invoke-ProbeTool java -cp "$($tools.FullName)/lib/d8.jar" com.android.tools.r8.D8 --lib $android --min-api 28 --output $temp "$temp/com/imperium/signingtest/StorageProbe.class"
    foreach ($name in 'old','new') {
        Invoke-ProbeTool keytool -genkeypair -keystore "$temp/$name.p12" -storetype PKCS12 -alias test '-storepass:env' GV_PROBE_PASS -keyalg RSA -keysize 2048 -validity 2 -dname "CN=Test $name"
    }
    $old = @('--ks', "$temp/old.p12", '--ks-pass', 'env:GV_PROBE_PASS')
    $new = @('--ks', "$temp/new.p12", '--ks-pass', 'env:GV_PROBE_PASS')
    $lineage = "$temp/test.lineage"
    Invoke-ProbeTool java -jar $signer rotate --out $lineage --old-signer @old --set-installed-data true --set-rollback false --set-auth false --set-permission true --set-shared-uid false --new-signer @new
    foreach ($v in 1,2,3) {
        @"
<manifest xmlns:android="http://schemas.android.com/apk/res/android" package="$pkg" android:versionCode="$v">
    <uses-sdk android:minSdkVersion="23" android:targetSdkVersion="35"/>
    <!-- Mirror the signature permission AndroidX declares on every Goblin Vault APK. -->
    <permission android:name="$pkg.DYNAMIC_RECEIVER_NOT_EXPORTED_PERMISSION" android:protectionLevel="signature"/>
    <uses-permission android:name="$pkg.DYNAMIC_RECEIVER_NOT_EXPORTED_PERMISSION"/>
    <application android:allowBackup="false" />
    <instrumentation android:name="com.imperium.signingtest.StorageProbe" android:targetPackage="$pkg"/>
</manifest>
"@ | Set-Content "$temp/AndroidManifest.xml" -Encoding utf8NoBOM
        $raw = "$temp/raw$v.apk"
        Invoke-ProbeTool "$($tools.FullName)/aapt2.exe" link -I $android --manifest "$temp/AndroidManifest.xml" -o $raw
        Invoke-ProbeTool jar --update --file $raw -C $temp classes.dex
        $options = if ($v -eq 1) { $old } elseif ($v -eq 2) {
            @('--lineage',$lineage,'--rotation-min-sdk-version','28') + $old + @('--next-signer') + $new
        } else { $new }
        Invoke-ProbeTool java -jar $signer sign --v4-signing-enabled false --out "$temp/$v.apk" @options $raw
        Invoke-ProbeTool java -jar $signer verify "$temp/$v.apk"
    }
    foreach ($v in 1,2,3) {
        if ($v -eq 2) {
            $rejected = & $adb -s $Serial install -r "$temp/3.apk" 2>&1
            if (!$LASTEXITCODE -or ($rejected -join ' ') -notmatch 'INSTALL_FAILED_(UPDATE_INCOMPATIBLE|DUPLICATE_PERMISSION)') {
                throw "Expected Android to reject a direct signer change. $rejected"
            }
            Write-Output 'PASS Android rejected the unrelated certificate before rotation.'
        }
        Invoke-ProbeTool $adb -s $Serial install -r "$temp/$v.apk"
        $installed = $true
        $mode = if ($v -eq 1) { 'write' } else { 'read' }
        $result = Invoke-ProbeTool $adb -s $Serial shell am instrument -w -e mode $mode "$pkg/com.imperium.signingtest.StorageProbe"
        if (($result -join ' ') -notmatch "probe=PASS-$mode") { throw "Stage $v failed. $result" }
        Write-Output "PASS stage $v Android Keystore and app storage $mode"
    }
} finally {
    $env:GV_PROBE_PASS = $previous
    if ($installed) { & $adb -s $Serial uninstall $pkg | Out-Null }
    $parent = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath([IO.Path]::GetTempPath()))
    $path = (Resolve-Path -LiteralPath $temp).Path
    if ((Split-Path $path -Parent) -eq $parent -and (Split-Path $path -Leaf) -like 'gv-signing-probe-*') {
        Remove-Item -LiteralPath $path -Recurse -Force
    }
}
