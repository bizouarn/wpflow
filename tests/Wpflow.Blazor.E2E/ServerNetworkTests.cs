using Microsoft.Playwright;

namespace Wpflow.Blazor.E2E;

/// <summary>
///     Blazor Server far from its server (ROADMAP-TESTS, batch 4): latency, cut then resumption of the circuit, page closed
///     during a gesture. WebAssembly is not concerned.
/// </summary>
[Collection(Isolated.Name)]
public sealed class ServerNetworkTests(ScenarioServerFixture app) : PagesTest(app), IClassFixture<ScenarioServerFixture>
{
    private static readonly string Orders = Css.OfNode("orders");

    private async Task<(IPage Page, List<string> Errors)> OpenAsync(DelayProxy proxy)
    {
        var page = await App.OpenAsync(url: proxy.Url);
        var errors = page.CollectErrors();
        await page.WaitForTimeoutAsync(1500); // second fitting, after the asynchronous loading
        return (page, errors);
    }

    private static Task<(double X, double Y)> TitleAsync(IPage page) => page.CenterAsync(Orders + " .title");

    private static async Task ExpectEventsAsync(IPage page, string expected, int oneWay)
    {
        await page.WaitForTimeoutAsync(oneWay * 4 + 900);
        Assert.Equal(expected, (await page.Locator("#events").InnerTextAsync()).Trim());
    }

    /// <summary>The round trip is 100 or 300 ms: the node does not jump during the drag and ends under the mouse.</summary>
    [Theory]
    [InlineData(50)]
    [InlineData(150)]
    public async Task A_slow_server_drags_without_jumps_and_keeps_the_event_order(int oneWay)
    {
        await using var proxy = new DelayProxy(app.Url);
        var (page, errors) = await OpenAsync(proxy);
        proxy.Delay = TimeSpan.FromMilliseconds(oneWay);
        var zoom = (await page.ViewportAsync()).Zoom;
        var start = await page.NodePosAsync("orders");

        // All the positions displayed during the gesture are recorded in the page.
        await page.EvaluateAsync("""
            selector => {
                window.seen = [];
                const node = document.querySelector(selector);
                new MutationObserver(() => {
                    const t = /translate\((-?[\d.]+)px,\s*(-?[\d.]+)px\)/.exec(node.getAttribute('style'));
                    window.seen.push([+t[1], +t[2]]);
                }).observe(node, { attributes: true, attributeFilter: ['style'] });
            }
            """, Css.OfNode("orders"));

        var from = await TitleAsync(page);
        await page.Mouse.MoveAsync((float)from.X, (float)from.Y);
        await page.Mouse.DownAsync();
        for (var i = 1; i <= 30; i++)
        {
            await page.Mouse.MoveAsync((float)from.X + i * 4, (float)from.Y + i * 2);
            await page.WaitForTimeoutAsync(20);
        }

        await page.Mouse.UpAsync(); // released before the server answered the last movements
        await page.WaitForTimeoutAsync(oneWay * 6 + 500);

        var end = await page.NodePosAsync("orders");
        Assert.InRange(end.X - start.X, 120 / zoom - 2, 120 / zoom + 2);
        Assert.InRange(end.Y - start.Y, 60 / zoom - 2, 60 / zoom + 2);
        var seen = await page.EvaluateAsync<double[][]>("() => window.seen");
        Assert.True(seen.Length > 3, "the node followed the pointer during the gesture: " + seen.Length);
        var previous = (start.X, start.Y);
        foreach (var p in seen)
        {
            Assert.True(p[0] >= previous.X - 0.5 && p[1] >= previous.Y - 0.5, $"step back: {previous} then ({p[0]}, {p[1]})");
            previous = (p[0], p[1]);
        }

        // Double-click: click, double-click, click, as without latency. A simple click afterwards is neither lost nor doubled.
        await page.ClickAsync("#clear-events");
        await page.WaitForTimeoutAsync(oneWay * 4 + 300);
        var column = await page.CenterAsync($"{Css.OfNode("customers")} [data-column='email'] em");
        await page.Mouse.DblClickAsync((float)column.X, (float)column.Y);
        await ExpectEventsAsync(page, "click customers.email > double-click customers.email > click customers.email", oneWay);
        await page.ClickAsync("#clear-events");
        await page.WaitForTimeoutAsync(oneWay * 4 + 600);
        var note = await page.CenterAsync($"{Css.OfNode("orders")} [data-column='note'] span");
        await page.Mouse.ClickAsync((float)note.X, (float)note.Y);
        await ExpectEventsAsync(page, "click orders.note", oneWay);
        Assert.Empty(errors);
    }

