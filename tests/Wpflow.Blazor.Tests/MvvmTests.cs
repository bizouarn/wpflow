using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Wpflow.Core;

namespace Wpflow.Blazor.Tests;

/// <summary><c>NodesSource</c> / <c>EdgesSource</c>: the same guarantees as in WPF.</summary>
public sealed class MvvmTests : FlowViewTestContext
{
    private abstract class Vm : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;
        public int Subscribers => PropertyChanged?.GetInvocationList().Length ?? 0;

        protected void Raise([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        protected void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return;
            field = value;
            Raise(name);
        }
    }

    private sealed class TaskVm(string id, double x = 0, double y = 0) : Vm
    {
        private double _x = x, _y = y;
        private bool _selected;
        private string _title = "title " + id;

        public string Id => id;
        public bool Locked { get; init; }

        public double X
        {
            get => _x;
            set
            {
                if (!Locked) _x = value;
                Raise();
            }
        }

        public double Y
        {
            get => _y;
            set
            {
                if (!Locked) _y = value;
                Raise();
            }
        }

        public bool IsSelected { get => _selected; set => Set(ref _selected, value); }

        /// <summary>Displayed by the template, never mapped.</summary>
        public string Title { get => _title; set => Set(ref _title, value); }
    }

    private sealed class LinkVm(string id, string source, string target) : Vm
    {
        public string Id => id;
        public string Source => source;
        public string Target => target;
    }

    private static readonly NodeMapping Mapping = new() { SelectedPath = "IsSelected" };

    private static RenderFragment<Node> Template => node => builder =>
        builder.AddMarkupContent(0, $"<b class='title'>{((TaskVm)node.Data!).Title}</b>");

    private readonly ObservableCollection<TaskVm> _tasks = [new("a"), new("b", 300, 100)];
    private readonly ObservableCollection<LinkVm> _links = [new("e", "a", "b")];

    private IRenderedComponent<FlowView> Render(Action<ComponentParameterCollectionBuilder<FlowView>>? configure = null) =>
        Render<FlowView>(p =>
        {
            p.Add(f => f.NodesSource, _tasks);
            p.Add(f => f.EdgesSource, _links);
            p.Add(f => f.NodeMapping, Mapping);
            p.Add(f => f.NodeTemplate, Template);
            p.Add(f => f.FitViewOnInit, false);
            configure?.Invoke(p);
        });

    private static async Task Drag(IRenderedComponent<FlowView> cut, string node, double dx, double dy)
    {
        await cut.Find($"[data-node-id='{node}']").TriggerEventAsync("onpointerdown", new PointerEventArgs { ClientX = 10, ClientY = 10 });
        await cut.InvokeAsync(() => cut.Instance.OnPointerMove(10 + dx, 10 + dy, false, false));
        await cut.InvokeAsync(() => cut.Instance.OnPointerUp(10 + dx, 10 + dy, false, false));
    }

    [Fact]
    public void With_a_source_history_keyboard_deletion_and_clipboard_shortcuts_are_off_unless_given()
    {
        var bound = Render();
        Assert.False(bound.Instance.HistoryEnabled);
        Assert.False(bound.Instance.DeleteKeyEnabled);
        Assert.False(bound.Instance.ClipboardShortcutsEnabled);

        var asked = Render(p =>
        {
            p.Add(f => f.HistoryEnabled, true);
            p.Add(f => f.DeleteKeyEnabled, true);
            p.Add(f => f.ClipboardShortcutsEnabled, true);
        });
        Assert.True(asked.Instance.HistoryEnabled);
        Assert.True(asked.Instance.DeleteKeyEnabled);
        Assert.True(asked.Instance.ClipboardShortcutsEnabled);

        var plain = Render<FlowView>(p => p.Add(f => f.FitViewOnInit, false));
        Assert.True(plain.Instance.HistoryEnabled);
        Assert.True(plain.Instance.DeleteKeyEnabled);
        Assert.True(plain.Instance.ClipboardShortcutsEnabled);
    }

