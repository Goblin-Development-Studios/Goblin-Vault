[CmdletBinding()]
param(
    [string]$PackageFolder,
    [switch]$TrustCertificate,
    [switch]$Force
)

$ErrorActionPreference = "Stop"

function Test-IsAdministrator {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = [Security.Principal.WindowsPrincipal]::new($identity)
    return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Trust-PackageCertificate {
    param([string]$CertificatePath)

    if (-not (Test-Path $CertificatePath)) {
        Write-Warning "Package certificate was not found at $CertificatePath."
        return
    }

    Import-Certificate -FilePath $CertificatePath -CertStoreLocation "Cert:\CurrentUser\TrustedPeople" | Out-Null
    Import-Certificate -FilePath $CertificatePath -CertStoreLocation "Cert:\CurrentUser\Root" | Out-Null

    if (Test-IsAdministrator) {
        Import-Certificate -FilePath $CertificatePath -CertStoreLocation "Cert:\LocalMachine\TrustedPeople" | Out-Null
        Import-Certificate -FilePath $CertificatePath -CertStoreLocation "Cert:\LocalMachine\Root" | Out-Null
        Write-Host "Trusted package certificate for CurrentUser and LocalMachine."
        return
    }

    Write-Warning "Trusted package certificate for CurrentUser only. Run this script as Administrator if Add-AppxPackage reports 0x800B0109."
}

$scriptRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = Resolve-Path (Join-Path $scriptRoot "..")

if ([string]::IsNullOrWhiteSpace($PackageFolder)) {
    $packageRoot = Join-Path $repoRoot "Goblin Vault\bin\Release\net10.0-windows10.0.19041.0\win-x64\AppPackages"
    $PackageFolder = Get-ChildItem -Path $packageRoot -Directory |
        Sort-Object -Property LastWriteTime -Descending |
        Select-Object -First 1 -ExpandProperty FullName
}

if ([string]::IsNullOrWhiteSpace($PackageFolder) -or -not (Test-Path $PackageFolder)) {
    throw "Package folder was not found. Build a Windows package first."
}

$installScript = Join-Path $PackageFolder "Install.ps1"

if (-not (Test-Path $installScript)) {
    throw "Install.ps1 was not found in $PackageFolder."
}

if ($TrustCertificate) {
    $certificate = Get-ChildItem -Path $PackageFolder -Filter "*.cer" |
        Sort-Object -Property LastWriteTime -Descending |
        Select-Object -First 1

    if ($certificate) {
        Trust-PackageCertificate -CertificatePath $certificate.FullName
    }
}

$arguments = @("-ExecutionPolicy", "Bypass", "-File", $installScript, "-SkipLoggingTelemetry")

if ($Force) {
    $arguments += "-Force"
}

powershell.exe @arguments
