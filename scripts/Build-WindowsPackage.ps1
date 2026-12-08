[CmdletBinding()]
param(
    [string]$Configuration = "Release",
    [string]$TargetFramework = "net10.0-windows10.0.19041.0",
    [string]$RuntimeIdentifier = "win-x64",
    [string]$CertificateSubject = "CN=Imperium",
    [switch]$TrustCertificate
)

$ErrorActionPreference = "Stop"

function Get-PackageCertificate {
    param([string]$Subject)

    $certificate = Get-ChildItem -Path Cert:\CurrentUser\My |
        Where-Object {
            $_.Subject -eq $Subject -and
            $_.HasPrivateKey -and
            $_.NotAfter -gt (Get-Date).AddDays(30)
        } |
        Sort-Object -Property NotAfter -Descending |
        Select-Object -First 1

    if ($certificate) {
        return $certificate
    }

    return New-SelfSignedCertificate `
        -Type Custom `
        -Subject $Subject `
        -FriendlyName "Goblin Vault Dev Package Signing" `
        -KeyUsage DigitalSignature `
        -CertStoreLocation "Cert:\CurrentUser\My" `
        -TextExtension @(
            "2.5.29.37={text}1.3.6.1.5.5.7.3.3",
            "2.5.29.19={text}"
        )
}

function Test-IsAdministrator {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = [Security.Principal.WindowsPrincipal]::new($identity)
    return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Trust-PackageCertificate {
    param(
        [System.Security.Cryptography.X509Certificates.X509Certificate2]$Certificate,
        [string]$RepoRoot
    )

    $certificatePath = Join-Path $RepoRoot "Goblin Vault\bin\GoblinVaultPackageSigning.cer"
    New-Item -ItemType Directory -Path (Split-Path $certificatePath) -Force | Out-Null
    Export-Certificate -Cert $Certificate -FilePath $certificatePath -Force | Out-Null
    Import-Certificate -FilePath $certificatePath -CertStoreLocation "Cert:\CurrentUser\TrustedPeople" | Out-Null
    Import-Certificate -FilePath $certificatePath -CertStoreLocation "Cert:\CurrentUser\Root" | Out-Null

    if (Test-IsAdministrator) {
        Import-Certificate -FilePath $certificatePath -CertStoreLocation "Cert:\LocalMachine\TrustedPeople" | Out-Null
        Import-Certificate -FilePath $certificatePath -CertStoreLocation "Cert:\LocalMachine\Root" | Out-Null
        Write-Host "Trusted package certificate for CurrentUser and LocalMachine."
        return
    }

    Write-Warning "Trusted package certificate for CurrentUser only. Run Install-WindowsPackage.ps1 as Administrator if AppX install reports 0x800B0109."
}

$scriptRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = Resolve-Path (Join-Path $scriptRoot "..")
$projectPath = Join-Path $repoRoot "Goblin Vault\Goblin Vault.csproj"
$certificate = Get-PackageCertificate -Subject $CertificateSubject

if ($TrustCertificate) {
    Trust-PackageCertificate -Certificate $certificate -RepoRoot $repoRoot
}

dotnet publish $projectPath `
    -f $TargetFramework `
    -c $Configuration `
    -p:WindowsPackageType=MSIX `
    -p:GenerateAppxPackageOnBuild=true `
    -p:AppxPackageSigningEnabled=true `
    -p:PackageCertificateThumbprint=$($certificate.Thumbprint)

$packageRoot = Join-Path (Split-Path $projectPath) "bin\$Configuration\$TargetFramework\$RuntimeIdentifier\AppPackages"
$package = Get-ChildItem -Path $packageRoot -Filter "*.msix" -Recurse |
    Sort-Object -Property LastWriteTime -Descending |
    Select-Object -First 1

if (-not $package) {
    throw "No MSIX package was produced under $packageRoot."
}

$signature = Get-AuthenticodeSignature -FilePath $package.FullName

Write-Host "Package: $($package.FullName)"
Write-Host "Certificate: $($certificate.Subject) / $($certificate.Thumbprint)"
Write-Host "Signature: $($signature.Status)"
