# The WPF self-tests with the real mouse, without disturbing anyone: they run in the Windows Sandbox, which has its own desktop,
# so its own mouse and its own keyboard. The sandbox window is placed off the screens without taking the focus;
# it appears for a second at startup. Do not minimize it ("Win+D" as well as "Win+M" minimize everything): a minimized remote desktop
# no longer receives any input.
#
#   ./tests/run-wpf-selftests-sandbox.ps1                  # all the self-tests
#   ./tests/run-wpf-selftests-sandbox.ps1 -Only matrix     # a single one (demo, examples, perf, scenarios, matrix, hostile)
#
# Requires the "Windows Sandbox" feature and the wsb command (Windows 11 24H2). The sandbox is cut off from the
# network and only sees three folders: the copied binaries and the .NET runtime (read-only), and the folder of the logs.
# The results and the exit code are those of run-wpf-selftests.ps1. The timings of the "perf" run are not
# comparable to those of the machine (virtual machine).
param(
    [string]$Configuration = 'Release',
    [string]$Output = (Join-Path $PSScriptRoot '..\artifacts\selftest'),
    [int]$PerfNodes = 500,
    [switch]$NoBuild,
    [string]$Only,                 # a single run name; all by default
    [int]$MemoryMB = 6144,
    [int]$TimeoutMinutes = 40
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path

if (-not (Get-Command wsb -ErrorAction SilentlyContinue)) {
    Write-Host 'wsb command not found: enable Windows Sandbox (Windows 11 24H2).'; exit 1
}
function Get-Sandboxes { @(((wsb list --raw) -join '' | ConvertFrom-Json).WindowsSandboxEnvironments | Where-Object { $_ }) }
# Only one instance at a time, and the one running is not ours: we never stop it.
if ((Get-Sandboxes).Count -gt 0) { Write-Host 'A Windows Sandbox is already running: close it, then run again.'; exit 1 }

$projects = @{ 'demo\wpf' = 'demo.csproj'; 'tests\Scenarios.Wpf' = 'Scenarios.Wpf.csproj' }
if (-not $NoBuild) {
    foreach ($folder in $projects.Keys) {
        dotnet build (Join-Path $root "$folder\$($projects[$folder])") -c $Configuration -v q --nologo
        if ($LASTEXITCODE -ne 0) { Write-Host 'Build failed.'; exit 1 }
    }
}

# Paths under the repository: the sandbox refuses Windows short names (those of %TEMP% sometimes are).
$work = Join-Path $root 'artifacts\sandbox'
$stage = Join-Path $work 'stage'
Remove-Item $stage -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $stage, $Output | Out-Null
$Output = (Resolve-Path $Output).Path
foreach ($folder in $projects.Keys) {
    $target = Join-Path $stage "$folder\bin\$Configuration\net10.0-windows"
    New-Item -ItemType Directory -Force $target | Out-Null
    Copy-Item (Join-Path $root "$folder\bin\$Configuration\net10.0-windows\*") $target -Recurse
}
New-Item -ItemType Directory -Force (Join-Path $stage 'tests') | Out-Null
Copy-Item (Join-Path $PSScriptRoot 'run-wpf-selftests.ps1') (Join-Path $stage 'tests')

$only = if ($Only) { "-Only $Only" } else { '' }
@"
`$env:DOTNET_ROOT = 'C:\dotnet'
powershell.exe -NoProfile -ExecutionPolicy Bypass -File C:\stage\tests\run-wpf-selftests.ps1 -NoBuild -Configuration $Configuration -PerfNodes $PerfNodes -Output C:\out $only *> C:\out\console.txt
`$LASTEXITCODE | Set-Content C:\out\exitcode.txt
"@ | Set-Content (Join-Path $stage 'in-sandbox.ps1')

$done = Join-Path $Output 'exitcode.txt'
$console = Join-Path $Output 'console.txt'
Remove-Item $done, $console -ErrorAction SilentlyContinue

function Format-Folder($from, $to, $readOnly) {
    "<MappedFolder><HostFolder>$([Security.SecurityElement]::Escape($from))</HostFolder><SandboxFolder>$to</SandboxFolder><ReadOnly>$readOnly</ReadOnly></MappedFolder>"
}
$dotnet = Split-Path (Get-Command dotnet).Source
$folders = (Format-Folder $stage 'C:\stage' 'true') + (Format-Folder $Output 'C:\out' 'false') + (Format-Folder $dotnet 'C:\dotnet' 'true')
$config = '<Configuration><Networking>Disable</Networking><ClipboardRedirection>Disable</ClipboardRedirection>' +
    '<PrinterRedirection>Disable</PrinterRedirection><AudioInput>Disable</AudioInput><VideoInput>Disable</VideoInput>' +
    "<MemoryInMB>$MemoryMB</MemoryInMB><MappedFolders>$folders</MappedFolders></Configuration>"

Add-Type -AssemblyName System.Windows.Forms
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class SandboxWindow {
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr window);
}
'@