    [Fact]
    public async Task With_a_source_the_delete_key_removes_no_view_model_unless_asked()
    {
        var cut = Render();
        await Measure(cut);
        await cut.InvokeAsync(() => cut.Instance.SelectAll());

        await cut.Find(Css.Flow).KeyDownAsync(new KeyboardEventArgs { Key = "Delete" });
        Assert.Equal(2, _tasks.Count);

        var asked = Render(p => p.Add(f => f.DeleteKeyEnabled, true));
        await Measure(asked);
        await asked.InvokeAsync(() => asked.Instance.SelectAll());
        await asked.Find(Css.Flow).KeyDownAsync(new KeyboardEventArgs { Key = "Delete" });
        Assert.Empty(_tasks);
    }

    [Fact]
    public async Task The_collections_are_projected_and_followed()
    {
        var cut = Render();
        await Measure(cut);
        Assert.Equal(["a", "b"], cut.Instance.Nodes.Select(n => n.Id));
        Assert.Single(cut.Instance.Edges);
        var unchanged = cut.Instance.Nodes[1];

        await cut.InvokeAsync(() => _tasks[0].X = 40);
        await cut.InvokeAsync(() => _tasks.Add(new TaskVm("c", 5, 5)));

        Assert.Equal(40, cut.Instance.Nodes[0].Position.X);
        cut.WaitForAssertion(() => Assert.Equal(3, cut.FindAll(Css.Node).Count));
        Assert.Same(unchanged.Data, cut.Instance.Nodes[1].Data);
    }

    [Fact]
    public async Task A_burst_of_changes_is_drawn_once()
    {
        var cut = Render();
        await Measure(cut);
        var before = cut.RenderCount;

        await cut.InvokeAsync(() =>
        {
            for (var i = 0; i < 100; i++) _tasks.Add(new TaskVm("n" + i, i * 10, 0));
        });

        cut.WaitForAssertion(() => Assert.Equal(102, cut.FindAll(Css.Node).Count));
        Assert.InRange(cut.RenderCount - before, 1, 5);
    }

    /// <summary>X and Y written by the view, without notifying them (as the ports example).</summary>
    private sealed class QuietVm(string id) : Vm
    {
        public string Id => id;
        public double X { get; set; }
        public double Y { get; set; }
    }

    [Fact]
    public async Task Each_step_of_a_drag_is_drawn_when_the_view_model_does_not_notify_its_position()
    {
        var cut = Render<FlowView>(p =>
        {
            p.Add(f => f.NodesSource, new ObservableCollection<QuietVm> { new("q") });
            p.Add(f => f.FitViewOnInit, false);
        });
        await Measure(cut);

        await cut.Find("[data-node-id='q']").TriggerEventAsync("onpointerdown", new PointerEventArgs { ClientX = 10, ClientY = 10 });
        await cut.InvokeAsync(() => cut.Instance.OnPointerMove(60, 40, false, false));

        // Before the release: the node is already where the pointer took it.
        Assert.Contains("translate(50px,30px)", cut.Find("[data-node-id='q']").GetAttribute("style")!.Replace(" ", ""));
    }

    [Fact]
    public async Task A_drag_writes_into_the_view_model_and_undo_brings_it_back()
    {
        var cut = Render(p => p.Add(f => f.HistoryEnabled, true)); // off by default with a source
        await Measure(cut);

        await Drag(cut, "a", 50, 30);

        Assert.Equal((50, 30), (_tasks[0].X, _tasks[0].Y));
        Assert.True(_tasks[0].IsSelected);
        await cut.InvokeAsync(() => cut.Instance.Undo());
        Assert.Equal((0, 0), (_tasks[0].X, _tasks[0].Y));
    }

    private sealed class PlacedVm(string id, float x, float y) : Vm
    {
        private System.Drawing.PointF _location = new(x, y);
        public string Id => id;
        public System.Drawing.PointF Location { get => _location; set => Set(ref _location, value); }
    }

    /// <summary>No Id: a link is only its two ends.</summary>
    private sealed class BareLinkVm(string source, string target)
    {
        public string Source => source;
        public string Target => target;
    }

