using System.Globalization;
using Microsoft.Playwright;

namespace Wpflow.Blazor.E2E;

public sealed class ServerHostileTests(ScenarioServerFixture app) : HostileTests(app), IClassFixture<ScenarioServerFixture>;

public sealed class WasmHostileTests(ScenarioWasmFixture app) : HostileTests(app), IClassFixture<ScenarioWasmFixture>;

/// <summary>Hostile integration conditions (ROADMAP-TESTS, batch 4), with real inputs.</summary>
public abstract class HostileTests(DemoFixture app) : PagesTest(app)
{
    private const string Left = "#left";

    private async Task<(IPage Page, List<string> Errors)> OpenAsync(string mode = "two", string extra = "",
        Action<BrowserNewContextOptions>? configure = null, string? css = null, string? url = null)
    {
        var edges = mode == "two" ? 2 : 1;
        var ready = css == null
            ? $"document.querySelectorAll('{Css.EdgePath}').length >= {edges}"
            : $"document.querySelectorAll('{Css.Node}').length >= 3";
        var page = await App.OpenAsync(query: $"?hostile={mode}{extra}", configure: configure, url: url, ready: ready,
            beforeLoad: css == null ? null : Inject(css));
        var errors = page.CollectErrors();
        return (page, errors);
    }

    /// <summary>A script that sets a style sheet before the first render.</summary>
    private static string Inject(string css) => $$"""
        document.addEventListener('DOMContentLoaded', () => {
            const style = document.createElement('style');
            style.id = 'hostile';
            style.textContent = {{System.Text.Json.JsonSerializer.Serialize(css)}};
            document.head.appendChild(style);
        });
        """;

    private static string Node(string id, string view = Left) => $"{view} [data-node-id='{id}']";

    private static string Handle(string id, string type, string view = Left) => $"{Node(id, view)} {Css.Handle}[data-type='{type}']";

    private static Task<string> TextAsync(IPage page, string id) => page.Locator("#" + id).InnerTextAsync();

    private static Task ExpectTextAsync(IPage page, string id, string expected) =>
        page.UntilAsync(async () => (await TextAsync(page, id)).Trim() == expected, $"#{id} vaut « {expected} »");

    /// <summary>The view as it is on screen: viewport, corner of the container and scale imposed by a parent.</summary>
    private sealed record Frame(double X, double Y, double Zoom, double Left, double Top, double Scale, double Width, double Height)
    {
        public (double X, double Y) ToClient(double flowX, double flowY) => (Left + (flowX * Zoom + X) * Scale, Top + (flowY * Zoom + Y) * Scale);

        public (double X, double Y) ToFlow(double clientX, double clientY) => (((clientX - Left) / Scale - X) / Zoom, ((clientY - Top) / Scale - Y) / Zoom);
    }

    private static async Task<Frame> FrameAsync(IPage page, string view = Left)
    {
        var values = await page.EvaluateAsync<double[]>("""
            view => {
                const root = document.querySelector(view + ' .wf-flow');
                const r = root.getBoundingClientRect();
                const style = root.querySelector('.wf-viewport').getAttribute('style');
                const t = /translate\((-?[\d.]+)px,\s*(-?[\d.]+)px\)\s*scale\((-?[\d.]+)\)/.exec(style);
                return [+t[1], +t[2], +t[3], r.left, r.top, r.width / root.offsetWidth, root.offsetWidth, root.offsetHeight];
            }
            """, view);
        return new Frame(values[0], values[1], values[2], values[3], values[4], values[5], values[6], values[7]);
    }

    private static async Task<(double X, double Y)> PosAsync(IPage page, string id, string view = Left)
    {
        var values = await page.EvaluateAsync<double[]>("""
            selector => {
                const t = /translate\((-?[\d.]+)px,\s*(-?[\d.]+)px\)/.exec(document.querySelector(selector).getAttribute('style'));
                return [+t[1], +t[2]];
            }
            """, Node(id, view));
        return (values[0], values[1]);
    }

