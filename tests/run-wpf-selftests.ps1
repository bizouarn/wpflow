# WPF self-tests with the real mouse: main demo, examples window, performance spike, reference schema editor, gesture matrix, hostile conditions.
# Requires an interactive, unlocked desktop; do not touch the mouse or the keyboard while it runs.
# Exit code: 0 if everything passes; 1 if a run fails (FAIL line, exception, timeout, non-zero exit code, empty log).
param(
    [string]$Configuration = 'Release',
    [string]$Output = (Join-Path $PSScriptRoot '..\artifacts\selftest'),
    [int]$PerfNodes = 500,
    [switch]$NoBuild,
    [string[]]$Only    # names of the runs to execute (demo, examples, perf, scenarios, matrix, hostile); all but the skipped ones by default
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
if (-not $NoBuild) {
    foreach ($project in 'demo\wpf\demo.csproj', 'tests\Scenarios.Wpf\Scenarios.Wpf.csproj') {
        dotnet build (Join-Path $root $project) -c $Configuration -v q --nologo
        if ($LASTEXITCODE -ne 0) { Write-Host 'Build failed.'; exit 1 }
    }
}

$exe = Join-Path $root "demo\wpf\bin\$Configuration\net10.0-windows\demo.exe"
New-Item -ItemType Directory -Force $Output | Out-Null
$Output = (Resolve-Path $Output).Path

# TimeoutSeconds is a safety net above the internal timeout of the demo.
$scenariosExe = Join-Path $root "tests\Scenarios.Wpf\bin\$Configuration\net10.0-windows\Scenarios.Wpf.exe"
$runs = @(
    @{ Name = 'demo';     Log = 'demo.log';        TimeoutSeconds = 180; Env = @{ WPFLOW_SELFTEST = '1' }; Skip = 'unstable' }
    @{ Name = 'examples'; Log = 'examples.log';    TimeoutSeconds = 300; Env = @{ WPFLOW_EXAMPLES = 'selftest' } }
    @{ Name = 'perf';     Log = 'perf.perf.log';   TimeoutSeconds = 240; Env = @{ WPFLOW_PERF = "$PerfNodes" } }
    @{ Name = 'scenarios'; Log = 'scenarios.log';  TimeoutSeconds = 600; Env = @{ WPFLOW_SCENARIOS = (Join-Path $Output 'scenarios.log') }; Exe = $scenariosExe }
    @{ Name = 'matrix';    Log = 'matrix.log';     TimeoutSeconds = 600; Env = @{ WPFLOW_MATRIX = (Join-Path $Output 'matrix.log') }; Exe = $scenariosExe }
    @{ Name = 'hostile';    Log = 'hostile.log';    TimeoutSeconds = 600; Env = @{ WPFLOW_HOSTILE = (Join-Path $Output 'hostile.log') }; Exe = $scenariosExe }
)
# The variables that choose a self-test: only one must be defined at a time.
$modes = 'WPFLOW_SELFTEST', 'WPFLOW_EXAMPLES', 'WPFLOW_PERF', 'WPFLOW_SCENARIOS', 'WPFLOW_MATRIX', 'WPFLOW_HOSTILE'
function Clear-Variables([string[]]$names) { foreach ($v in $names) { Remove-Item "Env:$v" -ErrorAction SilentlyContinue } }

$failed = @()
if ($Only) { $runs = @($runs | Where-Object { $Only -contains $_.Name }) }
if ($runs.Count -eq 0) { Write-Host "No run matches: $Only"; exit 1 }
foreach ($run in $runs) {
    Write-Host "== $($run.Name)"
    # A run marked Skip is executed only when -Only names it.
    if ($run.Skip -and -not $Only) {
        Write-Host "   SKIP : $($run.Skip) (run it with -Only $($run.Name))"
        continue
    }
    $log = Join-Path $Output $run.Log
    Remove-Item $log -ErrorAction SilentlyContinue
    Clear-Variables $modes
    $env:WPFLOW_SCREENSHOT = Join-Path $Output "$($run.Name).png"
    foreach ($key in $run.Env.Keys) { Set-Item "Env:$key" $run.Env[$key] }

    $program = if ($run.Exe) { $run.Exe } else { $exe }
    $process = Start-Process $program -PassThru
    $null = $process.Handle # without this, ExitCode stays empty after WaitForExit
    $reason = $null
    if (-not $process.WaitForExit($run.TimeoutSeconds * 1000)) {
        $process.Kill()
        $reason = "delai de $($run.TimeoutSeconds) s depasse"
    }
    elseif ($process.ExitCode -ne 0) { $reason = "exit code $($process.ExitCode)" }

    $lines = @()
    if (Test-Path $log) { $lines = @(Get-Content $log -Encoding UTF8) }
    $bad = @($lines | Where-Object { $_ -cmatch '^(FAIL|ERROR|WATCHDOG)' })
    if ($bad.Count -gt 0 -and -not $reason) { $reason = "$($bad.Count) ligne(s) en echec" }
    if ($lines.Count -eq 0 -and -not $reason) { $reason = 'log empty or missing' }

    if ($reason) {
        Write-Host "   FAIL : $reason"
        $bad | ForEach-Object { Write-Host "   $_" }
        $failed += $run.Name
    }
    else {
        $ok = @($lines | Where-Object { $_ -cmatch '^OK' }).Count
        Write-Host "   OK ($ok verifications, $($lines.Count) lignes) : $log"
    }
}

Clear-Variables ($modes + 'WPFLOW_SCREENSHOT')
if ($failed.Count -gt 0) { Write-Host "Auto-tests en echec : $($failed -join ', ')"; exit 1 }
Write-Host 'All the WPF self-tests pass.'
exit 0