    [Fact]
    public async Task A_point_position_and_links_without_id_work_like_in_wpf()
    {
        var places = new ObservableCollection<PlacedVm> { new("a", 0, 0), new("b", 300, 100) };
        var links = new ObservableCollection<BareLinkVm> { new("a", "b") };
        var cut = Render<FlowView>(p =>
        {
            p.Add(f => f.NodesSource, places);
            p.Add(f => f.EdgesSource, links);
            p.Add(f => f.NodeMapping, new NodeMapping { PositionPath = "Location" });
            p.Add(f => f.FitViewOnInit, false);
            p.Add(f => f.HistoryEnabled, true); // off by default with a source
        });
        await Measure(cut);
        Assert.Equal(new XYPosition(300, 100), cut.Instance.Nodes[1].Position);
        Assert.False(string.IsNullOrEmpty(Assert.Single(cut.Instance.Edges).Id));

        await Drag(cut, "a", 50, 30);

        Assert.Equal(new System.Drawing.PointF(50, 30), places[0].Location);
        await cut.InvokeAsync(() => cut.Instance.Undo());
        Assert.Equal(new System.Drawing.PointF(0, 0), places[0].Location);
    }

    private sealed record PortVm(string Title)
    {
        public override string ToString() => Title;
    }

    private sealed class OperationVm(string id, double x)
    {
        public string Id => id;
        public double X { get; set; } = x;
        public double Y { get; set; }
        public ObservableCollection<PortVm> Inputs { get; } = [new("in 1"), new("in 2")];
        public ObservableCollection<PortVm> Outputs { get; } = [new("out")];
    }

    private sealed class PortLinkVm(PortVm source, PortVm target)
    {
        public object Source { get; set; } = source;
        public object Target { get; set; } = target;
    }

    [Fact]
    public async Task A_port_node_shows_its_ports_and_an_edge_between_ports_ends_on_their_handles()
    {
        var a = new OperationVm("a", 0);
        var b = new OperationVm("b", 400);
        var cut = Render<FlowView>(p =>
        {
            p.Add(f => f.NodesSource, new ObservableCollection<OperationVm> { a, b });
            p.Add(f => f.EdgesSource, new ObservableCollection<PortLinkVm> { new(a.Outputs[0], b.Inputs[1]) });
            p.Add(f => f.NodeTemplate, node => builder =>
            {
                var op = (OperationVm)node.Data!;
                builder.OpenComponent<FlowPortNode>(0);
                builder.AddAttribute(1, nameof(FlowPortNode.Header), "Operation " + op.Id);
                builder.AddAttribute(2, nameof(FlowPortNode.Inputs), op.Inputs);
                builder.AddAttribute(3, nameof(FlowPortNode.Outputs), op.Outputs);
                builder.CloseComponent();
            });
        });
        await Measure(cut);

        var edge = Assert.Single(cut.Instance.Edges);
        Assert.Equal(("a", "b"), (edge.Source, edge.Target));
        Assert.Equal((FlowPorts.IdOf(a.Outputs[0]), FlowPorts.IdOf(b.Inputs[1])), (edge.SourceHandle, edge.TargetHandle));
        var handles = cut.FindAll(".wf-port-input .wf-handle");
        Assert.Equal(4, handles.Count);
        Assert.Contains(handles, h => h.GetAttribute("data-handleid") == edge.TargetHandle && h.GetAttribute("data-type") == "target");
        Assert.Contains("Operation b", cut.Markup);
        Assert.Contains("in 2", cut.Find(".wf-port-input:nth-child(2)").TextContent);
    }