    private static void Near((double X, double Y) expected, (double X, double Y) actual, double tolerance, string what) =>
        Assert.True(Math.Abs(expected.X - actual.X) <= tolerance && Math.Abs(expected.Y - actual.Y) <= tolerance,
            string.Create(CultureInfo.InvariantCulture, $"{what} : attendu ({expected.X:0.#}, {expected.Y:0.#}), obtenu ({actual.X:0.#}, {actual.Y:0.#})"));

    /// <summary>Each edge of the view leaves from the source handle of "a" and arrives at the target handle of "b".</summary>
    private static async Task AssertEdgeAttachedAsync(IPage page, string view = Left)
    {
        var detail = "";
        for (var i = 0; i < 40; i++)
        {
            var end = await page.EvaluateAsync<double[]>("""
                view => {
                    const path = document.querySelector(view + ' .wf-edge-path');
                    const m = path.getScreenCTM();
                    const a = path.getPointAtLength(0).matrixTransform(m);
                    const b = path.getPointAtLength(path.getTotalLength()).matrixTransform(m);
                    return [a.x, a.y, b.x, b.y];
                }
                """, view);
            var source = await page.CenterAsync(Handle("a", "source", view));
            var target = await page.CenterAsync(Handle("b", "target", view));
            // The path touches the edge of the handle (8 px wide, at the zoom of the view), not its center.
            var frame = await FrameAsync(page, view);
            var reach = 4 * frame.Zoom * frame.Scale + 3;
            if (Math.Abs(end[0] - source.X) < reach && Math.Abs(end[1] - source.Y) < reach &&
                Math.Abs(end[2] - target.X) < reach && Math.Abs(end[3] - target.Y) < reach) return;
            detail = string.Create(CultureInfo.InvariantCulture,
                $"edge ({end[0]:0},{end[1]:0})→({end[2]:0},{end[3]:0}), handles ({source.X:0},{source.Y:0})→({target.X:0},{target.Y:0})");
            await page.WaitForTimeoutAsync(100);
        }

        Assert.Fail("The edge is not attached to its handles: " + detail);
    }

    /// <summary>A point of the background of the view, far from the nodes, the controls and the minimap.</summary>
    private static async Task<(double X, double Y)> PanePointAsync(IPage page, string view = Left)
    {
        var box = await page.Locator($"{view} {Css.Flow}").BoundingBoxAsync();
        return (box!.X + box.Width * 0.12, box.Y + box.Height * 0.15);
    }

    /// <summary>What is under the two ends of a wire, and the viewport: to understand a missed connection.</summary>
    private static async Task<string> StateAsync(IPage page, string view, (double X, double Y) from, (double X, double Y) to) =>
        await page.EvaluateAsync<string>("""
            ([view, points]) => {
                const root = document.querySelector(view + ' .wf-flow');
                const r = root.getBoundingClientRect();
                const under = ([x, y]) => {
                    const e = document.elementFromPoint(x, y);
                    return `(${x.toFixed(0)},${y.toFixed(0)}) ${e?.closest('[data-node-id]')?.dataset.nodeId ?? ''} ${e?.getAttribute('class')}`;
                };
                return [root.querySelector('.wf-viewport').getAttribute('style'),
                    `vue ${r.left.toFixed(0)},${r.top.toFixed(0)} ${r.width.toFixed(0)}×${r.height.toFixed(0)}`, ...points.map(under),
                    `fil ${root.querySelector('.wf-connection-line')?.getAttribute('d') ?? 'aucun'}`].join(' | ');
            }
            """, new object[] { view, new[] { new[] { from.X, from.Y }, new[] { to.X, to.Y } } });

