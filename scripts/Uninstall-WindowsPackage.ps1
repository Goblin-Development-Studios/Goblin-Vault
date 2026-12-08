[CmdletBinding()]
param(
    [string]$PackageName = "Imperium.GoblinVault",
    [switch]$BackupLocalState,
    [switch]$BackupPackageState,
    [string]$BackupDirectory = "backups\package-state"
)

$ErrorActionPreference = "Stop"
$scriptRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = Resolve-Path (Join-Path $scriptRoot "..")
$packages = Get-AppxPackage -Name $PackageName

if (-not $packages) {
    Write-Host "$PackageName is not installed for the current user."
    return
}

foreach ($package in $packages) {
    if ($BackupLocalState -or $BackupPackageState) {
        $packageStateRoot = Join-Path $env:LOCALAPPDATA "Packages\$($package.PackageFamilyName)"
        $statePaths = @()

        foreach ($stateFolder in @("LocalState", "Settings")) {
            $statePath = Join-Path $packageStateRoot $stateFolder

            if (Test-Path $statePath) {
                $statePaths += $statePath
            }
        }

        if ($statePaths.Count -gt 0) {
            $backupRoot = Join-Path $repoRoot $BackupDirectory
            New-Item -ItemType Directory -Path $backupRoot -Force | Out-Null
            $timestamp = Get-Date -Format "yyyyMMdd-HHmmss"
            $backupPath = Join-Path $backupRoot "$($package.PackageFamilyName)-PackageState-$timestamp.zip"
            Compress-Archive -Path $statePaths -DestinationPath $backupPath -Force
            Write-Host "Backed up package state to $backupPath"
            Write-Host "Included folders: $($statePaths -join ', ')"
        }
        else {
            Write-Host "No LocalState or Settings folder found for $($package.PackageFamilyName)."
        }
    }

    Write-Host "Removing $($package.PackageFullName)"
    Remove-AppxPackage -Package $package.PackageFullName
}