    [Fact]
    public async Task Ports_show_whether_they_are_connected_alt_click_disconnects_one_and_a_wire_carries_its_port()
    {
        var a = new OperationVm("a", 0);
        var b = new OperationVm("b", 400);
        var links = new ObservableCollection<PortLinkVm> { new(a.Outputs[0], b.Inputs[1]) };
        ConnectStartEventArgs? started = null;
        var cut = Render<FlowView>(p =>
        {
            p.Add(f => f.NodesSource, new ObservableCollection<OperationVm> { a, b });
            p.Add(f => f.EdgesSource, links);
            p.Add(f => f.OnConnectStart, args => started = args);
            p.Add(f => f.ConnectOnClick, false);
            p.Add(f => f.NodeTemplate, node => builder =>
            {
                var op = (OperationVm)node.Data!;
                builder.OpenComponent<FlowPortNode>(0);
                builder.AddAttribute(1, nameof(FlowPortNode.Inputs), op.Inputs);
                builder.AddAttribute(2, nameof(FlowPortNode.Outputs), op.Outputs);
                builder.CloseComponent();
            });
        });
        // Measured as the browser does: one handle per port, with the port's id.
        static MeasuredNode WithPorts(OperationVm op) => new()
        {
            Id = op.Id, Width = 150, Height = 80,
            Handles =
            [
                .. op.Inputs.Select(p => new MeasuredHandle { Id = FlowPorts.IdOf(p), Type = "target", Position = "left", X = -5, Y = 30, Width = 10, Height = 10 }),
                .. op.Outputs.Select(p => new MeasuredHandle { Id = FlowPorts.IdOf(p), Type = "source", Position = "right", X = 145, Y = 30, Width = 10, Height = 10 })
            ]
        };
        await cut.InvokeAsync(() => cut.Instance.OnRootRect(0, 0, 800, 600));
        await cut.InvokeAsync(() => cut.Instance.OnMeasured([WithPorts(a), WithPorts(b)]));

        AngleSharp.Dom.IElement Port(PortVm port) =>
            cut.FindAll(".wf-port .wf-handle").Single(h => h.GetAttribute("data-handleid") == FlowPorts.IdOf(port));
        string Connected() => string.Join(",", cut.FindAll(".wf-handle.wf-connected").Select(h => h.GetAttribute("data-handleid")));
        cut.WaitForAssertion(() => Assert.Equal($"{FlowPorts.IdOf(a.Outputs[0])},{FlowPorts.IdOf(b.Inputs[1])}", Connected()));

        // A wire leaving a port carries the port and its node.
        await Port(a.Outputs[0]).TriggerEventAsync("onpointerdown", new PointerEventArgs { ClientX = 1, ClientY = 1 });
        await cut.InvokeAsync(() => cut.Instance.OnPointerUp(1, 1, false, false));
        Assert.NotNull(started);
        Assert.Same(a.Outputs[0], started?.Port);
        Assert.Same(a, started?.Model);

        await Port(b.Inputs[1]).TriggerEventAsync("onpointerdown", new PointerEventArgs { ClientX = 5, ClientY = 5, AltKey = true });
        await cut.InvokeAsync(() => cut.Instance.OnPointerUp(5, 5, false, false));
        Assert.Empty(links);
        Assert.Empty(cut.Instance.Edges);
        cut.WaitForAssertion(() => Assert.Equal("", Connected()));
    }

    [Fact]
    public async Task An_edge_template_gets_the_link_view_model_as_its_model()
    {
        var places = new ObservableCollection<PlacedVm> { new("a", 0, 0), new("b", 300, 100) };
        var link = new BareLinkVm("a", "b");
        var seen = new List<object?>();
        var cut = Render<FlowView>(p =>
        {
            p.Add(f => f.NodesSource, places);
            p.Add(f => f.EdgesSource, new ObservableCollection<BareLinkVm> { link });
            p.Add(f => f.NodeMapping, new NodeMapping { PositionPath = "Location" });
            p.Add(f => f.EdgeTemplate, c => b =>
            {
                seen.Add(c.Model);
                b.OpenElement(0, "path");
                b.AddAttribute(1, "class", c.Model is BareLinkVm ? "link-vm" : "other");
                b.CloseElement();
            });
        });
        await Measure(cut);

        Assert.Single(cut.FindAll(".link-vm")); // the ViewModel, although Edge.Data stays empty without DataPath
        Assert.Same(link, seen[^1]);
        Assert.Null(Assert.Single(cut.Instance.Edges).Data);
    }

