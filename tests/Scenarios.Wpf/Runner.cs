using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using demo;
using Wpflow.Core;
using Wpflow.Wpf;
using Rect = System.Windows.Rect;
using static demo.Sim;

namespace Scenarios.Wpf;

/// <summary>
///     The scenarios of the schema editor, with the real mouse and the real keyboard: the same lines as the Blazor scenarios.
///     Each scenario starts again from a new schema; an exception only stops that one.
/// </summary>
internal static class Runner
{
    private static MainWindow _window = null!;
    private static Action<string> _log = _ => { };

    private static FlowView F => _window.View;
    private static ISchemaModel Store => _window.Store;

    private static string _prefix = "";

    private static void Check(string name, bool ok, string detail = "") => _log(SelfTestReport.Line(_prefix + name, ok, detail));

    /// <summary>All the scenarios in controlled mode, then the same ones in MVVM in a second window.</summary>
    public static async Task Run(MainWindow window, Action<string> log)
    {
        _log = log;
        await RunAll(window, mvvm: false);

        var other = new MainWindow(mvvm: true) { Topmost = true };
        window.Hide();
        other.Show();
        other.Activate();
        try
        {
            await Task.Delay(1000);
            await RunAll(other, mvvm: true);
        }
        finally
        {
            window.Show();
            other.Close();
            _window = window;
        }
    }

    private static async Task RunAll(MainWindow window, bool mvvm)
    {
        _window = window;
        _prefix = mvvm ? "MVVM · " : "";
        var scenarios = new (string Name, Func<Task> Body)[]
        {
            ("loading", Loading), ("targeted element", Targets), ("columns", Columns), ("renaming", Renaming),
            ("menus", Menus), ("relations", Relations), ("connections", Connections), ("slow validation", SlowValidation), ("controlled", Controlled),
            ("reload", Reload), ("json", Json), ("background updates", Background), ("WPF controls", Widgets),
            ("palette", DragFromPalette), ("200 tables", () => Large(false)), ("200 tables virtualized", () => Large(true)),
            ("other thread", OtherThread)
        };
        var only = Environment.GetEnvironmentVariable("WPFLOW_SCENARIO");
        // "other thread" opens its own view bound to ViewModels: once is enough.
        foreach (var (name, body) in scenarios.Where(s => (string.IsNullOrEmpty(only) || s.Name == only) && !(mvvm && s.Name == "other thread")))
        {
            _log("INFO  == " + _prefix + name);
            try
            {
                await Fresh();
                await body();
            }
            catch (Exception ex)
            {
                Check(name + ": the scenario runs to the end", false, ex.Message);
            }

            if (mvvm) CheckViewMatchesViewModels(name);
            Check(name + ": no unhandled exception", _window.Errors.Count == 0, _window.Errors.FirstOrDefault() ?? "");
            _window.Errors.Clear();
        }
    }

    // ---------------- outils ----------------

    private static async Task Fresh()
    {
        Key(VkEscape);
        F.OnlyRenderVisibleElements = false;
        _window.Open(Schemas.Shop());
        await Task.Delay(700);
        F.FitView();
        await Task.Delay(500);
        _window.SelectionMenus.Clear();
    }

    private static NodeHost Host(string id) => Find<NodeHost>(F).First(h => h.Node?.Id == id);

    private static Grid Row(string table, string column) => Find<Grid>(Host(table)).First(g => g.Tag as string == column);

    private static Handle HandleOf(string table, string column, HandleType type) =>
        Find<Handle>(Row(table, column)).First(h => h.Type == type);

    private static T Tagged<T>(string table, string tag) where T : FrameworkElement => Find<T>(Host(table)).First(e => e.Tag as string == tag);

    private static Point Title(string table) => Screen(Tagged<Border>(table, "title"), new Point(60, 12));

    private static XYPosition Position(string id) => Store.Nodes.First(n => n.Id == id).Position;

    private static Point Offset(Point p, double dx, double dy) => new(p.X + dx, p.Y + dy);

    private static Task DragTo(Point from, Point to) => Drag(from, (to.X, to.Y));

    private static Point Empty() => Screen(F, new Point(F.ActualWidth - 30, 30));