$started = (wsb start --raw --config $config) -join ''
try { $id = ($started | ConvertFrom-Json).Id } catch { $id = $null }
if (-not $id) { Write-Host "The Windows Sandbox did not start: $started"; exit 1 }

$code = 1
try {
    # Open the session (the tests need a desktop), then move the window aside: ours carries our identifier.
    $previous = [SandboxWindow]::GetForegroundWindow()
    $null = Start-Process wsb -ArgumentList "connect --id $id" -WindowStyle Hidden -PassThru
    $window = [IntPtr]::Zero
    for ($i = 0; $i -lt 240 -and $window -eq [IntPtr]::Zero; $i++) {
        Start-Sleep -Milliseconds 250
        $mine = Get-CimInstance Win32_Process -Filter "Name='WindowsSandboxRemoteSession.exe'" |
            Where-Object { $_.CommandLine -like "*$id*" } | Select-Object -First 1
        if ($mine) { $window = (Get-Process -Id $mine.ProcessId).MainWindowHandle }
    }
    if ($window -eq [IntPtr]::Zero) { throw 'The Windows Sandbox window remains not found.' }
    $screens = [System.Windows.Forms.SystemInformation]::VirtualScreen
    function Hide-Window {
        [void][SandboxWindow]::ShowWindow($window, 4) # shown without activation
        # To the right of all the screens, at a fixed size: this is the resolution of the test desktop. 0x10: without activation.
        [void][SandboxWindow]::SetWindowPos($window, [IntPtr]1, $screens.Right + 200, 0, 1920, 1080, 0x10)
    }
    Hide-Window
    [void][SandboxWindow]::SetForegroundWindow($previous)

    # The session takes a few seconds to open: until then, exec fails.
    $ready = $false
    for ($i = 0; $i -lt 60 -and -not $ready; $i++) {
        Start-Sleep 2
        $ErrorActionPreference = 'Continue'
        wsb exec --id $id -r ExistingLogin -c 'cmd.exe /c exit 0' 2>&1 | Out-Null
        $ready = $LASTEXITCODE -eq 0
        $ErrorActionPreference = 'Stop'
    }
    if (-not $ready) { throw "The Windows Sandbox session did not open." }
    Hide-Window
    Write-Host "Self-tests running in the Windows Sandbox $id (window off screen). Logs: $Output"
    $runner = Start-Process wsb -WindowStyle Hidden -PassThru -ArgumentList `
        "exec --id $id -r ExistingLogin -c `"powershell.exe -NoProfile -ExecutionPolicy Bypass -File C:\stage\in-sandbox.ps1`""

    $until = (Get-Date).AddMinutes($TimeoutMinutes)
    $shown = 0
    while ((Get-Date) -lt $until -and -not (Test-Path $done)) {
        Start-Sleep 5
        $lines = @(Get-Content $console -ErrorAction SilentlyContinue)
        if ($lines.Count -gt $shown) { $lines[$shown..($lines.Count - 1)] | Write-Host; $shown = $lines.Count }
        if (-not (@(Get-Sandboxes).Id -contains $id)) { throw "The Windows Sandbox $id stopped before the end." }
    }
    if (-not (Test-Path $done)) { throw "Timeout of $TimeoutMinutes minutes exceeded." }
    Start-Sleep 1
    $lines = @(Get-Content $console -ErrorAction SilentlyContinue)
    if ($lines.Count -gt $shown) { $lines[$shown..($lines.Count - 1)] | Write-Host }
    $code = [int](Get-Content $done)
}
catch { Write-Host "FAIL: $($_.Exception.Message)" }
finally {
    $ErrorActionPreference = 'Continue'
    wsb stop --id $id 2>&1 | Out-Null
    # The window, off screen, would survive the stop: we close ours, and only ours.
    Get-CimInstance Win32_Process -Filter "Name='WindowsSandboxRemoteSession.exe'" |
        Where-Object { $_.CommandLine -like "*$id*" } |
        ForEach-Object { Stop-Process -Id $_.ProcessId -Force -Confirm:$false -ErrorAction SilentlyContinue }
}
exit $code