    [Fact]
    public async Task A_mapped_property_the_view_model_lacks_raises_OnError()
    {
        var errors = new List<FlowError>();
        var cut = Render<FlowView>(p =>
        {
            p.Add(f => f.NodesSource, _tasks);
            p.Add(f => f.NodeMapping, new NodeMapping { WidthPath = "Widht" });
            p.Add(f => f.OnError, (FlowError e) => errors.Add(e));
        });
        await cut.InvokeAsync(() => { });

        var error = Assert.Single(errors);
        Assert.Equal("mapping", error.Code);
        Assert.Contains("TaskVm has no public property 'Widht'", error.Message);
    }

    /// <summary>As in Nodify: a link holds its two node ViewModels.</summary>
    private sealed class ObjectLinkVm(TaskVm source, TaskVm target)
    {
        public TaskVm Source { get; set; } = source;
        public TaskVm Target { get; set; } = target;
    }

    [Fact]
    public async Task Links_may_hold_their_node_view_models_whatever_the_order_of_the_sources()
    {
        var links = new ObservableCollection<ObjectLinkVm> { new(_tasks[0], _tasks[1]) };
        var cut = Render<FlowView>(p =>
        {
            p.Add(f => f.EdgesSource, links); // before the nodes: the ends resolve once the nodes arrive
            p.Add(f => f.NodesSource, _tasks);
            p.Add(f => f.FitViewOnInit, false);
        });
        await Measure(cut);

        var edge = Assert.Single(cut.Instance.Edges);
        Assert.Equal(("a", "b"), (edge.Source, edge.Target));

        await cut.InvokeAsync(() => cut.Instance.ApplyEdgeChanges([new EdgeReplaceChange(edge.Id, edge with { Source = "b", Target = "a" })]));

        Assert.Same(_tasks[1], links[0].Source); // a reconnection writes the ViewModel, not its id
        Assert.Same(_tasks[0], links[0].Target);
    }

    [Fact]
    public async Task A_view_model_that_refuses_a_move_is_followed_by_the_view()
    {
        _tasks.Add(new TaskVm("locked", 500, 0) { Locked = true });
        var cut = Render();
        await Measure(cut);

        await Drag(cut, "locked", 60, 20);

        Assert.Equal(500, _tasks[2].X);
        Assert.Equal(new XYPosition(500, 0), cut.Instance.Nodes[2].Position);
    }

    [Fact]
    public async Task An_unmapped_property_shown_by_the_template_is_redrawn()
    {
        var cut = Render();
        await Measure(cut);

        await cut.InvokeAsync(() => _tasks[0].Title = "renamed");

        cut.WaitForAssertion(() => Assert.Equal(["renamed", "title b"], cut.FindAll(".title").Select(e => e.TextContent)));
    }

    [Fact]
    public async Task A_deletion_removes_the_view_models_and_undo_puts_the_same_ones_back()
    {
        var cut = Render(p => p.Add(f => f.HistoryEnabled, true)); // off by default with a source
        await Measure(cut);
        var first = _tasks[0];

        await cut.InvokeAsync(() => cut.Instance.DeleteElements(["a"]));

        Assert.Equal(["b"], _tasks.Select(t => t.Id));
        Assert.Empty(_links);
        await cut.InvokeAsync(() => cut.Instance.Undo());
        Assert.Contains(first, _tasks);
        Assert.Single(_links);
    }

    [Fact]
    public async Task A_connection_is_created_by_the_factory()
    {
        _links.Clear();
        var cut = Render(p => p.Add(f => f.EdgeFactory, edge => new LinkVm(edge.Id, edge.Source, edge.Target)));
        await Measure(cut);

        await cut.InvokeAsync(() => cut.Instance.AddEdges([new Edge("new", "a", "b")]));

        Assert.Equal("new", Assert.Single(_links).Id);
    }