    /// <summary>The network drops then comes back: the circuit resumes and the view stays usable, even cut in the middle of a gesture.</summary>
    // Skipped: the selector of the reconnection window does not suit Blazor 10 (see work-doc/TESTS-E2E-IGNORES.md).
    [Theory(Skip = "Reconnection selector incompatible with Blazor 10: work-doc/TESTS-E2E-IGNORES.md")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_view_survives_a_lost_connection(bool duringADrag)
    {
        await using var proxy = new DelayProxy(app.Url);
        var (page, _) = await OpenAsync(proxy);
        var from = await TitleAsync(page);
        if (duringADrag)
        {
            await page.Mouse.MoveAsync((float)from.X, (float)from.Y);
            await page.Mouse.DownAsync();
            await page.Mouse.MoveAsync((float)from.X + 40, (float)from.Y + 20, new MouseMoveOptions { Steps = 5 });
            await page.WaitForTimeoutAsync(400);
            Assert.Equal(1, await page.CountAsync(Orders + Css.Dragging));
        }

        proxy.Cut();
        var modal = page.Locator("#components-reconnect-modal");
        await modal.WaitForAsync(new LocatorWaitForOptions { Timeout = 20000 });
        // Released during the cut: the server does not know it yet.
        if (duringADrag) await page.Mouse.UpAsync();

        await page.WaitForTimeoutAsync(500);
        proxy.Restore();
        await page.UntilAsync(async () => !await modal.IsVisibleAsync(), "the circuit resumes", 60000);
        await page.WaitForTimeoutAsync(1500);

        // No gesture remains in progress: moving without a button moves nothing.
        await page.UntilAsync(async () => await page.CountAsync($"{Css.Node}{Css.Dragging}") == 0, "the interrupted gesture ends", 8000);
        var position = await page.NodePosAsync("orders");
        var viewport = await page.ViewportAsync();
        await page.Mouse.MoveAsync(400, 300, new MouseMoveOptions { Steps = 4 });
        await page.Mouse.MoveAsync(1270, 790, new MouseMoveOptions { Steps = 4 }); // at the edge: no automatic scrolling
        await page.WaitForTimeoutAsync(600);
        Assert.Equal(position, await page.NodePosAsync("orders"));
        Assert.Equal(viewport, await page.ViewportAsync());

        from = await TitleAsync(page);
        await page.DragAsync(from, (from.X + 50, from.Y + 25));
        await page.UntilAsync(async () => await page.NodePosAsync("orders") != position, "a new drag moves the node");
        await page.UntilAsync(async () => await page.CountAsync($"{Css.Node}{Css.Dragging}") == 0, "and ends");
    }

    /// <summary>The page closes during a gesture (automatic scrolling in progress): nothing comes up in the server log.</summary>
    [Fact]
    public async Task Closing_the_page_during_a_gesture_leaves_no_exception_on_the_server()
    {
        await using var proxy = new DelayProxy(app.Url);
        var (page, _) = await OpenAsync(proxy);
        var logged = app.ServerLog.Length;
        var from = await TitleAsync(page);
        await page.Mouse.MoveAsync((float)from.X, (float)from.Y);
        await page.Mouse.DownAsync();
        await page.Mouse.MoveAsync(1275, 790, new MouseMoveOptions { Steps = 10 });
        await page.WaitForTimeoutAsync(300);

        await page.CloseAsync(new PageCloseOptions { RunBeforeUnload = true });
        await Task.Delay(1500);
        proxy.Cut();
        await Task.Delay(1500);

        var log = app.ServerLog[logged..];
        Assert.DoesNotContain("JSDisconnectedException", log);
        Assert.DoesNotContain("Unhandled exception", log);
        Assert.DoesNotContain("fail:", log);
    }
}
