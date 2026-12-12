using static demo.Sim;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Wpflow.Core;
using Wpflow.Wpf;

namespace demo;

/// <summary>
///     Self-test of the examples window (WPFLOW_EXAMPLES=selftest + WPFLOW_SCREENSHOT): drives the real mouse and the
///     real Windows keyboard to check groups, keyboard, toolbar, drag and drop, connection modes, extent, theme,
///     JSON and virtualization. Each check is written to the .log as "OK/FAIL".
/// </summary>
internal static class ExamplesSelfTest
{


    private static Action<string> _log = _ => { };
    private static ExamplesWindow _win = null!;
    private static string _base = "";

    private static void Check(string name, bool ok, string detail = "") => _log(SelfTestReport.Line(name, ok, detail));

    public static async Task Run(ExamplesWindow win, string screenshotPath, Action<string> log)
    {
        _win = win;
        _log = log;
        _base = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(screenshotPath)!,
            System.IO.Path.GetFileNameWithoutExtension(screenshotPath));

        await Tab(0);
        await Shot("edges");
        Check("edges: 10 nodes and 5 edges displayed", win.Edges.Nodes.Count == 10 && win.Edges.Edges.Count == 5);
        // Animated edge: the dashes scroll, so two captures spaced in time differ (nothing else is animated here).
        var animA = Snapshot(win.Edges);
        await Task.Delay(260);
        var animB = Snapshot(win.Edges);
        Check("animated edge: the dashes scroll", !animA.SequenceEqual(animB));
        var overridden = (win.Edges.ThemeBrush("Flow.Edge") as SolidColorBrush)?.Color;
        var inherited = (win.Edges.ThemeBrush("Flow.Background") as SolidColorBrush)?.Color;
        Check("theme: the key overridden in FlowView.Resources wins, the rest comes from the theme",
            overridden == Color.FromRgb(0x1b, 0x86, 0xd6) && inherited == Colors.White, $"Flow.Edge={overridden}, Flow.Background={inherited}");

