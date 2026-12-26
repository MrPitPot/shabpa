# Use only on an unlocked, interactive Windows test desktop.
# The separate QA build must include SHABPA_TESTHOOKS. Do not use the installed app.
param([string]$App = (Join-Path $PSScriptRoot "App\Shabpa.exe"))
$ErrorActionPreference = 'Stop'
$App = (Resolve-Path -LiteralPath $App).Path
$work = Join-Path ([System.IO.Path]::GetTempPath()) ("Shabpa-display-" + [guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Path $work | Out-Null
Write-Host "Reports and isolated test data in $work"
$previousData = $env:SHABPA_DATA
$env:SHABPA_DATA = $work
function Invoke-DisplayProbe {
    param([string]$Probe, [string]$Options, [string]$Result, [string]$Expected)
    $arguments = "--demo --dry-run --screenshots shots --lang fa --theme rainglass --size 1050x680 " + $Options
    $process = Start-Process -FilePath $App -ArgumentList $arguments -WorkingDirectory $work -PassThru
    if (-not $process.WaitForExit(150000)) {
        $process.Kill()
        throw "$Probe timed out. See $work"
    }
    $report = Join-Path $work $Result
    if (-not (Test-Path -LiteralPath $report)) { throw "$Probe report missing. Verify QA executable and runtime." }
    $lines = Get-Content -LiteralPath $report
    $lines | Write-Output
    if ($process.ExitCode -ne 0 -or ($lines -match '^FAIL') -or -not ($lines -match $Expected)) {
        throw "$Probe failed. See $report"
    }
}
try {
    Invoke-DisplayProbe 'Menu, input and pixels' '--restore-test restore.txt --rounds 3 --hidden-ms 500 --check-compatibility --check-present' 'restore.txt' '^PASS all restore cycles'
    Invoke-DisplayProbe 'Rain and automatic recovery' '--rain-check rain' 'rain\checks.txt' '^PASS poster persists'
    Invoke-DisplayProbe 'Process-wide software mode' '--restore-test process.txt --restore-software --rounds 2 --check-present' 'process.txt' '^PASS all restore cycles'
    Write-Host "PASS all display probes. Reports in $work"
}
finally { $env:SHABPA_DATA = $previousData }