    /// <summary>All the gestures of a view hit their target: drop, click, drag, pan, wheel, connection.</summary>
    private static async Task AssertGesturesAimRightAsync(IPage page, string view = Left)
    {
        var side = view.TrimStart('#');

        // The drop first: nothing has yet pressed on the view since the layout change.
        var frame = await FrameAsync(page, view);
        var drop = await PanePointAsync(page, view);
        await page.DragAndDropAsync("#palette-item", view + $" {Css.Flow}", new PageDragAndDropOptions
        {
            TargetPosition = new TargetPosition { X = (float)(frame.Width * 0.12 * frame.Scale), Y = (float)(frame.Height * 0.15 * frame.Scale) }
        });
        await page.UntilAsync(async () => (await TextAsync(page, "drops")).Contains(';'), "drop received");
        frame = await FrameAsync(page, view);
        drop = await PanePointAsync(page, view);
        var parts = (await TextAsync(page, "drops")).Split(';').Select(p => double.Parse(p, CultureInfo.InvariantCulture)).ToArray();
        Near(frame.ToFlow(drop.X, drop.Y), (parts[0], parts[1]), 3, "drop position");

        var b = await page.CenterAsync(Node("b", view));
        await page.Mouse.ClickAsync((float)b.X, (float)b.Y);
        await ExpectTextAsync(page, "log", side + " click b");
        await page.WaitForTimeoutAsync(600); // the next click must not make a double-click

        frame = await FrameAsync(page, view);
        var before = await PosAsync(page, "b", view);
        b = await page.CenterAsync(Node("b", view));
        await page.DragAsync(b, (b.X + 80, b.Y + 40));
        await ExpectTextAsync(page, "log", side + " dragged b");
        await page.WaitForTimeoutAsync(300);
        var per = frame.Zoom * frame.Scale;
        Near((before.X + 80 / per, before.Y + 40 / per), await PosAsync(page, "b", view), 2, "dragging a node");
        await AssertEdgeAttachedAsync(page, view);

        var pane = await PanePointAsync(page, view);
        await page.DragAsync(pane, (pane.X + 40, pane.Y + 24));
        await page.WaitForTimeoutAsync(400);
        var panned = await FrameAsync(page, view);
        Near((frame.X + 40 / frame.Scale, frame.Y + 24 / frame.Scale), (panned.X, panned.Y), 2, "pan");

        var anchor = await page.CenterAsync(Node("a", view));
        var under = panned.ToFlow(anchor.X, anchor.Y);
        await page.Mouse.MoveAsync((float)anchor.X, (float)anchor.Y);
        await page.Mouse.WheelAsync(0, 120);
        await page.UntilAsync(async () => (await FrameAsync(page, view)).Zoom < panned.Zoom - 0.01, "the wheel zooms");
        await page.WaitForTimeoutAsync(300);
        Near(under, (await FrameAsync(page, view)).ToFlow(anchor.X, anchor.Y), 2, "the point under the mouse stays in place");

        var count = await page.CountAsync(view + $" {Css.Edge}");
        var source = await page.CenterAsync(Handle("a", "source", view));
        var target = await page.CenterAsync(Handle("c", "target", view));
        var seen = await StateAsync(page, view, source, target);
        await page.DragAsync(source, target);
        for (var i = 0; i < 100 && await page.CountAsync(view + $" {Css.Edge}") != count + 1; i++) await page.WaitForTimeoutAsync(50);
        var edges = await page.CountAsync(view + $" {Css.Edge}");
        if (edges != count + 1)
        {
            var now = await StateAsync(page, view, source, target);
            Assert.Fail($"No connection from a to c ({edges} edges); before the gesture: {seen}; after: {now}");
        }
    }

    /// <summary>The page changes after the measurement and the fitting, without the size of the graph changing.</summary>
    [Theory]
    [InlineData("page scrolled", """
        () => { document.querySelector('.graph').style.marginTop = '900px'; document.body.style.height = '2400px';
                scrollTo(0, 900); }
        """)]
    [InlineData("scrolling container", """
        () => { const g = document.querySelector('.graph'); g.style.height = '600px'; g.style.overflow = 'auto';
                for (const side of g.children) side.style.cssText = 'flex:1;height:600px;position:relative;margin-top:300px';
                g.scrollTop = 300; }
        """)]
    [InlineData("content inserted above", """
        () => { const bar = document.createElement('div'); bar.style.height = '130px';
                document.querySelector('.graph').before(bar); }
        """)]
    [InlineData("container moved sideways", """() => { document.querySelector('.graph').style.marginLeft = '37px'; }""")]
    [InlineData("parent scaled down (scale 0.6)", """
        () => { const g = document.querySelector('.graph'); g.style.transformOrigin = '0 0'; g.style.transform = 'scale(0.6)'; }
        """)]
    [InlineData("parent agrandi (scale 1,3)", """
        () => { const g = document.querySelector('.graph'); g.style.height = '560px'; // not narrower: "c" would stay at the edge, where the view scrolls by itself
                g.style.transformOrigin = '0 0'; g.style.transform = 'scale(1.3)'; }
        """)]
    public async Task Gestures_aim_right_after_the_page_changes(string condition, string script)
    {
        var (page, errors) = await OpenAsync();
        _ = condition;

        await page.EvaluateAsync(script);
        await page.WaitForTimeoutAsync(300);

        await AssertGesturesAimRightAsync(page);
        Assert.Empty(errors);
    }

