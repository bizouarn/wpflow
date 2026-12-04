using System.Globalization;
using Microsoft.Playwright;

namespace Wpflow.Blazor.E2E;

public sealed class ScenarioServerFixture : ServerFixture
{
    protected override string Project => Path.Combine("tests", "Scenarios.Blazor.Server");
    protected override string Assembly => "Scenarios.Blazor.Server.dll";
    protected override int ReadyEdges => 2;
}

public sealed class ScenarioWasmFixture : WasmFixture
{
    protected override string Project => Path.Combine("tests", "Scenarios.Blazor.Wasm");
    protected override int ReadyEdges => 2;
}

public sealed class ServerScenarioTests(ScenarioServerFixture app) : ScenarioTests(app), IClassFixture<ScenarioServerFixture>;

public sealed class WasmScenarioTests(ScenarioWasmFixture app) : ScenarioTests(app), IClassFixture<ScenarioWasmFixture>;

// The same scenarios, the application holding its schema in ViewModels (NodesSource / EdgesSource).
public sealed class ServerMvvmScenarioTests(ScenarioServerFixture app) : ScenarioTests(app), IClassFixture<ScenarioServerFixture>
{
    protected override string Query => "?mvvm=1";
}

public sealed class WasmMvvmScenarioTests(ScenarioWasmFixture app) : ScenarioTests(app), IClassFixture<ScenarioWasmFixture>
{
    protected override string Query => "?mvvm=1";
}

/// <summary>The reference schema editor, driven by real inputs (ROADMAP-TESTS, batch 2).</summary>
public abstract class ScenarioTests(DemoFixture app) : PagesTest(app)
{
    protected virtual string Query => "";

    private async Task<(IPage Page, List<string> Errors)> OpenAsync()
    {
        var page = await App.OpenAsync(query: Query);
        var errors = page.CollectErrors();
        await page.WaitForTimeoutAsync(900); // second fitting, after the asynchronous loading
        return (page, errors);
    }

    private static string Column(string table, string column) => $"[data-node-id='{table}'] [data-column='{column}']";

    private static string Handle(string table, string column, string type) => $"{Column(table, column)} {Css.Handle}[data-type='{type}']";

    private static Task<string> TextAsync(IPage page, string id) => page.Locator("#" + id).InnerTextAsync();

    private static Task ExpectTextAsync(IPage page, string id, string expected) =>
        page.UntilAsync(async () => (await TextAsync(page, id)).Trim() == expected, $"#{id} vaut « {expected} »");

    /// <summary>The two ends of each edge path, in screen coordinates.</summary>
    private static async Task<double[][]> EndsAsync(IPage page) => await page.EvaluateAsync<double[][]>("""
        () => [...document.querySelectorAll('.wf-edge-path')].map(path => {
            const m = path.getScreenCTM();
            const a = path.getPointAtLength(0).matrixTransform(m);
            const b = path.getPointAtLength(path.getTotalLength()).matrixTransform(m);
            return [a.x, a.y, b.x, b.y];
        })
        """);

    /// <summary>An edge leaves from the handle of the source column and arrives at that of the target column.</summary>
    private static async Task AssertAttachedAsync(IPage page, string from, string fromColumn, string to, string toColumn)
    {
        var detail = "";
        var until = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < until)
        {
            var ends = await EndsAsync(page);
            var source = await page.CenterAsync(Handle(from, fromColumn, "source"));
            var target = await page.CenterAsync(Handle(to, toColumn, "target"));
            if (ends.Any(e => Math.Abs(e[1] - source.Y) < 4 && Math.Abs(e[0] - source.X) < 10 &&
                              Math.Abs(e[3] - target.Y) < 4 && Math.Abs(e[2] - target.X) < 10)) return;
            detail = string.Create(CultureInfo.InvariantCulture,
                $"handles ({source.X:0},{source.Y:0})→({target.X:0},{target.Y:0}), edges ") + string.Join(" ; ",
                ends.Select(e => string.Create(CultureInfo.InvariantCulture, $"({e[0]:0},{e[1]:0})→({e[2]:0},{e[3]:0})")));
            await page.WaitForTimeoutAsync(100);
        }

