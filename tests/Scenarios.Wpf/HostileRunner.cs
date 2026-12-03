using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using demo;
using Wpflow.Core;
using Wpflow.Wpf;
using Rect = System.Windows.Rect;
using static demo.Sim;

namespace Scenarios.Wpf;

/// <summary>
///     Hostile integration conditions (ROADMAP-TESTS, batch 4), with the real mouse: the same gestures must hit their target
///     whatever the container of the view. WPFLOW_HOSTILE=path.log; WPFLOW_CONDITION=prefix plays only a part of them.
/// </summary>
internal static class HostileRunner
{
    private static Action<string> _log = _ => { };
    private static MainWindow _main = null!;
    private static string _condition = "";

    private static void Check(string name, bool ok, string detail = "") => _log(SelfTestReport.Line(_condition + " : " + name, ok, detail));

    public static async Task Run(MainWindow main, Action<string> log)
    {
        _log = log;
        _main = main;
        var conditions = new (string Name, Func<Task> Body)[]
        {
            ("tab reloaded", TabReload),
            ("tab never shown", TabNeverShown),
            ("ScrollViewer scrolled", Scrolled),
            ("Expander collapsed", Collapsed),
            ("Viewbox", InViewbox),
            ("LayoutTransform", () => Transformed(layout: true, 0.6)),
            ("RenderTransform", () => Transformed(layout: false, 1.3)),
            ("Popup", InPopup),
            ("secondary window", SecondaryWindow),
            ("rendu logiciel", SoftwareRendering),
            ("deux vues", TwoViews),
            ("styles implicites", ImplicitStyles),
            ("culture fr-FR", French),
            ("exception at the start of a drag", () => Throwing("start")),
            ("exception at the end of a drag", () => Throwing("end")),
            ("exception at the click", () => Throwing("click")),
            ("exception at the requested connection", () => Throwing("connection")),
            ("exception at the start of a connection", () => Throwing("connect start")),
            ("fifty windows", FiftyWindows)
        };

        var only = Environment.GetEnvironmentVariable("WPFLOW_CONDITION");
        main.Hide();
        try
        {
            foreach (var (name, body) in conditions.Where(c => string.IsNullOrEmpty(only) || c.Name.StartsWith(only)))
            {
                _condition = name;
                _log("INFO  == " + name);
                _main.Errors.Clear();
                var windows = Application.Current.Windows.OfType<Window>().ToList();
                try
                {
                    await body();
                    Check("no unhandled exception", _main.Errors.Count == 0, _main.Errors.FirstOrDefault() ?? "");
                }
                catch (Exception ex)
                {
                    Check("the condition runs to the end", false, ex.ToString().ReplaceLineEndings(" "));
                }
                finally
                {
                    Mouse.Capture(null);
                    foreach (var w in Application.Current.Windows.OfType<Window>().Except(windows).ToList()) w.Close();
                }
            }
        }
        finally
        {
            main.Show();
        }
    }

    // ---------------- outils ----------------

    /// <summary>A view and what the application receives from it.</summary>
    private sealed class Probe
    {
        public FlowView View { get; }
        public string Last = "";

        public Probe(bool chrome = false)
        {
            View = new FlowView
            {
                Nodes =
                [
                    new Node("a", new XYPosition(0, 0), "input", Data: "A"),
                    new Node("b", new XYPosition(0, 150), Data: "B"),
                    new Node("c", new XYPosition(250, 80), "output", Data: "C")
                ],
                Edges = [new Edge("e", "a", "b")],
                MaxZoom = 1,
                FitViewOnInit = true
            };
            if (chrome)
            {
                var overlay = new Grid();
                overlay.Children.Add(new FlowControls { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom });
                overlay.Children.Add(new MiniMap
                {
                    Width = 160, Height = 110, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom
                });
                View.Content = overlay;
            }

            View.NodeClick += (_, e) => Last = "click " + e.Id;
            View.NodeDragStopped += (_, e) => Last = "dragged " + string.Join(",", e.NodeIds);
        }

