using Microsoft.Playwright;

namespace Wpflow.Blazor.E2E;

/// <summary>End-to-end gestures in a real browser: JS bridge, measurement, pointer, wheel, keyboard, touch, export.</summary>
public abstract class BrowserTests(DemoFixture demo) : PagesTest(demo)
{
    private static async Task<(double X, double Y)> HandleAsync(IPage page, string node, string kind) =>
        await page.CenterAsync($"[data-node-id='{node}'] {Css.Handle}[data-type='{kind}']");

    [Fact]
    public async Task The_demo_measures_its_nodes_and_draws_the_edges()
    {
        var page = await App.OpenAsync();

        Assert.Equal(7, await page.CountAsync(Css.Node));
        Assert.Equal(5, await page.CountAsync(Css.EdgePath));
        // the handles are measured: the edges end at the edge of the nodes, not at the top-left corner of the container
        var d = await page.Locator(Css.EdgePath).First.GetAttributeAsync("d");
        Assert.DoesNotContain("M0,0", d);
        Assert.Empty((await page.QuerySelectorAllAsync(Css.MinimapNode)).Skip(7));
    }

    [Fact]
    public async Task Double_clicking_a_node_reaches_the_node_and_does_not_zoom()
    {
        var page = await App.OpenAsync();
        var zoom = (await page.ViewportAsync()).Zoom;
        var centre = await page.CenterAsync(Css.OfNode("2"));

        await page.Mouse.DblClickAsync((float)centre.X, (float)centre.Y);

        await page.UntilAsync(async () => await page.Locator(".demo-double").InnerTextAsync() == "double-click on 2", "the node received the double-click");
        await page.WaitForTimeoutAsync(400); // the zoom of the background would be animated over 200 ms
        Assert.Equal(zoom, (await page.ViewportAsync()).Zoom);
    }

    [Fact]
    public async Task The_data_attributes_of_the_clicked_element_reach_the_node_event()
    {
        var page = await App.OpenAsync();
        // a "column" with a child: the attribute is read on a parent of the element actually clicked
        await page.EvaluateAsync("""
            node => {
                const row = document.createElement('div');
                row.dataset.column = 'client_id';
                row.innerHTML = '<span id="cell">cellule</span>';
                document.querySelector(node).appendChild(row);
            }
            """, Css.OfNode("2"));
        var cell = await page.CenterAsync("#cell");

        await page.Mouse.DblClickAsync((float)cell.X, (float)cell.Y);

        await page.UntilAsync(async () => await page.Locator(".demo-double").InnerTextAsync() == "double-click on 2 (client_id)", "the column is identified");
    }

    [Fact]
    public async Task Double_clicking_an_edge_does_not_zoom()
    {
        var page = await App.OpenAsync();
        var zoom = (await page.ViewportAsync()).Zoom;
        // a point of the path itself (the center of the rectangle of a curve can be off to the side)
        var point = await page.EvaluateAsync<double[]>("""
            () => {
                const path = document.querySelector('.wf-edge-hit');
                const p = path.getPointAtLength(path.getTotalLength() / 2).matrixTransform(path.getScreenCTM());
                return [p.x, p.y];
            }
            """);

        await page.Mouse.DblClickAsync((float)point[0], (float)point[1]);

        await page.WaitForTimeoutAsync(500);
        Assert.Equal(zoom, (await page.ViewportAsync()).Zoom);
    }

    [Fact]
    public async Task A_drag_released_outside_the_view_still_ends_the_gesture()
    {
        var page = await App.OpenAsync();
        var before = await page.NodePosAsync("2");
        var from = await page.CenterAsync(Css.OfNode("2"));

        await page.Mouse.MoveAsync((float)from.X, (float)from.Y);
        await page.Mouse.DownAsync();
        await page.Mouse.MoveAsync(-50, -50); // leaves in a single jump
        await page.UntilAsync(async () => await page.NodePosAsync("2") != before, "the node followed");
        await page.Mouse.UpAsync();
        await page.WaitForTimeoutAsync(300);
        var after = await page.NodePosAsync("2");

        await page.Mouse.MoveAsync(640, 400);
        await page.WaitForTimeoutAsync(300);
        Assert.Equal(after, await page.NodePosAsync("2")); // the gesture is indeed over
    }

