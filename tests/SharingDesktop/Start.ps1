param([switch]$Check,[switch]$NoBuild,[switch]$DesktopAlert)
$ErrorActionPreference='Stop'
if ($DesktopAlert -and !$Check) { throw 'Use -DesktopAlert with -Check.' }
Push-Location -LiteralPath (Join-Path $PSScriptRoot '../..')
try {
    # Automated checks can run while the interactive pair still has its binaries open.
    $output = if ($Check) { 'SharingDesktopChecks' } else { 'SharingDesktop' }
    if (!$NoBuild) {
        $fixture = (Resolve-Path -LiteralPath 'tests/SharingDesktop/Fixture.targets').Path
        dotnet build 'Goblin Vault/Goblin Vault.csproj' -f net10.0-windows10.0.19041.0 -c Debug -v:minimal -p:BuildInParallel=false "-p:CustomAfterMicrosoftCommonTargets=$fixture" -p:FirebaseClientFile=../tests/SharingDesktop/client.json "-p:OutputPath=bin/$output/" "-p:IntermediateOutputPath=obj/$output/"
        if ($LASTEXITCODE) { throw 'Windows test build failed' }
    }
    $exe = Get-ChildItem -LiteralPath "Goblin Vault/bin/$output" -Recurse -Filter 'Goblin Vault.exe' | Select-Object -First 1
    $java = Get-ChildItem -LiteralPath 'C:\Program Files\Android\openjdk' -Filter 'jdk-21*' -Directory |
        Sort-Object Name -Descending | Select-Object -First 1
    $jar = Get-ChildItem -LiteralPath "$HOME\.cache\firebase\emulators" -Filter 'cloud-firestore-emulator-*.jar' |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (!$exe -or !$java -or !$jar) { throw 'Missing the test executable, Android JDK 21 or Firestore emulator.' }
    $run = New-Item -ItemType Directory -Path ('artifacts/desktop-pair-' + [guid]::NewGuid().ToString('N').Substring(0,10))
    $env:GV_PAIR_JAVA = Join-Path $java.FullName 'bin/java.exe'
    $env:GV_PAIR_JAR = $jar.FullName
    $env:GV_PAIR_EXE = $exe.FullName
    $env:GV_PAIR_RUN = $run.FullName
    $env:GV_PAIR_MODE = if ($Check) { 'check' } else { 'interactive' }
    $env:GV_PAIR_DESKTOP_ALERT = if ($DesktopAlert) { '1' } else { '0' }
    $marker = if ($Check) { 'passed' } else { 'ready' }
    $service = Start-Process -FilePath (Get-Command node.exe).Source -ArgumentList 'tests/SharingDesktop/pair.cjs' -WindowStyle Hidden -PassThru -RedirectStandardOutput "$run/stdout.log" -RedirectStandardError "$run/stderr.log"
    Write-Output "Local test folder $run"
    $deadline = [DateTime]::UtcNow.AddMinutes(3)
    while (!(Test-Path -LiteralPath "$run/$marker")) {
        if ($service.HasExited -or [DateTime]::UtcNow -ge $deadline) {
            Get-Content -LiteralPath "$run/stderr.log" -Tail 15
            Get-ChildItem -LiteralPath $run.FullName -Filter '*.error' | ForEach-Object { Get-Content -LiteralPath $_.FullName -First 8 }
            throw 'The local pair did not finish startup.'
        }
        Start-Sleep -Milliseconds 350
    }
    Get-Content -LiteralPath "$run/$marker"
    if (!$Check) {
        $ids = Get-Content -LiteralPath "$run/processes.json" -Raw | ConvertFrom-Json
        Get-Process -Id $ids | Select-Object Id,MainWindowTitle,Responding
    }
} finally {
    Pop-Location
}