    /// <summary>A parent scaled from the start: the measurement and the fitting take the real size of the graph into account.</summary>
    [Fact]
    public async Task A_scaled_parent_at_load_does_not_skew_measure_and_fit()
    {
        var (page, errors) = await OpenAsync(css: ".graph { transform: scale(0.6); transform-origin: 0 0; }");
        await page.WaitForTimeoutAsync(500);

        await AssertEdgeAttachedAsync(page);
        var frame = await FrameAsync(page);
        var nodes = new List<LocatorBoundingBoxResult>();
        foreach (var id in new[] { "a", "b", "c" }) nodes.Add((await page.Locator(Node(id)).BoundingBoxAsync())!);
        var (left, top) = frame.ToFlow(nodes.Min(n => n.X), nodes.Min(n => n.Y));
        var (right, bottom) = frame.ToFlow(nodes.Max(n => n.X + n.Width), nodes.Max(n => n.Y + n.Height));
        // The fitted content is at the center of the graph (layout size, before the scale of the parent).
        Near((frame.Width / 2, frame.Height / 2), (frame.X + (left + right) / 2 * frame.Zoom, frame.Y + (top + bottom) / 2 * frame.Zoom), 4, "content centered");

        await AssertGesturesAimRightAsync(page);
        Assert.Empty(errors);
    }

    /// <summary>The browser zoom changes the size of the page in CSS pixels and the density of the screen.</summary>
    [Theory]
    [InlineData(0.67f)]
    [InlineData(1.5f)]
    [InlineData(2f)]
    public async Task Gestures_aim_right_at_another_browser_zoom_or_pixel_density(float factor)
    {
        var (page, errors) = await OpenAsync(configure: o =>
        {
            o.DeviceScaleFactor = factor;
            o.ViewportSize = factor == 2f
                ? new ViewportSize { Width = 1280, Height = 800 }
                : new ViewportSize { Width = (int)(1280 / factor), Height = (int)(800 / factor) };
        });

        await AssertEdgeAttachedAsync(page);
        await AssertGesturesAimRightAsync(page);
        Assert.Empty(errors);
    }

    [Theory]
    [InlineData("hidden tab", ".graph { display: none; }")]
    [InlineData("conteneur invisible", ".graph { visibility: hidden; }")]
    [InlineData("conteneur de largeur nulle", ".graph > div { flex: none !important; width: 0; overflow: hidden; }")]
    public async Task A_view_shown_after_loading_hidden_is_measured_and_framed(string condition, string css)
    {
        var (page, errors) = await OpenAsync(css: css);
        _ = condition;
        await page.WaitForTimeoutAsync(500);

        await page.EvaluateAsync("() => document.getElementById('hostile').remove()");

        await page.UntilAsync(async () => await page.CountAsync(Css.EdgePath) == 2, "the edges are drawn");
        await page.WaitForTimeoutAsync(600);
        await AssertEdgeAttachedAsync(page);
        var root = (await page.Locator(Left + $" {Css.Flow}").BoundingBoxAsync())!;
        foreach (var id in new[] { "a", "b", "c" })
        {
            var box = (await page.Locator(Node(id)).BoundingBoxAsync())!;
            Assert.True(box.X >= root.X && box.Y >= root.Y && box.X + box.Width <= root.X + root.Width && box.Y + box.Height <= root.Y + root.Height,
                $"The node {id} is not fitted in the view: ({box.X:0},{box.Y:0}) {box.Width:0}×{box.Height:0}, zoom {(await FrameAsync(page)).Zoom}");
        }

        await AssertGesturesAimRightAsync(page);
        Assert.Empty(errors);
    }

