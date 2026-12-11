using System.Collections.ObjectModel;
using System.Text.Json;

namespace Wpflow.Core.Tests;

/// <summary>
///     The JSON of <see cref="GraphSerializer" /> is the one of React Flow's <c>toObject()</c> (<c>ReactFlowJsonObject</c> of
///     <c>@xyflow/react</c> 12: <c>NodeBase</c>, <c>EdgeBase</c> and the React <c>Edge</c>). Round trips alone would not see a key
///     renamed on both sides: these tests pin the written text and read documents written by React Flow.
/// </summary>
public class ReactFlowJsonTests
{
    private static (List<Node> Nodes, List<Edge> Edges) FullGraph()
    {
        var node = new Node("a", new XYPosition(10, 20.5), "input", new Dictionary<string, object> { ["label"] = "A" },
            FixedWidth: 150, FixedHeight: 40, Selected: true, Draggable: false, Selectable: false, ParentId: "g",
            SourcePosition: Position.Right, TargetPosition: Position.Left, Connectable: false, Deletable: false, Hidden: true,
            DragHandle: ".grip", ExpandParent: true, ZIndex: 3, AriaLabel: "Node A", Origin: new XYPosition(0.5, 0.5),
            InitialWidth: 150, InitialHeight: 40, Extent: new Rect(0, 0, 500, 400),
            Handles: [new HandleInfo("out", HandleType.Source, Position.Right, 146, 16, 8, 8)]);
        var group = new Node("g", XYPosition.Zero, "group");
        var child = new Node("c", new XYPosition(5, 5), ParentId: "g", ExtentParent: true);
        var edge = new Edge("e", "a", "c", "out", "in", "smoothstep", "label", Animated: true, Selected: true,
            MarkerEnd: EdgeMarker.ArrowClosed, MarkerStartKey: "dot", Data: new Dictionary<string, object> { ["weight"] = 2 },
            Hidden: true, Selectable: false, Deletable: false, Reconnectable: false, InteractionWidth: 20, ZIndex: 1, AriaLabel: "Edge",
            Style: new EdgeStyleOptions("#ff0000", 2, [5, 5]), LabelStyle: new EdgeLabelOptions("#111111", "#eeeeee", false, 12, 4, 2),
            PathOptions: new EdgePathOptions(BorderRadius: 8, Offset: 20), MarkerEndOptions: new EdgeMarkerOptions("#00ff00", 20, 20, 1, 45));
        return ([node, group, child], [edge]);
    }

    [Fact]
    public void Writes_the_keys_and_shapes_of_react_flow()
    {
        var (nodes, edges) = FullGraph();

        var json = GraphSerializer.ToJson(nodes, edges, new Viewport(1, 2, 1.5), indented: false);

        // Each key and value shape below is the one of @xyflow/react 12. "rotation" is the only wpflow extension, and is not written at 0.
        const string expected =
            """{"nodes":[{"id":"a","type":"input","position":{"x":10,"y":20.5},"data":{"label":"A"},"width":150,"height":40,"selected":true,"draggable":false,"selectable":false,"parentId":"g","sourcePosition":"right","targetPosition":"left","connectable":false,"deletable":false,"hidden":true,"dragHandle":".grip","expandParent":true,"zIndex":3,"ariaLabel":"Node A","origin":[0.5,0.5],"initialWidth":150,"initialHeight":40,"extent":[[0,0],[500,400]],"handles":[{"id":"out","type":"source","position":"right","x":146,"y":16,"width":8,"height":8}]},"""
            + """{"id":"g","type":"group","position":{"x":0,"y":0}},{"id":"c","type":"default","position":{"x":5,"y":5},"parentId":"g","extent":"parent"}]"""
            + ""","edges":[{"id":"e","source":"a","target":"c","sourceHandle":"out","targetHandle":"in","type":"smoothstep","label":"label","animated":true,"selected":true,"markerEnd":{"type":"arrowclosed","color":"#00ff00","width":20,"height":20,"strokeWidth":1,"orient":"45"},"markerStart":"dot","data":{"weight":2},"hidden":true,"selectable":false,"deletable":false,"reconnectable":false,"interactionWidth":20,"zIndex":1,"ariaLabel":"Edge","style":{"stroke":"#ff0000","strokeWidth":2,"strokeDasharray":"5 5"},"labelStyle":{"fill":"#111111","fontSize":12},"labelShowBg":false,"labelBgStyle":{"fill":"#eeeeee"},"labelBgPadding":[4,4],"labelBgBorderRadius":2,"pathOptions":{"borderRadius":8,"offset":20}}]"""
            + ""","viewport":{"x":1,"y":2,"zoom":1.5}}""";
        Assert.Equal(expected, json);
    }