    /// <summary>
    ///     The edge end that the view computes for a column (measured handles) coincides with the displayed handle: otherwise the
    ///     edges are drawn at the old place. We compare the handles measured by the view with their real position.
    /// </summary>
    private static (bool Ok, string Detail) Measured(string table, string column, HandleType type)
    {
        var host = Host(table);
        var handle = HandleOf(table, column, type);
        var real = handle.TransformToAncestor(host).Transform(new Point(handle.ActualWidth / 2, handle.ActualHeight / 2));
        var known = host.Handles.FirstOrDefault(h => h.Id == column && h.Type == type);
        if (known == null) return (false, $"{table}.{column}: handle unknown to the view");
        var (x, y) = (known.X + known.Width / 2, known.Y + known.Height / 2);
        return (Math.Abs(x - real.X) < 1.5 && Math.Abs(y - real.Y) < 1.5, $"{table}.{column}: measured ({x:0},{y:0}), displayed ({real.X:0},{real.Y:0})");
    }

    private static void CheckAttached(string name)
    {
        var bad = Store.Edges.SelectMany(e => new[]
        {
            Measured(e.Source, e.SourceHandle!, HandleType.Source), Measured(e.Target, e.TargetHandle!, HandleType.Target)
        }).Where(r => !r.Ok).ToList();
        Check(name, bad.Count == 0, string.Join(" ; ", bad.Select(b => b.Detail)));
    }

    // ---------------- scenarios ----------------

    private static Task Loading()
    {
        Check("loading: 4 tables and 2 relations displayed", Find<NodeHost>(F).Count() == 4 && Store.Edges.Count == 2);
        CheckAttached("loading: the edges leave from their columns");
        return Task.CompletedTask;
    }

    private static async Task Targets()
    {
        await Click(Center(Row("orders", "note")));
        Check("click: the column is known", _window.LogText == "click orders.note", _window.LogText);
        await Task.Delay(600);
        await RightClick(Center(Row("orders", "customer_id")));
        Check("context menu: the column is known", _window.MenuText == "column orders.customer_id", _window.MenuText);
        var zoom = F.Viewport.Zoom;
        _window.DoubleClicks.Clear();
        _window.Events.Clear();
        await DoubleClick(Center(Row("customers", "email")));
        await Task.Delay(500);
        Check("order: a double-click gives click, double-click, click (as in Blazor)",
            string.Join(" > ", _window.Events) == "click customers.email > double-click customers.email > click customers.email",
            string.Join(" > ", _window.Events));
        // In WPF, NodeClick follows the double-click (on the second release): both are recorded separately.
        Check("double-click: the column is known, once, without zoom",
            _window.DoubleClicks.SequenceEqual(["customers.email"]) && F.Viewport.Zoom == zoom,
            string.Join(", ", _window.DoubleClicks));
        Key(VkEscape);
    }

    private static async Task Columns()
    {
        Store.MoveColumn("customers", "id", 2);
        await Task.Delay(500);
        CheckAttached("columns reordered: the edges follow");
        Store.AddColumn("customers", new Column("added", "int"), 0);
        await Task.Delay(500);
        CheckAttached("column added: the edges follow");
        Store.RemoveColumn("customers", "name");
        await Task.Delay(500);
        CheckAttached("column removed: the edges follow");
        Store.ToggleCollapsed("customers");
        await Task.Delay(500);
        CheckAttached("table collapsed: the edges follow");
        Store.ToggleCollapsed("customers");
        await Task.Delay(500);
        CheckAttached("table expanded: the edges follow");

        // Handles moved WITHOUT a change of size of the node nor a reload (style trigger, for example).
        Store.Apply([new NodeResizeChange("orders", 222, 150)]);
        await Task.Delay(500);
        var first = Row("orders", "id");
        var second = Row("orders", "customer_id");
        var size = Host("orders").RenderSize;
        first.Margin = new Thickness(0, 20, 0, 0);
        await Task.Delay(600);
        F.UpdateNodeInternals("orders");
        await Task.Delay(400);
        var r = Measured("orders", "customer_id", HandleType.Target);
        Check("handles moved without a change of size: UpdateNodeInternals measures them again", r.Ok && Host("orders").RenderSize == size,
            r.Detail + $" (taille {size} -> {Host("orders").RenderSize}, ligne {second.ActualHeight:0})");
        CheckAttached("after UpdateNodeInternals: the edges follow");
    }