    [Fact]
    public async Task A_view_hidden_then_shown_again_keeps_working()
    {
        var (page, errors) = await OpenAsync();
        var frame = await FrameAsync(page);

        await page.EvaluateAsync("() => document.querySelector('.graph').style.display = 'none'");
        await page.WaitForTimeoutAsync(600);
        await page.EvaluateAsync("() => document.querySelector('.graph').style.display = 'flex'");
        await page.WaitForTimeoutAsync(600);

        Assert.Equal(frame, await FrameAsync(page));
        await AssertEdgeAttachedAsync(page);
        await AssertGesturesAimRightAsync(page);
        Assert.Empty(errors);
    }

    [Fact]
    public async Task Two_views_on_a_page_are_independent()
    {
        var (page, errors) = await OpenAsync();

        // SVG markers and background patterns: distinct identifiers, otherwise a view borrows those of the other.
        var ids = await page.EvaluateAsync<string[]>("() => [...document.querySelectorAll('.graph [id] marker, .graph marker, .graph pattern')].map(e => e.id)");
        Assert.Equal(ids.Distinct().Count(), ids.Length);

        var rightFrame = await FrameAsync(page, "#right");
        var rightB = await PosAsync(page, "b", "#right");
        await AssertGesturesAimRightAsync(page);
        Assert.Equal(rightFrame, await FrameAsync(page, "#right"));
        Assert.Equal(rightB, await PosAsync(page, "b", "#right"));
        Assert.Equal(1, await page.CountAsync($"#right {Css.Edge}"));
        Assert.Equal(0, await page.CountAsync($"#right {Css.Node}[aria-selected='true']"));

        // Selection and keyboard: the key only concerns the view that has the focus.
        var c = await page.CenterAsync(Node("c"));
        await page.Mouse.ClickAsync((float)c.X, (float)c.Y);
        await page.WaitForTimeoutAsync(600);
        var other = await page.CenterAsync(Node("a", "#right"));
        await page.Mouse.ClickAsync((float)other.X, (float)other.Y);
        await page.WaitForTimeoutAsync(300);
        Assert.Equal(1, await page.CountAsync($"#left {Css.Node}[aria-selected='true']"));
        await page.Keyboard.PressAsync("Delete");
        await page.UntilAsync(async () => await page.CountAsync($"#right {Css.Node}") == 2, "the node on the right is deleted");
        Assert.Equal(3, await page.CountAsync($"#left {Css.Node}"));
        await page.Keyboard.PressAsync("Control+z");
        await page.WaitForTimeoutAsync(1000);

        await page.UntilAsync(async () => await page.CountAsync($"#right {Css.Node}") == 3, "undo on the right");
        Assert.Equal(3, await page.CountAsync($"#left {Css.Node}"));

        // Clipboard: what the right view copies is not pasted into the left one.
        await page.Mouse.ClickAsync((float)other.X, (float)other.Y);
        await page.WaitForTimeoutAsync(300);
        await page.Keyboard.PressAsync("Control+c");
        var leftPane = await PanePointAsync(page);
        await page.Mouse.ClickAsync((float)leftPane.X, (float)leftPane.Y);
        await page.WaitForTimeoutAsync(300);
        await page.Keyboard.PressAsync("Control+v");
        await page.WaitForTimeoutAsync(500);
        Assert.Equal(3, await page.CountAsync($"#left {Css.Node}"));
        Assert.Equal(3, await page.CountAsync($"#right {Css.Node}"));

        // A wire drawn in one view does not connect into the other.
        var leftEdges = await page.CountAsync($"#left {Css.Edge}");
        await page.DragAsync(await page.CenterAsync(Handle("a", "source")), await page.CenterAsync(Handle("c", "target", "#right")));
        await page.WaitForTimeoutAsync(500);
        Assert.Equal(leftEdges, await page.CountAsync($"#left {Css.Edge}"));
        Assert.Equal(1, await page.CountAsync($"#right {Css.Edge}"));
        Assert.Equal(0, await page.CountAsync(Css.ConnectionLine));
        Assert.Empty(errors);
    }

