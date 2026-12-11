using System.Windows;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Engines;

namespace Bench;

/// <summary>
///     One operation is a frame: apply the change, then wait until layout, bindings and render preparation have drained.
///     An invocation plays a whole cycle of 40 frames, so that every measure covers the same positions and zooms.
/// </summary>
[MemoryDiagnoser]
[MedianColumn]
public abstract class FrameBenchmarksBase
{
    private const int Cycle = 40;
    private Window _window = null!;
    private IGraph _graph = null!;

    public abstract string Library { get; set; }

    [Params(100, 500, 2000)]
    public int Nodes { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _window = Host.Open();
        _graph = Host.Show(_window, Library, Nodes);
        // Proof that a frame does the work: what is displayed follows both kinds of change.
        var before = _graph.Probe();
        _graph.Move(1, 30, 20);
        Host.Idle();
        var moved = _graph.Probe();
        _graph.SetView(40, 30, 0.6);
        Host.Idle();
        if (moved == before || _graph.Probe() == moved) throw new InvalidOperationException($"nothing moved: {before}");
        _graph.Move(1, 0, 0);
        _graph.SetView(0, 0, 0.5);
        Host.Idle();
    }

    [GlobalCleanup]
    public void Cleanup() => _window.Close();

    private void Frames(Action<int> step)
    {
        for (var i = 1; i <= Cycle; i++)
        {
            step(i % Cycle);
            Host.Idle();
        }
    }

    [Benchmark(OperationsPerInvoke = Cycle), STAThread]
    public void Drag1() => Frames(i => _graph.Move(1, i * 3, i * 2));

    [Benchmark(OperationsPerInvoke = Cycle), STAThread]
    public void Drag50() => Frames(i => _graph.Move(Math.Min(50, Nodes), i * 3, i * 2));

    [Benchmark(OperationsPerInvoke = Cycle), STAThread]
    public void Pan() => Frames(i => _graph.SetView(i * 10, i * 6, 0.5));

    [Benchmark(OperationsPerInvoke = Cycle), STAThread]
    public void Zoom() => Frames(i => _graph.SetView(0, 0, 0.3 + i * 0.0125));
}

public class FrameBenchmarks : FrameBenchmarksBase
{
    [Params("wpflow", "wpflow-mvvm", "wpflow-virt", "nodify")]
    public override string Library { get; set; } = "";
}

/// <summary>The same frames with each library's minimap shown (`run-wpf.ps1 -Filter *Minimap*`).</summary>
public class MinimapFrameBenchmarks : FrameBenchmarksBase
{
    [Params("wpflow-minimap", "nodify-minimap")]
    public override string Library { get; set; } = "";
}

/// <summary>First display in a new process each time (JIT and themes included): from nothing to every node measured.</summary>
[SimpleJob(RunStrategy.ColdStart, launchCount: 15, warmupCount: 0, iterationCount: 1)]
[MemoryDiagnoser]
[MedianColumn]
public abstract class LoadBenchmarksBase
{
    private Window _window = null!;

    public abstract string Library { get; set; }

    [Params(100, 500, 2000)]
    public int Nodes { get; set; }

    [GlobalSetup]
    public void Setup() => _window = Host.Open();

    [GlobalCleanup]
    public void Cleanup() => _window.Close();

    [Benchmark, STAThread]
    public void FirstDisplay() => Host.Show(_window, Library, Nodes);
}

public class LoadBenchmarks : LoadBenchmarksBase
{
    [Params("wpflow", "wpflow-mvvm", "wpflow-virt", "nodify")]
    public override string Library { get; set; } = "";
}

public class MinimapLoadBenchmarks : LoadBenchmarksBase
{
    [Params("wpflow-minimap", "nodify-minimap")]
    public override string Library { get; set; } = "";
}