    private static async Task Renaming()
    {
        var position = Position("customers");
        await Click(Title("customers")); // the node is selected: the arrows of the graph would move it
        await Task.Delay(600);
        await DoubleClick(Center(Row("customers", "id")));
        await Task.Delay(300);
        var box = Find<TextBox>(Row("customers", "id")).First();
        Check("renaming: the field has the focus", box.IsKeyboardFocused, $"{System.Windows.Input.Keyboard.FocusedElement}");

        foreach (var c in "ABCD") Key((byte)c);
        Key(VkLeft);
        Key(VkLeft);
        Key(VkDelete);
        Key(VkBack);
        Key(VkSpace);
        await Task.Delay(300);
        Check("renaming: typing, arrows, Delete, Return and Space stay in the field", box.Text == "a d", $"« {box.Text} »");
        Key(VkUp);
        Key(VkDown);
        await Task.Delay(300);
        Check("renaming: up and down arrows do not move the node", Position("customers") == position, $"{position} -> {Position("customers")}");
        Key(VkA, ctrl: true);
        await Task.Delay(150);
        Check("renaming: Ctrl+A selects the text of the field", box.SelectedText == box.Text && Store.Nodes.Count(n => n.Selected) <= 1,
            $"« {box.SelectedText} », {Store.Nodes.Count(n => n.Selected)} nodes selected");
        Key(VkDelete);
        await Task.Delay(200);
        for (var i = 0; i < 12; i++) Key(VkZ, ctrl: true); // including beyond the history of the field
        await Task.Delay(300);
        Check("renaming: Delete and Ctrl+Z do not touch the graph", Store.Nodes.Count == 4 && Store.Edges.Count == 2 && Position("customers") == position,
            $"{Store.Nodes.Count} nodes, {Store.Edges.Count} edges");

        box.Text = "";
        foreach (var c in "UID") Key((byte)c);
        Key(VkReturn);
        await Task.Delay(600);
        Check("renaming: Enter validates, the relation follows the new name",
            Store.Table("customers").Columns[0].Name == "uid" && Store.Edges.First(e => e.Id == "r-orders").SourceHandle == "uid",
            Store.Table("customers").Columns[0].Name);
        CheckAttached("renaming: the edges stay attached");
    }

    private static async Task Menus()
    {
        var label = Find<Button>(F).First(b => b.Tag as string == "r-orders");
        await Click(Center(label));
        Check("label de relation cliquable", _window.LogText == "label r-orders", _window.LogText);

        await RightClick(Empty());
        Check("background menu", _window.MenuText == "background", _window.MenuText);

        await Click(Title("orders"));
        KeyDown(VkControl);
        await Task.Delay(200);
        await Click(Title("lines"));
        KeyRelease(VkControl);
        await Task.Delay(400);
        _window.Events.Clear();
        await RightClick(Title("lines"));
        Check("order: right click on a selection, its menu then that of the table (as in Blazor)",
            string.Join(" > ", _window.Events) == "selection of 2 > table lines", string.Join(" > ", _window.Events));
        Check("menu of a selection", _window.SelectionMenus.LastOrDefault() == "selection of 2",
            $"{_window.SelectionMenus.LastOrDefault()}, selection={string.Join(",", Store.Nodes.Where(n => n.Selected).Select(n => n.Id))}");
        Check("right click: the selection is kept", Store.Nodes.Count(n => n.Selected) == 2);
        Key(VkEscape);
        await Task.Delay(300);

        // The relation r-lines (right angles) leaves horizontally from the source handle: we aim at this first segment.
        var start = Center(HandleOf("orders", "id", HandleType.Source));
        await RightClick(Offset(start, 18 * F.Viewport.Zoom, 0));
        Check("menu of a relation", _window.MenuText == "relation r-lines", _window.MenuText);

        // A WPF ContextMenu placed in the template: it opens, its entry acts, the node does not move.
        var title = Tagged<Border>("lines", "title");
        var position = Position("lines");
        await RightClick(Title("lines"));
        Check("menu of a table", _window.MenuText == "table lines", _window.MenuText);
        var menu = title.ContextMenu!;
        Check("template ContextMenu: opened", menu.IsOpen);
        if (menu.IsOpen)
        {
            var item = (MenuItem)menu.Items[0];
            var before = _window.TemplateMenuClicks;
            await Click(Center(item));
            Check("template ContextMenu: the entry acts without moving the node",
                _window.TemplateMenuClicks == before + 1 && Position("lines") == position, $"{_window.TemplateMenuClicks - before} clic(s)");
        }

        MoveTo(Center(Row("lines", "label")));
        await Task.Delay(1500);
        Check("template ToolTip: displayed on hover",
            PresentationSource.CurrentSources.OfType<PresentationSource>().Any(s => s.RootVisual is FrameworkElement root && Find<ToolTip>(root).Any(t => t.IsVisible)));
    }

