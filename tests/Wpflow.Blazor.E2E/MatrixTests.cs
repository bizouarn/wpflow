using Microsoft.Playwright;
using Scenarios;

namespace Wpflow.Blazor.E2E;

// The matrix is by far the longest suite: each host plays it in two halves, which run in parallel.
public sealed class ServerMatrixTests1(ScenarioServerFixture app) : MatrixTests(app), IClassFixture<ScenarioServerFixture>
{
    [Theory]
    [MemberData(nameof(Gestures), 0)]
    public Task A_gesture_raises_exactly_its_events(string name) => PlayAsync(name);
}

public sealed class ServerMatrixTests2(ScenarioServerFixture app) : MatrixTests(app), IClassFixture<ScenarioServerFixture>
{
    [Theory]
    [MemberData(nameof(Gestures), 1)]
    public Task A_gesture_raises_exactly_its_events(string name) => PlayAsync(name);
}

public sealed class WasmMatrixTests1(ScenarioWasmFixture app) : MatrixTests(app), IClassFixture<ScenarioWasmFixture>
{
    [Theory]
    [MemberData(nameof(Gestures), 0)]
    public Task A_gesture_raises_exactly_its_events(string name) => PlayAsync(name);
}

public sealed class WasmMatrixTests2(ScenarioWasmFixture app) : MatrixTests(app), IClassFixture<ScenarioWasmFixture>
{
    [Theory]
    [MemberData(nameof(Gestures), 1)]
    public Task A_gesture_raises_exactly_its_events(string name) => PlayAsync(name);
}

/// <summary>
///     The matrix of events and gestures (<see cref="GestureMatrix" />) with real browser inputs: each
///     gesture must raise exactly the expected sequence, the same as in WPF, and leave no gesture in progress.
/// </summary>
public abstract class MatrixTests(DemoFixture app)
{
    private const int Shards = 2;

    /// <summary>The part <paramref name="shard" /> of the gestures: one in <see cref="Shards" />, none is forgotten.</summary>
    public static TheoryData<string> Gestures(int shard)
    {
        var data = new TheoryData<string>();
        foreach (var gesture in GestureMatrix.All.Where((_, i) => i % Shards == shard)) data.Add(gesture.Name);
        return data;
    }

    protected async Task PlayAsync(string name)
    {
        var gesture = GestureMatrix.Named(name);
        var page = await app.OpenAsync(query: "?matrix=" + name);
        var errors = page.CollectErrors();
        try
        {
            await page.WaitForTimeoutAsync(700); // loading, measurements and fitting
            var player = new Player(page);
            var play = player.Plays(name);
            await play.Prepare();
            await page.WaitForTimeoutAsync(650); // no double-click with the preparation
            // On a loaded machine, the events of the preparation may arrive late: they must not be
            // counted in the gesture.
            var settled = await player.QuietJournalAsync();

            var whole = name.StartsWith("lifecycle."); // these gestures check the log since the opening
            var before = whole ? 0 : settled;
            await play.Act();
            await page.WaitForTimeoutAsync(700);
            var got = gesture.Reduce((await player.JournalAsync()).Skip(before).ToList());
            var expected = gesture.ExpectedFor(blazor: true);
            Assert.True(got.SequenceEqual(expected),
                $"{name}: expected [{string.Join(" > ", expected)}], received [{string.Join(" > ", got)}]");

            if (name == "selection.click-one") Assert.Equal(2, await page.CountAsync($"{Css.Node}{Css.Selected}"));
            // zoomStep at 10: a notch on the minimap zooms like a notch on the surface.
            if (name == "minimap.wheel")
                Assert.Equal(Wpflow.Core.ViewportMath.WheelZoomFactor(Player.Notch), await player.ZoomAsync(), 3);
            await player.AssertNothingInProgressAsync();
            Assert.Empty(errors);
        }
        finally
        {
            await page.Context.CloseAsync();
        }
    }

    private sealed record Play(Func<Task> Act, Func<Task> Prepare);

    private sealed class Player(IPage page)
    {
        private IMouse Mouse => page.Mouse;

        public async Task<IReadOnlyList<string>> JournalAsync() =>
            (await page.Locator("#journal").TextContentAsync() ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries);

        /// <summary>The length of the log, once it has not changed for 400 ms (5 s at most).</summary>
        public async Task<int> QuietJournalAsync()
        {
            var count = (await JournalAsync()).Count;
            for (var i = 0; i < 12; i++)
            {
                await page.WaitForTimeoutAsync(400);
                var next = (await JournalAsync()).Count;
                if (next == count) break;
                count = next;
            }

            return count;
        }

