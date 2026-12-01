// BrowserCheck --url <graph address> [--serve <folder>] [--navigate <home address>] [--reload-renderer <name>]
// Writes one OK/FAIL line per check; exit code 0 only if everything passes.
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Microsoft.Playwright;

var options = new Dictionary<string, string>();
for (var i = 0; i + 1 < args.Length; i += 2) options[args[i]] = args[i + 1];
var url = options["--url"];

// Standalone WebAssembly publication: a static file server, with nothing more than what a host offers.
WebApplication? files = null;
if (options.TryGetValue("--serve", out var folder))
{
    var builder = WebApplication.CreateBuilder();
    builder.Logging.ClearProviders();
    files = builder.Build();
    files.Urls.Add(new Uri(url).GetLeftPart(UriPartial.Authority));
    var provider = new PhysicalFileProvider(Path.GetFullPath(folder));
    var types = new FileExtensionContentTypeProvider();
    types.Mappings[".dat"] = types.Mappings[".blat"] = "application/octet-stream";
    files.UseStaticFiles(new StaticFileOptions { FileProvider = provider, ContentTypeProvider = types, ServeUnknownFileTypes = true });
    files.MapFallback(async context =>
    {
        // Only the routes of the application fall back to index.html: a missing file must remain a 404.
        if (Path.HasExtension(context.Request.Path.Value)) context.Response.StatusCode = 404;
        else
        {
            context.Response.ContentType = "text/html";
            await context.Response.SendFileAsync(provider.GetFileInfo("index.html"));
        }
    });
    await files.StartAsync();
}

var failed = false;
void Check(string name, bool ok, string detail = "")
{
    failed |= !ok;
    Console.WriteLine($"{(ok ? "OK    " : "FAIL  ")}{name}{(detail.Length > 0 ? " — " + detail : "")}");
}

try
{
    using var playwright = await Playwright.CreateAsync();
    var channel = Environment.GetEnvironmentVariable("WPFLOW_BROWSER_CHANNEL") is { Length: > 0 } c ? c : "chrome";
    await using var browser = await playwright.Chromium.LaunchAsync(new() { Channel = channel, Headless = true });
    var page = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 1280, Height = 800 } });
    var errors = new List<string>();
    // "Failed to load resource" does not say which resource: the failed responses are recorded with their URL below.
    page.Console += (_, m) => { if (m.Type == "error" && !m.Text.StartsWith("Failed to load resource")) errors.Add("console : " + m.Text); };
    page.RequestFailed += (_, r) => { if (r.Failure != "net::ERR_ABORTED") errors.Add($"{r.Failure} {r.Url}"); };
    page.PageError += (_, e) => errors.Add("page : " + e);
    page.Response += (_, r) => { if (r.Status >= 400 && !r.Url.EndsWith("favicon.ico") && !r.Url.EndsWith("favicon.png")) errors.Add($"{r.Status} {r.Url}"); };

    async Task Graph(string step)
    {
        try
        {
            await page.WaitForSelectorAsync(".wf-edge-path", new() { State = WaitForSelectorState.Attached, Timeout = 60000 });
        }
        catch (TimeoutException)
        {
            Check($"{step}: the graph is displayed, edge drawn", false);
            return;
        }

        await page.WaitForTimeoutAsync(800); // interactivity and fitting
        Check($"{step}: two nodes and one edge", await page.Locator(".wf-node").CountAsync() == 2 && await page.Locator(".wf-edge-path").CountAsync() == 1);
        Check($"{step}: style sheet loaded",
            await page.EvaluateAsync<string>("() => getComputedStyle(document.querySelector('.wf-node')).position") == "absolute");

        // Real interactivity: dragging a node moves it.
        var node = page.Locator("[data-node-id='2']");
        var before = await node.BoundingBoxAsync();
        await page.Mouse.MoveAsync(before!.X + before.Width / 2, before.Y + before.Height / 2);
        await page.Mouse.DownAsync();
        await page.Mouse.MoveAsync(before.X + before.Width / 2 + 90, before.Y + before.Height / 2 + 40, new() { Steps = 10 });
        await page.Mouse.UpAsync();
        await page.WaitForTimeoutAsync(500);
        var after = await node.BoundingBoxAsync();
        Check($"{step}: a drag moves the node", after!.X - before.X > 60, $"x {before.X:0} -> {after.X:0}");
    }

    if (options.TryGetValue("--navigate", out var home))
    {
        // Interactivity per page: arrival and departure through enhanced navigation, without reloading the document.
        await page.GotoAsync(home);
        await page.EvaluateAsync("() => window.__sameDocument = true");
        await page.ClickAsync("#to-graph");
        await Graph("first visit");
        await page.ClickAsync("#to-home");
        await page.WaitForSelectorAsync(".wf-node", new() { State = WaitForSelectorState.Detached, Timeout = 15000 });
        await page.ClickAsync("#to-graph");
        await Graph("back to the graph");
        Check("enhanced navigation (document kept)", await page.EvaluateAsync<bool>("() => window.__sameDocument === true"));
    }
    else
    {
        await page.GotoAsync(url);
        await Graph("premier affichage");
        Check("JSON : aller-retour", await page.InnerTextAsync("#json") == "ok", await page.InnerTextAsync("#json"));
        await page.ClickAsync("#export");
        await page.WaitForTimeoutAsync(500);
        Check("export SVG", await page.InnerTextAsync("#svg") == "ok", await page.InnerTextAsync("#svg"));
        Console.WriteLine("INFO  rendu : " + await page.InnerTextAsync("#renderer"));

        if (options.TryGetValue("--reload-renderer", out var expected))
        {
            await page.WaitForTimeoutAsync(8000); // InteractiveAuto: the WebAssembly runtime downloads in the background
            await page.ReloadAsync();
            await Graph("second chargement");
            var renderer = await page.InnerTextAsync("#renderer");
            Check($"second chargement : rendu {expected}", renderer == expected, renderer);
        }
    }

    Check("no error (console, page, requests)", errors.Count == 0, string.Join(" | ", errors.Take(8)));
}
catch (Exception ex)
{
    Check("execution", false, ex.Message);
}
finally
{
    if (files != null) await files.StopAsync();
}

return failed ? 1 : 0;
