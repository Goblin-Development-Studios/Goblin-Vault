# Check the actual APK or bundle before signing. App Distribution must stay
# out of the app even if a future dependency pulls it in transitively.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Package)
$ErrorActionPreference = 'Stop'
$zip = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $Package).Path)
try {
    $count = 0
    foreach ($entry in $zip.Entries) {
        if ($entry.FullName -notmatch '(^|/)classes\d*\.dex$') { continue }
        $count++
        $reader = [IO.StreamReader]::new($entry.Open(), [Text.Encoding]::ASCII)
        try { $dex = $reader.ReadToEnd() } finally { $reader.Dispose() }
        if ($dex.Contains('Lcom/google/firebase/appdistribution/') -or
            $dex.Contains('Lcom/imperium/goblinvault/beta/BetaDistribution;')) {
            throw "Firebase App Distribution found in $($entry.FullName)."
        }
    }
    if (!$count) { throw 'No Android bytecode found.' }
    Write-Output "Checked $count DEX files for retired Firebase App Distribution code."
} finally { $zip.Dispose() }