    private static EdgeVisual Drawn(string relation) => Find<EdgeVisual>(F).First(v => v.EdgeId == relation);

    private static string ShapeOf(string path) => path.Contains('C') ? "bezier" : path.Contains('Q') ? "right angles" : "straight";

    /// <summary>A point of the path actually drawn, in flow coordinates.</summary>
    private static XYPosition PointOn(string path, double fraction)
    {
        Geometry.Parse(path).GetFlattenedPathGeometry().GetPointAtFractionLength(fraction, out var p, out _);
        return new XYPosition(p.X, p.Y);
    }

    private static Point ToScreen(XYPosition flow) => Screen(F, F.FlowToScreen(flow));

    /// <summary>Something is drawn (other than the white background) at this flow point, to within one pixel.</summary>
    private static bool Painted(byte[] pixels, FrameworkElement root, XYPosition flow)
    {
        var at = F.TranslatePoint(F.FlowToScreen(flow), root);
        var width = (int)root.ActualWidth;
        for (var dy = -1; dy <= 1; dy++)
        for (var dx = -1; dx <= 1; dx++)
        {
            var i = (((int)at.Y + dy) * width + (int)at.X + dx) * 4;
            if (i < 0 || i + 3 >= pixels.Length || pixels[i + 3] == 0) continue;
            if (Math.Min(pixels[i], Math.Min(pixels[i + 1], pixels[i + 2])) < pixels[i + 3] * 0.9) return true;
        }

        return false;
    }

    private static async Task ClickAway()
    {
        await Task.Delay(600); // no double-click with the previous click
        await Click(Empty());
        await Task.Delay(600);
    }

    /// <summary>A single edge type: the path and the drawn markers follow <c>Edge.Data</c>, including when it changes.</summary>
    private static async Task Relations()
    {
        Check("relations: one visual per edge", Find<EdgeVisual>(F).Count() == Store.Edges.Count, $"{Find<EdgeVisual>(F).Count()}");
        Check("relations: on loading, each cardinality has its path",
            ShapeOf(Drawn("r-orders").PathData!) == "bezier" && ShapeOf(Drawn("r-lines").PathData!) == "right angles",
            $"{Drawn("r-orders").PathData} | {Drawn("r-lines").PathData}");

        // "lines" below: the three possible paths of r-lines clearly diverge from one another.
        Store.Apply([new NodePositionChange("lines", new XYPosition(760, 260))]);
        await Task.Delay(500);
        F.Viewport = new Viewport(200 - 600 * 2, 100, 2);
        await Task.Delay(600);
        string? previous = null;
        foreach (var (cardinality, shape, endMarker, startMarker) in new[]
                 {
                     ("1-1", "right angles", false, false), ("1-n", "bezier", true, false), ("n-n", "straight", false, true),
                     ("1-1", "right angles", false, false)
                 })
        {
            Store.SetCardinality("r-lines", cardinality);
            await Task.Delay(500);
            var path = Drawn("r-lines").PathData!;
            var label = Find<Button>(F).First(b => b.Tag as string == "r-lines").Content as string;
            Check($"relations {cardinality}: path {shape} and label", ShapeOf(path) == shape && label == cardinality, $"{path} ; label {label}");

            var root = (FrameworkElement)_window.Content;
            var pixels = Snapshot(root);
            var (start, end) = (PointOn(path, 0), PointOn(path, 1));
            // The arrows point to their node: their base is 6 units away, 4 on each side of the stroke.
            var atEnd = Painted(pixels, root, new XYPosition(end.X - 6, end.Y - 3.8));
            var atStart = Painted(pixels, root, new XYPosition(start.X + 6, start.Y - 4.2));
            Check($"relations {cardinality}: markers drawn", atEnd == endMarker && atStart == startMarker,
                $"arrival {atEnd} (expected {endMarker}), start {atStart} (expected {startMarker})");

            var on = PointOn(path, 0.2);
            await ClickAway();
            await Click(ToScreen(on));
            Check($"relations {cardinality}: a click on the drawn path reaches the relation", _window.LogText == "click relation r-lines", _window.LogText);

            if (previous != null)
            {
                var old = PointOn(previous, 0.2);
                var apart = Math.Sqrt(Math.Pow(old.X - on.X, 2) + Math.Pow(old.Y - on.Y, 2));
                await ClickAway();
                await Click(ToScreen(old));
                Check($"relations {cardinality}: nothing left at the old place", apart > 10 && _window.LogText == "click on the background",
                    $"gap {apart:0}, {_window.LogText}");
            }

            previous = path;
        }
    }

