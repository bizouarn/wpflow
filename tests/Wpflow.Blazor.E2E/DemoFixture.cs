using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace Wpflow.Blazor.E2E;

/// <summary>
///     Starts the Blazor demo (real process) and a real Chrome driven by Playwright: these tests exercise the JS bridge
///     (<c>wpflow.js</c>) and the gestures end to end, which bUnit cannot do. Two hosts: Blazor Server and WebAssembly.
/// </summary>
public abstract class DemoFixture : IAsyncLifetime
{
    private Process? _server;
    private IPlaywright? _playwright;
    private readonly List<string> _log = [];
    private readonly System.Collections.Concurrent.ConcurrentBag<IBrowserContext> _contexts = [];

    /// <summary>The command that starts the demo on <paramref name="url" />.</summary>
    protected abstract ProcessStartInfo CreateStartInfo(string root, string config, string url);

    /// <summary>Number of drawn edges that says the application is ready.</summary>
    protected virtual int ReadyEdges => 5;

    public string Url { get; private set; } = "";

    public IBrowser Browser { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        var root = FindRepoRoot();
        var config = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar)).Parent!.Name;
        var port = FreePort();
        Url = $"http://127.0.0.1:{port}/";
        var start = CreateStartInfo(root, config, Url);
        start.RedirectStandardOutput = true;
        start.RedirectStandardError = true;
        start.UseShellExecute = false;
        start.Environment["ASPNETCORE_ENVIRONMENT"] = "Development"; // serves the static resources of the libraries
        _server = Process.Start(start)!;
        _server.OutputDataReceived += (_, e) => { if (e.Data != null) lock (_log) _log.Add(e.Data); };
        _server.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (_log) _log.Add(e.Data); };
        _server.BeginOutputReadLine();
        _server.BeginErrorReadLine();
        await WaitForServer();

        _playwright = await Playwright.CreateAsync();
        // An installed browser (no download): Chrome by default, WPFLOW_BROWSER_CHANNEL=msedge for Edge.
        var channel = Environment.GetEnvironmentVariable("WPFLOW_BROWSER_CHANNEL") is { Length: > 0 } c ? c : "chrome";
        Browser = await _playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { Channel = channel, Headless = true });
    }

    /// <summary>Closes the pages opened so far (see <see cref="PagesTest" />).</summary>
    public async Task CloseContextsAsync()
    {
        while (_contexts.TryTake(out var context)) await context.CloseAsync(); // already closed by the test: no effect
    }

    public async Task DisposeAsync()
    {
        if (Browser != null) await Browser.CloseAsync();
        _playwright?.Dispose();
        if (_server is { HasExited: false })
        {
            _server.Kill(true);
            await _server.WaitForExitAsync();
        }

        // The output of the server: an exception of a Blazor Server circuit only appears there.
        // One file per instance: several classes in parallel each have their own application.
        var name = $"{GetType().Name}-{new Uri(Url).Port}.server.log";
        lock (_log) File.WriteAllLines(Path.Combine(AppContext.BaseDirectory, name), _log);
    }

    private async Task WaitForServer()
    {
        using var http = new HttpClient();
        for (var i = 0; i < 150; i++)
        {
            if (_server!.HasExited) throw new InvalidOperationException("The demo stopped: " + string.Join("\n", _log));
            try
            {
                if ((await http.GetAsync(Url)).StatusCode == HttpStatusCode.OK) return;
            }
            catch (HttpRequestException)
            {
            }

            await Task.Delay(200);
        }

        throw new TimeoutException("The demo does not respond: " + string.Join("\n", _log));
    }

    protected static string FindRepoRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "wpflow.sln"))) return d.FullName;
        throw new DirectoryNotFoundException("wpflow.sln not found above " + AppContext.BaseDirectory);
    }

    private static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    /// <summary>Opens the demo (fixed size) and waits until it is interactive and measured (the edges are drawn).</summary>
    /// <param name="configure">Settings of the browser context (device scale, language…).</param>
    /// <param name="beforeLoad">Script run in the page before it loads.</param>
    /// <param name="url">Another address than that of the application (relay that delays the network).</param>
    /// <param name="ready">JavaScript condition that says the page is ready (by default, the edges are drawn).</param>
    public async Task<IPage> OpenAsync(bool touch = false, string query = "", Action<BrowserNewContextOptions>? configure = null,
        string? beforeLoad = null, string? url = null, string? ready = null)
    {
        var options = new BrowserNewContextOptions
        {
            ViewportSize = new ViewportSize { Width = 1280, Height = 800 },
            HasTouch = touch,
            AcceptDownloads = true
        };
        configure?.Invoke(options);
        var context = await Browser.NewContextAsync(options);
        _contexts.Add(context);
        var page = await context.NewPageAsync();
        if (beforeLoad != null) await page.AddInitScriptAsync(beforeLoad);
        await page.GotoAsync((url ?? Url) + query);
        // WebAssembly downloads the runtime first: long timeout.
        await page.WaitForFunctionAsync(ready ?? $"document.querySelectorAll('{Css.EdgePath}').length >= " + ReadyEdges, null,
            new PageWaitForFunctionOptions { Timeout = 60000 });
        await page.WaitForTimeoutAsync(300); // cadrage initial
        return page;
    }

    /// <summary>What the server has written so far: an exception of a Blazor Server circuit only appears there.</summary>
    public string ServerLog
    {
        get
        {
            lock (_log) return string.Join("\n", _log);
        }
    }
}

