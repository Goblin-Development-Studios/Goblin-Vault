[CmdletBinding()]
param(
    [string]$PackageName = "Imperium.GoblinVault",
    [string]$AppId = "Imperium.GoblinVault_rzpjbcg9jzwgc!App",
    [string]$ProcessName = "Goblin Vault",
    [switch]$Launch
)

$ErrorActionPreference = "Stop"
$scriptRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = Resolve-Path (Join-Path $scriptRoot "..")
$startedAt = Get-Date
$issues = [System.Collections.Generic.List[string]]::new()

function Get-LatestPackage {
    param([string]$Root)

    if (-not (Test-Path $Root)) {
        return $null
    }

    return Get-ChildItem -Path $Root -Filter "*.msix" -Recurse |
        Sort-Object -Property LastWriteTime -Descending |
        Select-Object -First 1
}

function Get-JsonCount {
    param([string]$Path)

    if (-not (Test-Path $Path)) {
        return $null
    }

    $json = Get-Content -Raw -LiteralPath $Path

    if ([string]::IsNullOrWhiteSpace($json)) {
        return 0
    }

    try {
        $parsed = $json | ConvertFrom-Json

        if ($null -eq $parsed) {
            return 0
        }

        if ($parsed -is [array]) {
            return $parsed.Count
        }

        return @($parsed).Count
    }
    catch {
        return "parse failed"
    }
}

$package = Get-AppxPackage -Name $PackageName | Select-Object -First 1

if (-not $package) {
    $issues.Add("$PackageName is not installed for the current user.")
}

$packageRoot = Join-Path $repoRoot "Goblin Vault\bin\Release\net10.0-windows10.0.19041.0\win-x64\AppPackages"
$latestMsix = Get-LatestPackage -Root $packageRoot
$signature = $null

if ($latestMsix) {
    $signature = Get-AuthenticodeSignature -FilePath $latestMsix.FullName

    if ($signature.Status -ne "Valid") {
        $issues.Add("Latest MSIX signature is $($signature.Status).")
    }
}
else {
    $issues.Add("No Release MSIX found under $packageRoot.")
}

if ($Launch -and -not (Get-Process -Name $ProcessName -ErrorAction SilentlyContinue)) {
    Start-Process "shell:AppsFolder\$AppId"
    Start-Sleep -Seconds 5
}

$process = Get-Process -Name $ProcessName -ErrorAction SilentlyContinue |
    Sort-Object -Property StartTime -Descending |
    Select-Object -First 1

if (-not $process) {
    $issues.Add("$ProcessName is not running.")
}
elseif (-not $process.Responding) {
    $issues.Add("$ProcessName process is not responding.")
}

$appModelEvents = Get-WinEvent -LogName "Microsoft-Windows-AppModel-Runtime/Admin" -MaxEvents 30 -ErrorAction SilentlyContinue |
    Where-Object {
        $_.TimeCreated -ge $startedAt.AddMinutes(-15) -and
        ($_.Message -like "*$PackageName*" -or $_.Message -like "*$AppId*")
    } |
    Select-Object TimeCreated, Id, LevelDisplayName, Message

$errorEvents = $appModelEvents | Where-Object { $_.LevelDisplayName -in @("Error", "Critical") }

if ($errorEvents) {
    $issues.Add("AppModel runtime logged errors for $PackageName.")
}

$localState = $null
$settingsPath = $null
$settingsStoreExists = $false
$settingsStoreBytes = $null
$storeCounts = @()

if ($package) {
    $localState = Join-Path $env:LOCALAPPDATA "Packages\$($package.PackageFamilyName)\LocalState"
    $settingsPath = Join-Path $env:LOCALAPPDATA "Packages\$($package.PackageFamilyName)\Settings"
    $settingsStore = Join-Path $settingsPath "settings.dat"

    if (Test-Path $localState) {
        $storeCounts = Get-ChildItem -Path $localState -Filter "*.json" -File -ErrorAction SilentlyContinue |
            ForEach-Object {
                [pscustomobject]@{
                    Name = $_.Name
                    Count = Get-JsonCount -Path $_.FullName
                    Bytes = $_.Length
                    LastWriteTime = $_.LastWriteTime
                }
            }
    }
    else {
        $issues.Add("LocalState was not found at $localState.")
    }

    if (Test-Path $settingsStore) {
        $settingsStoreExists = $true
        $settingsStoreBytes = (Get-Item -Path $settingsStore).Length
    }
}

$packageFullName = $null
$installLocation = $null
$latestMsixPath = $null
$signatureStatus = $null
$processId = $null
$processResponding = $null
$installKind = "Not installed"

if ($package) {
    $packageFullName = $package.PackageFullName
    $installLocation = $package.InstallLocation

    if ($installLocation -like "*\bin\Debug\*") {
        $installKind = "Loose Debug AppX"
    }
    elseif ($installLocation -like "*\WindowsApps\*") {
        $installKind = "Installed MSIX"
    }
    else {
        $installKind = "Packaged install"
    }
}

if ($latestMsix) {
    $latestMsixPath = $latestMsix.FullName
}

if ($signature) {
    $signatureStatus = $signature.Status
}

if ($process) {
    $processId = $process.Id
    $processResponding = $process.Responding
}

[pscustomobject]@{
    PackageInstalled = [bool]$package
    PackageFullName = $packageFullName
    InstallLocation = $installLocation
    InstallKind = $installKind
    LatestMsix = $latestMsixPath
    SignatureStatus = $signatureStatus
    ProcessRunning = [bool]$process
    ProcessId = $processId
    ProcessResponding = $processResponding
    LocalState = $localState
    SettingsPath = $settingsPath
    SettingsStoreExists = $settingsStoreExists
    SettingsStoreBytes = $settingsStoreBytes
    StoreCounts = $storeCounts
    AppModelEvents = @($appModelEvents).Count
    Issues = $issues
}

if ($issues.Count -gt 0) {
    exit 1
}
