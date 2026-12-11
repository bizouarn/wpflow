using System.Collections.ObjectModel;
using System.ComponentModel;

namespace Wpflow.Core.Tests;

/// <summary>A position mapped as one point property, and ViewModels without an id.</summary>
public class SourceAdapterMappingTests
{
    /// <summary>Like <c>System.Windows.Point</c>: read-only properties and a constructor (x, y).</summary>
    private readonly struct Pt(double x, double y)
    {
        public double X { get; } = x;
        public double Y { get; } = y;
    }

    /// <summary>No constructor (x, y): writable float fields.</summary>
    private sealed class MutablePoint
    {
        public float X;
        public float Y;
    }

    private abstract class Notifying : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        protected void Set<T>(ref T field, T value, string name)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return;
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }

    private sealed class PtNode(string id, Pt location) : Notifying
    {
        private Pt _location = location;
        public string Id { get; } = id;
        public Pt Location { get => _location; set => Set(ref _location, value, nameof(Location)); }
        public double Width { get; set; } = double.NaN;
        public double Height { get; set; } = double.NaN;
    }

    private sealed class XYNode(string id, XYPosition at) : Notifying
    {
        private XYPosition _at = at;
        public string Id { get; } = id;
        public XYPosition At { get => _at; set => Set(ref _at, value, nameof(At)); }
    }

    private sealed class MutableNode(string id) : Notifying
    {
        private MutablePoint _where = new() { X = 1, Y = 2 };
        public string Id { get; } = id;
        public MutablePoint Where { get => _where; set => Set(ref _where, value, nameof(Where)); }
    }

    /// <summary>No Id property: as in Nodify, a connection is only its two ends.</summary>
    private sealed class Link(string source, string target)
    {
        public string Source { get; } = source;
        public string Target { get; } = target;
    }

    private static (NodeSourceAdapter Adapter, Func<IReadOnlyList<Node>> Nodes) Nodes<T>(ObservableCollection<T> source, string positionPath)
    {
        IReadOnlyList<Node> nodes = [];
        var adapter = new NodeSourceAdapter(source, new NodeMappingBase { PositionPath = positionPath, WidthPath = "Width", HeightPath = "Height" },
            () => nodes, items => nodes = items, () => null);
        return (adapter, () => nodes);
    }

    [Fact]
    public void A_point_property_is_read_as_the_position()
    {
        var (_, nodes) = Nodes(new ObservableCollection<PtNode> { new("a", new Pt(10, 20)) }, "Location");

        Assert.Equal(new XYPosition(10, 20), Assert.Single(nodes()).Position);
    }

    [Fact]
    public void A_drag_writes_a_new_point_into_the_view_model()
    {
        var vm = new PtNode("a", new Pt(10, 20));
        var (adapter, nodes) = Nodes(new ObservableCollection<PtNode> { vm }, "Location");

        adapter.WriteBack([new NodePositionChange("a", new XYPosition(35, 45))]);

        Assert.Equal(35, vm.Location.X);
        Assert.Equal(45, vm.Location.Y);
        Assert.Equal(new XYPosition(35, 45), Assert.Single(nodes()).Position); // the notified ViewModel is read back
    }

    [Fact]
    public void A_resize_from_the_left_writes_the_point()
    {
        var vm = new PtNode("a", new Pt(10, 20));
        var (adapter, _) = Nodes(new ObservableCollection<PtNode> { vm }, "Location");

        adapter.WriteBack([new NodeResizeChange("a", 120, 60, new XYPosition(4, 20))]);

        Assert.Equal(4, vm.Location.X);
        Assert.Equal(120, vm.Width);
    }

    [Fact]
    public void A_point_changed_by_the_view_model_moves_the_node()
    {
        var vm = new PtNode("a", new Pt(10, 20));
        var (_, nodes) = Nodes(new ObservableCollection<PtNode> { vm }, "Location");

        vm.Location = new Pt(70, 80);

        Assert.Equal(new XYPosition(70, 80), Assert.Single(nodes()).Position);
    }

    [Fact]
    public void An_xy_position_property_is_used_as_is()
    {
        var vm = new XYNode("a", new XYPosition(3, 4));
        var (adapter, nodes) = Nodes(new ObservableCollection<XYNode> { vm }, "At");
        Assert.Equal(new XYPosition(3, 4), Assert.Single(nodes()).Position);

        adapter.WriteBack([new NodePositionChange("a", new XYPosition(5, 6))]);

        Assert.Equal(new XYPosition(5, 6), vm.At);
    }

    [Fact]
    public void A_point_type_without_constructor_is_built_from_its_writable_fields()
    {
        var vm = new MutableNode("a");
        var (adapter, nodes) = Nodes(new ObservableCollection<MutableNode> { vm }, "Where");
        Assert.Equal(new XYPosition(1, 2), Assert.Single(nodes()).Position);

        adapter.WriteBack([new NodePositionChange("a", new XYPosition(7.5, 8.5))]);

        Assert.Equal(7.5f, vm.Where.X);
        Assert.Equal(8.5f, vm.Where.Y);
    }

    [Fact]
    public void With_a_position_path_x_and_y_are_not_read()
    {
        var mapping = new NodeMappingBase { PositionPath = "Location" };

        Assert.DoesNotContain(ModelBindings.For(mapping), b => b.Path is "X" or "Y");
    }

    private static (EdgeSourceAdapter Adapter, Func<IReadOnlyList<Edge>> Edges) Edges(ObservableCollection<Link> source,
        Func<Edge, object?>? factory = null)
    {
        IReadOnlyList<Edge> edges = [];
        var adapter = new EdgeSourceAdapter(source, new EdgeMappingBase(), () => edges, items => edges = items, () => factory);
        return (adapter, () => edges);
    }

    [Fact]
    public void Edge_view_models_without_an_id_get_distinct_stable_ids()
    {
        var source = new ObservableCollection<Link> { new("a", "b"), new("a", "b") }; // twice the same ends
        var (_, edges) = Edges(source);
        var ids = edges().Select(e => e.Id).ToList();

        Assert.Equal(2, ids.Distinct().Count());
        Assert.All(ids, id => Assert.False(string.IsNullOrEmpty(id)));

        source.Add(new Link("b", "c")); // a rebuild keeps the ids already given
        Assert.Equal(ids, edges().Take(2).Select(e => e.Id));
        Assert.Equal(3, edges().Select(e => e.Id).Distinct().Count());
    }

    [Fact]
    public void An_edge_added_by_the_view_keeps_its_id_on_a_view_model_without_one()
    {
        var source = new ObservableCollection<Link>();
        var (adapter, edges) = Edges(source, e => new Link(e.Source, e.Target));

        adapter.WriteBack([new EdgeAddChange(new Edge("xy-edge__a-b", "a", "b"))]);

        var link = Assert.Single(source);
        Assert.Equal("xy-edge__a-b", Assert.Single(edges()).Id);
        Assert.Equal("xy-edge__a-b", adapter.IdOfKnown(link));
    }

    private sealed class TaskVm(string id) : Notifying
    {
        public string Id { get; } = id;
        public double X { get; set; }
        public double Y { get; set; }
    }

    /// <summary>As in Nodify: the ends are the node objects, not their ids.</summary>
    private sealed class ObjectLink : Notifying
    {
        private TaskVm? _source, _target;
        public TaskVm? Source { get => _source; set => Set(ref _source, value, nameof(Source)); }
        public TaskVm? Target { get => _target; set => Set(ref _target, value, nameof(Target)); }
    }

    private sealed class ObjectGraph
    {
        public readonly TaskVm A = new("a"), B = new("b"), C = new("c");
        public readonly ObservableCollection<TaskVm> Tasks;
        public readonly ObservableCollection<ObjectLink> Links = [];
        public IReadOnlyList<Node> Nodes = [];
        public IReadOnlyList<Edge> Edges = [];
        public NodeSourceAdapter? NodeAdapter;
        public readonly EdgeSourceAdapter EdgeAdapter;

        public ObjectGraph(bool nodesFirst = true)
        {
            Tasks = [A, B, C];
            Links.Add(new ObjectLink { Source = A, Target = B });
            if (nodesFirst) StartNodes();
            EdgeAdapter = new EdgeSourceAdapter(Links, new EdgeMappingBase(), () => Edges, items => Edges = items,
                () => e => new ObjectLink(), () => NodeAdapter);
        }

        public void StartNodes() =>
            NodeAdapter = new NodeSourceAdapter(Tasks, new NodeMappingBase(), () => Nodes, items => Nodes = items, () => null);
    }

    [Fact]
    public void Edge_ends_may_hold_node_view_models()
    {
        var graph = new ObjectGraph();

        var edge = Assert.Single(graph.Edges);
        Assert.Equal(("a", "b"), (edge.Source, edge.Target));
        Assert.False(string.IsNullOrEmpty(edge.Id)); // no Id on the link either
    }

    [Fact]
    public void Edge_ends_resolve_once_the_node_source_arrives()
    {
        var graph = new ObjectGraph(nodesFirst: false);
        Assert.NotEqual("a", Assert.Single(graph.Edges).Source);

        graph.StartNodes();
        graph.EdgeAdapter.Refresh(); // what the views do when NodesSource changes

        Assert.Equal(("a", "b"), (Assert.Single(graph.Edges).Source, Assert.Single(graph.Edges).Target));
    }

    [Fact]
    public void A_reconnection_writes_the_node_view_model_into_the_link()
    {
        var graph = new ObjectGraph();
        var edge = Assert.Single(graph.Edges);

        graph.EdgeAdapter.WriteBack([new EdgeReplaceChange(edge.Id, edge with { Target = "c" })]);

        Assert.Same(graph.C, graph.Links[0].Target);
        Assert.Same(graph.A, graph.Links[0].Source);
        Assert.Equal("c", Assert.Single(graph.Edges).Target);
    }

    [Fact]
    public void A_connection_made_by_the_view_creates_a_link_between_the_node_view_models()
    {
        var graph = new ObjectGraph();

        graph.EdgeAdapter.WriteBack([new EdgeAddChange(new Edge("xy-edge__b-c", "b", "c"))]);

        var link = graph.Links[1];
        Assert.Same(graph.B, link.Source);
        Assert.Same(graph.C, link.Target);
        Assert.Equal("xy-edge__b-c", graph.Edges[1].Id);
    }

    [Fact]
    public void A_link_whose_end_is_reassigned_by_the_view_model_follows()
    {
        var graph = new ObjectGraph();

        graph.Links[0].Target = graph.C;

        Assert.Equal("c", Assert.Single(graph.Edges).Target);
    }

    [Fact]
    public void Undoing_a_removal_puts_the_same_view_model_back_with_its_id()
    {
        var link = new Link("a", "b");
        var source = new ObservableCollection<Link> { link };
        var (adapter, edges) = Edges(source, _ => throw new InvalidOperationException("the removed ViewModel must be reused"));
        var edge = Assert.Single(edges());

        adapter.WriteBack([new EdgeRemoveChange(edge.Id)]);
        Assert.Empty(source);
        adapter.WriteBack([new EdgeAddChange(edge)]);

        Assert.Same(link, Assert.Single(source));
        Assert.Equal(edge.Id, Assert.Single(edges()).Id);
    }

    /// <summary>As the connectors of Nodify: no id, the view generates one.</summary>
    private sealed class PortVm(string title)
    {
        public string Title { get; } = title;
    }

    private sealed class OperationVm(string id) : Notifying
    {
        public string Id { get; } = id;
        public double X { get; set; }
        public double Y { get; set; }
        public ObservableCollection<PortVm> Inputs { get; } = [new("in 1"), new("in 2")];
        public ObservableCollection<PortVm> Outputs { get; } = [new("out")];
    }

    /// <summary>A link between two ports; <c>object</c> ends may also hold nodes or ids.</summary>
    private sealed class PortLink : Notifying
    {
        private object? _source, _target;
        public object? Source { get => _source; set => Set(ref _source, value, nameof(Source)); }
        public object? Target { get => _target; set => Set(ref _target, value, nameof(Target)); }
    }

    private sealed class PortGraph
    {
        public readonly OperationVm A = new("a"), B = new("b");
        public readonly ObservableCollection<PortLink> Links = [];
        public IReadOnlyList<Node> Nodes = [];
        public IReadOnlyList<Edge> Edges = [];
        public readonly NodeSourceAdapter NodeAdapter;
        public readonly EdgeSourceAdapter EdgeAdapter;

        public PortGraph()
        {
            NodeAdapter = new NodeSourceAdapter(new ObservableCollection<OperationVm> { A, B }, new NodeMappingBase(), () => Nodes,
                items => Nodes = items, () => null);
            Links.Add(new PortLink { Source = A.Outputs[0], Target = B.Inputs[1] });
            EdgeAdapter = new EdgeSourceAdapter(Links, new EdgeMappingBase(), () => Edges, items => Edges = items,
                () => e => new PortLink(), () => NodeAdapter);
        }
    }

    [Fact]
    public void A_port_id_is_its_text_its_id_or_a_stable_generated_one()
    {
        var port = new PortVm("x");

        Assert.Equal("in", FlowPorts.IdOf("in"));
        Assert.Equal("3", FlowPorts.IdOf(3));
        Assert.Equal("p", FlowPorts.IdOf(new { Id = "p" }));
        Assert.Equal(FlowPorts.IdOf(port), FlowPorts.IdOf(port));
        Assert.NotEqual(FlowPorts.IdOf(port), FlowPorts.IdOf(new PortVm("x")));
    }

    [Fact]
    public void Edge_ends_may_hold_ports_which_give_the_node_and_the_handle()
    {
        var graph = new PortGraph();

        var edge = Assert.Single(graph.Edges);
        Assert.Equal(("a", "b"), (edge.Source, edge.Target));
        Assert.Equal(FlowPorts.IdOf(graph.A.Outputs[0]), edge.SourceHandle);
        Assert.Equal(FlowPorts.IdOf(graph.B.Inputs[1]), edge.TargetHandle);
        Assert.Same(graph.B.Inputs[1], graph.NodeAdapter.PortAt("b", edge.TargetHandle!));
    }

    [Fact]
    public void A_port_added_after_the_nodes_is_found()
    {
        var graph = new PortGraph();
        var late = new PortVm("late");
        graph.B.Inputs.Add(late);

        graph.Links[0].Target = late;

        Assert.Equal(FlowPorts.IdOf(late), Assert.Single(graph.Edges).TargetHandle);
    }

    [Fact]
    public void A_reconnection_writes_the_port_into_the_link()
    {
        var graph = new PortGraph();
        var edge = Assert.Single(graph.Edges);
        var first = graph.B.Inputs[0];

        graph.EdgeAdapter.WriteBack([new EdgeReplaceChange(edge.Id, edge with { TargetHandle = FlowPorts.IdOf(first) })]);

        Assert.Same(first, graph.Links[0].Target);
        Assert.Same(graph.A.Outputs[0], graph.Links[0].Source);
    }

    [Fact]
    public void A_connection_made_by_the_view_creates_a_link_between_the_ports()
    {
        var graph = new PortGraph();

        graph.EdgeAdapter.WriteBack([new EdgeAddChange(new Edge("e2", "b", "a", FlowPorts.IdOf(graph.B.Outputs[0]), FlowPorts.IdOf(graph.A.Inputs[0])))]);

        var link = graph.Links[1];
        Assert.Same(graph.B.Outputs[0], link.Source);
        Assert.Same(graph.A.Inputs[0], link.Target);
    }

    [Fact]
    public void A_connection_to_a_handle_without_port_gets_the_node()
    {
        var graph = new PortGraph();

        graph.EdgeAdapter.WriteBack([new EdgeAddChange(new Edge("e2", "b", "a"))]);

        Assert.Same(graph.B, graph.Links[1].Source);
    }
}
