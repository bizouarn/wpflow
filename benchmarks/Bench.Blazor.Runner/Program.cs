using BenchmarkDotNet.Running;
using BenchRunner;

// `memory`: the managed heap retained by each graph (see Memory.cs). Otherwise, BenchmarkDotNet arguments.
if (args is ["memory"]) return await Memory.Run();

var summaries = BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args).ToList();
return summaries.Count > 0 && summaries.All(s => !s.HasCriticalValidationErrors && s.Reports.All(r => r.Success)) ? 0 : 1;