    /// <summary>The global styles of a CSS framework (Bootstrap, Tailwind, icon libraries) do not break the graph.</summary>
    [Fact]
    public async Task Aggressive_global_css_does_not_break_the_graph()
    {
        var (page, errors) = await OpenAsync();
        var handle = (await page.Locator(Handle("a", "source")).BoundingBoxAsync())!;
        var control = (await page.Locator(Left + $" {Css.Controls} button").First.BoundingBoxAsync())!;
        var minimap = (await page.Locator(Left + $" {Css.Minimap} svg").BoundingBoxAsync())!;

        await page.AddStyleTagAsync(new PageAddStyleTagOptions
        {
            Content = """
                *, *::before, *::after { box-sizing: border-box; }
                * { margin: 0; padding: 0; }
                img, svg, video, canvas { display: block; vertical-align: middle; max-width: 100%; height: auto; }
                svg { width: 16px; height: 16px; overflow: hidden; }
                path { fill: currentColor; stroke: none; }
                button { padding: 14px 24px; margin: 6px; font-size: 20px; line-height: 2; min-width: 80px; border: 3px solid red;
                         position: relative; top: 2px; }
                div { line-height: 1.8; }
                """
        });
        await page.WaitForTimeoutAsync(600);

        Assert.Equal(handle.Width, (await page.Locator(Handle("a", "source")).BoundingBoxAsync())!.Width, 1);
        var after = (await page.Locator(Left + $" {Css.Controls} button").First.BoundingBoxAsync())!;
        Assert.Equal((control.Width, control.Height), (after.Width, after.Height));
        var map = (await page.Locator(Left + $" {Css.Minimap} svg").BoundingBoxAsync())!;
        Assert.Equal((minimap.Width, minimap.Height), (map.Width, map.Height));
        var background = (await page.Locator(Left + $" {Css.Background}").BoundingBoxAsync())!;
        var root = (await page.Locator(Left + $" {Css.Flow}").BoundingBoxAsync())!;
        Assert.Equal((root.Width, root.Height), (background.Width, background.Height));

        // The edge is visible (neither hidden nor clipped) and can be clicked, and its path is not filled.
        var state = await page.EvaluateAsync<string[]>("""
            () => {
                const path = document.querySelector('#left .wf-edge-hit');
                const m = path.getScreenCTM();
                const p = path.getPointAtLength(path.getTotalLength() / 2).matrixTransform(m);
                const line = document.querySelector('#left .wf-edge-path');
                const svg = document.querySelector('#left .wf-edges');
                return [String(document.elementFromPoint(p.x, p.y)?.getAttribute('class')), getComputedStyle(line).fill,
                        getComputedStyle(line).stroke, String(svg.getBoundingClientRect().width > 0), getComputedStyle(svg).overflow];
            }
            """);
        Assert.Equal(Css.ClassName(Css.EdgeHit), state[0]);
        Assert.Equal("none", state[1]);
        Assert.NotEqual("none", state[2]);
        Assert.Equal("true", state[3]);
        Assert.Equal("visible", state[4]);

        await AssertGesturesAimRightAsync(page);
        Assert.Empty(errors);
    }

    private static async Task<int> WindowListenersAsync(ICDPSession cdp)
    {
        await cdp.SendAsync("HeapProfiler.collectGarbage");
        var window = await cdp.SendAsync("Runtime.evaluate", new Dictionary<string, object> { ["expression"] = "window" });
        var id = window!.Value.GetProperty("result").GetProperty("objectId").GetString()!;
        var listeners = await cdp.SendAsync("DOMDebugger.getEventListeners", new Dictionary<string, object> { ["objectId"] = id });
        return listeners!.Value.GetProperty("listeners").GetArrayLength();
    }

