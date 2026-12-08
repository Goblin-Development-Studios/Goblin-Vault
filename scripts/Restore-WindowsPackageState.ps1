[CmdletBinding(SupportsShouldProcess = $true)]
param(
    [string]$PackageName = "Imperium.GoblinVault",
    [string]$BackupPath,
    [string]$BackupDirectory = "backups\package-state"
)

$ErrorActionPreference = "Stop"
$scriptRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = Resolve-Path (Join-Path $scriptRoot "..")

if (-not $BackupPath) {
    $backupRoot = Join-Path $repoRoot $BackupDirectory
    $latestBackup = Get-ChildItem -Path $backupRoot -Filter "*.zip" -File -ErrorAction SilentlyContinue |
        Sort-Object -Property LastWriteTime -Descending |
        Select-Object -First 1

    if (-not $latestBackup) {
        throw "No package-state backup zip found under $backupRoot."
    }

    $BackupPath = $latestBackup.FullName
}

$resolvedBackupPath = (Resolve-Path -Path $BackupPath).Path
$package = Get-AppxPackage -Name $PackageName | Select-Object -First 1

if (-not $package) {
    throw "$PackageName is not installed for the current user."
}

$packageStateRoot = Join-Path $env:LOCALAPPDATA "Packages\$($package.PackageFamilyName)"
New-Item -ItemType Directory -Path $packageStateRoot -Force | Out-Null

Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [System.IO.Compression.ZipFile]::OpenRead($resolvedBackupPath)

try {
    $hasPackageStateFolders = @($archive.Entries | Where-Object {
            $_.FullName -like "LocalState/*" -or
            $_.FullName -like "Settings/*"
        }).Count -gt 0
}
finally {
    $archive.Dispose()
}

$restoreDestination = $packageStateRoot

if (-not $hasPackageStateFolders) {
    $restoreDestination = Join-Path $packageStateRoot "LocalState"
    New-Item -ItemType Directory -Path $restoreDestination -Force | Out-Null
}

if ($PSCmdlet.ShouldProcess($restoreDestination, "Restore package state from $resolvedBackupPath")) {
    Expand-Archive -Path $resolvedBackupPath -DestinationPath $restoreDestination -Force
    Write-Host "Restored package state from $resolvedBackupPath"
    Write-Host "Destination: $restoreDestination"
}
