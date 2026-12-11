# wpflow against Nodify with BenchmarkDotNet (about half an hour), then the memory that each graph retains.
# The window stays off screen and no real input is used. Leave the machine idle meanwhile.
#
#   ./benchmarks/run-wpf.ps1                      # everything
#   ./benchmarks/run-wpf.ps1 -Filter *Drag50*     # a part
param(
    [string]$Filter = '*',
    [string]$Output = (Join-Path $PSScriptRoot '..\artifacts\bench\wpf')
)
$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'Bench.Wpf'
New-Item -ItemType Directory -Force $Output | Out-Null
$Output = (Resolve-Path $Output).Path
dotnet run --project $project -c Release -- --filter $Filter --artifacts $Output --exporters json github
if ($LASTEXITCODE -ne 0) { throw 'Benchmarks failed.' }
if ($Filter -eq '*') {
    $exe = Join-Path $project 'bin\Release\net10.0-windows\Bench.Wpf.exe'
    $memory = foreach ($size in 100, 500, 2000) {
        foreach ($library in 'wpflow', 'wpflow-mvvm', 'wpflow-virt', 'nodify', 'wpflow-minimap', 'nodify-minimap') { & $exe memory $library $size }
    }
    $memory | Tee-Object (Join-Path $Output 'memory.txt')
}