        public NodeHost Host(string id) => Find<NodeHost>(View).First(h => h.Node?.Id == id);

        public Handle Handle(string id, HandleType type) => Find<Handle>(Host(id)).First(h => h.Type == type);

        public XYPosition Position(string id) => View.Nodes.First(n => n.Id == id).Position;

        public Point Pane() => View.PointToScreen(new Point(View.ActualWidth * 0.12, View.ActualHeight * 0.15));

        /// <summary>Physical screen pixels per unit of the view: parent transformations and display scale included.</summary>
        public double Scale() => (View.PointToScreen(new Point(100, 0)).X - View.PointToScreen(new Point(0, 0)).X) / 100;

        public XYPosition FlowAt(Point screen)
        {
            var local = View.PointFromScreen(screen);
            var v = View.Viewport;
            return new XYPosition((local.X - v.X) / v.Zoom, (local.Y - v.Y) / v.Zoom);
        }
    }

    private static Window Show(UIElement content, double width = 1100, double height = 700, Window? owner = null)
    {
        var window = new Window
        {
            Title = "hostile " + _condition, Content = content, Width = width, Height = height, Left = 40, Top = 40,
            WindowStartupLocation = WindowStartupLocation.Manual, Topmost = true, Owner = owner
        };
        window.Show();
        window.Activate();
        return window;
    }

    private static Task Settle(int ms = 700) => Task.Delay(ms);

    private static bool Close(double a, double b, double tolerance = 2) => Math.Abs(a - b) <= tolerance;

    private static string Text(XYPosition p) => string.Create(CultureInfo.InvariantCulture, $"({p.X:0.#}, {p.Y:0.#})");

    /// <summary>Click, dragging a node, pan, wheel and connection hit their target.</summary>
    private static async Task AimRight(Probe p, string when = "")
    {
        var f = p.View;
        p.Last = "";
        await Click(Center(p.Host("b")));
        Check(when + "the click reaches the targeted node", p.Last == "click b", p.Last);
        await Task.Delay(600); // the next click must not make a double-click

        var per = p.Scale() * f.Viewport.Zoom;
        var before = p.Position("b");
        var from = Center(p.Host("b"));
        await Drag(from, (from.X + 80, from.Y + 40));
        await Task.Delay(200);
        var after = p.Position("b");
        Check(when + "the node follows the mouse", Close(after.X, before.X + 80 / per, 3) && Close(after.Y, before.Y + 40 / per, 3),
            $"attendu {Text(new XYPosition(before.X + 80 / per, before.Y + 40 / per))}, obtenu {Text(after)}");

        var scale = p.Scale();
        var viewport = f.Viewport;
        var pane = p.Pane();
        await Drag(pane, (pane.X + 40, pane.Y + 24));
        await Task.Delay(200);
        Check(when + "the background follows the mouse",
            Close(f.Viewport.X, viewport.X + 40 / scale, 3) && Close(f.Viewport.Y, viewport.Y + 24 / scale, 3),
            $"attendu {Text(new XYPosition(viewport.X + 40 / scale, viewport.Y + 24 / scale))}, obtenu {Text(new XYPosition(f.Viewport.X, f.Viewport.Y))}");

        var anchor = Center(p.Host("a"));
        MoveTo(anchor);
        await Task.Delay(200);
        var under = p.FlowAt(anchor);
        var zoom = f.Viewport.Zoom;
        Wheel(-120);
        await Task.Delay(500);
        var still = p.FlowAt(anchor);
        Check(when + "the wheel zooms under the mouse", f.Viewport.Zoom < zoom - 0.01 && Close(still.X, under.X, 3) && Close(still.Y, under.Y, 3),
            $"zoom {zoom:0.##} → {f.Viewport.Zoom:0.##}, point {Text(under)} → {Text(still)}");

        var edges = f.Edges.Count;
        await Drag(Center(p.Handle("a", HandleType.Source)), Tuple(Center(p.Handle("c", HandleType.Target))));
        await Task.Delay(400);
        Check(when + "the connection is made", f.Edges.Count == edges + 1 && f.Edges[^1] is { Source: "a", Target: "c" },
            $"{f.Edges.Count} edges");
        Check(when + "no gesture remains in progress", Mouse.Captured == null && !f.Nodes.Any(n => n.Dragging),
            Mouse.Captured?.ToString() ?? "");
    }