    /// <summary>MVVM: the view kept nothing that the ViewModels do not have (position, selection, ends, data).</summary>
    private static void CheckViewMatchesViewModels(string name)
    {
        var nodes = F.Nodes.ToDictionary(n => n.Id);
        var edges = F.Edges.ToDictionary(e => e.Id);
        var wrong = new List<string>();
        foreach (var n in Store.Nodes)
            if (!nodes.TryGetValue(n.Id, out var v) || v.Position != n.Position || v.Selected != n.Selected)
                wrong.Add($"node {n.Id} : ViewModel {n.Position} {n.Selected}, vue {v?.Position} {v?.Selected}");
        foreach (var e in Store.Edges)
            if (!edges.TryGetValue(e.Id, out var v) || v.Source != e.Source || v.SourceHandle != e.SourceHandle ||
                v.Target != e.Target || v.TargetHandle != e.TargetHandle || v.Selected != e.Selected ||
                !Equals(v.Data, e.Data) || v.MarkerEnd != e.MarkerEnd)
                wrong.Add("edge " + e.Id);
        Check(name + ": the view and the ViewModels say the same thing",
            wrong.Count == 0 && nodes.Count == Store.Nodes.Count && edges.Count == Store.Edges.Count,
            wrong.Count > 0 ? string.Join(" ; ", wrong) : $"{nodes.Count}/{Store.Nodes.Count} nodes, {edges.Count}/{Store.Edges.Count} edges");
    }

    private static async Task Connections()
    {
        await DragTo(Center(HandleOf("customers", "name", HandleType.Source)), Center(HandleOf("lines", "id", HandleType.Target)));
        await Task.Delay(300);
        Check("connection text -> int refused", Store.Edges.Count == 2, $"{Store.Edges.Count} edges");
        await DragTo(Center(HandleOf("customers", "id", HandleType.Source)), Center(HandleOf("lines", "id", HandleType.Target)));
        await Task.Delay(500);
        Check("connection int -> int accepted", Store.Edges.Count == 3, $"{Store.Edges.Count} edges");
        CheckAttached("connection: the new edge is attached");
    }

    /// <summary>
    ///     IsValidConnectionAsync: the handle is pending while the validator thinks, the release waits for its answer (the edge
    ///     only appears once it says yes), and a refusal creates nothing.
    /// </summary>
    private static async Task SlowValidation()
    {
        var calls = 0;
        var answer = false;
        F.IsValidConnectionAsync = async (_, ct) =>
        {
            calls++;
            await Task.Delay(1200, ct);
            return answer;
        };
        try
        {
            var target = HandleOf("lines", "id", HandleType.Target);
            var edges = Store.Edges.Count;

            // The answer is no: nothing is created, however long the release waited.
            await DragTo(Center(HandleOf("customers", "id", HandleType.Source)), Center(target));
            await Task.Delay(1800);
            Check("slow validation, refused: no connection", Store.Edges.Count == edges, $"{Store.Edges.Count} edges");
            Check("slow validation, refused: the validator was asked once (the hover answer is reused)", calls == 1, $"{calls} call(s)");
            Check("slow validation, refused: the handles return to rest", target.ConnectionStatus == HandleConnectionStatus.None,
                $"{target.ConnectionStatus}");

            // The answer is yes, after the release.
            answer = true;
            calls = 0;
            var status = HandleConnectionStatus.None;
            await DragHolding(Center(HandleOf("customers", "id", HandleType.Source)), (Center(target).X, Center(target).Y), async () =>
            {
                await Task.Delay(150);
                status = target.ConnectionStatus;
            });
            Check("slow validation: the target handle is pending while the validator thinks", status == HandleConnectionStatus.Pending, $"{status}");
            Check("slow validation: released before the answer, nothing is created yet", Store.Edges.Count == edges, $"{Store.Edges.Count} edges");
            await Task.Delay(1600);
            Check("slow validation: the connection is made once the validator says yes", Store.Edges.Count == edges + 1, $"{Store.Edges.Count} edges");
            Check("slow validation: the validator was asked once", calls == 1, $"{calls} call(s)");
            Check("slow validation: the handles return to rest", target.ConnectionStatus == HandleConnectionStatus.None, $"{target.ConnectionStatus}");
        }
        finally
        {
            F.IsValidConnectionAsync = null;
        }
    }