    [Fact]
    public void A_minimal_graph_writes_only_what_react_flow_requires()
    {
        var json = GraphSerializer.ToJson([new Node("n", XYPosition.Zero)], [new Edge("e", "n", "n")], Viewport.Identity, indented: false);

        Assert.Equal("""{"nodes":[{"id":"n","type":"default","position":{"x":0,"y":0}}],"edges":[{"id":"e","source":"n","target":"n"}],"viewport":{"x":0,"y":0,"zoom":1}}""",
            json);
    }

    /// <summary>What <c>toObject()</c> of React Flow 12 gives after the user played with the graph: measured sizes, nulls, internal flags.</summary>
    private const string ReactFlowExport = """
        {
          "nodes": [
            {
              "id": "1", "type": "input", "position": { "x": 250, "y": 25 }, "data": { "label": "Input Node" },
              "measured": { "width": 150, "height": 40 }, "selected": false, "dragging": false, "sourcePosition": "right",
              "handles": [ { "id": null, "type": "source", "position": "right", "x": 146, "y": 16, "width": 8, "height": 8 } ]
            },
            {
              "id": "2", "position": { "x": 100, "y": 125 }, "data": { "label": "Default Node" }, "measured": { "width": 150, "height": 40 },
              "width": 180, "height": 60, "parentId": "group", "extent": null, "origin": [0.5, 0], "zIndex": 2, "resizing": false,
              "className": "light", "style": { "background": "#fff" }, "focusable": true
            },
            { "id": "group", "type": "group", "position": { "x": 0, "y": 0 }, "data": {}, "extent": [[0, 0], [800, 600]], "expandParent": true }
          ],
          "edges": [
            {
              "id": "e1-2", "source": "1", "target": "2", "sourceHandle": null, "targetHandle": null, "animated": true,
              "markerEnd": { "type": "arrowclosed", "color": "#b1b1b7", "orient": "auto-start-reverse", "markerUnits": "strokeWidth" },
              "markerStart": "custom-dot", "style": { "stroke": "#ff0072", "strokeWidth": "2px" }, "label": "edge",
              "labelBgPadding": [8, 4], "labelShowBg": true, "reconnectable": "source", "focusable": false, "className": "x",
              "type": "smoothstep", "pathOptions": { "offset": 10, "borderRadius": 4 }, "interactionWidth": 25
            }
          ],
          "viewport": { "x": -12.5, "y": 30, "zoom": 0.75 }
        }
        """;

    [Fact]
    public void Reads_a_react_flow_export_with_the_fields_wpflow_does_not_use()
    {
        var graph = GraphSerializer.FromJson(ReactFlowExport);

        Assert.Equal(new Viewport(-12.5, 30, 0.75), graph.Viewport);
        var (input, node, group) = (graph.Nodes[0], graph.Nodes[1], graph.Nodes[2]);
        Assert.Equal(("input", Position.Right, false), (input.Type, input.SourcePosition, input.Selected));
        var handle = Assert.Single(input.Handles!);
        Assert.Equal(new HandleInfo(null, HandleType.Source, Position.Right, 146, 16, 8, 8), handle);
        Assert.Null(input.FixedWidth); // "measured" is the size React Flow saw, not a size to impose

        Assert.Equal(("default", 180.0, 60.0, "group"), (node.Type, node.FixedWidth, node.FixedHeight, node.ParentId));
        Assert.Null(node.Extent);
        Assert.False(node.ExtentParent);
        Assert.Equal((new XYPosition(0.5, 0), 2), (node.Origin, node.ZIndex));

        Assert.Equal(new Rect(0, 0, 800, 600), group.Extent);
        Assert.True(group.ExpandParent);

        var edge = Assert.Single(graph.Edges);
        Assert.Equal(("1", "2", (string?)null, (string?)null), (edge.Source, edge.Target, edge.SourceHandle, edge.TargetHandle));
        Assert.Equal((EdgeMarker.ArrowClosed, "#b1b1b7"), (edge.MarkerEnd, edge.MarkerEndOptions!.Color));
        Assert.Null(edge.MarkerEndOptions.Orient); // "auto-start-reverse": not an angle
        Assert.Equal((EdgeMarker.None, "custom-dot"), (edge.MarkerStart, edge.MarkerStartKey));
        Assert.Equal(("#ff0072", (double?)2), (edge.Style!.Stroke, edge.Style.StrokeWidth)); // a CSS length
        Assert.Equal((8.0, true), (edge.LabelStyle!.Padding, edge.LabelStyle.ShowBackground));
        Assert.True(edge.Reconnectable); // "source": one end only in React Flow, both here
        Assert.Equal(("smoothstep", 10.0, 4.0, 25.0), (edge.Type, edge.PathOptions!.Offset, edge.PathOptions.BorderRadius, edge.InteractionWidth));
    }

