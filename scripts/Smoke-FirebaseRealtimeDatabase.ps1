[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$WebApiKey,

    [Parameter(Mandatory = $true)]
    [string]$Email,

    [Parameter(Mandatory = $true)]
    [string]$Password,

    [string]$DatabaseUrl = "https://goblin-vault-default-rtdb.europe-west1.firebasedatabase.app",
    [string]$RootPath = "goblin-vault/v1",
    [switch]$CreateAccount
)

$ErrorActionPreference = "Stop"
$issues = [System.Collections.Generic.List[string]]::new()

function ConvertTo-FirebaseError {
    param([string]$Body)

    if ([string]::IsNullOrWhiteSpace($Body)) {
        return "Unknown Firebase error."
    }

    try {
        $json = $Body | ConvertFrom-Json
        $message = $json.error.message

        switch ($message) {
            "EMAIL_EXISTS" { return "That email is already registered." }
            "EMAIL_NOT_FOUND" { return "No Firebase Auth user exists for that email." }
            "INVALID_PASSWORD" { return "The Firebase Auth password is invalid." }
            "INVALID_LOGIN_CREDENTIALS" { return "The Firebase Auth credentials are invalid." }
            "OPERATION_NOT_ALLOWED" { return "Enable Email/Password sign-in in Firebase Authentication." }
            "PERMISSION_DENIED" { return "Realtime Database permission denied. Check auth and rules." }
            default {
                if ([string]::IsNullOrWhiteSpace($message)) {
                    return "Unknown Firebase error."
                }

                return $message
            }
        }
    }
    catch {
        return "Unknown Firebase error."
    }
}

function Get-ErrorBody {
    param($ErrorRecord)

    if (-not [string]::IsNullOrWhiteSpace($ErrorRecord.ErrorDetails.Message)) {
        return $ErrorRecord.ErrorDetails.Message
    }

    $response = $ErrorRecord.Exception.Response

    if ($null -eq $response) {
        return $ErrorRecord.Exception.Message
    }

    try {
        if ($response -is [System.Net.Http.HttpResponseMessage]) {
            return $response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
        }

        $stream = $response.GetResponseStream()
        $reader = New-Object System.IO.StreamReader($stream)
        return $reader.ReadToEnd()
    }
    catch {
        return $ErrorRecord.Exception.Message
    }
}

function Invoke-FirebaseAuth {
    param(
        [string]$Method,
        [string]$ApiKey,
        [string]$UserEmail,
        [string]$UserPassword
    )

    $endpoint = "https://identitytoolkit.googleapis.com/v1/$($Method)?key=$([Uri]::EscapeDataString($ApiKey))"
    $body = @{
        email = $UserEmail.Trim()
        password = $UserPassword
        returnSecureToken = $true
    } | ConvertTo-Json

    try {
        return Invoke-RestMethod -Method Post -Uri $endpoint -ContentType "application/json" -Body $body -TimeoutSec 20
    }
    catch {
        $errorBody = Get-ErrorBody -ErrorRecord $_
        throw "Firebase Auth failed: $(ConvertTo-FirebaseError -Body $errorBody)"
    }
}

function New-FirebaseEndpoint {
    param(
        [string]$BaseUrl,
        [string]$Path,
        [string]$Token
    )

    $normalizedUrl = $BaseUrl.Trim().TrimEnd("/")
    $normalizedPath = $Path.Trim().Trim("/")
    return "$normalizedUrl/$normalizedPath.json?auth=$([Uri]::EscapeDataString($Token))"
}

function Get-NodeCount {
    param($Value)

    if ($null -eq $Value) {
        return 0
    }

    if ($Value -is [string]) {
        if ([string]::IsNullOrWhiteSpace($Value) -or $Value.Trim() -eq "null") {
            return 0
        }

        return 1
    }

    if ($Value -is [array]) {
        return $Value.Count
    }

    $properties = @($Value.PSObject.Properties)

    if ($properties.Count -gt 0) {
        return $properties.Count
    }

    return 1
}

$authMethod = "accounts:signInWithPassword"

if ($CreateAccount) {
    $authMethod = "accounts:signUp"
}

$auth = Invoke-FirebaseAuth -Method $authMethod -ApiKey $WebApiKey -UserEmail $Email -UserPassword $Password

if ([string]::IsNullOrWhiteSpace($auth.idToken) -or [string]::IsNullOrWhiteSpace($auth.localId)) {
    throw "Firebase Auth returned an incomplete session."
}

$userRootPath = "users/$($auth.localId)/$($RootPath.Trim().Trim('/'))"
$areas = @(
    @{ Name = "Transactions"; Path = "transactions"; Label = "cloud rows"; Singleton = $false },
    @{ Name = "Budget"; Path = "budgetPlan"; Label = "cloud plans"; Singleton = $true },
    @{ Name = "Goals"; Path = "savingsGoals"; Label = "cloud goals"; Singleton = $false },
    @{ Name = "Goal Movements"; Path = "savingsGoalMovements"; Label = "cloud movements"; Singleton = $false },
    @{ Name = "Receipts"; Path = "receipts"; Label = "cloud receipts"; Singleton = $false },
    @{ Name = "Close Log"; Path = "closeLog"; Label = "cloud close entries"; Singleton = $false },
    @{ Name = "Forecast"; Path = "forecastAssumptions"; Label = "cloud assumptions"; Singleton = $false },
    @{ Name = "Rules"; Path = "classificationRules"; Label = "cloud learned rules"; Singleton = $false }
)

$results = foreach ($area in $areas) {
    $endpoint = New-FirebaseEndpoint -BaseUrl $DatabaseUrl -Path "$userRootPath/$($area.Path)" -Token $auth.idToken

    try {
        $value = Invoke-RestMethod -Method Get -Uri $endpoint -TimeoutSec 20
        $count = Get-NodeCount -Value $value

        if ($area.Singleton -and $count -gt 0) {
            $count = 1
        }

        [pscustomobject]@{
            Area = $area.Name
            Status = "OK"
            Count = $count
            Detail = "$count $($area.Label)"
        }
    }
    catch {
        $errorBody = Get-ErrorBody -ErrorRecord $_
        $message = ConvertTo-FirebaseError -Body $errorBody
        $issues.Add("$($area.Name): $message")
        [pscustomobject]@{
            Area = $area.Name
            Status = "Error"
            Count = $null
            Detail = $message
        }
    }
}

[pscustomobject]@{
    Authenticated = $true
    Email = $auth.email
    UserId = $auth.localId
    RootPath = $userRootPath
    Results = $results
    Issues = $issues
}

if ($issues.Count -gt 0) {
    exit 1
}