    [Fact]
    public async Task The_bound_selection_works_both_ways()
    {
        IReadOnlyList<object> reported = [];
        object? single = null;
        var cut = Render(p =>
        {
            p.Add(f => f.SelectedNodeItemsChanged, EventCallback.Factory.Create<IReadOnlyList<object>>(this, v => reported = v));
            p.Add(f => f.SelectedNodeChanged, EventCallback.Factory.Create<object?>(this, v => single = v));
        });
        await Measure(cut);

        await cut.InvokeAsync(() => cut.Instance.SelectOnly("b", null));

        Assert.Same(_tasks[1], Assert.Single(reported));
        Assert.Same(_tasks[1], single);
        cut.Render(p => p.Add(f => f.SelectedNodeItems, new object[] { _tasks[0] }));
        Assert.True(_tasks[0].IsSelected);
        Assert.False(_tasks[1].IsSelected);
    }

    [Fact]
    public async Task A_selection_given_once_is_not_imposed_again_at_each_render()
    {
        object[] initial = [_tasks[0]];
        var cut = Render(p => p.Add(f => f.SelectedNodeItems, initial));
        await Measure(cut);
        Assert.True(_tasks[0].IsSelected);

        await cut.InvokeAsync(() => cut.Instance.SelectOnly("b", null));
        cut.Render(p => p.Add(f => f.SelectedNodeItems, initial)); // the parent redraws

        Assert.True(_tasks[1].IsSelected);
        Assert.False(_tasks[0].IsSelected);
    }

    private sealed class OwnHistory : IFlowHistory
    {
        public List<string> Calls { get; } = [];
        public bool CanUndo => true;
        public bool CanRedo => false;
        public void Checkpoint() => Calls.Add("point");
        public void Undo() => Calls.Add("undo");
        public void Redo() => Calls.Add("redo");
    }

    [Fact]
    public async Task The_application_history_replaces_the_built_in_one()
    {
        var history = new OwnHistory();
        var cut = Render(p => p.Add(f => f.History, history));
        await Measure(cut);

        await Drag(cut, "a", 50, 30);
        await cut.InvokeAsync(() => cut.Instance.Undo());

        Assert.Equal(["point", "undo"], history.Calls);
        Assert.Equal(50, _tasks[0].X); // the view did not undo anything itself
    }

    [Fact]
    public async Task The_controller_drives_the_view_without_exposing_it()
    {
        IFlowController? controller = null;
        var cut = Render(p => p.Add(f => f.ControllerChanged, EventCallback.Factory.Create<IFlowController>(this, c => controller = c)));
        await Measure(cut);

        Assert.IsNotType<FlowView>(controller);
        await controller!.ZoomTo(2);
        await controller.SelectAll();

        Assert.Equal(2, cut.Instance.Viewport.Zoom);
        Assert.All(_tasks, t => Assert.True(t.IsSelected));
    }

    [Fact]
    public async Task Json_writes_what_the_selector_gives_and_loads_through_the_factories()
    {
        var cut = Render(p =>
        {
            p.Add(f => f.NodeFactory, node => new TaskVm(node.Id));
            p.Add(f => f.EdgeFactory, edge => new LinkVm(edge.Id, edge.Source, edge.Target));
        });
        await Measure(cut);
        await cut.InvokeAsync(() => _tasks[1].X = 123);

        Assert.DoesNotContain("title a", cut.Instance.ToJson());
        var json = cut.Instance.ToJson(n => new { title = ((TaskVm)n.Data!).Title });
        Assert.Contains("title a", json);

        await cut.InvokeAsync(() => cut.Instance.LoadJson(json));

        Assert.Equal(123, _tasks[1].X);
        Assert.Single(_links);
        Assert.False(cut.Instance.CanUndo);
    }

    [Fact]
    public async Task Disposing_the_view_unsubscribes_from_the_view_models()
    {
        var cut = Render();
        await Measure(cut);
        Assert.Equal(1, _tasks[0].Subscribers);

        await cut.InvokeAsync(async () => await cut.Instance.DisposeAsync());

        Assert.Equal(0, _tasks[0].Subscribers);
    }
}