        await Groups();
        await Tools();
        await Palette();
        await Layout();
        await Options();
        await Gestures();
        await Gestures2();
        await ClickedElement();
        await Customization();
        await Mvvm();
        await Ports();
        await Perf();
    }

    // ---------------- scenarios ----------------

    private static async Task Groups()
    {
        await Tab(1);
        var f = _win.Groups;
        await Shot("groups-initial");

        var g1 = Host(f, "g1");
        var before = Abs(f, "c1");
        var start = Screen(g1, new Point(40, 12));
        await Drag(start, (start.X + 60, start.Y + 40));
        var after = Abs(f, "c1");
        Check("group: the children follow the parent",
            Math.Abs(after.X - before.X - 60 / f.Viewport.Zoom) < 1.5 && Math.Abs(after.Y - before.Y - 40 / f.Viewport.Zoom) < 1.5,
            $"c1 {before} -> {after}");

        // A child dragged very far stays in the group (extent: parent).
        var c2 = Host(f, "c2");
        var p = Screen(c2, new Point(c2.ActualWidth / 2, c2.ActualHeight / 2));
        await Drag(p, (p.X + 500, p.Y + 400));
        var rel = f.Nodes.First(n => n.Id == "c2");
        var parent = f.Nodes.First(n => n.Id == "g1");
        Check("groupe: extent parent",
            rel.Position.X <= parent.FixedWidth!.Value - rel.Width!.Value + 0.5 &&
            rel.Position.Y <= parent.FixedHeight!.Value - rel.Height!.Value + 0.5,
            $"c2 relatif {rel.Position}, parent {parent.FixedWidth}x{parent.FixedHeight}");

        // Keyboard: Tab selects, arrows move, Ctrl+Z undoes, Esc deselects.
        var empty = Screen(f, new Point(f.ActualWidth - 80, 80));
        await Click(empty);
        Key(VkTab);
        await Task.Delay(200);
        var firstSelected = f.Nodes.FirstOrDefault(n => n.Selected)?.Id;
        Check("keyboard: Tab selects the first node", firstSelected == "g1", firstSelected ?? "none");
        Key(VkTab);
        await Task.Delay(200);
        var second = f.Nodes.FirstOrDefault(n => n.Selected)?.Id;
        Check("keyboard: Tab next", second == "c1", second ?? "none");

        var posBefore = f.Nodes.First(n => n.Id == "c1").Position;
        Key(VkRight);
        Key(VkRight);
        await Task.Delay(200);
        var posAfter = f.Nodes.First(n => n.Id == "c1").Position;
        Check("keyboard: arrows move by 5 px", Math.Abs(posAfter.X - posBefore.X - 10) < 0.01, $"{posBefore} -> {posAfter}");
        Key(VkZ, ctrl: true);
        await Task.Delay(200);
        var undone = f.Nodes.First(n => n.Id == "c1").Position;
        Check("keyboard: Ctrl+Z undoes a keyboard movement", undone.X < posAfter.X, $"{posAfter} -> {undone}");
        Key(VkEscape);
        await Task.Delay(200);
        Check("keyboard: Esc deselects", f.Nodes.All(n => !n.Selected));

        // Accessibility: the peers exist and expose name + selection.
        var peer = System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(Host(f, "c1"));
        Check("accessibility: node peer", peer is NodeHostAutomationPeer && peer.GetName().Contains("Child 1"), peer?.GetName() ?? "null");
        var flowPeer = System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(f);
        Check("accessibility: surface peer", flowPeer is FlowViewAutomationPeer, flowPeer?.GetClassName() ?? "null");

        // Deleting the group: the children go with it.
        var gp = Screen(Host(f, "g1"), new Point(40, 12));
        await Click(gp);
        Key(VkDelete);
        await Task.Delay(300);
        Check("group: deleting the parent deletes the children", f.Nodes.Count == 1 && f.Nodes[0].Id == "free",
            string.Join(",", f.Nodes.Select(n => n.Id)));
        await Shot("groups-after");
    }

    private static async Task Tools()
    {
        await Tab(2);
        var f = _win.Tools;
        var t1 = Host(f, "t1");
        await Click(Screen(t1, new Point(30, 40)));
        await Task.Delay(300);
        var toolbar = Find<NodeToolbar>(t1).First();
        Check("toolbar: visible when the node is selected", toolbar.Visibility == Visibility.Visible && toolbar.ActualHeight > 0);
        var resizer = Find<NodeResizer>(t1).First();
        Check("resizer: visible when the node is selected", resizer.Visibility == Visibility.Visible);
        await Shot("tools");

        var dup = Find<Button>(t1).First(b => (string)b.Content == "Duplicate");
        await Click(Screen(dup, new Point(dup.ActualWidth / 2, dup.ActualHeight / 2)));
        await Task.Delay(400);
        Check("toolbar: the Duplicate button works", f.Nodes.Count == 3, $"{f.Nodes.Count} nodes");
    }

    private static async Task Palette()
    {
        await Tab(3);
        var f = _win.Palette;
        var item = Find<Border>(_win).First(b => b.Tag is "default");
        var from = Screen(item, new Point(item.ActualWidth / 2, item.ActualHeight / 2));
        var to = Screen(f, new Point(f.ActualWidth / 2, f.ActualHeight / 2));
        await Drag(from, (to.X, to.Y), steps: 25, delay: 30);
        await Task.Delay(500);
        Check("palette: drag and drop adds a node", f.Nodes.Count == 2, $"{f.Nodes.Count} nodes");
        if (f.Nodes.Count == 2)
        {
            var dropped = f.Nodes[1];
            var expected = f.ScreenToFlow(f.PointFromScreen(to));
            Check("palette: drop position", Math.Abs(dropped.Position.X + 75 - expected.X) < 3, $"{dropped.Position} ~ {expected}");
        }
    }

    private static async Task Layout()
    {
        await Tab(4);
        var f = _win.Layout;
        await Task.Delay(500);
        _win.OnAutoLayout(null, null);
        await Task.Delay(800);
        var x = f.Nodes.ToDictionary(n => n.Id, n => n.Position.X);
        Check("layout: layers from left to right", x["a"] < x["b"] && x["b"] < x["d"] && x["d"] < x["f"] && x["a"] == 0,
            string.Join(" ", x.Select(kv => $"{kv.Key}={kv.Value:0}")));
        await Shot("layout");
    }

    private static async Task Options()
    {
        await Tab(5);
        var f = _win.Options;
        await Task.Delay(500);

        // Strict: source to source refused.
        var edgesBefore = f.Edges.Count;
        await ConnectSources(f, "oE", "oA");
        Check("strict: source to source refused", f.Edges.Count == edgesBefore, $"{f.Edges.Count} edges, last: {f.Edges.Last()}");

        // Loose: accepted.
        _win.Loose.IsChecked = true;
        _win.OnOptionsChanged(null, null);
        await ConnectSources(f, "oE", "oA");
        Check("loose: source to source accepted", f.Edges.Count == edgesBefore + 1, $"{f.Edges.Count} edges");

        // isValidConnection: refused with the predicate, accepted without.
        _win.NoSelf.IsChecked = true;
        _win.OnOptionsChanged(null, null);
        var n = f.Edges.Count;
        await ConnectSources(f, "oA", "oD");
        Check("isValidConnection: refuses the connections to Node D", f.Edges.Count == n, $"{f.Edges.Count} edges");
        _win.NoSelf.IsChecked = false;
        _win.OnOptionsChanged(null, null);
        await ConnectSources(f, "oA", "oD");
        Check("isValidConnection: the same connection passes without the predicate", f.Edges.Count == n + 1, $"{f.Edges.Count} edges");

        // translateExtent: an extreme pan stays within the limits (or centered if the extent is smaller than the view).
        _win.Extent.IsChecked = true;
        _win.OnOptionsChanged(null, null);
        var start = Screen(f, new Point(f.ActualWidth - 60, 60)); // on the background: the minimap and the controls are at the bottom
        await Drag(start, (start.X - 700, start.Y + 500));
        var visible = ViewportMath.GetVisibleRect(f.Viewport, f.ActualWidth, f.ActualHeight);
        var extent = new Wpflow.Core.Rect(-100, -100, 800, 500);
        var xOk = visible.X >= extent.X - 1 && visible.Right <= extent.Right + 1 || visible.Width > extent.Width && Math.Abs(visible.Center.X - extent.Center.X) < 1;
        var yOk = visible.Y >= extent.Y - 1 && visible.Bottom <= extent.Bottom + 1 || visible.Height > extent.Height && Math.Abs(visible.Center.Y - extent.Center.Y) < 1;
        Check("translateExtent: pan limited", xOk && yOk, $"visible {visible} in {extent}");
        _win.Extent.IsChecked = false;
        _win.OnOptionsChanged(null, null);

        // Space + drag on a node: the view moves, the node stays in place.
        var nodeB = Host(f, "oB");
        var nodePos = f.Nodes.First(x => x.Id == "oB").Position;
        var vpBefore = f.Viewport;
        var nb = Screen(nodeB, new Point(nodeB.ActualWidth / 2, 12));
        KeyDown(VkSpace);
        await Drag(nb, (nb.X + 50, nb.Y + 30));
        KeyRelease(VkSpace);
        await Task.Delay(200);
        Check("space + drag: moves the view without moving the node",
            f.Nodes.First(x => x.Id == "oB").Position == nodePos && Math.Abs(f.Viewport.X - vpBefore.X - 50) < 2,
            $"viewport {vpBefore.X:0}->{f.Viewport.X:0}");
        f.FitView();

        // JSON: export then import give back the same graph.
        var nodesBefore = f.Nodes.Select(x => (x.Id, x.Position)).ToList();
        _win.OnExport(null, null);
        var json = _win.Json.Text;
        f.Nodes = [];
        f.Edges = [];
        _win.OnImport(null, null);
        await Task.Delay(300);
        Check("json: export/import identiques", f.Nodes.Select(x => (x.Id, x.Position)).SequenceEqual(nodesBefore) && json.Contains("\"viewport\""),
            $"{f.Nodes.Count} nodes, {f.Edges.Count} edges");

        // Dark theme.
        _win.Dark.IsChecked = true;
        _win.OnOptionsChanged(null, null);
        await Task.Delay(600);
        f.FitView();
        await Task.Delay(400);
        var bg = (f.ThemeBrush("Flow.Background") as SolidColorBrush)?.Color;
        Check("dark theme applied", bg == Color.FromRgb(0x14, 0x14, 0x14), $"background {bg}");
        await Shot("dark");
        _win.Dark.IsChecked = false;
        _win.OnOptionsChanged(null, null);
    }

    /// <summary>Gestures added by the P2/P3 batches: hover, double-click, click-to-connect, selection, copy-paste, auto-scrolling, wheel.</summary>
    private static async Task Gestures()
    {
        await Tab(5);
        var f = _win.Options;
        f.FitView();
        await Task.Delay(500);

        // Hover: entering then leaving a node raises the events.
        int enter = 0, leave = 0;
        f.NodeMouseEnter += (_, _) => enter++;
        f.NodeMouseLeave += (_, _) => leave++;
        MoveTo(Empty());
        await Task.Delay(150);
        var b = Host(f, "oB");
        MoveTo(Screen(b, new Point(b.ActualWidth / 2, b.ActualHeight / 2)));
        await Task.Delay(200);
        MoveTo(Empty());
        await Task.Delay(200);
        Check("survol: NodeMouseEnter puis NodeMouseLeave", enter >= 1 && leave >= 1, $"enter={enter}, leave={leave}");

        // Double-click on a node, then on the background (animated ×2 zoom).
        var doubles = 0;
        f.NodeDoubleClick += (_, _) => doubles++;
        await DoubleClick(Screen(b, new Point(b.ActualWidth / 2, b.ActualHeight / 2)));
        Check("double-click: NodeDoubleClick raised", doubles == 1, $"{doubles}");
        var zoom0 = f.Viewport.Zoom;
        await DoubleClick(Empty());
        await Task.Delay(500);
        Check("double-click on the background: ×2 zoom (animated)", f.Viewport.Zoom > zoom0 * 1.5 || f.Viewport.Zoom >= f.MaxZoom - 0.01,
            $"zoom {zoom0:0.00} -> {f.Viewport.Zoom:0.00}");
        f.FitView();
        await Task.Delay(400);

        // Two-click connection.
        f.ConnectOnClick = true;
        var (hs, ht) = UnlinkedHandles(f, _ => true, _ => true);
        var edgesBefore = f.Edges.Count;
        ClickConnectEndEvent? ended = null;
        f.ClickConnectEnded += (_, e) => ended = new ClickConnectEndEvent(e.IsValid);
        await Click(Screen(hs, new Point(hs.ActualWidth / 2, hs.ActualHeight / 2)));
        var armed = f.IsConnecting && f.ConnectionState != null;
        MoveTo(Screen(ht, new Point(ht.ActualWidth / 2, ht.ActualHeight / 2)));
        await Task.Delay(200);
        var preview = f.ConnectionState;
        await Click(Screen(ht, new Point(ht.ActualWidth / 2, ht.ActualHeight / 2)));
        Check("connectOnClick: two clicks create the edge", armed && f.Edges.Count == edgesBefore + 1 && ended is { Valid: true } && !f.IsConnecting,
            $"armed={armed}, edges {edgesBefore}->{f.Edges.Count}, end={ended}, IsConnecting={f.IsConnecting}");
        Check("connection: the state exposes the target and its validity during the gesture", preview is { IsValid: true, ToNodeId: not null }, $"{preview}");

        // Esc cancels a click-to-connect.
        await Click(Screen(hs, new Point(hs.ActualWidth / 2, hs.ActualHeight / 2)));
        Key(VkEscape);
        await Task.Delay(200);
        Check("connectOnClick: Esc cancels", !f.IsConnecting && f.ConnectionState == null && f.Edges.Count == edgesBefore + 1);
        f.ConnectOnClick = false;

        // Selection rectangle: partial then full, and selection of the edges between selected nodes.
        f.FitView();
        await Task.Delay(400);
        var bc = BC();
        f.AutoPanOnSelection = false; // the start corner is less than 40 px from the edge: otherwise the view would scroll
        f.SelectionMode = FlowSelectionMode.Full;
        await ShiftDrag((bc.X, bc.Y));
        var fullSelected = f.Nodes.First(n => n.Id == "oB").Selected;
        f.SelectionMode = FlowSelectionMode.Partial;
        await ShiftDrag((bc.X, bc.Y));
        var partialSelected = f.Nodes.First(n => n.Id == "oB").Selected;
        Check("selection: Full requires the whole node, Partial touches it", !fullSelected && partialSelected, $"full={fullSelected}, partial={partialSelected}, selection={string.Join(",", f.Nodes.Where(n => n.Selected).Select(n => n.Id))}, bc={bc}, oB={b.PointToScreen(new Point(0, 0))} {b.ActualWidth}x{b.ActualHeight}, view={Screen(f, new Point(0, 0))} {f.ActualWidth}x{f.ActualHeight}");
        var corner = Screen(f, new Point(f.ActualWidth - 10, f.ActualHeight - 10));
        await ShiftDrag((corner.X, corner.Y));
        Check("selection: the edges between selected nodes are selected too",
            f.Nodes.All(n => n.Selected) && f.Edges.Count > 0 && f.Edges.All(e => e.Selected),
            $"{f.Nodes.Count(n => n.Selected)}/{f.Nodes.Count} nodes, {f.Edges.Count(e => e.Selected)}/{f.Edges.Count} edges");

        f.AutoPanOnSelection = true;

        // Copy-paste with the keyboard (the click gives the focus and selects oB).
        f.FitView();
        await Task.Delay(400);
        bc = BC();
        await Click(Empty()); // deselects everything
        await Click(bc);
        var nodesBefore = f.Nodes.Count;
        Key(VkC, ctrl: true);
        Key(VkV, ctrl: true);
        await Task.Delay(300);
        Check("copy-paste: Ctrl+C / Ctrl+V duplicate the selected node",
            f.Nodes.Count == nodesBefore + 1 && f.Nodes.Any(n => n.Id == "oB-copy" && n.Selected), $"{nodesBefore} -> {f.Nodes.Count} nodes, selection={string.Join(",", f.Nodes.Where(n => n.Selected).Select(n => n.Id))}, focus={System.Windows.Input.Keyboard.FocusedElement}");
        Key(VkZ, ctrl: true);
        await Task.Delay(250);
        Check("copier-coller: annulable", f.Nodes.Count == nodesBefore, $"{f.Nodes.Count} nodes");

        // Wheel: scrolling instead of zooming with PanOnScroll.
        f.FitView();
        await Task.Delay(400);
        f.PanOnScroll = true;
        var vp = f.Viewport;
        MoveTo(Empty());
        await Task.Delay(150);
        Wheel(120);
        await Task.Delay(300);
        Check("panOnScroll: the wheel moves the view without zooming",
            Math.Abs(f.Viewport.Zoom - vp.Zoom) < 1e-6 && Math.Abs(f.Viewport.Y - vp.Y - 60) < 2, $"{vp} -> {f.Viewport}");
        f.PanOnScroll = false;

        // Auto-scrolling: a node held near the right edge scrolls the view.
        f.FitView();
        await Task.Delay(400);
        var before = f.Viewport;
        var nb = Screen(b, new Point(b.ActualWidth / 2, 12));
        var edge = Screen(f, new Point(f.ActualWidth - 8, 0));
        await DragHolding(nb, (edge.X, nb.Y), () => Task.Delay(700));
        Check("auto-scrolling: the view scrolls when a node is dragged towards the edge", f.Viewport.X < before.X - 20, $"x {before.X:0} -> {f.Viewport.X:0}");
        f.FitView();
        await Task.Delay(300);
        return;

        Point Empty() => Screen(f, new Point(10, 10)); // corner of the view: empty after a fit with a margin (the window may move)

        // Selection rectangle drawn from the empty corner with Shift held.
        async Task ShiftDrag((double X, double Y) to)
        {
            KeyDown(VkShift);
            await Task.Delay(200); // lets Keyboard.Modifiers catch up
            await Drag(Empty(), to);
            KeyRelease(VkShift);
        }

        Point BC() => Screen(b, new Point(b.ActualWidth / 2, b.ActualHeight / 2));
    }

    private sealed record ClickConnectEndEvent(bool Valid);

    private static DataTemplate CardTemplate(bool grip, bool noDrag)
    {
        var root = new FrameworkElementFactory(typeof(Grid));
        root.SetValue(FrameworkElement.WidthProperty, 150.0);
        root.SetValue(FrameworkElement.HeightProperty, 60.0);
        var card = new FrameworkElementFactory(typeof(Border));
        card.SetValue(Border.BackgroundProperty, Brushes.White);
        card.SetValue(Border.BorderBrushProperty, Brushes.Black);
        card.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        root.AppendChild(card);
        if (grip)
        {
            var handle = new FrameworkElementFactory(typeof(Border));
            handle.SetValue(FrameworkElement.HeightProperty, 16.0);
            handle.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Top);
            handle.SetValue(Border.BackgroundProperty, Brushes.LightSkyBlue);
            handle.SetValue(NodeHost.DragHandleProperty, "grip");
            root.AppendChild(handle);
        }

        if (noDrag) root.SetValue(FlowView.NoDragProperty, true);
        return new DataTemplate { VisualTree = root };
    }

    /// <summary>Drag handle (<c>DragHandle</c>), <c>NoDrag</c>, <c>PanOnDrag</c>, <c>SelectionOnDrag</c> and <c>DefaultEdgeOptions</c>, with the real mouse.</summary>
    private static async Task Gestures2()
    {
        await Tab(5);
        var f = _win.Options;
        f.Resources["wpflow-node-grip"] = CardTemplate(true, false);
        f.Resources["wpflow-node-nodrag"] = CardTemplate(false, true);
        var added = f.Nodes.ToList();
        added.Add(new Node("gripN", new XYPosition(-250, -140), Type: "grip", DragHandle: "grip"));
        added.Add(new Node("lockN", new XYPosition(-250, -40), Type: "nodrag"));
        f.Nodes = added;
        await Task.Delay(600);
        f.FitView();
        await Task.Delay(500);

        // DragHandle: dragging the body of the node does not move it (the view scrolls), dragging the handle moves it.
        var grip = Host(f, "gripN");
        var before = f.Nodes.First(n => n.Id == "gripN").Position;
        var vp = f.Viewport;
        var body = Screen(grip, new Point(75, 40));
        await Drag(body, (body.X + 60, body.Y + 30));
        var afterBody = f.Nodes.First(n => n.Id == "gripN").Position;
        Check("dragHandle: dragging the body does not move the node (the view scrolls)", afterBody == before && f.Viewport.X > vp.X + 30,
            $"node {before} -> {afterBody}, vue {vp.X:0} -> {f.Viewport.X:0}");
        grip = Host(f, "gripN");
        var handle = Screen(grip, new Point(75, 8));
        await Drag(handle, (handle.X + 60, handle.Y + 30));
        var afterGrip = f.Nodes.First(n => n.Id == "gripN").Position;
        Check("dragHandle: dragging the handle moves the node", afterGrip.X > before.X + 30, $"{before} -> {afterGrip}");

        // NoDrag: a node whose content is marked does not move.
        var lockHost = Host(f, "lockN");
        var lockBefore = f.Nodes.First(n => n.Id == "lockN").Position;
        var lp = Screen(lockHost, new Point(75, 30));
        await Drag(lp, (lp.X + 60, lp.Y + 30));
        Check("noDrag: the marked content prevents the movement", f.Nodes.First(n => n.Id == "lockN").Position == lockBefore);

        // PanOnDrag false: dragging the background no longer moves the view.
        f.PanOnDrag = false;
        var empty = Screen(f, new Point(10, f.ActualHeight / 2));
        var vp2 = f.Viewport;
        await Drag(empty, (empty.X + 80, empty.Y + 40));
        Check("panOnDrag false: the view stays in place", f.Viewport == vp2, $"{vp2} -> {f.Viewport}");
        f.PanOnDrag = true;

        // SelectionOnDrag: dragging the background draws a rectangle (without Shift).
        f.SelectionOnDrag = true;
        f.AutoPanOnSelection = false;
        var oB = Host(f, "oB");
        var target = Screen(oB, new Point(oB.ActualWidth / 2, oB.ActualHeight / 2));
        await Drag(Screen(f, new Point(10, 10)), (target.X, target.Y));
        Check("selectionOnDrag: dragging on the background selects", f.Nodes.First(n => n.Id == "oB").Selected);
        f.SelectionOnDrag = false;
        f.AutoPanOnSelection = true;

        // DefaultEdgeOptions: the edge created with the mouse takes the default type and animation.
        f.DefaultEdgeOptions = new Edge("", "", "", Type: "smoothstep", Animated: true);
        f.ConnectionMode = ConnectionMode.Strict;
        var (hs, ht) = UnlinkedHandles(f, n => n.Type is "default" or "input", n => n.Type is "default" or "output");
        var count = f.Edges.Count;
        await Drag(Screen(hs, new Point(hs.ActualWidth / 2, hs.ActualHeight / 2)), (Screen(ht, new Point(ht.ActualWidth / 2, ht.ActualHeight / 2)).X, Screen(ht, new Point(ht.ActualWidth / 2, ht.ActualHeight / 2)).Y));
        var created = f.Edges.LastOrDefault();
        Check("defaultEdgeOptions: the new edge takes the type and the animation", f.Edges.Count == count + 1 && created is { Type: "smoothstep", Animated: true },
            $"{count} -> {f.Edges.Count}, {created?.Type}/{created?.Animated}");
        f.DefaultEdgeOptions = null;
        f.Nodes = f.Nodes.Where(n => n.Id is not ("gripN" or "lockN")).ToList();
        f.FitView();
        await Task.Delay(300);
    }

    // A "table" with two columns: each row is marked by FlowView.TargetData, the header is not.
    private static DataTemplate TableTemplate()
    {
        var root = new FrameworkElementFactory(typeof(StackPanel));
        root.SetValue(FrameworkElement.WidthProperty, 160.0);
        root.SetValue(Panel.BackgroundProperty, Brushes.White);
        foreach (var column in new[] { null, "id", "client_id" })
        {
            var row = new FrameworkElementFactory(typeof(Border));
            row.SetValue(FrameworkElement.HeightProperty, 26.0);
            row.SetValue(Border.BackgroundProperty, column == null ? Brushes.LightSkyBlue : Brushes.White);
            if (column != null) row.SetValue(FlowView.TargetDataProperty, column);
            // The element actually clicked is the text: the data is read on its parent.
            var text = new FrameworkElementFactory(typeof(TextBlock));
            text.SetValue(TextBlock.TextProperty, column ?? "commandes");
            text.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            text.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            row.AppendChild(text);
            root.AppendChild(row);
        }

        return new DataTemplate { VisualTree = root };
    }

    /// <summary>Knowing which element of a node was clicked, double-clicked or targeted by the context menu (events and commands).</summary>
    private static async Task ClickedElement()
    {
        await Tab(5);
        var f = _win.Options;
        var saved = f.Nodes;
        f.Resources["wpflow-node-table"] = TableTemplate();
        f.Nodes = [..saved, new Node("table", new XYPosition(-250, -140), Type: "table")];
        await Task.Delay(500);
        f.FitView();
        await Task.Delay(500);

        var clicks = new List<ElementEventArgs>();
        var doubles = new List<ElementEventArgs>();
        var menus = new List<ElementEventArgs>();
        var panes = new List<ElementEventArgs>();
        EventHandler<ElementEventArgs> onClick = (_, e) => clicks.Add(e), onDouble = (_, e) => doubles.Add(e),
            onMenu = (_, e) => menus.Add(e), onPane = (_, e) => panes.Add(e);
        f.NodeClick += onClick;
        f.NodeDoubleClick += onDouble;
        f.NodeContextMenuRequested += onMenu;
        f.PaneClick += onPane;

        var texts = Find<TextBlock>(Host(f, "table")).ToList();

        await Click(Row(2));
        Check("clicked element: NodeClick gives the column", clicks.Count == 1 && Equals(clicks[0].TargetData, "client_id") && clicks[0].OriginalSource != null,
            $"{clicks.Count} clic(s), {clicks.LastOrDefault()?.TargetData}");
        await Task.Delay(600); // beyond the double-click delay
        await Click(Row(0));
        Check("clicked element: without a mark (header), TargetData is null", clicks.Count == 2 && clicks[1].TargetData == null, $"{clicks.LastOrDefault()?.TargetData}");
        await Task.Delay(600);

        var zoom = f.Viewport.Zoom;
        await DoubleClick(Row(1));
        Check("clicked element: NodeDoubleClick gives the column, without zoom",
            doubles.Count == 1 && Equals(doubles[0].TargetData, "id") && Math.Abs(f.Viewport.Zoom - zoom) < 1e-9,
            $"{doubles.Count}, {doubles.LastOrDefault()?.TargetData}");

        await RightClick(Row(2));
        Check("clicked element: the context menu gives the column", menus.Count == 1 && Equals(menus[0].TargetData, "client_id"),
            $"{menus.Count}, {menus.LastOrDefault()?.TargetData}");

        await Click(Screen(f, new Point(10, 10)));
        Check("clicked element: on the background, TargetData is null", panes.Count == 1 && panes[0].TargetData == null);

        var before = clicks.Count;
        var from = Row(2);
        await Drag(from, (from.X + 50, from.Y + 30));
        Check("clicked element: a drag is not a click", clicks.Count == before, $"{before} -> {clicks.Count}");

        object? parameter = null;
        f.NodeClickCommand = new ParameterCommand(p => parameter = p);
        texts = Find<TextBlock>(Host(f, "table")).ToList();
        await Task.Delay(600);
        await Click(Row(1));
        Check("commands: by default, the parameter stays the element", parameter is Node { Id: "table" }, $"{parameter?.GetType().Name}");
        f.CommandsReceiveEventArgs = true;
        await Task.Delay(600);
        await Click(Row(2));
        Check("commands: with CommandsReceiveEventArgs, the command receives the column",
            parameter is ElementEventArgs { Id: "table", TargetData: "client_id" }, $"{parameter?.GetType().Name}");

        f.CommandsReceiveEventArgs = false;
        f.NodeClickCommand = null;
        f.NodeClick -= onClick;
        f.NodeDoubleClick -= onDouble;
        f.NodeContextMenuRequested -= onMenu;
        f.PaneClick -= onPane;
        f.Nodes = saved;
        f.FitView();
        await Task.Delay(300);
        return;

        Point Row(int i) => Center(texts[i]);
    }

    private sealed class ParameterCommand(Action<object?> execute) : System.Windows.Input.ICommand
    {
        public event EventHandler? CanExecuteChanged
        {
            add { }
            remove { }
        }

        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => execute(parameter);
    }

    private static async Task Perf()
    {
        await Tab(6);
        _win.OnLoadMany(null, null);
        await Task.Delay(6000);
        _win.UpdatePerfStatus();
        var visibleCount = _win.CountVisibleNodes();
        Check("virtualization: only the visible nodes are rendered", visibleCount > 0 && visibleCount < 1000,
            $"{_win.Perf.Nodes.Count} nodes, {visibleCount} rendus");
        await Shot("perf");

        // After a pan, new nodes are rendered.
        var f = _win.Perf;
        f.Viewport = new Viewport(-3000, -1500, 0.6);
        await Task.Delay(1500);
        var after = _win.CountVisibleNodes();
        Check("virtualization: the pan shows other nodes", after > 0 && after < 1000, $"{after} rendus");
        var someMeasured = f.Nodes.Count(n => n.Rect != null);
        Check("virtualization: the nodes that entered the view are measured", someMeasured > 0, $"{someMeasured} measured");
    }

    private static async Task Customization()
    {
        await Tab(7);
        var view = (CustomizationExample)((TabItem)_win.TabsControl.Items[7]).Content;
        var f = view.Flow;
        await Task.Delay(800);
        await Shot("custom-initial");

        var hosts = Find<NodeHost>(f).ToList();
        Check("custom: the \"default\" template redefined by a resource is used by all the nodes",
            hosts.Count == 4 && hosts.All(h => Find<Border>(h).Any(b => b.Tag as string == "custom-default")), $"{hosts.Count} nodes");
        var handles = Find<Handle>(f).ToList();
        Check("custom: the handles take the template and the size of the implicit style",
            handles.Count == 8 && handles.All(h => h.Template != null && h.Width == 14 && h.ActualWidth > 12), $"{handles.Count} handles");

        var wave = Find<EdgeVisual>(f).First(v => v.EdgeId == "wave");
        Check("custom: the \"wave\" edge type comes from an IEdgePathProvider resource",
            wave.PathData!.Count(c => c == 'L') > 10 && wave.HasCustomEndMarker, $"{wave.PathData!.Count(c => c == 'L')} segments");
        Check("custom: the built-in types stay drawn directly, \"pulse\" by its template",
            Find<EdgeVisual>(f).Count() == 3 && Find<EdgeTemplateVisual>(f).Count() == 1);
        Check("custom: the label of a type comes from the template \"wpflow-edge-label-pulse\"",
            Find<EdgeLabel>(f).Select(l => l.EdgeId).SequenceEqual(["pulse"]));

        await Click(OnEdge(Geometry.Parse(wave.PathData!)));
        await Task.Delay(250);
        Check("custom: a click on the \"wave\" edge selects it", f.Edges.First(e => e.Id == "wave").Selected);

        var templated = Find<EdgeTemplateVisual>(f).First();
        await Click(OnEdge(((EdgeRenderContext)templated.Content).Geometry));
        await Task.Delay(250);
        Check("custom: a click on the templated edge (\"pulse\") selects it", f.Edges.First(e => e.Id == "pulse").Selected);

        // Mouse connection between two diamond handles.
        var before = f.Edges.Count;
        var src = Find<Handle>(Find<NodeHost>(f).First(h => h.Node?.Id == "b")).First(h => h.Type == HandleType.Source);
        var dst = Find<Handle>(Find<NodeHost>(f).First(h => h.Node?.Id == "c")).First(h => h.Type == HandleType.Target);
        await Drag(Center(src), (Center(dst).X, Center(dst).Y));
        Check("custom: we connect with the custom handles", f.Edges.Count == before + 1, $"{before} -> {f.Edges.Count}");
        await Shot("custom-final");
        return;

        // Real click on each custom path: it must select the edge (click area, template included).
        Point OnEdge(Geometry g)
        {
            PathGeometry.CreateFromGeometry(g).GetPointAtFractionLength(0.5, out var p, out _);
            var v = f.Viewport;
            return f.PointToScreen(new Point(p.X * v.Zoom + v.X, p.Y * v.Zoom + v.Y));
        }
    }

    private static async Task Mvvm()
    {
        await Tab(8);
        var view = (MvvmExample)((TabItem)_win.TabsControl.Items[8]).Content;
        var f = view.Flow;
        var vm = (MvvmViewModel)view.DataContext;
        await Task.Delay(800);
        Check("mvvm: 3 ViewModels projected into 3 nodes and 2 edges", f.Nodes.Count == 3 && f.Edges.Count == 2 && vm.Tasks.Count == 3,
            $"{f.Nodes.Count} nodes, {f.Edges.Count} edges");
        await Shot("mvvm-initial");

        // Drag with the real mouse: the ViewModel receives the new position.
        var first = vm.Tasks[0];
        var (x0, y0) = (first.X, first.Y);
        var host = Host(f, "1");
        var start = Screen(host, new Point(4, 4));
        await Drag(start, (start.X + 90, start.Y + 40));
        Check("mvvm: dragging writes X/Y into the ViewModel",
            Math.Abs(first.X - (x0 + 90 / f.Viewport.Zoom)) < 1.5 && Math.Abs(first.Y - (y0 + 40 / f.Viewport.Zoom)) < 1.5,
            $"({x0},{y0}) -> ({first.X:0.0},{first.Y:0.0}), zoom {f.Viewport.Zoom:0.00}, screen start {start}");
        Check("mvvm: the dragged node appears in SelectedNodes (ObservableCollection of the ViewModel)",
            vm.Selection.Count == 1 && ReferenceEquals(vm.Selection[0], first) && vm.Summary.Contains("1 selected"), vm.Summary);

        // Click commands: they receive the ViewModel, or the flow position for the background.
        await Click(Screen(Host(f, "2"), new Point(4, 4)));
        Check("mvvm: NodeClickCommand receives the clicked ViewModel", vm.Hint.Contains("Bind NodesSource"), vm.Hint);
        await Click(Screen(f, new Point(f.ActualWidth - 60, 60)));
        Check("mvvm: PaneClickCommand receives the flow position of the click on the background", vm.Hint.Contains("background click"), vm.Hint);
        var host3 = Host(f, "3");
        var grab = Screen(host3, new Point(4, 4));
        await Drag(grab, (grab.X + 30, grab.Y + 20));
        Check("mvvm: NodeDragStopCommand is called at the end of the movement", vm.Hint.Contains("moved"), vm.Hint);


        // ViewModel -> view: "Reframe" command, then a title change.
        vm.ShuffleCommand.Execute(null);
        await Task.Delay(300);
        Check("mvvm: changing X/Y in the ViewModel moves the nodes",
            f.Nodes.Select((n, i) => Math.Abs(n.Position.X - 60 * i) < 0.01).All(b => b), string.Join(" ", f.Nodes.Select(n => n.Position.X)));
        first.Title = "Title from the VM";
        await Task.Delay(300);
        Check("mvvm: the title of the ViewModel is displayed in the template",
            Find<TextBox>(Host(f, "1")).First().Text == "Title from the VM");

        // Mouse connection: a LinkVm is created by the factory.
        var src = Find<Handle>(Host(f, "2")).First(h => h.Type == HandleType.Source);
        var dst = Find<Handle>(Host(f, "3")).First(h => h.Type == HandleType.Target);
        await Drag(Center(src), (Center(dst).X, Center(dst).Y));
        Check("mvvm: connecting with the mouse adds a LinkVm", vm.Links.Count == 3 && f.Edges.Count == 3, $"{vm.Links.Count} liens");

        // Addition / selection / deletion driven by the ViewModel.
        vm.AddCommand.Execute(null);
        await Task.Delay(300);
        Check("mvvm: adding a ViewModel creates a node", f.Nodes.Count == 4 && f.Nodes[3].Id == "4");
        vm.Selection.Clear();
        vm.Selection.Add(vm.Tasks[3]);
        await Task.Delay(200);
        Check("mvvm: adding to Selection selects the node", f.Nodes[3].Selected && vm.Tasks[3].IsSelected && f.Nodes.Count(n => n.Selected) == 1);
        vm.NodesDeleteCommand.Execute(new List<object> { vm.Tasks[3] });
        await Task.Delay(300);
        Check("mvvm: removing on the ViewModel side removes the node", f.Nodes.Count == 3 && vm.Tasks.Count == 3);

        // Controller handed over by binding, linked zoom, routed commands.
        Check("mvvm: the control hands an IFlowController to the ViewModel, not the FlowView", vm.Flow != null && vm.Flow is not FlowView);
        vm.Flow!.ZoomTo(1.5);
        await Task.Delay(200);
        Check("mvvm: ZoomTo of the controller updates Zoom, bound in TwoWay", Math.Abs(f.Viewport.Zoom - 1.5) < 1e-6 && Math.Abs(vm.Zoom - 1.5) < 1e-6,
            $"viewport {f.Viewport.Zoom:0.00}, vm {vm.Zoom:0.00}");
        vm.Zoom = 0.8;
        await Task.Delay(200);
        Check("mvvm: writing Zoom in the ViewModel zooms the view", Math.Abs(f.Viewport.Zoom - 0.8) < 1e-6, $"{f.Viewport.Zoom:0.00}");
        vm.FitCommand.Execute(null);
        await Task.Delay(300);
        Check("mvvm: Fit (via the controller) changes the zoom and the ViewModel follows", Math.Abs(vm.Zoom - f.Viewport.Zoom) < 1e-6);

        // Connection: the CanExecute of ConnectCommand is the validator (business rule: never towards task 1).
        var src3 = Find<Handle>(Host(f, "3")).First(h => h.Type == HandleType.Source);
        var dst1 = Find<Handle>(Host(f, "1")).First(h => h.Type == HandleType.Target);
        var linksBefore = vm.Links.Count;
        await Drag(Center(src3), (Center(dst1).X, Center(dst1).Y));
        Check("mvvm: ConnectCommand.CanExecute false refuses the connection", vm.Links.Count == linksBefore && f.Edges.Count == linksBefore,
            $"{linksBefore} -> {vm.Links.Count}");

        var dst2 = Find<Handle>(Host(f, "2")).First(h => h.Type == HandleType.Target);
        var connecting = false;
        await DragHolding(Center(src3), (Center(dst2).X, Center(dst2).Y), () =>
        {
            connecting = f.IsConnecting;
            return Task.CompletedTask;
        });
        Check("mvvm: IsConnecting is true during the drawing, false afterwards", connecting && !f.IsConnecting);
        Check("mvvm: ConnectCommand adds the link (and the view does not create a duplicate)", vm.Links.Count == linksBefore + 1 && f.Edges.Count == linksBefore + 1 && vm.Hint.Contains("link 3"),
            $"{vm.Links.Count} liens, {vm.Hint}");

        Check("mvvm: the routed Undo command is available", FlowCommands.Undo.CanExecute(null, f) && f.CanUndo);
        FlowCommands.Undo.Execute(null, f);
        await Task.Delay(300);
        Check("mvvm: Undo (routed command) removes the link from the ViewModel", vm.Links.Count == linksBefore, $"{vm.Links.Count} liens");

        // Delete key: the view removes the ViewModel from the collection.
        await Click(Screen(Host(f, "2"), new Point(4, 4)));
        Key(VkDelete);
        await Task.Delay(300);
        Check("mvvm: Delete in the view removes the ViewModel and its links", vm.Tasks.Count == 2 && vm.Links.All(l => l.Source.Id != "2" && l.Target.Id != "2"),
            $"{vm.Tasks.Count} tasks, {vm.Links.Count} links");
        await Shot("mvvm-final");
    }

    private static async Task Ports()
    {
        await Tab(9);
        var view = (PortsExample)((TabItem)_win.TabsControl.Items[9]).Content;
        var f = view.Flow;
        var vm = (PortsViewModel)view.DataContext;
        await Task.Delay(800);
        Check("ports: 5 nodes and 5 links between ports", f.Nodes.Count == 5 && f.Edges.Count == 5, $"{f.Nodes.Count} nodes, {f.Edges.Count} edges");
        var toTotal = f.Edges.First(e => e.Target == f.Nodes[4].Id);
        Check("ports: a link between two ports ends on their handles (port ids)",
            toTotal is { SourceHandle: "result", TargetHandle: "a" } && toTotal.Source == f.Nodes[2].Id, $"{toTotal}");
        Check("ports: the values flow along the links (3 + 4)", vm.Total.Inputs[0].Value == 7, $"{vm.Total.Inputs[0].Value}");
        await Shot("ports-initial");

        Handle HandleOf(CalcNodeVm node, PortVm port) => Find<Handle>(Host(f, f.Nodes[vm.Nodes.IndexOf(node)].Id)).First(h => h.Port == port);
        Check("ports: a port knows whether an edge ends at it (IsConnected)",
            HandleOf(vm.Total, vm.Total.Inputs[0]).IsConnected && !HandleOf(vm.Product, vm.Product.Outputs[0]).IsConnected,
            $"total a: {HandleOf(vm.Total, vm.Total.Inputs[0]).IsConnected}, product result: {HandleOf(vm.Product, vm.Product.Outputs[0]).IsConnected}");

        // A real-mouse connection from the product to the result, once the sum is unlinked: the view creates a link that holds both ports.
        vm.Links.Remove(vm.Links.First(l => l.Target == vm.Total.Inputs[0]));
        await Task.Delay(300);
        var from = HandleOf(vm.Product, vm.Product.Outputs[0]);
        var to = HandleOf(vm.Total, vm.Total.Inputs[0]);
        await Drag(Center(from), (Center(to).X, Center(to).Y));
        var created = vm.Links.LastOrDefault();
        Check("ports: connecting two port handles creates a link that holds the two ports",
            vm.Links.Count == 5 && created?.Source == vm.Product.Outputs[0] && created.Target == vm.Total.Inputs[0],
            $"{vm.Links.Count} links, {created?.Source?.Id} -> {created?.Target?.Id}");
        Check("ports: the new link feeds the result (3 × 4)", vm.Total.Inputs[0].Value == 12, $"{vm.Total.Inputs[0].Value}");

        vm.A.Number = 5;
        await Task.Delay(300);
        Check("ports: a value edited in the ViewModel flows to the result (5 × 4)", vm.Total.Inputs[0].Value == 20, $"{vm.Total.Inputs[0].Value}");

        // Alt+click on the result's input deletes the link that ends there.
        KeyDown(VkAlt);
        await Task.Delay(200); // lets Keyboard.Modifiers catch up
        await Click(Center(HandleOf(vm.Total, vm.Total.Inputs[0])));
        KeyRelease(VkAlt);
        await Task.Delay(300);
        Check("ports: Alt+click on a port deletes its link and the port shows it is free",
            vm.Links.Count == 4 && vm.Links.All(l => l.Target != vm.Total.Inputs[0]) && !HandleOf(vm.Total, vm.Total.Inputs[0]).IsConnected
            && !HandleOf(vm.Product, vm.Product.Outputs[0]).IsConnected,
            $"{vm.Links.Count} links, total a connected: {HandleOf(vm.Total, vm.Total.Inputs[0]).IsConnected}");
        await Shot("ports-final");
    }

    // ---------------- outils ----------------

    private static async Task ConnectSources(FlowView f, string from, string to)
    {
        var a = Find<Handle>(Host(f, from)).First(h => h.Type == HandleType.Source);
        var b = Find<Handle>(Host(f, to)).First(h => h.Type == HandleType.Source);
        var p1 = Screen(a, new Point(a.ActualWidth / 2, a.ActualHeight / 2));
        var p2 = Screen(b, new Point(b.ActualWidth / 2, b.ActualHeight / 2));
        await Drag(p1, (p2.X, p2.Y));
    }

    private static async Task Tab(int index)
    {
        _win.TabsControl.SelectedIndex = index;
        await Task.Delay(900);
    }

    private static async Task Shot(string name)
    {
        await Task.Delay(300);
        _win.Capture($"{_base}-{name}.png");
    }

    private static NodeHost Host(FlowView f, string id) => Find<NodeHost>(f).First(h => h.Node?.Id == id);

    /// <summary>Source handle of a node and target handle of another one, with no edge between them in either direction.</summary>
    private static (Handle Source, Handle Target) UnlinkedHandles(FlowView f, Func<Node, bool> isSource, Func<Node, bool> isTarget)
    {
        var (from, to) = (from x in f.Nodes.Where(isSource)
            from y in f.Nodes.Where(isTarget)
            where x.Id != y.Id && !f.Edges.Any(e => (e.Source == x.Id && e.Target == y.Id) || (e.Source == y.Id && e.Target == x.Id))
            select (x, y)).First();
        return (Find<Handle>(Host(f, from.Id)).First(h => h.Type == HandleType.Source),
            Find<Handle>(Host(f, to.Id)).First(h => h.Type == HandleType.Target));
    }

    private static XYPosition Abs(FlowView f, string id) => f.AbsoluteNodes.First(n => n.Id == id).Position;
}