    private static (double, double) Tuple(Point p) => (p.X, p.Y);

    private static bool AllVisible(Probe p, out string detail)
    {
        var outside = new List<string>();
        foreach (var id in p.View.Nodes.Select(n => n.Id))
        {
            var host = Find<NodeHost>(p.View).FirstOrDefault(h => h.Node?.Id == id);
            if (host == null || !host.IsVisible)
            {
                outside.Add(id + " absent");
                continue;
            }

            var box = host.TransformToAncestor(p.View).TransformBounds(new Rect(host.RenderSize));
            if (!new Rect(p.View.RenderSize).Contains(box)) outside.Add($"{id} en {box}");
        }

        detail = string.Join(" ; ", outside) + $" ; zoom {p.View.Viewport.Zoom:0.##}";
        return outside.Count == 0;
    }

    // ---------------- conteneurs ----------------

    private static (TabControl Tabs, Probe Probe) Tabbed(int selected)
    {
        var probe = new Probe();
        var tabs = new TabControl();
        tabs.Items.Add(new TabItem { Header = "graphe", Content = probe.View });
        tabs.Items.Add(new TabItem { Header = "other", Content = new TextBlock { Text = "other tab" } });
        tabs.SelectedIndex = selected;
        Show(tabs);
        return (tabs, probe);
    }

    private static async Task TabReload()
    {
        var (tabs, p) = Tabbed(0);
        await Settle();
        var viewport = p.View.Viewport;
        for (var i = 0; i < 3; i++)
        {
            tabs.SelectedIndex = 1;
            await Settle(300);
            // The application keeps modifying the graph while the view is unloaded.
            if (i == 2) p.View.Nodes = [.. p.View.Nodes, new Node("d", new XYPosition(250, 200), Data: "D")];
            tabs.SelectedIndex = 0;
            await Settle(400);
        }

        Check("the viewport is kept", p.View.Viewport == viewport, p.View.Viewport.ToString()!);
        Check("the node added during the absence is displayed", AllVisible(p, out var detail), detail);
        await AimRight(p);
    }

    private static async Task TabNeverShown()
    {
        var (tabs, p) = Tabbed(1);
        await Settle();
        tabs.SelectedIndex = 0;
        await Settle(900);
        Check("the view is fitted at its first display", AllVisible(p, out var detail), detail);
        await AimRight(p);
    }

    private static async Task Scrolled()
    {
        var p = new Probe();
        p.View.Width = 1000;
        p.View.Height = 560;
        p.View.Margin = new Thickness(0, 500, 0, 500);
        var scroll = new ScrollViewer { Content = p.View };
        Show(scroll);
        await Settle(300);
        scroll.ScrollToVerticalOffset(480);
        await Settle(600);
        await AimRight(p);
        Check("the wheel over the view does not scroll the parent", Close(scroll.VerticalOffset, 480, 0.5), $"scroll {scroll.VerticalOffset}");
    }

    private static async Task Collapsed()
    {
        var p = new Probe();
        p.View.Height = 560;
        var expander = new Expander { Header = "graphe", Content = p.View, VerticalAlignment = VerticalAlignment.Top };
        Show(expander);
        await Settle();
        expander.IsExpanded = true;
        await Settle(900);
        Check("the view is fitted when it opens", AllVisible(p, out var detail), detail);
        await AimRight(p);
    }