    [Fact]
    public async Task Dragging_a_node_moves_it_and_undo_brings_it_back()
    {
        var page = await App.OpenAsync();
        var before = await page.NodePosAsync("2");
        var from = await page.CenterAsync(Css.OfNode("2"));

        await page.DragAsync(from, (from.X + 120, from.Y + 60));
        await page.UntilAsync(async () => await page.NodePosAsync("2") != before, "the node moved");
        var after = await page.NodePosAsync("2");
        var zoom = (await page.ViewportAsync()).Zoom;
        Assert.Equal(before.X + 120 / zoom, after.X, 0);
        Assert.Equal(before.Y + 60 / zoom, after.Y, 0);

        await page.Keyboard.PressAsync("Control+z");
        await page.UntilAsync(async () => await page.NodePosAsync("2") == before, "undo puts the node back in place");
    }

    [Fact]
    public async Task Dragging_from_a_handle_to_another_handle_creates_an_edge()
    {
        var page = await App.OpenAsync();
        var edges = await page.CountAsync(Css.EdgePath);

        await page.DragAsync(await HandleAsync(page, "1", "source"), await HandleAsync(page, "4", "target"), steps: 25);

        await page.UntilAsync(async () => await page.CountAsync(Css.EdgePath) == edges + 1, "one more edge");
    }

    [Fact]
    public async Task The_wheel_zooms_around_the_cursor_and_the_pane_pans()
    {
        var page = await App.OpenAsync();
        var start = await page.ViewportAsync();

        await page.Mouse.MoveAsync(640, 400);
        await page.Mouse.WheelAsync(0, -300);
        await page.UntilAsync(async () => (await page.ViewportAsync()).Zoom > start.Zoom, "the zoom increases");

        var zoomed = await page.ViewportAsync();
        await page.DragAsync((100, 500), (160, 540));
        await page.UntilAsync(async () => (await page.ViewportAsync()).X > zoomed.X + 50, "the view scrolled");
        var panned = await page.ViewportAsync();
        Assert.Equal(zoomed.X + 60, panned.X, 0);
        Assert.Equal(zoomed.Y + 40, panned.Y, 0);
    }

    [Fact]
    public async Task A_slider_inside_a_node_keeps_its_behaviour_and_does_not_drag_the_node()
    {
        var page = await App.OpenAsync();
        var node = await page.NodePosAsync("s");
        var slider = page.Locator($"{Css.OfNode("s")} input[type=range]");
        var value = await slider.InputValueAsync();
        var box = (await slider.BoundingBoxAsync())!;

        await page.DragAsync((box.X + box.Width * 0.5, box.Y + box.Height / 2), (box.X + box.Width * 0.9, box.Y + box.Height / 2));

        await page.UntilAsync(async () => await slider.InputValueAsync() != value, "the slider changed");
        Assert.Equal(node, await page.NodePosAsync("s"));
    }

    [Fact]
    public async Task A_drag_handle_restricts_dragging_to_the_handle()
    {
        var page = await App.OpenAsync();
        var before = await page.NodePosAsync("g");

        var body = await page.CenterAsync($"{Css.OfNode("g")} .body");
        await page.DragAsync(body, (body.X + 80, body.Y + 80));
        await page.WaitForTimeoutAsync(300);
        Assert.Equal(before, await page.NodePosAsync("g")); // the body does not move it

        var grip = await page.CenterAsync($"{Css.OfNode("g")} .grip");
        await page.DragAsync(grip, (grip.X + 80, grip.Y + 80));
        await page.UntilAsync(async () => await page.NodePosAsync("g") != before, "the handle moves the node");
    }