    private static async Task Controlled()
    {
        var locked = Position("audit");
        var free = Position("orders");
        var from = Title("audit");
        await DragTo(from, Offset(from, 90, 40));
        Check("controlled: the service refuses to move the locked table", Position("audit") == locked && Store.Refused.Contains("move of audit"),
            string.Join(", ", Store.Refused));
        await Task.Delay(600);
        await Click(Title("audit"));
        Key(VkDelete);
        await Task.Delay(400);
        Check("controlled: the service refuses to delete it", Store.Nodes.Count == 4);
        from = Title("orders");
        await DragTo(from, Offset(from, 60, 30));
        await Task.Delay(300);
        Check("controlled: entering another table moves it, only it", Position("orders") != free && Position("audit") == locked,
            $"orders {free} -> {Position("orders")}, audit {locked} -> {Position("audit")}");
    }

    private static async Task Reload()
    {
        var from = Title("orders");
        await DragTo(from, Offset(from, 60, 30));
        _window.Open(Schemas.Library());
        await Task.Delay(900);
        var hosts = Find<NodeHost>(F).ToList();
        var inside = hosts.All(h =>
        {
            var r = h.TransformToAncestor(F).TransformBounds(new Rect(0, 0, h.ActualWidth, h.ActualHeight));
            return r.Left >= -1 && r.Top >= -1 && r.Right <= F.ActualWidth + 1 && r.Bottom <= F.ActualHeight + 1;
        });
        Check("reload: the new schema is displayed and fitted", hosts.Count == 2 && inside, $"{hosts.Count} nodes");
        Check("reload: no selection", Store.Nodes.All(n => !n.Selected));
        F.Undo();
        await Task.Delay(400);
        Check("reload: undo does not bring back the old schema", Store.Nodes.Count == 2 && Find<NodeHost>(F).Count() == 2);
        CheckAttached("reload: the edges are attached");
    }

    private static async Task Json()
    {
        var json = _window.SaveDocument();
        _window.Open(Schemas.Library());
        await Task.Delay(600);
        _window.RestoreDocument(json);
        await Task.Delay(900);
        Check("JSON: the schema comes back with typed data", Store.Nodes.Count == 4 && Store.Nodes.All(n => n.Data is Table)
            && Store.Edges.All(e => e.Data is Relation));
        CheckAttached("JSON: the edges are attached");
        await Click(Center(Row("orders", "note")));
        Check("JSON: the column remains identifiable", _window.LogText == "click orders.note", _window.LogText);
    }

    private static async Task Background()
    {
        var tick = 0;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
        timer.Tick += (_, _) => Store.Tick(++tick % 2 == 0 ? "customers" : "orders");
        timer.Start();
        try
        {
            var zoom = F.Viewport.Zoom;
            var start = Position("orders");
            var from = Title("orders");
            await Drag(from, (from.X + 120, from.Y + 60), steps: 40);
            var end = Position("orders");
            var scale = VisualTreeHelper.GetDpi(F).DpiScaleX;
            Check("background updates: the drag ends at the right place",
                Math.Abs(end.X - start.X - 120 / scale / zoom) < 3 && Math.Abs(end.Y - start.Y - 60 / scale / zoom) < 3,
                $"{start} -> {end}, zoom {zoom:0.00}, scale {scale}");
            await Drag(Center(HandleOf("customers", "id", HandleType.Source)),
                (Center(HandleOf("lines", "id", HandleType.Target)).X, Center(HandleOf("lines", "id", HandleType.Target)).Y), steps: 40);
            await Task.Delay(300);
            Check("background updates: the connection succeeds", Store.Edges.Count == 3 && tick > 20, $"{Store.Edges.Count} edges, {tick} updates");
        }
        finally
        {
            timer.Stop();
        }
    }

