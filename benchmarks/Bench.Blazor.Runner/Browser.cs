using Microsoft.Playwright;

namespace BenchRunner;

/// <summary>
///     The published WebAssembly app (<c>WPFLOW_BENCH_SITE</c>) in a headless installed Chrome. The files are served from the
///     folder, input is synthetic.
/// </summary>
internal sealed class Browser : IAsyncDisposable
{
    private const string Origin = "http://bench.local";
    private IPlaywright _playwright = null!;
    private IBrowser _browser = null!;
    private IBrowserContext? _context;
    private readonly List<string> _errors = [];

    public IPage Page { get; private set; } = null!;
    public ICDPSession Cdp { get; private set; } = null!;

    public static string Setting(string name) =>
        Environment.GetEnvironmentVariable(name) ?? throw new InvalidOperationException($"{name} is not set: use benchmarks/run-blazor.ps1");

    public static async Task<Browser> Start()
    {
        var browser = new Browser { _playwright = await Playwright.CreateAsync() };
        var channel = Environment.GetEnvironmentVariable("WPFLOW_BROWSER_CHANNEL") is { Length: > 0 } c ? c : "chrome";
        browser._browser = await browser._playwright.Chromium.LaunchAsync(new() { Channel = channel, Headless = true });
        return browser;
    }

    /// <summary>A new page of the app, ready for <see cref="Load" />.</summary>
    public async Task Open(string library, int nodes)
    {
        if (_context != null) await _context.CloseAsync();
        _context = await _browser.NewContextAsync(new() { ViewportSize = new() { Width = 1600, Height = 900 } });
        await _context.RouteAsync(Origin + "/**", Serve);
        Page = await _context.NewPageAsync();
        Page.PageError += (_, e) => _errors.Add(e);
        Page.Console += (_, m) => { if (m.Type == "error") _errors.Add(m.Text); };
        await Page.GotoAsync($"{Origin}/?lib={library}&n={nodes}");
        await Page.WaitForSelectorAsync("#load", new() { Timeout = 60000 });
        Cdp = await _context.NewCDPSessionAsync(Page);
        await Cdp.SendAsync("Performance.enable");
    }

    private static Task Serve(IRoute route)
    {
        var root = Setting("WPFLOW_BENCH_SITE");
        var path = Path.Combine(root, new Uri(route.Request.Url).AbsolutePath.TrimStart('/'));
        if (!File.Exists(path)) path = Path.Combine(root, "index.html");
        var type = Path.GetExtension(path) switch
        {
            ".html" => "text/html", ".js" => "text/javascript", ".css" => "text/css", ".json" => "application/json",
            ".wasm" => "application/wasm", _ => "application/octet-stream"
        };
        return route.FulfillAsync(new() { Path = path, ContentType = type });
    }

    public static string NodeSelector(string library) => library.StartsWith("zbd") ? ".diagram-node" : ".wf-node";
    public static string EdgeSelector(string library) => library.StartsWith("zbd") ? ".diagram-link path[d]" : "path.wf-edge-path[d]";

    /// <summary>Builds the graph and returns once these numbers of nodes and edges are in the page.</summary>
    public Task Load(string library, int nodes, int edges) => Page.EvaluateAsync(
        """
        ([nodeSelector, edgeSelector, nodes, edges]) => new Promise((resolve, reject) => {
            const done = () => document.querySelectorAll(nodeSelector).length >= nodes && document.querySelectorAll(edgeSelector).length >= edges;
            const observer = new MutationObserver(() => { if (done()) { observer.disconnect(); clearTimeout(limit); resolve(); } });
            const limit = setTimeout(() => reject(new Error('never ready')), 240000);
            observer.observe(document.body, { subtree: true, childList: true, attributes: true });
            document.getElementById('load').click();
        })
        """, new object[] { NodeSelector(library), EdgeSelector(library), nodes, edges });

    /// <summary>How many nodes and edges the finished graph shows: loads it and waits for the page to stay unchanged.</summary>
    public async Task<(int Nodes, int Edges)> Learn(string library, int nodes)
    {
        await Open(library, nodes);
        using var stop = new CancellationTokenSource();
        var trace = Trace(library, stop.Token);
        var counts = await Page.EvaluateAsync<int[]>(
            """
            ([nodeSelector, edgeSelector]) => new Promise(resolve => {
                let last = performance.now();
                const observer = new MutationObserver(() => last = performance.now());
                observer.observe(document.body, { subtree: true, childList: true, attributes: true });
                const check = () => {
                    const n = document.querySelectorAll(nodeSelector).length, e = document.querySelectorAll(edgeSelector).length;
                    if (performance.now() - last > 2000 && n > 0 && e > 0) { observer.disconnect(); resolve([n, e]); }
                    else setTimeout(check, 100);
                };
                document.getElementById('load').click();
                check();
            })
            """, new object[] { NodeSelector(library), EdgeSelector(library) }).WaitAsync(TimeSpan.FromSeconds(180));
        stop.Cancel();
        await trace;
        var virtualized = library.EndsWith("virt") && !library.StartsWith("zbd");
        if (!virtualized && (counts[0] < nodes || counts[1] < nodes - 1))
            throw new InvalidOperationException($"incomplete graph: {counts[0]} nodes, {counts[1]} edges");
        Check();
        return (counts[0], counts[1]);
    }

    /// <summary>Every 5 seconds while <see cref="Learn" /> waits: what the page shows, to find out why it does not finish.</summary>
    private async Task Trace(string library, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try { await Task.Delay(5000, stop); } catch (OperationCanceledException) { return; }
            try
            {
                var shown = await Page.EvaluateAsync<int[]>(
                    "([n, e]) => [document.querySelectorAll(n).length, document.querySelectorAll(e).length, document.body.innerHTML.length]",
                    new object[] { NodeSelector(library), EdgeSelector(library) });
                Console.WriteLine($"{DateTime.Now:HH:mm:ss}   page shows {shown[0]} nodes, {shown[1]} edges, {shown[2]} characters of HTML; errors: {_errors.Count}{(_errors.Count > 0 ? " first: " + _errors[0] : "")}");
            }
            catch (Exception e) { Console.WriteLine($"{DateTime.Now:HH:mm:ss}   page not readable: {e.Message}"); }
        }
    }

    public async Task<double> BusyMilliseconds()
    {
        var reply = (await Cdp.SendAsync("Performance.getMetrics"))!.Value;
        return reply.GetProperty("metrics").EnumerateArray().First(m => m.GetProperty("name").GetString() == "TaskDuration")
            .GetProperty("value").GetDouble() * 1000;
    }

    /// <summary>The managed heap of the page in bytes, after a full collection (<c>BenchMemory.Managed</c>).</summary>
    public async Task<double> ManagedBytes() =>
        await Page.EvaluateAsync<double>("() => DotNet.invokeMethodAsync('Bench.Blazor', 'Managed')");

    /// <summary>The bytes the page allocated on its managed heap since it started (<c>BenchMemory.Allocated</c>).</summary>
    public async Task<double> AllocatedBytes() =>
        await Page.EvaluateAsync<double>("() => DotNet.invokeMethodAsync('Bench.Blazor', 'Allocated')");

    public void Check()
    {
        if (_errors.Count > 0) throw new InvalidOperationException(_errors[0]);
    }

    public async ValueTask DisposeAsync()
    {
        await _browser.CloseAsync();
        _playwright.Dispose();
    }
}