    private static async Task<double> MetricAsync(ICDPSession cdp, string name)
    {
        var metrics = await cdp.SendAsync("Performance.getMetrics");
        return metrics!.Value.GetProperty("metrics").EnumerateArray().First(m => m.GetProperty("name").GetString() == name)
            .GetProperty("value").GetDouble();
    }

    /// <summary>Fifty mounts and unmounts: JS listeners, DOM elements and .NET references are released.</summary>
    [Fact]
    public async Task Fifty_mounts_release_listeners_and_views()
    {
        var (page, errors) = await OpenAsync("mount");
        var cdp = await page.Context.NewCDPSessionAsync(page);
        await cdp.SendAsync("Performance.enable");

        // A first round trip: what is created only once (JS module) does not count.
        await ToggleAsync(false);
        await ToggleAsync(true);
        await ToggleAsync(false);
        var listeners = await WindowListenersAsync(cdp);
        var jsListeners = await MetricAsync(cdp, "JSEventListeners");
        var nodes = await MetricAsync(cdp, "Nodes");

        for (var i = 0; i < 25; i++)
        {
            await ToggleAsync(true);
            // A gesture in progress leaves states (timers, capture) to release as well.
            var b = await page.CenterAsync(Node("b"));
            await page.DragAsync(b, (b.X + 30, b.Y + 20), steps: 4);
            await ToggleAsync(false);
        }

        Assert.Equal(listeners, await WindowListenersAsync(cdp));
        await page.WaitForTimeoutAsync(500);
        await cdp.SendAsync("HeapProfiler.collectGarbage");
        Assert.InRange(await MetricAsync(cdp, "JSEventListeners"), 0, jsListeners + 5);
        Assert.InRange(await MetricAsync(cdp, "Nodes"), 0, nodes + 200);

        // The removed views are released; Blazor may keep the very last one (previous render tree).
        await page.ClickAsync("#count-alive");
        await page.UntilAsync(async () => (await TextAsync(page, "alive")).Contains('/'), "comptage", 15000);
        var counts = (await TextAsync(page, "alive")).Split('/').Select(int.Parse).ToArray();
        Assert.True(counts[1] >= 27, "mounted views: " + counts[1]);
        Assert.InRange(counts[0], 0, 1);
        Assert.Empty(errors);
        return;

        async Task ToggleAsync(bool shown)
        {
            await page.ClickAsync("#toggle");
            await page.UntilAsync(async () => await page.CountAsync(Css.EdgePath) == (shown ? 1 : 0),
                shown ? "the view is mounted and measured" : "the view is removed");
        }
    }

    /// <summary>An application exception during a gesture: the gesture ends and the view stays usable.</summary>
    [Theory]
    [InlineData("start", "drag")]
    [InlineData("end", "drag")]
    [InlineData("click", "click")]
    [InlineData("connexion", "connect")]
    public async Task A_throwing_handler_leaves_the_view_usable(string where, string gesture)
    {
        var (page, errors) = await OpenAsync("throw");
        await page.ClickAsync("#arm");
        await ExpectTextAsync(page, "arm", "exceptions armed");

        var b = await page.CenterAsync(Node("b"));
        switch (gesture)
        {
            case "drag":
                await page.DragAsync(b, (b.X + 60, b.Y + 30));
                break;
            case "click":
                await page.Mouse.ClickAsync((float)b.X, (float)b.Y);
                break;
            default:
                await page.DragAsync(await page.CenterAsync(Handle("b", "source")), await page.CenterAsync(Handle("c", "target")));
                break;
        }

        await page.UntilAsync(async () => (await TextAsync(page, "thrown") + string.Join(" ", errors)).Contains(where) || errors.Count > 0,
            "the exception is raised");
        await page.WaitForTimeoutAsync(700);
        await page.ClickAsync("#arm");
        await ExpectTextAsync(page, "arm", "arm the exceptions");

        // The gesture is over: a movement without a button no longer moves anything and no wire follows the mouse.
        var position = await PosAsync(page, "b");
        var frame = await FrameAsync(page);
        await page.Mouse.MoveAsync(300, 300);
        await page.Mouse.MoveAsync(500, 450, new MouseMoveOptions { Steps = 5 });
        await page.WaitForTimeoutAsync(400);
        Assert.Equal(position, await PosAsync(page, "b"));
        Assert.Equal(frame, await FrameAsync(page));
        Assert.Equal(0, await page.CountAsync(Css.ConnectionLine));
        Assert.Equal(0, await page.CountAsync($"{Css.Node}{Css.Dragging}"));

        await AssertGesturesAimRightAsync(page);
    }

