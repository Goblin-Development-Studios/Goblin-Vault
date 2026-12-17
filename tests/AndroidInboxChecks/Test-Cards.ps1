<#
From the repository root with a booted x86_64 Android emulator, use a fresh output
folder to avoid mixing Android runtime files with a previous fixture build.

$folder = "InboxCheck-$([Guid]::NewGuid().ToString('N').Substring(0,8))"
dotnet build "Goblin Vault/Goblin Vault.csproj" -f net10.0-android -c Debug -t:SignAndroidPackage --no-restore `
    -p:ApplicationId=com.imperium.goblinvault.inboxchecks -p:FirebaseClientFile=firebase-client.example.json `
    "-p:CustomAfterMicrosoftCommonTargets=$PWD/tests/AndroidInboxChecks/Fixture.targets" `
    -p:RuntimeIdentifiers=android-x64 -p:EmbedAssembliesIntoApk=true -p:AndroidPackageFormats=apk `
    "-p:IntermediateOutputPath=obj/$folder/net10.0-android/" "-p:OutputPath=bin/$folder/net10.0-android/"
adb -s emulator-5554 install -r "Goblin Vault/bin/$folder/net10.0-android/com.imperium.goblinvault.inboxchecks-Signed.apk"
./tests/AndroidInboxChecks/Test-Cards.ps1 -Serial emulator-5554
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^emulator-\d+$')][string]$Serial,
    [string]$AdbPath = "$env:ANDROID_HOME\platform-tools\adb.exe"
)
$ErrorActionPreference = 'Stop'
$package = 'com.imperium.goblinvault.inboxchecks'
function Invoke-InboxAdb {
    $result = & $AdbPath -s $Serial @args
    if ($LASTEXITCODE) { throw "Android command $($args[0]) failed." }
    $result
}
if ((Invoke-InboxAdb shell getprop ro.boot.qemu) -ne '1') { throw 'Expected an emulator.' }
function Get-InboxScreen {
    $dump = (Invoke-InboxAdb exec-out uiautomator dump /dev/stdout) -join ''
    [xml]$doc = [regex]::Match($dump, '(?s)<hierarchy\b.*?</hierarchy>').Value
    $doc.SelectNodes("//node[@package='$package']")
}
function Find-InboxNode($nodes, $id) {
    $node = $nodes | Where-Object { ($_.'resource-id' -replace '^.*:id/', '') -eq $id } | Select-Object -First 1
    if (!$node) { throw "Missing $id in the inbox fixture." }
    $node
}
function Invoke-InboxTap($nodes, $id, $fraction = 0.5) {
    $node = Find-InboxNode $nodes $id
    if ($node.bounds -notmatch '^\[(\d+),(\d+)\]\[(\d+),(\d+)\]$') { throw "Invalid bounds on $id." }
    $x = [int]([int]$Matches[1] + $fraction * ([int]$Matches[3] - [int]$Matches[1]))
    $y = [int](([int]$Matches[2] + [int]$Matches[4]) / 2)
    $focus = Invoke-InboxAdb shell dumpsys window | Select-String 'mCurrentFocus=' | Select-Object -First 1
    if (!$focus -or !$focus.Line.Contains("$package/")) { throw 'Inbox fixture lost focus.' }
    Invoke-InboxAdb shell input tap $x $y
    Start-Sleep -Milliseconds 600
    Get-InboxScreen
}

$activity = Invoke-InboxAdb shell cmd package resolve-activity --brief $package | Select-Object -Last 1
if (!$activity -or !$activity.StartsWith("$package/")) { throw 'Install the isolated Debug fixture first.' }
Invoke-InboxAdb shell am start -S -W -n $activity | Out-Null
Start-Sleep -Seconds 5
$nodes = Invoke-InboxTap (Get-InboxScreen) 'inbox-bell'
$nodes = Invoke-InboxTap $nodes 'inbox-filter-updates'
# Tapping the text's coordinates tests actual touch dispatch. SendClicked skips it.
$preview = $nodes | Where-Object { $_.'resource-id' -match 'inbox-preview-release-' } | Select-Object -First 1
if (!$preview) { throw 'No release card is visible.' }
$id = $preview.'resource-id' -replace '^.*inbox-preview-', ''
$nodes = Invoke-InboxTap $nodes "inbox-preview-$id"
$body = Find-InboxNode $nodes 'notification-full-text'
if (!$body.text.StartsWith($preview.text)) { throw 'Changelog did not open the selected release.' }
"PASS $id preview opens the full changelog"
$nodes = Invoke-InboxTap $nodes 'page-back'
$null = Find-InboxNode $nodes "inbox-message-$id"
$nodes = Invoke-InboxTap $nodes "inbox-message-$id" 0.07
if ((Find-InboxNode $nodes 'notification-full-text').text -ne $body.text) { throw 'Wrong release from icon.' }
'PASS back and reopening the same card from its icon'
$nodes = Invoke-InboxTap $nodes 'page-back'
$nodes = Invoke-InboxTap $nodes ('inbox-preview-' + 'a' * 32)
if ((Find-InboxNode $nodes 'notification-full-text').text -notmatch 'Both of you can add purchases') {
    throw 'The detail view omitted the second paragraph of the sample announcement.'
}
'PASS announcement shows the text beyond its preview'
$nodes = Invoke-InboxTap $nodes 'page-back'
$nodes = Invoke-InboxTap $nodes 'inbox-filter-invites'
$nodes = Invoke-InboxTap $nodes ('inbox-message-' + 'b' * 32)
$null = Find-InboxNode $nodes 'notification-full-text'
'PASS invitation opens from the middle of the card'