    private static async Task InViewbox()
    {
        var p = new Probe();
        p.View.Width = 1600;
        p.View.Height = 1000;
        Show(new Viewbox { Child = p.View }, 900, 600);
        await Settle(900);
        Check("the scale of the Viewbox is applied", p.Scale() < 0.8 * Dpi(p.View), $"scale {p.Scale():0.##}");
        await AimRight(p);
    }

    private static double Dpi(Visual v) => VisualTreeHelper.GetDpi(v).DpiScaleX;

    private static async Task Transformed(bool layout, double factor)
    {
        var p = new Probe();
        p.View.Width = 800;
        p.View.Height = 480;
        p.View.HorizontalAlignment = HorizontalAlignment.Left;
        p.View.VerticalAlignment = VerticalAlignment.Top;
        var parent = new Grid();
        parent.Children.Add(p.View);
        var window = Show(parent);
        await Settle(600);
        // The transformation arrives after the measurement and the fitting.
        if (layout) parent.LayoutTransform = new ScaleTransform(factor, factor);
        else parent.RenderTransform = new ScaleTransform(factor, factor);
        await Settle(600);
        Check("the scale of the parent is applied", Close(p.Scale(), factor * Dpi(window), 0.01), $"scale {p.Scale():0.##}");
        await AimRight(p);
    }

    private static async Task InPopup()
    {
        var p = new Probe();
        p.View.Width = 800;
        p.View.Height = 480;
        var anchor = new Border { Background = Brushes.White };
        var window = Show(anchor);
        var popup = new Popup { Child = p.View, PlacementTarget = anchor, Placement = PlacementMode.Relative, HorizontalOffset = 60, VerticalOffset = 60 };
        window.Closed += (_, _) => popup.IsOpen = false;
        popup.IsOpen = true;
        try
        {
            await Settle(900);
            await AimRight(p);
        }
        finally
        {
            popup.IsOpen = false;
        }
    }

    private static async Task SecondaryWindow()
    {
        var owner = Show(new Border { Background = Brushes.White }, 400, 300);
        var p = new Probe();
        Show(p.View, 1000, 640, owner);
        await Settle(900);
        await AimRight(p);
    }

    private static async Task SoftwareRendering()
    {
        var p = new Probe(chrome: true);
        var window = Show(p.View);
        ((HwndSource)PresentationSource.FromVisual(window)!).CompositionTarget!.RenderMode = RenderMode.SoftwareOnly;
        await Settle(900);
        await AimRight(p);
    }

    private static async Task TwoViews()
    {
        var left = new Probe();
        var right = new Probe();
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(right.View, 1);
        left.View.ClipToBounds = right.View.ClipToBounds = true;
        grid.Children.Add(left.View);
        grid.Children.Add(right.View);
        Show(grid, 1200, 700);
        await Settle(900);

        var (viewport, nodes, edges) = (right.View.Viewport, right.View.Nodes, right.View.Edges);
        await AimRight(left);
        Check("the gestures on the left do not touch the view on the right",
            right.View.Viewport == viewport && ReferenceEquals(right.View.Nodes, nodes) && ReferenceEquals(right.View.Edges, edges));

        await Click(Center(left.Host("c")));
        await Task.Delay(600);
        await Click(Center(right.Host("a")));
        await Task.Delay(300);
        Check("each view keeps its selection", left.View.Nodes.Count(n => n.Selected) == 1 && right.View.Nodes.Count(n => n.Selected) == 1);
        Key(VkDelete);
        await Task.Delay(400);
        Check("Delete only acts on the view that has the keyboard", right.View.Nodes.Count == 2 && left.View.Nodes.Count == 3,
            $"{left.View.Nodes.Count} / {right.View.Nodes.Count} nodes");
        Key(VkZ, ctrl: true);
        await Task.Delay(400);
        Check("Ctrl+Z undoes after the deletion of the node that had the keyboard", right.View.Nodes.Count == 3 && left.View.Nodes.Count == 3,
            $"{left.View.Nodes.Count} / {right.View.Nodes.Count} nodes");

        // The clipboard is shared between the WPF views (documented): pasting only acts on the view that has the keyboard.
        await Click(Center(right.Host("a")));
        await Task.Delay(300);
        Key(VkC, ctrl: true);
        await Task.Delay(200);
        await Click(left.Pane());
        await Task.Delay(600);
        Key(VkV, ctrl: true);
        await Task.Delay(500);
        Check("paste only acts on the view that has the keyboard", left.View.Nodes.Count == 4 && right.View.Nodes.Count == 3,
            $"{left.View.Nodes.Count} / {right.View.Nodes.Count} nodes");

        var (leftEdges, rightEdges) = (left.View.Edges.Count, right.View.Edges.Count);
        await Drag(Center(left.Handle("b", HandleType.Source)), Tuple(Center(right.Handle("c", HandleType.Target))));
        await Task.Delay(400);
        Check("a wire does not connect into the other view",
            left.View.Edges.Count == leftEdges && right.View.Edges.Count == rightEdges && Mouse.Captured == null);
    }