        /// <summary>
        ///     The <c>deltaY</c> of a wheel notch upwards: measured in Chrome under Windows with a real
        ///     <c>WM_MOUSEWHEEL</c> of ±120 (3 lines per notch, 100% scale).
        /// </summary>
        public const int Notch = -100;

        public Task<double> ZoomAsync() => page.EvaluateAsync<double>(
            $"() => new DOMMatrix(getComputedStyle(document.querySelector('{Css.Viewport}')).transform).a");

        /// <summary>Mouse released, moving it must no longer move anything.</summary>
        public async Task AssertNothingInProgressAsync()
        {
            const string state = $"() => [document.querySelector('{Css.Viewport}')?.getAttribute('style'), " +
                                 $"...[...document.querySelectorAll('{Css.Node}')].map(n => n.getAttribute('style'))].join(';')";
            await Move(await Blank());
            await page.WaitForTimeoutAsync(300);
            var before = await page.EvaluateAsync<string>(state);
            var blank = await Blank();
            await Move((blank.X + 60, blank.Y + 40));
            await page.WaitForTimeoutAsync(300);
            Assert.Equal(before, await page.EvaluateAsync<string>(state));
            Assert.Equal(0, await page.CountAsync(Css.SelectionBox));
        }

        // ---------------- the targeted points ----------------

        private async Task<(double X, double Y)> Flow(double x, double y)
        {
            var box = await page.Locator(".graph").BoundingBoxAsync() ?? throw new InvalidOperationException(".graph");
            return (box.X + 60 + x, box.Y + 60 + y);
        }

        private Task<(double X, double Y)> Blank() => Flow(270, 450);

        private Task<(double X, double Y)> At(string selector) => page.CenterAsync(selector);

        private static string NodeSelector(string node) => $"[data-node-id='{node}']";

        // On the title of the tables; the two other nodes are targeted at their upper quarter, far from their handles.
        private async Task<(double X, double Y)> Title(string node)
        {
            if (node is not ("box" or "grip")) return await At(NodeSelector(node) + " .title");
            var box = await page.Locator(NodeSelector(node)).BoundingBoxAsync() ?? throw new InvalidOperationException(node);
            return (box.X + box.Width / 4, box.Y + box.Height / 4);
        }

        private Task<(double X, double Y)> Handle(string table, string column, string type) =>
            At($"{NodeSelector(table)} [data-column='{column}'] {Css.Handle}[data-type='{type}']");

        private Task<(double X, double Y)> NodeHandle(string node) => At(NodeSelector(node) + $" {Css.Handle}");

        private Task<(double X, double Y)> From() => Handle("customers", "id", "source");

        private Task<(double X, double Y)> Into() => Handle("lines", "id", "target");

        /// <summary>
        ///     A point of the path of the relation <c>r-lines</c> (the second one): at a fraction of its length, or, in pixels, after
        ///     its start (positive) or before its arrival (negative).
        /// </summary>
        private async Task<(double X, double Y)> OnEdge(double fraction = 0.3, double pixels = 0)
        {
            var p = await page.EvaluateAsync<double[]>("""
                ([fraction, pixels]) => {
                    const path = document.querySelectorAll('.wf-edge-hit')[1];
                    const length = path.getTotalLength();
                    const at = pixels > 0 ? pixels : pixels < 0 ? length + pixels : length * fraction;
                    const p = path.getPointAtLength(at).matrixTransform(path.getScreenCTM());
                    return [p.x, p.y];
                }
                """, new object[] { fraction, pixels });
            return (p[0], p[1]);
        }

        // ---------------- the basic actions ----------------

        private Task Move((double X, double Y) p, int steps = 1) =>
            Mouse.MoveAsync((float)p.X, (float)p.Y, new MouseMoveOptions { Steps = steps });

        private Task Click((double X, double Y) p, MouseButton button = MouseButton.Left) =>
            Mouse.ClickAsync((float)p.X, (float)p.Y, new MouseClickOptions { Button = button, Delay = 40 });

        private Task DoubleClick((double X, double Y) p) =>
            Mouse.DblClickAsync((float)p.X, (float)p.Y, new MouseDblClickOptions { Delay = 40 });

        private Task Right((double X, double Y) p) => Click(p, MouseButton.Right);

        private Task Middle((double X, double Y) p) => Click(p, MouseButton.Middle);

