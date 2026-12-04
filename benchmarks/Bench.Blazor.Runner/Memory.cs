namespace BenchRunner;

/// <summary>
///     The managed heap that a displayed graph retains, as in the WPF runner: the page is opened with the application
///     loaded and no graph, then the graph is built, and the difference after a full collection is the memory of the graph.
///     Written to <c>memory.txt</c> in <c>WPFLOW_BENCH_OUT</c>; each step is also logged, with its time, on the console.
/// </summary>
internal static class Memory
{
    public static async Task<int> Run()
    {
        var lines = new List<string>();
        Log("start");
        var browser = await Browser.Start();
        try
        {
            foreach (var nodes in new[] { 100, 500, 2000 })
                foreach (var library in new[] { "wpflow", "wpflow-virt", "zbd" })
                {
                    Log($"{library} {nodes}: learning the graph");
                    var (count, edges) = await browser.Learn(library, nodes);
                    Log($"{library} {nodes}: learned {count} nodes, {edges} edges; opening a new page");
                    await browser.Open(library, nodes);
                    var before = await browser.ManagedBytes();
                    Log($"{library} {nodes}: loading the graph");
                    await browser.Load(library, count, edges);
                    var after = await browser.ManagedBytes();
                    lines.Add($"{library} {nodes}: managed heap {(after - before) / 1048576.0:0.0} MB");
                    Log(lines[^1]);
                }
            browser.Check();
        }
        finally
        {
            await browser.DisposeAsync();
        }
        File.WriteAllLines(Path.Combine(Browser.Setting("WPFLOW_BENCH_OUT"), "memory.txt"), lines);
        Log("done");
        return 0;
    }

    private static void Log(string message) => Console.WriteLine($"{DateTime.Now:HH:mm:ss} {message}");
}