    private static Style Implicit(Type type, params (DependencyProperty Property, object Value)[] setters)
    {
        var style = new Style(type);
        foreach (var (property, value) in setters) style.Setters.Add(new Setter(property, value));
        return style;
    }

    private static Dictionary<string, string> Chrome(Probe p)
    {
        var sizes = new Dictionary<string, string>();
        var i = 0;
        foreach (var button in Find<ButtonBase>(p.View)) sizes["bouton " + i++] = $"{button.ActualWidth:0}×{button.ActualHeight:0}";
        var handle = p.Handle("a", HandleType.Source);
        sizes["handle"] = $"{handle.ActualWidth:0}×{handle.ActualHeight:0}";
        var map = Find<MiniMap>(p.View).First();
        sizes["minimap"] = $"{map.ActualWidth:0}×{map.ActualHeight:0}";
        return sizes;
    }

    private static async Task ImplicitStyles()
    {
        var resources = new ResourceDictionary
        {
            [typeof(Button)] = Implicit(typeof(Button), (Control.PaddingProperty, new Thickness(24, 14, 24, 14)),
                (FrameworkElement.MarginProperty, new Thickness(6)), (FrameworkElement.MinWidthProperty, 90d),
                (FrameworkElement.MinHeightProperty, 40d), (Control.FontSizeProperty, 22d)),
            [typeof(RepeatButton)] = Implicit(typeof(RepeatButton), (FrameworkElement.MinWidthProperty, 90d),
                (FrameworkElement.MarginProperty, new Thickness(6))),
            [typeof(ToggleButton)] = Implicit(typeof(ToggleButton), (FrameworkElement.MinWidthProperty, 90d),
                (FrameworkElement.MarginProperty, new Thickness(6))),
            [typeof(TextBlock)] = Implicit(typeof(TextBlock), (FrameworkElement.MarginProperty, new Thickness(8)),
                (TextBlock.FontSizeProperty, 22d), (TextBlock.ForegroundProperty, Brushes.Red)),
            [typeof(ContentControl)] = Implicit(typeof(ContentControl), (FrameworkElement.MarginProperty, new Thickness(12))),
            [typeof(Canvas)] = Implicit(typeof(Canvas), (FrameworkElement.MarginProperty, new Thickness(9))),
            [typeof(Border)] = Implicit(typeof(Border), (Border.CornerRadiusProperty, new CornerRadius(12)))
        };

        var plain = new Probe(chrome: true);
        var first = Show(plain.View);
        await Settle(900);
        var expected = Chrome(plain);
        first.Close();

        Application.Current.Resources.MergedDictionaries.Add(resources);
        try
        {
            var p = new Probe(chrome: true);
            Show(p.View);
            await Settle(900);
            var actual = Chrome(p);
            var changed = expected.Where(e => actual.GetValueOrDefault(e.Key) != e.Value)
                .Select(e => $"{e.Key} {e.Value} → {actual.GetValueOrDefault(e.Key)}").ToList();
            Check("controls, handles and minimap keep their size", changed.Count == 0, string.Join(" ; ", changed));
            await AimRight(p);

            // Theme changed on the fly, several times.
            foreach (var mode in new[] { ColorMode.Dark, ColorMode.Light, ColorMode.Dark })
            {
                p.View.ColorMode = mode;
                await Settle(300);
            }

            var background = (p.View.Background as SolidColorBrush)?.Color;
            Check("the dark theme is applied", background is { R: < 60, G: < 60, B: < 60 }, background?.ToString() ?? "no background");
            p.View.Nodes = [.. new Probe().View.Nodes];
            p.View.Edges = [new Edge("e", "a", "b")];
            p.View.FitView();
            await Settle(500);
            await AimRight(p, "after the theme change, ");
        }
        finally
        {
            Application.Current.Resources.MergedDictionaries.Remove(resources);
        }
    }