    [Fact]
    public void A_react_flow_export_survives_a_round_trip_through_wpflow()
    {
        var first = GraphSerializer.FromJson(ReactFlowExport);

        var again = GraphSerializer.FromJson(GraphSerializer.ToJson(first.Nodes, first.Edges, first.Viewport));

        Assert.Equal(first.Viewport, again.Viewport);
        Assert.Equal(first.Nodes.Select(n => n with { Data = null }), again.Nodes.Select(n => n with { Data = null }), new NodeComparer());
        Assert.Equal(first.Edges.Select(e => e with { Data = null }), again.Edges.Select(e => e with { Data = null }));
        Assert.Equal("Input Node", ((JsonElement)again.Nodes[0].Data!).GetProperty("label").GetString());
    }

    /// <summary>Records holding lists compare them by reference: the handles are compared item by item.</summary>
    private sealed class NodeComparer : IEqualityComparer<Node>
    {
        public bool Equals(Node? x, Node? y) =>
            x! with { Handles = null } == y! with { Handles = null } && (x.Handles ?? []).SequenceEqual(y.Handles ?? []);

        public int GetHashCode(Node n) => n.Id.GetHashCode();
    }

    [Fact]
    public void Marker_orient_is_written_as_text_and_read_from_text_or_number()
    {
        var edge = new Edge("e", "a", "b", MarkerEnd: EdgeMarker.Arrow, MarkerEndOptions: new EdgeMarkerOptions(Orient: 90));

        Assert.Contains("\"orient\":\"90\"", GraphSerializer.ToJson([], [edge], Viewport.Identity, indented: false));
        Assert.Equal(90, GraphSerializer.FromJson("""{"edges":[{"id":"e","source":"a","target":"b","markerEnd":{"type":"arrow","orient":90}}]}""")
            .Edges[0].MarkerEndOptions!.Orient);
    }

    private sealed record PortVm(string Id);

    private sealed class OperationVm
    {
        public string Id { get; init; } = "";
        public double X { get; set; }
        public double Y { get; set; }
        public List<PortVm> Inputs { get; } = [new("in")];
        public List<PortVm> Outputs { get; } = [new("out")];
    }

    private sealed class LinkVm
    {
        public object? Source { get; set; }
        public object? Target { get; set; }
    }

    [Fact]
    public void Edges_between_ports_write_the_port_ids_as_handles_and_load_back_onto_the_ports()
    {
        // Saved: two operations linked output to input, as ViewModels.
        var a = new OperationVm { Id = "a" };
        var b = new OperationVm { Id = "b", X = 300 };
        IReadOnlyList<Node> nodes = [];
        IReadOnlyList<Edge> edges = [];
        var nodeAdapter = new NodeSourceAdapter(new ObservableCollection<OperationVm> { a, b }, new NodeMappingBase(), () => nodes,
            items => nodes = items, () => null);
        _ = new EdgeSourceAdapter(new ObservableCollection<LinkVm> { new() { Source = a.Outputs[0], Target = b.Inputs[0] } },
            new EdgeMappingBase(), () => edges, items => edges = items, () => null, () => nodeAdapter);

        var json = GraphSerializer.ToJson(nodes, edges, Viewport.Identity, indented: false, data: _ => null);

        Assert.Contains("\"source\":\"a\",\"target\":\"b\",\"sourceHandle\":\"out\",\"targetHandle\":\"in\"", json);

        // Loaded into new ViewModels: the link holds the new ports again.
        var graph = GraphSerializer.FromJson(json);
        var operations = new ObservableCollection<OperationVm>();
        var links = new ObservableCollection<LinkVm>();
        IReadOnlyList<Node> loadedNodes = [];
        IReadOnlyList<Edge> loadedEdges = [];
        var loadedNodeAdapter = new NodeSourceAdapter(operations, new NodeMappingBase(), () => loadedNodes, items => loadedNodes = items,
            () => n => new OperationVm { Id = n.Id });
        var loadedEdgeAdapter = new EdgeSourceAdapter(links, new EdgeMappingBase(), () => loadedEdges, items => loadedEdges = items,
            () => _ => new LinkVm(), () => loadedNodeAdapter);
        loadedNodeAdapter.Load(graph.Nodes);
        loadedEdgeAdapter.Load(graph.Edges);

        var link = Assert.Single(links);
        Assert.Same(operations[0].Outputs[0], link.Source);
        Assert.Same(operations[1].Inputs[0], link.Target);
    }
}