    [Fact]
    public async Task Selecting_resizing_and_rotating_work_with_the_pointer()
    {
        var page = await App.OpenAsync();
        var node = page.Locator(Css.OfNode("r"));

        var centre = await page.CenterAsync(Css.OfNode("r"));
        await page.Mouse.ClickAsync((float)centre.X, (float)centre.Y);
        await page.UntilAsync(async () => await page.CountAsync($"{Css.OfNode("r")} {Css.Resize}") == 8, "the handles appear");

        var before = (await node.BoundingBoxAsync())!;
        var corner = await page.CenterAsync($"{Css.OfNode("r")} {Css.ResizeBottomright}");
        await page.DragAsync(corner, (corner.X + 60, corner.Y + 40));
        await page.UntilAsync(async () => (await node.BoundingBoxAsync())!.Width > before.Width + 20, "the node widens");

        var rotator = await page.CenterAsync($"{Css.OfNode("r")} {Css.Rotator}");
        var box = (await node.BoundingBoxAsync())!;
        await page.DragAsync(rotator, (box.X + box.Width + 100, box.Y + box.Height / 2));
        await page.UntilAsync(async () => (await node.GetAttributeAsync("style"))!.Contains("rotate("), "the node rotates");
    }

    [Fact]
    public async Task Keyboard_select_all_arrows_and_delete()
    {
        var page = await App.OpenAsync();
        await page.Mouse.ClickAsync(60, 700); // background: gives the focus to the graph

        await page.Keyboard.PressAsync("Control+a");
        await page.UntilAsync(async () => await page.CountAsync($"{Css.Node}{Css.Selected}") == 7, "everything is selected");

        var before = await page.NodePosAsync("2");
        await page.Keyboard.PressAsync("ArrowRight");
        await page.UntilAsync(async () => (await page.NodePosAsync("2")).X == before.X + 5, "the arrows move by 5 px");

        await page.Keyboard.PressAsync("Delete");
        await page.UntilAsync(async () => await page.CountAsync(Css.Node) == 0, "everything is deleted");
        Assert.Equal(0, await page.CountAsync(Css.EdgePath));
    }

    [Fact]
    public async Task Shift_drag_draws_a_selection_box()
    {
        var page = await App.OpenAsync();
        var a = await page.CenterAsync(Css.OfNode("2"));
        var b = await page.CenterAsync(Css.OfNode("3"));

        await page.Keyboard.DownAsync("Shift");
        await page.DragAsync((Math.Min(a.X, b.X) - 150, a.Y - 80), (Math.Max(a.X, b.X) + 150, a.Y + 80));
        await page.Keyboard.UpAsync("Shift");

        await page.UntilAsync(async () => await page.CountAsync($"{Css.Node}{Css.Selected}") >= 2, "the rectangle selects the nodes");
        Assert.Contains(Css.ClassName(Css.Selected), await page.Locator(Css.OfNode("2")).GetAttributeAsync("class"));
        Assert.DoesNotContain(Css.ClassName(Css.Selected), await page.Locator(Css.OfNode("4")).GetAttributeAsync("class"));
    }

    [Fact]
    public async Task Dragging_near_the_edge_scrolls_the_view_automatically()
    {
        var page = await App.OpenAsync();
        var start = await page.ViewportAsync();
        var from = await page.CenterAsync(Css.OfNode("3"));

        // the cursor stays still near the right edge: only the automatic scrolling moves the view
        await page.DragAsync(from, (1272, from.Y), steps: 15, pauseMs: 800);

        Assert.True((await page.ViewportAsync()).X < start.X - 20, "the view scrolled to the right");
    }

    [Fact]
    public async Task A_two_finger_pinch_zooms()
    {
        var page = await App.OpenAsync(touch: true);
        var start = (await page.ViewportAsync()).Zoom;
        var cdp = await page.Context.NewCDPSessionAsync(page);

        await Touch("touchStart", Points(60));
        for (var spread = 70; spread <= 200; spread += 10)
        {
            await Touch("touchMove", Points(spread));
            await page.WaitForTimeoutAsync(30);
        }

        await Touch("touchEnd", []);

        await page.UntilAsync(async () => (await page.ViewportAsync()).Zoom > start * 1.1, "the pinch zooms");
        return;

        object[] Points(double spread) =>
        [
            new { x = 640 - spread, y = 400, id = 1 },
            new { x = 640 + spread, y = 400, id = 2 }
        ];

        async Task Touch(string type, object[] points) =>
            await cdp.SendAsync("Input.dispatchTouchEvent", new Dictionary<string, object> { ["type"] = type, ["touchPoints"] = points });
    }