        private async Task Drag((double X, double Y) from, (double X, double Y) to, MouseButton button = MouseButton.Left,
            Func<Task>? whileHeld = null, bool release = true)
        {
            await Move(from);
            await Mouse.DownAsync(new MouseDownOptions { Button = button });
            for (var i = 1; i <= 10; i++)
            {
                await Move((from.X + (to.X - from.X) * i / 10, from.Y + (to.Y - from.Y) * i / 10));
                await page.WaitForTimeoutAsync(20);
            }

            await page.WaitForTimeoutAsync(80);
            if (whileHeld != null) await whileHeld();
            if (release) await Mouse.UpAsync(new MouseUpOptions { Button = button });
        }

        private static (double X, double Y) By((double X, double Y) p, double dx, double dy) => (p.X + dx, p.Y + dy);

        private async Task DragBy((double X, double Y) from, double dx, double dy, MouseButton button = MouseButton.Left) =>
            await Drag(from, By(from, dx, dy), button);

        /// <summary>A drag that comes back to its starting point: it is not a click.</summary>
        private Task ThereAndBack((double X, double Y) from) => Drag(from, By(from, 60, 30), whileHeld: async () =>
        {
            await Move(from, 6);
            await page.WaitForTimeoutAsync(200);
        });

        /// <summary>
        ///     The release never arrives (dialog box, other application): the next movement no longer has a button
        ///     pressed. Sent through the Chrome protocol: it is a browser input, not a fabricated event.
        /// </summary>
        private async Task Interrupted((double X, double Y) from, (double X, double Y) to)
        {
            await Drag(from, to, release: false);
            var cdp = await page.Context.NewCDPSessionAsync(page);
            await cdp.SendAsync("Input.dispatchMouseEvent", new Dictionary<string, object>
            {
                ["type"] = "mouseMoved", ["x"] = to.X + 4, ["y"] = to.Y + 4, ["button"] = "none", ["buttons"] = 0
            });
            await page.WaitForTimeoutAsync(300);
        }

        /// <summary>Alt + drag across the middle of r-lines, from the background above it to the background below it.</summary>
        private async Task CutAcrossLines()
        {
            var on = await OnEdge(0.5);
            await page.Keyboard.DownAsync("Alt");
            await Drag((on.X, on.Y - 50), (on.X, on.Y + 50));
            await page.Keyboard.UpAsync("Alt");
        }

        private async Task ClickWith(string key, (double X, double Y) p)
        {
            await page.Keyboard.DownAsync(key);
            await Click(p);
            await page.Keyboard.UpAsync(key);
        }

        private async Task Select(params string[] nodes)
        {
            await Click(await Title(nodes[0]));
            foreach (var node in nodes.Skip(1))
            {
                await page.WaitForTimeoutAsync(550);
                await ClickWith("Control", await Title(node));
            }
        }

        private async Task Hover(params (double X, double Y)[] path)
        {
            foreach (var p in path)
            {
                await Move(p);
                await page.WaitForTimeoutAsync(200);
            }
        }

        // ---------------- the gestures ----------------