    private static async Task French()
    {
        var thread = Thread.CurrentThread;
        var (culture, ui) = (thread.CurrentCulture, thread.CurrentUICulture);
        // Without the user's settings: a Windows in French may keep the decimal point.
        var french = new CultureInfo("fr-FR", false);
        CultureInfo.DefaultThreadCurrentCulture = thread.CurrentCulture = thread.CurrentUICulture = french;
        try
        {
            var p = new Probe(chrome: true);
            Show(p.View);
            await Settle(900);
            Check("the decimal comma is in force", 1.5.ToString() == "1,5", 1.5.ToString());
            await AimRight(p);
            var json = p.View.ToJson();
            var (nodes, viewport) = (p.View.Nodes, p.View.Viewport);
            p.View.Nodes = [];
            p.View.Edges = [];
            p.View.LoadJson(json);
            await Settle(500);
            Check("the JSON read back gives the same positions and the same viewport",
                p.View.Nodes.Select(n => n.Position).SequenceEqual(nodes.Select(n => n.Position)) &&
                Close(p.View.Viewport.X, viewport.X, 0.001) && Close(p.View.Viewport.Zoom, viewport.Zoom, 0.0001), json[..Math.Min(200, json.Length)]);
            Check("l'export en image fonctionne", p.View.RenderToBitmap() is { PixelWidth: > 100 });
        }
        finally
        {
            CultureInfo.DefaultThreadCurrentCulture = null;
            thread.CurrentCulture = culture;
            thread.CurrentUICulture = ui;
        }
    }

    // ---------------- exceptions de l'application ----------------

    private static async Task Throwing(string where)
    {
        var p = new Probe();
        var armed = true;
        var thrown = 0;

        p.View.NodeDragStarted += (_, _) => Throw("start");
        p.View.NodeDragStopped += (_, _) => Throw("end");
        p.View.NodeClick += (_, _) => Throw("click");
        p.View.ConnectRequested += (_, _) => Throw("connection");
        p.View.ConnectStarted += (_, _) => Throw("connect start");
        Show(p.View);
        await Settle(900);

        switch (where)
        {
            case "click":
                await Click(Center(p.Host("b")));
                break;
            case "connection" or "connect start":
                await Drag(Center(p.Handle("b", HandleType.Source)), Tuple(Center(p.Handle("c", HandleType.Target))));
                break;
            default:
                var from = Center(p.Host("b"));
                await Drag(from, (from.X + 60, from.Y + 30));
                break;
        }

        await Settle(500);
        armed = false;
        Check("the exception is indeed raised", thrown > 0 && _main.Errors.Count > 0, $"{thrown} raised");
        _main.Errors.Clear();
        Check("the mouse is no longer captured", Mouse.Captured == null, Mouse.Captured?.ToString() ?? "");

        // The gesture is over: a movement without a button no longer moves anything.
        var (position, viewport) = (p.Position("b"), p.View.Viewport);
        MoveTo(p.Pane());
        await Task.Delay(150);
        MoveTo(p.View.PointToScreen(new Point(p.View.ActualWidth / 2, p.View.ActualHeight / 2)));
        await Task.Delay(400);
        Check("moving without a button moves nothing", p.Position("b") == position && p.View.Viewport == viewport);
        Check("no node remains being dragged", !p.View.Nodes.Any(n => n.Dragging));

        // A connection may have been made before the exception: the graph starts again from its initial state.
        p.View.Edges = [new Edge("e", "a", "b")];
        await Task.Delay(300);
        await AimRight(p, "then, ");
        return;

        void Throw(string at)
        {
            if (!armed || at != where) return;
            thrown++;
            throw new InvalidOperationException("Exception from the application: " + at);
        }
    }

