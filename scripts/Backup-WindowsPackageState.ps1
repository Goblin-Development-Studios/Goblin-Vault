[CmdletBinding()]
param(
    [string]$PackageName = "Imperium.GoblinVault",
    [string]$BackupDirectory = "backups\package-state"
)

$ErrorActionPreference = "Stop"
$scriptRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = Resolve-Path (Join-Path $scriptRoot "..")
$package = Get-AppxPackage -Name $PackageName | Select-Object -First 1

if (-not $package) {
    throw "$PackageName is not installed for the current user."
}

$packageStateRoot = Join-Path $env:LOCALAPPDATA "Packages\$($package.PackageFamilyName)"
$statePaths = @()

foreach ($stateFolder in @("LocalState", "Settings")) {
    $statePath = Join-Path $packageStateRoot $stateFolder

    if (Test-Path $statePath) {
        $statePaths += $statePath
    }
}

if ($statePaths.Count -eq 0) {
    throw "No LocalState or Settings folder found for $($package.PackageFamilyName)."
}

$backupRoot = Join-Path $repoRoot $BackupDirectory
New-Item -ItemType Directory -Path $backupRoot -Force | Out-Null
$timestamp = Get-Date -Format "yyyyMMdd-HHmmss"
$backupPath = Join-Path $backupRoot "$($package.PackageFamilyName)-PackageState-$timestamp.zip"
Compress-Archive -Path $statePaths -DestinationPath $backupPath -Force

[pscustomobject]@{
    PackageFullName = $package.PackageFullName
    PackageFamilyName = $package.PackageFamilyName
    BackupPath = $backupPath
    IncludedFolders = $statePaths
}