/// <summary>The demo hosted by Blazor Server: browser events go through the SignalR circuit.</summary>
public class ServerFixture : DemoFixture
{
    protected virtual string Project => Path.Combine("demo", "blazor");
    protected virtual string Assembly => "demo-blazor.dll";

    protected override ProcessStartInfo CreateStartInfo(string root, string config, string url)
    {
        var dir = Path.Combine(root, Project);
        // The same variable as in the csproj of the Server hosts: it must be set at build time and at test time.
        var tfm = Environment.GetEnvironmentVariable("WPFLOW_SERVER_DEMO_TFM") is { Length: > 0 } t ? t : "net8.0";
        var dll = Path.Combine(dir, "bin", config, tfm, Assembly);
        if (!File.Exists(dll)) throw new FileNotFoundException("The application is not built: " + dll);
        return new ProcessStartInfo("dotnet", $"\"{dll}\" --urls {url}") { WorkingDirectory = dir };
    }
}

/// <summary>The demo hosted by Blazor WebAssembly: everything runs in the browser.</summary>
public class WasmFixture : DemoFixture
{
    protected virtual string Project => Path.Combine("demo", "blazor-wasm");

    protected override ProcessStartInfo CreateStartInfo(string root, string config, string url) =>
        new("dotnet", $"run --no-build -c {config} --project \"{Path.Combine(root, Project)}\" --urls {url}") { WorkingDirectory = root };
}

public static class PageExtensions
{
    private static readonly Regex Translate = new(@"translate\((-?[\d.]+)px,\s*(-?[\d.]+)px\)");
    private static readonly Regex Scale = new(@"scale\((-?[\d.]+)\)");

    /// <summary>The viewport (X, Y, zoom) read from the style of the layer.</summary>
    public static async Task<(double X, double Y, double Zoom)> ViewportAsync(this IPage page)
    {
        var style = await page.Locator(Css.Viewport).GetAttributeAsync("style") ?? "";
        var t = Translate.Match(style);
        var s = Scale.Match(style);
        return (Number(t.Groups[1]), Number(t.Groups[2]), Number(s.Groups[1]));
    }

    /// <summary>The absolute position (flow) of a node, read from its style.</summary>
    public static async Task<(double X, double Y)> NodePosAsync(this IPage page, string id)
    {
        var style = await page.Locator($"[data-node-id='{id}']").GetAttributeAsync("style") ?? "";
        var t = Translate.Match(style);
        return (Number(t.Groups[1]), Number(t.Groups[2]));
    }

    private static double Number(Group group) => double.Parse(group.Value, System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The console errors and the page exceptions from now on; a test waits for them to be empty.</summary>
    public static List<string> CollectErrors(this IPage page)
    {
        var errors = new List<string>();
        page.Console += (_, m) =>
        {
            // The WebAssembly development server sometimes asks for a file of the .NET SDK tools that it does not serve.
            if (m.Type == "error" && !m.Location.Contains("/_framework/dotnet-browser-tools/")) errors.Add($"{m.Text} @ {m.Location}");
        };
        page.PageError += (_, e) => errors.Add(e);
        return errors;
    }

    public static async Task<(double X, double Y)> CenterAsync(this IPage page, string selector)
    {
        var box = await page.Locator(selector).First.BoundingBoxAsync() ?? throw new InvalidOperationException("Introuvable : " + selector);
        return (box.X + box.Width / 2, box.Y + box.Height / 2);
    }

    public static async Task DragAsync(this IPage page, (double X, double Y) from, (double X, double Y) to, int steps = 12, int pauseMs = 0)
    {
        await page.Mouse.MoveAsync((float)from.X, (float)from.Y);
        await page.Mouse.DownAsync();
        await page.Mouse.MoveAsync((float)to.X, (float)to.Y, new MouseMoveOptions { Steps = steps });
        if (pauseMs > 0) await page.WaitForTimeoutAsync(pauseMs);
        await page.Mouse.UpAsync();
    }

    /// <summary>Waits until a condition becomes true (updates go through the server or the runtime).</summary>
    public static async Task UntilAsync(this IPage page, Func<Task<bool>> condition, string because, int timeoutMs = 5000)
    {
        var until = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < until)
        {
            if (await condition()) return;
            await page.WaitForTimeoutAsync(50);
        }

        Assert.Fail("Timeout exceeded: " + because);
    }

    /// <summary>The text of the element with this id.</summary>
    public static Task<string> TextAsync(this IPage page, string id) => page.Locator("#" + id).InnerTextAsync();

    /// <summary>Waits until the element with this id shows the expected text.</summary>
    public static Task ExpectTextAsync(this IPage page, string id, string expected) =>
        page.UntilAsync(async () => (await page.TextAsync(id)).Trim() == expected, $"#{id} shows \"{expected}\"");

    public static async Task<int> CountAsync(this IPage page, string selector) => await page.Locator(selector).CountAsync();
}