    /// <summary>
    ///     On a loaded page, the next frame is late: the release arrives before the last movement has been sent.
    ///     The gesture must end where the mouse was released.
    /// </summary>
    [Theory]
    [InlineData("node")]
    [InlineData("connexion")]
    [InlineData("background")]
    public async Task A_release_before_the_next_frame_ends_where_the_mouse_is(string gesture)
    {
        var (page, errors) = await OpenAsync();
        await page.EvaluateAsync("() => { window.requestAnimationFrame = callback => setTimeout(() => callback(performance.now()), 2000); }");
        var frame = await FrameAsync(page);
        var position = await PosAsync(page, "b");
        var edges = await page.CountAsync($"#left {Css.Edge}");

        switch (gesture)
        {
            case "node":
                var b = await page.CenterAsync(Node("b"));
                await page.DragAsync(b, (b.X + 80, b.Y + 40));
                await page.UntilAsync(async () => (await TextAsync(page, "log")).Contains("dragged b"), "end of the drag");
                Near((position.X + 80 / frame.Zoom, position.Y + 40 / frame.Zoom), await PosAsync(page, "b"), 2, "the node ends under the mouse");
                break;
            case "connexion":
                await page.DragAsync(await page.CenterAsync(Handle("b", "source")), await page.CenterAsync(Handle("c", "target")));
                await page.UntilAsync(async () => await page.CountAsync($"#left {Css.Edge}") == edges + 1, "the connection is made");
                break;
            default:
                var pane = await PanePointAsync(page);
                await page.DragAsync(pane, (pane.X + 40, pane.Y + 24));
                await page.WaitForTimeoutAsync(600);
                var panned = await FrameAsync(page);
                Near((frame.X + 40, frame.Y + 24), (panned.X, panned.Y), 2, "the view ends under the mouse");
                break;
        }

        Assert.Empty(errors);
    }

    /// <summary>The decimal comma does not pass into the styles, the paths or the SVG attributes.</summary>
    [Fact]
    public async Task A_french_culture_keeps_styles_and_paths_valid()
    {
        var (page, errors) = await OpenAsync(configure: o => o.Locale = "fr-FR");

        Assert.Equal("1,5", await page.Locator("#culture").InnerTextAsync());
        await AssertGesturesAimRightAsync(page);
        var invalid = await page.EvaluateAsync<string[]>("""
            () => {
                const bad = [];
                // The browser discards a declaration it does not understand: each declaration written must have been understood.
                for (const e of document.querySelectorAll('.wf-flow [style]')) {
                    for (const declaration of e.getAttribute('style').split(';')) {
                        const at = declaration.indexOf(':');
                        if (at < 0) continue;
                        const name = declaration.slice(0, at).trim(), value = declaration.slice(at + 1).trim();
                        if (value && !name.startsWith('--') && !CSS.supports(name, value)) bad.push(declaration);
                    }
                }
                for (const e of document.querySelectorAll('.wf-flow svg, .wf-flow svg *'))
                    for (const name of ['x', 'y', 'width', 'height', 'r', 'cx', 'cy', 'rx', 'stroke-width', 'markerWidth', 'markerHeight'])
                        if (e.getAttribute(name)?.includes(',')) bad.push(name + '=' + e.getAttribute(name));
                // In a path, the comma only separates two numbers: three numbers in a row betray a decimal.
                for (const path of document.querySelectorAll('.wf-flow path[d]'))
                    if (/\d,\d+,\d/.test(path.getAttribute('d'))) bad.push('d=' + path.getAttribute('d'));
                return bad;
            }
            """);
        Assert.Empty(invalid);
        await AssertEdgeAttachedAsync(page);
        Assert.Empty(errors);
    }
}