        public Play Plays(string name)
        {
            return name switch
            {
                "node.click" => ClickOrders(),
                "node.click-selected" => P(async () => await Click(await Title("orders")), () => Select("orders")),
                "node.click-column" => P(async () => await Click(await At($"{Css.OfNode("orders")} [data-column='note'] span"))),
                "node.double-click" => P(async () => await DoubleClick(await Title("orders"))),
                "node.right-click" => P(async () => await Right(await Title("orders"))),
                "node.middle-click" => P(async () => await Middle(await Title("orders"))),
                "node.ctrl-click-adds" => P(async () => await ClickWith("Control", await Title("orders")), () => Select("customers")),
                "node.ctrl-click-removes" => P(async () => await ClickWith("Control", await Title("orders")), () => Select("orders")),
                "node.shift-click-adds" => P(async () => await ClickWith("Shift", await Title("orders")), () => Select("customers")),
                "node.drag-under-threshold" => P(async () => await DragBy(await Title("orders"), 6, 0)),
                "node.drag" => DragOrders(),
                "node.drag-back-to-start" => P(async () => await ThereAndBack(await Title("orders"))),
                "node.drag-released-outside" => P(async () => await Drag(await Title("orders"), (-60, 400))),
                "node.drag-escape" => P(async () =>
                {
                    var from = await Title("orders");
                    await Drag(from, By(from, 60, 30), whileHeld: async () =>
                    {
                        await page.Keyboard.PressAsync("Escape");
                        await page.WaitForTimeoutAsync(200);
                        await Move(By(from, 90, 50), 4);
                        await page.WaitForTimeoutAsync(200);
                    });
                }),
                "node.drag-interrupted" => P(async () =>
                {
                    var from = await Title("orders");
                    await Interrupted(from, By(from, 70, 40));
                }),

                "selection.click-one" => P(async () => await Click(await Title("orders")), () => Select("orders", "lines")),
                "selection.drag" => P(async () => await DragBy(await Title("orders"), 60, 30), () => Select("orders", "lines")),
                "selection.right-click" => P(async () => await Right(await Title("lines")), () => Select("orders", "lines")),
                "selection.box" => P(async () =>
                {
                    await page.Keyboard.DownAsync("Shift");
                    await Drag(await Flow(340, 30), await Flow(640, 200));
                    await page.Keyboard.UpAsync("Shift");
                }),
                "selection.box-interrupted" => P(async () =>
                {
                    await page.Keyboard.DownAsync("Shift");
                    await Interrupted(await Flow(340, 30), await Flow(640, 200));
                    await page.Keyboard.UpAsync("Shift");
                }),

                "pane.click" => P(async () => await Click(await Blank()), () => Select("orders")),
                "pane.double-click" => P(async () => await DoubleClick(await Blank())),
                "pane.right-click" => P(async () => await Right(await Blank())),
                "pane.middle-click" => P(async () => await Middle(await Blank())),
                "pane.drag-under-threshold" => P(async () => await DragBy(await Blank(), 6, 0)),
                "pane.drag" => DragPane(),
                "pane.alt-drag-cut" or "locked.pane.alt-drag" or "no-cut.pane.alt-drag" => P(CutAcrossLines),
                "pane.drag-with-selection" => P(async () => await DragBy(await Blank(), 80, 40), () => Select("orders")),
                "pane.click-after-drag-back" => P(async () => await ThereAndBack(await Blank())),
                "pane.middle-drag" => P(async () => await DragBy(await Blank(), 80, 40, MouseButton.Middle)),
                "pane.right-drag" => P(async () => await DragBy(await Blank(), 80, 40, MouseButton.Right)),
                "pane.drag-released-outside" => P(async () => await Drag(await Blank(), (-60, 400))),
                "pane.drag-interrupted" => P(async () =>
                {
                    var from = await Blank();
                    await Interrupted(from, By(from, 80, 40));
                }),
                "pane.wheel" or "no-zoom-on-scroll.wheel" => P(Wheel),

                "edge.click" or "background.edge-click" or "locked.edge.click" or "edge-not-selectable.click" => ClickEdge(),
                "edge.click-near-end" => P(async () => await Click(await OnEdge(pixels: 14))),
                "edge.double-click" or "edge.double-click-split" => P(async () => await DoubleClick(await OnEdge())),
                "edge.right-click" => P(async () => await Right(await OnEdge())),
                "edge.middle-click" => P(async () => await Middle(await OnEdge())),
                "edge.ctrl-click-adds" => P(async () => await ClickWith("Control", await OnEdge()), () => Select("orders")),
                "edge.drag" => P(async () => await DragBy(await OnEdge(), 0, 60)),
                "label.click" => P(async () => await Click(await At("[data-relation='r-lines']"))),
                "label.double-click" => P(async () => await DoubleClick(await At("[data-relation='r-lines']"))),

                "handle.click" or "no-connect-on-click.handle.click" => P(async () => await Click(await From())),
                "handle.click-connect" => P(async () =>
                {
                    await Arm();
                    await Click(await Into());
                }),
                "handle.click-connect-cancel" => P(async () =>
                {
                    await Arm();
                    await Click(await Blank());
                }),
                "handle.click-connect-escape" => P(async () =>
                {
                    await Arm();
                    await page.Keyboard.PressAsync("Escape");
                }),
                "handle.drag-connect" or "locked.handle.drag" or "no-nodes-connectable.handle.drag"
                    or "node-not-connectable.handle.drag" => DragHandle(),
                "handle.drag-void" => P(async () => await Drag(await From(), await Blank())),
                "handle.drag-to-node" or "connect-anywhere.handle.drag-to-node" => P(async () => await Drag(await From(), await Title("lines"))),
                "handle.drag-released-outside" => P(async () => await Drag(await From(), (-60, 400))),
                "handle.drag-interrupted" => P(async () => await Interrupted(await From(), await Blank())),
                "handle.right-click" => P(async () => await Right(await From())),
                "handle.alt-click" or "locked.handle.alt-click" or "no-disconnect.handle.alt-click" => P(async () => await ClickWith("Alt", await From())),
                "handle.connected" => P(async () => await Drag(await NodeHandle("box"), await NodeHandle("grip"))),

                "reconnect.to-handle" or "reconnect.nearest-end" or "no-edges-reconnectable.drag"
                    or "edge-not-reconnectable.drag" => Reconnect(),
                "minimap.wheel" => P(async () =>
                {
                    await Move(await At(Css.Minimap));
                    await Mouse.WheelAsync(0, Notch);
                    await page.WaitForTimeoutAsync(500);
                }),
                "reconnect.to-void" => P(async () => await Drag(await OnEdge(pixels: -14), await Blank())),
                "reconnect.interrupted" => P(async () => await Interrupted(await OnEdge(pixels: -14), await Blank())),

                "delete.key" or "node-not-deletable.delete.key" or "no-delete-keys.delete.key" => DeleteKey(),
                "drop.palette" => P(async () =>
                {
                    var blank = await Blank();
                    var graph = await page.Locator(".graph").BoundingBoxAsync() ?? throw new InvalidOperationException(".graph");
                    await page.DragAndDropAsync("#palette", ".graph",
                        new() { TargetPosition = new() { X = (float)(blank.X - graph.X), Y = (float)(blank.Y - graph.Y) } });
                }),

                "controls.zoom-in" => ControlButton("Zoom in"),
                "controls.zoom-out" => ControlButton("Zoom out"),
                "controls.fit" => ControlButton("Fit view"),
                "controls.zoom-level" => ControlButton("Zoom to 100%"),
                "controls.lock" => ControlButton("Lock"),
                "minimap.node-click" => P(async () =>
                {
                    var box = await page.Locator(Css.MinimapNode).Nth(1).BoundingBoxAsync()
                              ?? throw new InvalidOperationException("minimap");
                    await Click((box.X + box.Width / 2, box.Y + box.Height / 2));
                }),
                "resizer.drag" => P(async () => await DragBy(await At($"{Css.OfNode("box")} {Css.ResizeBottomright}"), 40, 20),
                    () => Select("box")),
                "resize-control.drag" => P(async () => await DragBy(await At(".grip-control"), 40, 20)),
                "toolbar.click" => P(async () => await Click(await At($"{Css.OfNode("box")} .tool")), () => Select("box")),
                "widget.click" => P(async () => await Click(await At($"{Css.OfNode("audit")} .w-button"))),
                "widget.double-click" => P(async () => await DoubleClick(await At($"{Css.OfNode("audit")} .w-button"))),

                "hover.node" => P(async () =>
                {
                    var title = await Title("orders");
                    await Hover(title, By(title, 6, 3), await Blank());
                }, async () => await Hover(await Blank())),
                "hover.edge" => P(async () =>
                {
                    var on = await OnEdge();
                    await Hover(on, By(on, 4, 0), await Blank());
                }, async () => await Hover(await Blank())),
                "hover.pane" => P(async () =>
                {
                    var blank = await Blank();
                    await Hover(blank, By(blank, 8, 4), await Title("orders"));
                }, async () => await Hover(await Title("orders"))),

                "lifecycle.load" or "lifecycle.error" => P(Nothing),
                "background.node-drag" or "locked.node.drag" or "no-nodes-draggable.node.drag" or "node-not-draggable.drag"
                    or "no-select-on-drag.node.drag" => DragOrders(),
                "background.state" or "no-pan-on-drag.pane.drag" => DragPane(),
                "locked.node.click" or "no-elements-selectable.node.click" or "node-not-selectable.click" => ClickOrders(),
                "locked.delete.key" => P(() => page.Keyboard.PressAsync("Delete")),
                "no-zoom-on-double-click.pane" => P(async () => await DoubleClick(await Blank())),
                _ => throw new InvalidOperationException("gesture not played in Blazor: " + name)
            };

            static Task Nothing() => Task.CompletedTask;

            Play P(Func<Task> act, Func<Task>? prepare = null) => new(act, prepare ?? Nothing);

            Play ClickOrders() => P(async () => await Click(await Title("orders")));

            Play DragOrders() => P(async () => await DragBy(await Title("orders"), 70, 40));

            Play ClickEdge() => P(async () => await Click(await OnEdge()));

            Play DragPane() => P(async () => await DragBy(await Blank(), 80, 40));

            Play DragHandle() => P(async () => await Drag(await From(), await Into()));

            Play DeleteKey() => P(() => page.Keyboard.PressAsync("Delete"), () => Select("orders"));

            Play Reconnect() => P(async () => await Drag(await OnEdge(pixels: -14), await Into()));

            Play ControlButton(string title) => P(() => page.ClickAsync($"{Css.Controls} button[title='{title}']"));

            async Task Arm()
            {
                await Click(await From());
                await page.WaitForTimeoutAsync(300);
            }

            async Task Wheel()
            {
                await Move(await Blank());
                await Mouse.WheelAsync(0, -120);
                await page.WaitForTimeoutAsync(500);
            }
        }
    }
}
