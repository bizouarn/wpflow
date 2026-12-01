using System.Diagnostics;
using System.Windows.Threading;
using Wpflow.Core;
using Wpflow.Wpf;

namespace demo;

/// <summary>
///     Performance spike (WPFLOW_PERF=N): N nodes by default in a grid, ~N edges. Measures the time of the
///     first display, then the average cost of a frame during a node movement and during a pan.
/// </summary>
internal static class PerfTest
{
    public static async Task Run(FlowView flow, int count, Action<string> log)
    {
        if (Environment.GetEnvironmentVariable("WPFLOW_PERF_VIRT") == "1") flow.OnlyRenderVisibleElements = true;
        var cols = (int)Math.Ceiling(Math.Sqrt(count));
        var nodes = Enumerable.Range(0, count)
            .Select(i => new Node($"n{i}", new XYPosition(i % cols * 200, i / cols * 80), "default", $"Node {i}"))
            .ToList();
        var edges = Enumerable.Range(1, count - 1)
            .Select(i => new Edge($"e{i}", $"n{i - 1}", $"n{i}"))
            .ToList();

        var baseline = Heap();
        var sw = Stopwatch.StartNew();
        flow.NodesSource = null; // the generated nodes replace those of the ViewModel
        flow.EdgesSource = null;
        flow.Edges = edges;
        flow.Nodes = nodes;
        flow.Viewport = new Viewport(0, 0, 0.5);

        // Waiting for the measurement of all the nodes.
        // With virtualization, the nodes out of view are never measured: we only wait for those that are visible.
        var virtualized = flow.OnlyRenderVisibleElements;
        while ((virtualized ? flow.Nodes.Count(n => n.Rect != null) < 50 : flow.Nodes.Any(n => n.Rect is null))
               && sw.Elapsed.TotalSeconds < 120)
            await flow.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Background);
        await flow.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
        log($"{count} nodes / {edges.Count} edges : premier affichage + mesure = {sw.ElapsedMilliseconds} ms");
        var loaded = Heap();
        log($"memory: managed heap {baseline.Managed / 1048576.0:0.0} -> {loaded.Managed / 1048576.0:0.0} MB (+{(loaded.Managed - baseline.Managed) / 1024.0 / count:0.0} KB/node), working set +{(loaded.WorkingSet - baseline.WorkingSet) / 1048576.0:0} Mo");

        const int frames = 60;
        var (a0, g0) = (GC.GetAllocatedBytesForCurrentThread(), (GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2)));
        var id = "n0";
        sw.Restart();
        for (var i = 1; i <= frames; i++)
        {
            flow.Nodes = Changes.Apply([new NodePositionChange(id, new XYPosition(i * 3, i * 2))], flow.Nodes);
            await flow.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
        }

        log($"node move: {sw.ElapsedMilliseconds / (double)frames:0.0} ms / frame, {(GC.GetAllocatedBytesForCurrentThread() - a0) / frames / 1024.0:0} KB allocated / frame, GC gen0/1/2 = {GC.CollectionCount(0) - g0.Item1}/{GC.CollectionCount(1) - g0.Item2}/{GC.CollectionCount(2) - g0.Item3}");
        var a1 = GC.GetAllocatedBytesForCurrentThread();

        sw.Restart();
        for (var i = 1; i <= frames; i++)
        {
            flow.Viewport = new Viewport(i * 5, i * 3, 0.5);
            await flow.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
        }

        log($"pan: {sw.ElapsedMilliseconds / (double)frames:0.0} ms / frame, {(GC.GetAllocatedBytesForCurrentThread() - a1) / frames / 1024.0:0} KB allocated / frame");
    }

    // Managed heap after a full collection, and resident memory of the process.
    private static (long Managed, long WorkingSet) Heap()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        return (GC.GetTotalMemory(true), Process.GetCurrentProcess().WorkingSet64);
    }
}