    // The browser raises one "pointermove" per finger, both before the next frame. They are dispatched here from one script,
    // as a phone does: the DevTools touch events above send the fingers one at a time.
    private const string Fingers = """
        async () => {
            const root = document.querySelector('.wf-flow'), layer = root.querySelector('.wf-viewport');
            const pattern = root.querySelector('.wf-background > pattern'), map = document.querySelector('.wf-minimap svg');
            const r = root.getBoundingClientRect(), cx = r.left + r.width / 2, cy = r.top + r.height / 2;
            const read = () => {
                const m = /translate\(\s*(-?[\d.]+)px(?:,\s*(-?[\d.]+)px)?\) scale\((-?[\d.]+)\)/.exec(layer.style.transform);
                return { x: +m[1], y: +(m[2] ?? 0), zoom: +m[3] };
            };
            const frame = () => new Promise(done => requestAnimationFrame(() => setTimeout(done)));
            const wait = ms => new Promise(done => setTimeout(done, ms));
            const finger = (type, id, spread) => root.dispatchEvent(new PointerEvent(type, {
                pointerId: id, pointerType: 'touch', isPrimary: id === 101, bubbles: true, cancelable: true,
                button: type === 'pointermove' ? -1 : 0, buttons: type === 'pointerup' ? 0 : 1,
                clientX: cx + (id === 101 ? -spread : spread), clientY: cy + (id === 101 ? -spread : spread) / 2
            }));
            const both = async (type, spread) => { finger(type, 101, spread); finger(type, 102, spread); await frame(); await frame(); };

            await both('pointerdown', 200);
            await wait(100);
            const start = read(), mapBefore = map.getAttribute('viewBox') + map.querySelector('path').getAttribute('d');
            const mapNow = () => map.getAttribute('viewBox') + map.querySelector('path').getAttribute('d');
            // How far the flow point that was under the middle of the fingers got from it.
            const fx = (r.width / 2 - start.x) / start.zoom, fy = (r.height / 2 - start.y) / start.zoom;
            const off = v => Math.max(Math.abs(v.x + fx * v.zoom - r.width / 2), Math.abs(v.y + fy * v.zoom - r.height / 2));
            let worst = 0;
            for (let spread = 190; spread >= 140; spread -= 10) { await both('pointermove', spread); worst = Math.max(worst, off(read())); }
            const moving = {
                zoom: read().zoom / start.zoom, viewSilent: mapNow() === mapBefore,
                background: pattern.hasAttribute('patternTransform')
            };
            await wait(600); // the fingers pause: the view is told, and draws the minimap and the background again
            const paused = {
                told: mapNow() !== mapBefore,
                background: pattern.hasAttribute('patternTransform'), off: off(read())
            };
            for (let spread = 130; spread >= 30; spread -= 10) await both('pointermove', spread); // past MinZoom
            const held = [];
            for (let i = 0; i < 8; i++) { await both('pointermove', i % 2 ? 30 : 31); held.push(read().zoom); }
            await both('pointerup', 30);
            await wait(600);
            const end = read();
            return [worst, moving.zoom, +moving.viewSilent, +moving.background,
                +paused.told, +!paused.background, paused.off,
                Math.max(...held) - Math.min(...held), end.zoom, off(end), +!pattern.hasAttribute('patternTransform'),
                Number(pattern.getAttribute('width')) / end.zoom];
        }
        """;