        detail += " ; " + await page.EvaluateAsync<string>("""
            () => [document.querySelector('.wf-viewport').getAttribute('style'),
                ...[...document.querySelectorAll('.wf-node')].map(n => `${n.dataset.nodeId} ${n.getAttribute('style')} ${n.offsetWidth}×${n.offsetHeight}`),
                ...[...document.querySelectorAll('.wf-edge-path')].map(p => p.getAttribute('d'))].join(' / ')
            """);
        Assert.Fail($"No edge is attached to {from}.{fromColumn} → {to}.{toColumn}: {detail}");
    }

    private static async Task ClickAsync(IPage page, string selector, MouseButton button = MouseButton.Left)
    {
        var p = await page.CenterAsync(selector);
        await page.Mouse.ClickAsync((float)p.X, (float)p.Y, new() { Button = button });
    }

    [Fact]
    public async Task The_schema_loads_asynchronously_and_edges_attach_to_their_columns()
    {
        var (page, errors) = await OpenAsync();

        await ExpectTextAsync(page, "count", "4 tables, 2 relations");
        await AssertAttachedAsync(page, "customers", "id", "orders", "customer_id");
        await AssertAttachedAsync(page, "orders", "id", "lines", "order_id");
        Assert.Empty(errors);
    }

    [Fact]
    public async Task The_clicked_double_clicked_and_right_clicked_column_is_known()
    {
        var (page, errors) = await OpenAsync();

        await ClickAsync(page, Column("orders", "note") + " span");
        await ExpectTextAsync(page, "log", "click orders.note");
        await ClickAsync(page, Column("orders", "customer_id") + " span", MouseButton.Right);
        await ExpectTextAsync(page, "menu", "column orders.customer_id");
        await ClickAsync(page, $"{Css.OfNode("orders")} .title", MouseButton.Right);
        await ExpectTextAsync(page, "menu", "table orders");
        var zoom = (await page.ViewportAsync()).Zoom;
        var p = await page.CenterAsync(Column("customers", "email") + " em");
        await page.Mouse.DblClickAsync((float)p.X, (float)p.Y);
        await page.UntilAsync(async () => (await TextAsync(page, "events")).Contains("double-click customers.email"), "double-click received");
        await page.WaitForTimeoutAsync(400);
        Assert.Equal(zoom, (await page.ViewportAsync()).Zoom);
        Assert.Empty(errors);
    }

    [Theory]
    [InlineData("move-column")]
    [InlineData("add-column")]
    [InlineData("remove-column")]
    [InlineData("collapse")]
    public async Task Edges_follow_their_handles_when_the_columns_change(string action)
    {
        var (page, errors) = await OpenAsync();

        await page.ClickAsync("#" + action);
        await page.WaitForTimeoutAsync(500);

        await AssertAttachedAsync(page, "customers", "id", "orders", "customer_id");
        Assert.Empty(errors);
    }

    /// <summary>
    ///     With virtualization, a table that left the view keeps its element, hidden: what changes meanwhile must be measured
    ///     when it comes back, which only a browser can tell.
    /// </summary>
    [Theory]
    [InlineData("move-column")]
    [InlineData("add-column")]
    [InlineData("collapse")]
    public async Task Edges_follow_the_handles_of_a_table_that_changed_while_it_was_held(string action)
    {
        var (page, errors) = await OpenAsync();
        await page.CheckAsync("#virtualize");
        await page.WaitForTimeoutAsync(500);
        var tables = await page.CountAsync(Css.ShownNode);
        var box = (await page.Locator(Css.Flow).BoundingBoxAsync())!;
        var left = (X: (double)box.X + 8, Y: (double)box.Y + 8);
        var right = (X: (double)box.X + box.Width - 8, Y: (double)box.Y + 8);

        // Twice the width of the view: the schema ends up beyond the display zone.
        await page.DragAsync(right, left);
        await page.DragAsync(right, left);
        await page.UntilAsync(async () => await page.CountAsync(Css.ShownNode) == 0, "every table left the view");
        Assert.Equal(tables, await page.CountAsync(Css.Held));

        await page.ClickAsync("#" + action);
        await page.WaitForTimeoutAsync(500);
        await page.DragAsync(left, right);
        await page.DragAsync(left, right);

        await page.UntilAsync(async () => await page.CountAsync(Css.ShownNode) == tables, "the tables are back");
        Assert.Equal(0, await page.CountAsync(Css.Held));
        if (action != "collapse") await AssertAttachedAsync(page, "customers", "id", "orders", "customer_id");
        else await AssertEveryEdgeEndsOnAHandleAsync(page);
        Assert.Empty(errors);
    }

    private static Task AssertEveryEdgeEndsOnAHandleAsync(IPage page) => page.UntilAsync(async () => await page.EvaluateAsync<bool>("""
        () => {
            const handles = [...document.querySelectorAll('.wf-node:not(.wf-held) .wf-handle')].map(h => h.getBoundingClientRect());
            const near = p => handles.some(r => Math.hypot(r.x + r.width / 2 - p.x, r.y + r.height / 2 - p.y) < 12);
            const paths = [...document.querySelectorAll('.wf-edge-path')];
            return paths.length > 0 && paths.every(path => {
                const m = path.getScreenCTM();
                return near(path.getPointAtLength(0).matrixTransform(m)) && near(path.getPointAtLength(path.getTotalLength()).matrixTransform(m));
            });
        }
        """), "every edge ends on a handle");

    [Fact]
    public async Task Renaming_a_column_keeps_every_key_inside_the_field()
    {
        var (page, errors) = await OpenAsync();
        var viewport = await page.ViewportAsync();
        var position = await page.NodePosAsync("customers");
        var p = await page.CenterAsync(Column("customers", "id") + " span");
        await page.Mouse.DblClickAsync((float)p.X, (float)p.Y);
        var input = page.Locator("input.rename");
        await input.WaitForAsync();
        await page.WaitForFunctionAsync("() => document.activeElement?.classList.contains('rename')");

        await page.Keyboard.PressAsync("Control+a");
        await page.Keyboard.TypeAsync("ab cd");
        await page.Keyboard.PressAsync("ArrowLeft");
        await page.Keyboard.PressAsync("ArrowLeft");
        await page.Keyboard.PressAsync("Delete");
        await page.Keyboard.PressAsync("Backspace");
        await page.Keyboard.PressAsync("ArrowUp");
        await page.WaitForTimeoutAsync(300);

        Assert.Equal("abd", await input.InputValueAsync());
        await page.Keyboard.PressAsync("Control+z"); // undo of the field, not of the graph
        await page.WaitForTimeoutAsync(300);
        await ExpectTextAsync(page, "count", "4 tables, 2 relations");
        Assert.Equal(position, await page.NodePosAsync("customers"));
        Assert.Equal(viewport, await page.ViewportAsync());

        await input.FillAsync("uid");
        await page.Keyboard.PressAsync("Enter");
        await page.Locator(Column("customers", "uid")).WaitForAsync();
        await AssertAttachedAsync(page, "customers", "uid", "orders", "customer_id");
        Assert.Empty(errors);
    }

    [Fact]
    public async Task Each_target_has_its_own_context_menu()
    {
        var (page, errors) = await OpenAsync();

        await ClickAsync(page, ".relation-label[data-relation='r-orders']");
        await ExpectTextAsync(page, "log", "label r-orders");

        var point = await page.EvaluateAsync<double[]>("""
            () => {
                const path = document.querySelector('.wf-edge-hit');
                const p = path.getPointAtLength(path.getTotalLength() * 0.25).matrixTransform(path.getScreenCTM());
                return [p.x, p.y];
            }
            """);
        await page.Mouse.ClickAsync((float)point[0], (float)point[1], new() { Button = MouseButton.Right });
        await page.UntilAsync(async () => (await TextAsync(page, "menu")).StartsWith("relation "), "menu of a relation");

        var graph = await page.Locator(".graph").BoundingBoxAsync();
        await page.Mouse.ClickAsync(graph!.X + graph.Width - 40, graph.Y + 20, new() { Button = MouseButton.Right });
        await ExpectTextAsync(page, "menu", "background");

        await ClickAsync(page, $"{Css.OfNode("orders")} .title");
        await page.Keyboard.DownAsync("Control");
        await ClickAsync(page, $"{Css.OfNode("lines")} .title");
        await page.Keyboard.UpAsync("Control");
        await page.WaitForTimeoutAsync(300);
        await ClickAsync(page, $"{Css.OfNode("lines")} .title", MouseButton.Right);
        await ExpectTextAsync(page, "selection-menu", "selection of 2");
        Assert.Empty(errors);
    }

    [Fact]
    public async Task A_right_click_keeps_the_selection_and_is_not_a_pane_click()
    {
        var (page, errors) = await OpenAsync();
        await ClickAsync(page, $"{Css.OfNode("orders")} .title");
        await ExpectTextAsync(page, "log", "click orders");

        await ClickAsync(page, $"{Css.OfNode("orders")} .title", MouseButton.Right);
        await ExpectTextAsync(page, "menu", "table orders");
        await page.WaitForTimeoutAsync(500);
        Assert.Equal(1, await page.CountAsync($"{Css.OfNode("orders")}[aria-selected='true']"));
        await ExpectTextAsync(page, "log", "click orders");

        // Not on the background either: the menu opens, without click or deselection.
        var graph = await page.Locator(".graph").BoundingBoxAsync();
        await page.Mouse.ClickAsync(graph!.X + graph.Width - 40, graph.Y + 20, new() { Button = MouseButton.Right });
        await ExpectTextAsync(page, "menu", "background");
        await page.WaitForTimeoutAsync(500);
        Assert.Equal(1, await page.CountAsync($"{Css.OfNode("orders")}[aria-selected='true']"));
        await ExpectTextAsync(page, "log", "click orders");
        Assert.Empty(errors);
    }

    /// <summary>The same sequence of events as in WPF (the "order of events" scenario of Scenarios.Wpf).</summary>
    [Fact]
    public async Task A_double_click_raises_click_double_click_click()
    {
        var (page, errors) = await OpenAsync();
        await page.ClickAsync("#clear-events");

        var p = await page.CenterAsync(Column("customers", "email") + " em");
        await page.Mouse.DblClickAsync((float)p.X, (float)p.Y);
        await page.WaitForTimeoutAsync(900);
        await ExpectTextAsync(page, "events", "click customers.email > double-click customers.email > click customers.email");

        // A simple click afterwards is neither delayed nor doubled.
        await page.ClickAsync("#clear-events");
        await ClickAsync(page, Column("orders", "note") + " span");
        await page.WaitForTimeoutAsync(900);
        await ExpectTextAsync(page, "events", "click orders.note");
        Assert.Empty(errors);
    }

    [Fact]
    public async Task A_right_click_on_a_selection_raises_the_selection_menu_then_the_node_menu()
    {
        var (page, errors) = await OpenAsync();
        await ClickAsync(page, $"{Css.OfNode("orders")} .title");
        await page.Keyboard.DownAsync("Control");
        await ClickAsync(page, $"{Css.OfNode("lines")} .title");
        await page.Keyboard.UpAsync("Control");
        await page.WaitForTimeoutAsync(300);
        await page.ClickAsync("#clear-events");

        await ClickAsync(page, $"{Css.OfNode("lines")} .title", MouseButton.Right);

        await ExpectTextAsync(page, "events", "selection of 2 > table lines");
        Assert.Empty(errors);
    }

    /// <summary>A single edge type: the path and the markers follow <c>Edge.Data</c>.</summary>
    [Fact]
    public async Task One_edge_type_draws_each_cardinality_differently()
    {
        var (page, errors) = await OpenAsync();

        var edges = await page.EvaluateAsync<string[][]>("""
            () => [...document.querySelectorAll('.wf-edge')].map(g => {
                const path = g.querySelector('.wf-edge-path');
                return [g.getAttribute('aria-label') ?? '', path.getAttribute('d'), path.getAttribute('marker-end') ?? ''];
            })
            """);

        var many = Assert.Single(edges, e => e[2] != "");   // 1-n: arrow at the arrival
        var one = Assert.Single(edges, e => e[2] == "");    // 1-1 : aucune
        Assert.Contains("C", many[1]);                      // bezier
        Assert.DoesNotContain("C", one[1]);                 // angles droits adoucis
        Assert.Empty(errors);
    }

    [Fact]
    public async Task Connections_are_validated_by_column_type()
    {
        var (page, errors) = await OpenAsync();

        // text to int: refused; int to int: accepted.
        await page.DragAsync(await page.CenterAsync(Handle("customers", "name", "source")), await page.CenterAsync(Handle("lines", "id", "target")));
        await page.WaitForTimeoutAsync(500);
        await ExpectTextAsync(page, "count", "4 tables, 2 relations");

        await page.DragAsync(await page.CenterAsync(Handle("customers", "id", "source")), await page.CenterAsync(Handle("lines", "id", "target")));
        await ExpectTextAsync(page, "count", "4 tables, 3 relations");
        await AssertAttachedAsync(page, "customers", "id", "lines", "id");
        Assert.Empty(errors);
    }

    [Fact]
    public async Task The_controlled_store_can_refuse_changes()
    {
        var (page, errors) = await OpenAsync();
        var locked = await page.NodePosAsync("audit");
        var free = await page.NodePosAsync("orders");

        var from = await page.CenterAsync($"{Css.OfNode("audit")} .title");
        await page.DragAsync(from, (from.X + 90, from.Y + 40));
        await page.WaitForTimeoutAsync(400);
        Assert.Equal(locked, await page.NodePosAsync("audit"));
        await page.UntilAsync(async () => (await TextAsync(page, "refused")).Contains("move of audit"), "refusal noted");

        await ClickAsync(page, $"{Css.OfNode("audit")} .title");
        await page.Keyboard.PressAsync("Delete");
        await page.WaitForTimeoutAsync(400);
        await ExpectTextAsync(page, "count", "4 tables, 2 relations");

        from = await page.CenterAsync($"{Css.OfNode("orders")} .title");
        await page.DragAsync(from, (from.X + 60, from.Y + 30));
        await page.UntilAsync(async () => await page.NodePosAsync("orders") != free, "a free node moves");
        Assert.Empty(errors);
    }

    [Fact]
    public async Task Loading_another_schema_reframes_and_forgets_selection_and_history()
    {
        var (page, errors) = await OpenAsync();
        var from = await page.CenterAsync($"{Css.OfNode("orders")} .title");
        await page.DragAsync(from, (from.X + 60, from.Y + 30)); // one history entry, a selected node
        await page.WaitForTimeoutAsync(400);

        await page.ClickAsync("#load-library");
        await ExpectTextAsync(page, "count", "2 tables, 1 relations");
        await page.ClickAsync("#fit");
        await AssertAttachedAsync(page, "books", "id", "authors", "book_id");
        var box = await page.Locator(Css.OfNode("authors")).BoundingBoxAsync();
        Assert.InRange(box!.X, 0, 1280 - box.Width);
        Assert.Equal(0, await page.CountAsync($"{Css.Node}[aria-selected='true']"));

        // Undo must not bring back the old schema.
        await page.ClickAsync("#undo");
        await page.WaitForTimeoutAsync(500);
        await ExpectTextAsync(page, "count", "2 tables, 1 relations");
        Assert.Equal(2, await page.CountAsync(Css.Node));
        Assert.Empty(errors);
    }

    [Fact]
    public async Task Saving_and_reading_json_keeps_typed_data()
    {
        var (page, errors) = await OpenAsync();
        await page.ClickAsync("#save");
        await page.WaitForTimeoutAsync(300);
        await page.ClickAsync("#load-library");
        await ExpectTextAsync(page, "count", "2 tables, 1 relations");

        await page.ClickAsync("#restore");

        await ExpectTextAsync(page, "count", "4 tables, 2 relations");
        await page.ClickAsync("#fit");
        await AssertAttachedAsync(page, "customers", "id", "orders", "customer_id");
        await ClickAsync(page, Column("orders", "note") + " span");
        await ExpectTextAsync(page, "log", "click orders.note");
        Assert.Empty(errors);
    }

    [Fact]
    public async Task Background_updates_do_not_break_a_drag_or_a_connection()
    {
        var (page, errors) = await OpenAsync();
        await page.ClickAsync("#ticks");
        var zoom = (await page.ViewportAsync()).Zoom;
        var start = await page.NodePosAsync("orders");

        var from = await page.CenterAsync($"{Css.OfNode("orders")} .title");
        await page.DragAsync(from, (from.X + 120, from.Y + 60), steps: 40, pauseMs: 300);
        await page.WaitForTimeoutAsync(500);
        var end = await page.NodePosAsync("orders");
        Assert.InRange(end.X - start.X, 120 / zoom - 3, 120 / zoom + 3);
        Assert.InRange(end.Y - start.Y, 60 / zoom - 3, 60 / zoom + 3);

        await page.DragAsync(await page.CenterAsync(Handle("customers", "id", "source")),
            await page.CenterAsync(Handle("lines", "id", "target")), steps: 40, pauseMs: 300);
        await ExpectTextAsync(page, "count", "4 tables, 3 relations");
        Assert.NotEqual("0", await page.Locator($"{Css.OfNode("orders")} .rows").InnerTextAsync());
        await page.ClickAsync("#ticks");
        Assert.Empty(errors);
    }

    /// <summary>The measurement of a single table exceeds a SignalR message: the circuit must not drop.</summary>
    [Fact]
    public async Task A_table_with_many_columns_does_not_drop_the_circuit()
    {
        var (page, errors) = await OpenAsync();

        await page.ClickAsync("#load-wide");

        await ExpectTextAsync(page, "count", "2 tables, 1 relations");
        await page.ClickAsync("#fit");
        await AssertAttachedAsync(page, "wide", "column_149", "other", "id");
        Assert.Empty(errors);
    }

    [Fact]
    public async Task Controls_inside_a_node_keep_their_behaviour()
    {
        var (page, errors) = await OpenAsync();
        var position = await page.NodePosAsync("audit");
        var viewport = await page.ViewportAsync();

        await ClickAsync(page, ".w-button");
        await page.UntilAsync(async () => await page.Locator(".w-button").InnerTextAsync() == "clicks 1", "bouton");
        await page.SelectOptionAsync(".w-select", "b");
        await ClickAsync(page, ".w-check");
        await page.UntilAsync(async () => await page.Locator(".w-state").InnerTextAsync() == "b True", "list and checkbox");

        var scroll = await page.CenterAsync(".w-scroll");
        await page.Mouse.MoveAsync((float)scroll.X, (float)scroll.Y);
        await page.Mouse.WheelAsync(0, 120);
        await page.UntilAsync(async () => await page.Locator(".w-scroll").EvaluateAsync<int>("e => e.scrollTop") > 0, "the area scrolls");
        Assert.Equal(viewport, await page.ViewportAsync());

        var text = await page.Locator(".w-text").BoundingBoxAsync();
        await page.DragAsync((text!.X + 2, text.Y + text.Height / 2), (text.X + text.Width - 2, text.Y + text.Height / 2));
        Assert.NotEqual("", await page.EvaluateAsync<string>("() => getSelection().toString().trim()"));
        Assert.Equal(position, await page.NodePosAsync("audit"));

        await ClickAsync(page, ".w-link");
        await page.UntilAsync(() => Task.FromResult(page.Url.EndsWith("#ancre")), "the link navigates");
        Assert.Empty(errors);
    }
}