    // ---------------- lifetime ----------------

    /// <summary>A ViewModel history, shared by the successive views of the same document.</summary>
    private sealed class SharedHistory : IFlowHistory, System.ComponentModel.INotifyPropertyChanged
    {
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
        public bool CanUndo => false;
        public bool CanRedo => false;
        public void Checkpoint() => PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(CanUndo)));
        public void Undo() { }
        public void Redo() { }
    }

    private static readonly SharedHistory History = new();

    /// <summary>The selection of the document, bound to each view that displays it.</summary>
    private static readonly System.Collections.ObjectModel.ObservableCollection<object> Selection = [];

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static async Task<(WeakReference View, WeakReference Window)> OpenAndClose(MvvmSchema schema, bool drag)
    {
        var view = new FlowView
        {
            NodeMapping = new NodeMapping { SelectedPath = "IsSelected", TypePath = "Type", WidthPath = "Width", HeightPath = "Height" },
            EdgeMapping = new EdgeMapping { SourceHandlePath = "SourceColumn", TargetHandlePath = "TargetColumn", SelectedPath = "IsSelected" },
            NodesSource = schema.Tables, EdgesSource = schema.Relations,
            NodeFactory = schema.NodeFactory, EdgeFactory = schema.EdgeFactory, FitViewOnInit = true,
            SelectedNodes = Selection, History = History
        };
        var overlay = new Grid();
        overlay.Children.Add(new FlowControls());
        overlay.Children.Add(new MiniMap { Width = 160, Height = 110 });
        view.Content = overlay;
        var window = Show(view, 900, 600);
        await Task.Delay(drag ? 500 : 60);
        if (drag)
        {
            // A drag up to the edge starts the automatic scrolling and its timer.
            var host = Find<NodeHost>(view).First();
            await Drag(host.PointToScreen(new Point(20, 8)), Tuple(view.PointToScreen(new Point(view.ActualWidth - 4, view.ActualHeight - 4))));
            view.FitView(new FitViewOptions { Duration = TimeSpan.FromSeconds(5) }); // closed during a transition
        }

        window.Close();
        return (new WeakReference(view), new WeakReference(window));
    }

    private static async Task FiftyWindows()
    {
        // The ViewModels live longer than the views: this is the case of an application that reopens a document.
        var schema = new MvvmSchema(_ => { });
        schema.Load(Schemas.Shop());
        var opened = new List<(WeakReference View, WeakReference Window)>();
        for (var i = 0; i < 50; i++) opened.Add(await OpenAndClose(schema, drag: i % 10 == 0));

        // A last window elsewhere: the focus and the mouse no longer hold the previous ones.
        var other = Show(new TextBox(), 300, 200);
        await Task.Delay(300);
        await Click(Center((TextBox)other.Content));
        await Task.Delay(500);
        for (var i = 0; i < 6; i++)
        {
            await Application.Current.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            await Task.Delay(250);
        }

        var views = opened.Count(o => o.View.IsAlive);
        var windows = opened.Count(o => o.Window.IsAlive);
        // WPF may keep the last active window for some time.
        Check("closed views are released despite ViewModels still alive", views <= 2, $"{views} views and {windows} windows alive out of 50");
        GC.KeepAlive(schema);
    }
}