    [Fact]
    public async Task A_pinch_is_followed_by_the_script_and_told_to_the_view_when_it_pauses_or_ends()
    {
        var page = await App.OpenAsync(touch: true);
        var errors = page.CollectErrors();

        var r = await page.EvaluateAsync<double[]>(Fingers);

        Assert.InRange(r[0], 0, 0.5); // pixels: the point between the fingers stays there
        Assert.InRange(r[1], 0.69, 0.71); // 140 / 200 of the starting distance
        Assert.Equal([1d, 1d], r[2..4]); // while moving: nothing asked of the view, the background moved by the script
        Assert.Equal([1d, 1d], r[4..6]); // paused: the view has drawn it, and the background itself
        Assert.InRange(r[6], 0, 0.5);
        Assert.InRange(r[7], 0, 0.0005); // against MinZoom, still fingers leave the zoom alone
        Assert.Equal(0.5, r[8], 3);
        Assert.InRange(r[9], 0, 1);
        Assert.Equal(1, r[10]);
        Assert.InRange(r[11], 19.9, 20.1); // the background is drawn for the final zoom

        // The view works from where the pinch left it.
        var end = await page.ViewportAsync();
        await page.GetByLabel("Zoom in").ClickAsync();
        await page.UntilAsync(async () => (await page.ViewportAsync()).Zoom > end.Zoom, "zoom in after the pinch");
        Assert.Empty(errors);
    }

    [Fact]
    public async Task The_dark_theme_and_the_controls_work()
    {
        var page = await App.OpenAsync();

        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Sombre" }).ClickAsync();
        await page.UntilAsync(async () => (await page.Locator(Css.Flow).GetAttributeAsync("class"))!.Contains(Css.ClassName(Css.Dark)), "dark theme");

        var start = (await page.ViewportAsync()).Zoom;
        await page.GetByLabel("Zoom in").ClickAsync();
        await page.UntilAsync(async () => (await page.ViewportAsync()).Zoom > start, "zoom in");

        await page.GetByLabel("Lock").ClickAsync();
        var before = await page.NodePosAsync("2");
        var from = await page.CenterAsync(Css.OfNode("2"));
        await page.DragAsync(from, (from.X + 100, from.Y + 100));
        await page.WaitForTimeoutAsync(300);
        Assert.Equal(before, await page.NodePosAsync("2")); // locked
    }

    // Skipped: after the download, closing the context stops the Playwright driver (see work-doc/TESTS-E2E-IGNORES.md).
    [Fact(Skip = "Crashes the Playwright 1.49 driver with Edge: work-doc/TESTS-E2E-IGNORES.md")]
    public async Task The_png_export_downloads_a_real_image()
    {
        var page = await App.OpenAsync();

        var download = await page.RunAndWaitForDownloadAsync(() => page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "PNG" }).ClickAsync());

        Assert.Equal("graphe.png", download.SuggestedFilename);
        var path = await download.PathAsync();
        var bytes = await File.ReadAllBytesAsync(path!);
        Assert.True(bytes.Length > 8000, "image of " + bytes.Length + " bytes"); // the actual render, not an empty frame
        if (Environment.GetEnvironmentVariable("WPFLOW_E2E_OUT") is { Length: > 0 } copy) File.Copy(path!, copy, true);
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, bytes[..4]); // signature PNG
    }

    [Fact]
    public async Task Minimap_click_recentres_the_view()
    {
        var page = await App.OpenAsync();
        var start = await page.ViewportAsync();
        var box = (await page.Locator($"{Css.Minimap} svg").BoundingBoxAsync())!;

        await page.Mouse.ClickAsync((float)(box.X + 10), (float)(box.Y + 10)); // top-left corner of the minimap

        await page.UntilAsync(async () => (await page.ViewportAsync()).X != start.X, "the view re-centered");
    }
}

/// <summary>The same gestures with Blazor Server.</summary>
public sealed class ServerBrowserTests(ServerFixture demo) : BrowserTests(demo), IClassFixture<ServerFixture>;

/// <summary>The same gestures with Blazor WebAssembly.</summary>
public sealed class WasmBrowserTests(WasmFixture demo) : BrowserTests(demo), IClassFixture<WasmFixture>;