    private static async Task Widgets()
    {
        // The locked table carries the controls; we frame it alone so that they are all on screen.
        F.Viewport = new Viewport(-380 + 200, -300 + 20, 1);
        await Task.Delay(500);
        var position = Position("audit");
        var viewport = F.Viewport;

        var button = Tagged<Button>("audit", "w-button");
        await Click(Center(button));
        Check("Button: the click acts", (string)button.Content == "clicks 1" && Still(), $"{button.Content}");

        var check = Tagged<CheckBox>("audit", "w-check");
        await Click(Screen(check, new Point(8, check.ActualHeight / 2)));
        Check("CheckBox: checked", check.IsChecked == true && Still());

        var combo = Tagged<ComboBox>("audit", "w-combo");
        await Click(Center(combo));
        await Task.Delay(500);
        var open = combo.IsDropDownOpen;
        if (open) await Click(Center((ComboBoxItem)combo.Items[1]));
        await Task.Delay(300);
        Check("ComboBox: the menu opens, the choice applies, the graph does not move", open && combo.SelectedIndex == 1 && !combo.IsDropDownOpen && Still(),
            $"ouvert={open}, index={combo.SelectedIndex}");

        var text = Tagged<TextBox>("audit", "w-text");
        await Click(Screen(text, new Point(text.ActualWidth - 6, text.ActualHeight / 2)));
        Key(VkA, ctrl: true);
        Key((byte)'Z');
        Key(VkSpace);
        Key((byte)'Z');
        Key(VkLeft);
        await Task.Delay(300);
        Check("TextBox: typing and focus kept", text.IsKeyboardFocused && text.Text == "z z" && Still(), $"« {text.Text} »");
        await Drag(Screen(text, new Point(4, text.ActualHeight / 2)), (Screen(text, new Point(40, 0)).X, Screen(text, new Point(0, text.ActualHeight / 2)).Y));
        Check("TextBox: dragging selects text without moving the node", text.SelectionLength > 0 && Still(), $"{text.SelectionLength} character(s)");

        var list = Tagged<ListBox>("audit", "w-list");
        await Click(Center((ListBoxItem)list.Items[0]));
        var scroll = Find<ScrollViewer>(list).First();
        MoveTo(Center(list));
        await Task.Delay(150);
        Wheel(-240);
        await Task.Delay(400);
        Check("ListBox: selection and wheel kept", list.SelectedIndex >= 0 && scroll.VerticalOffset > 0 && Still(),
            $"index {list.SelectedIndex}, scroll {scroll.VerticalOffset}, view {viewport} -> {F.Viewport}");

        var viewer = Tagged<ScrollViewer>("audit", "w-scroll");
        MoveTo(Center(viewer));
        await Task.Delay(150);
        Wheel(-240);
        await Task.Delay(400);
        Check("ScrollViewer: the wheel scrolls without zooming", viewer.VerticalOffset > 0 && Still(), $"scroll {viewer.VerticalOffset}");

        var grid = Tagged<DataGrid>("audit", "w-grid");
        grid.ItemsSource = new ObservableCollection<Column>(Enumerable.Range(0, 8).Select(i => new Column($"ligne{i}", "int")));
        await Task.Delay(500);
        var cell = Find<DataGridCell>(grid).First();
        await Click(Center(cell));
        var gridScroll = Find<ScrollViewer>(grid).First();
        MoveTo(Center(grid));
        await Task.Delay(150);
        Wheel(-240);
        await Task.Delay(400);
        Check("DataGrid: selection and wheel kept", grid.SelectedIndex >= 0 && gridScroll.VerticalOffset > 0 && Still(),
            $"index {grid.SelectedIndex}, scroll {gridScroll.VerticalOffset}");
        return;

        bool Still() => Position("audit") == position && F.Viewport == viewport;
    }

    private static async Task DragFromPalette()
    {
        var item = (ListBoxItem)_window.Tables.Items[0];
        var target = Screen(F, new Point(80, F.ActualHeight - 80));
        await Drag(Center(item), (target.X, target.Y), steps: 25, delay: 30);
        await Task.Delay(500);
        var added = Store.Nodes.Skip(4).Select(n => n.Id).ToList();
        var hosts = Find<NodeHost>(F).Select(h => h.Node?.Id).ToList();
        Check("palette: the drop adds the table", added.SequenceEqual(["invoices"]) && hosts.Contains("invoices"),
            $"added: {string.Join(",", added)} ; displayed: {string.Join(",", hosts)}");
    }

