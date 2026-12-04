# wpflow.Blazor against Z.Blazor.Diagrams with BenchmarkDotNet (about half an hour): publishes the WebAssembly app, then
# measures it in a headless installed Chrome. Leave the machine idle meanwhile.
#
#   ./benchmarks/run-blazor.ps1                      # everything
#   ./benchmarks/run-blazor.ps1 -Filter *Drag*       # a part
param(
    [string]$Filter = '*',
    [string]$Output = (Join-Path $PSScriptRoot '..\artifacts\bench\blazor')
)
$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Force $Output | Out-Null
$Output = (Resolve-Path $Output).Path
dotnet publish (Join-Path $PSScriptRoot 'Bench.Blazor') -c Release -o (Join-Path $Output 'app') -v q --nologo
if ($LASTEXITCODE -ne 0) { throw 'Publish failed.' }
# The publish does not copy the Z.Blazor.Diagrams static files: the page would load index.html for them (SyntaxError).
$zbdFiles = Join-Path $env:USERPROFILE '.nuget\packages\z.blazor.diagrams\3.0.5\staticwebassets'
$zbdTarget = Join-Path $Output 'app\wwwroot\_content\Z.Blazor.Diagrams'
New-Item -ItemType Directory -Force $zbdTarget | Out-Null
Copy-Item (Join-Path $zbdFiles '*') $zbdTarget -Force
$env:WPFLOW_BENCH_SITE = Join-Path $Output 'app\wwwroot'
$env:WPFLOW_BENCH_OUT = $Output
dotnet run --project (Join-Path $PSScriptRoot 'Bench.Blazor.Runner') -c Release -- --filter $Filter --artifacts $Output --exporters json github
if ($LASTEXITCODE -ne 0) { throw 'Benchmarks failed.' }
if ($Filter -eq '*') {
    dotnet run --project (Join-Path $PSScriptRoot 'Bench.Blazor.Runner') -c Release -- memory
    if ($LASTEXITCODE -ne 0) { throw 'Memory measure failed.' }
}