    private static async Task Large(bool virtualize)
    {
        F.OnlyRenderVisibleElements = virtualize;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Store.Load(Schemas.Large());
        F.Viewport = new Viewport(20, 20, 0.5);
        await _window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        await Task.Delay(1500);
        var shown = Find<NodeHost>(F).Count();
        var name = virtualize ? "200 tables virtualized" : "200 tables";
        _log($"INFO  {name}: {shown} nodes created, {clock.ElapsedMilliseconds} ms (wait included)");
        Check(name + ": displayed", virtualize ? shown is > 0 and < 200 : shown == 200, $"{shown}");
        // Far from the edges: otherwise the automatic scrolling adds its own movement.
        F.Viewport = new Viewport(150, 150, 0.5);
        await Task.Delay(1000);
        var before = Position("t0");
        var from = Title("t0");
        await DragTo(from, Offset(from, 50, 30));
        await Task.Delay(500);
        var scale = VisualTreeHelper.GetDpi(F).DpiScaleX;
        var after = Position("t0");
        Check(name + ": a drag moves the table by the right distance",
            Math.Abs(after.X - before.X - 100 / scale) < 4 && Math.Abs(after.Y - before.Y - 60 / scale) < 4, $"{before} -> {after}");
    }

    private static async Task OtherThread()
    {
        var tables = new ObservableCollection<TableViewModel>
        {
            new("customers", 0, 0, [new("id", "int", true), new("name", "text"), new("email", "text")]),
            new("orders", 380, 60, [new("id", "int", true), new("customer_id", "int")])
        };
        var links = new ObservableCollection<RelationViewModel> { new("r", "customers", "id", "orders", "customer_id") };
        var window = new Window { Width = 900, Height = 600, Topmost = true, Resources = _window.Resources, WindowStartupLocation = WindowStartupLocation.CenterScreen };
        var view = new FlowView
        {
            FitViewOnInit = true,
            NodeMapping = new NodeMapping { SelectedPath = "IsSelected", TypePath = "Type" },
            EdgeMapping = new EdgeMapping { SourceHandlePath = "SourceColumn", TargetHandlePath = "TargetColumn", TypePath = "Type" }
        };
        _window.UseViewModelTemplates(view);
        view.NodesSource = tables;
        view.EdgesSource = links;
        window.Content = view;
        window.Show();
        try
        {
            await Task.Delay(1200);
            NodeHost Of(string id) => Find<NodeHost>(view).First(h => h.Node?.Id == id);
            (bool, string) Customer()
            {
                var host = Of("customers");
                var row = Find<Grid>(host).First(g => g.Tag as string == "id");
                var handle = Find<Handle>(row).First(h => h.Type == HandleType.Source);
                var real = handle.TransformToAncestor(host).Transform(new Point(handle.ActualWidth / 2, handle.ActualHeight / 2));
                var known = host.Handles.FirstOrDefault(h => h.Id == "id" && h.Type == HandleType.Source);
                var y = known == null ? double.NaN : known.Y + known.Height / 2;
                return (Math.Abs(y - real.Y) < 1.5, $"measured {y:0}, displayed {real.Y:0}");
            }

            tables[0].Columns.Move(0, 2); // same node size, same containers
            await Task.Delay(600);
            var (moved, detail) = Customer();
            Check("MVVM: columns reordered (ObservableCollection.Move), the edges follow", moved, detail);

            Exception? failure = null;
            await Task.Run(() =>
            {
                try
                {
                    window.Dispatcher.Invoke(() =>
                    {
                        tables[0].Columns.Insert(0, new Column("from_thread", "int"));
                        tables[0].Rows = 7;
                    });
                }
                catch (Exception ex)
                {
                    failure = ex;
                }
            });
            await Task.Delay(600);
            var (followed, detail2) = Customer();
            Check("MVVM: a change from another thread, sent back to the interface thread, is followed", failure == null && followed, failure?.Message ?? detail2);

            var title = Find<Border>(Of("orders")).First(b => b.Tag as string == "title");
            var from = Screen(title, new Point(60, 12));
            var x = tables[1].X;
            await Drag(from, (from.X + 60, from.Y + 30));
            Check("MVVM: a drag writes into the ViewModel", tables[1].X > x + 20, $"{x} -> {tables[1].X:0}");
        }
        finally
        {
            window.Close();
        }
    }
}
