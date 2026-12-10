namespace Wpflow.Core.Tests;

/// <summary>The loop lookups on node and edge lists shared by both views.</summary>
public sealed class GraphListsTests
{
    private static readonly Node[] Nodes =
    [
        new("a", new XYPosition(0, 0)),
        new("b", new XYPosition(0, 0), Selected: true),
        new("c", new XYPosition(0, 0), Selected: true)
    ];

    private static readonly Edge[] Edges = [new("e1", "a", "b"), new("e2", "b", "c", Selected: true)];

    [Fact]
    public void FindById_returns_the_element_or_null()
    {
        Assert.Same(Nodes[1], Nodes.FindById("b"));
        Assert.Same(Edges[1], Edges.FindById("e2"));
        Assert.Null(Nodes.FindById("missing"));
        Assert.Null(Edges.FindById(null));
    }

    [Fact]
    public void Selection_helpers_keep_the_order_of_the_list()
    {
        Assert.Equal(["b", "c"], Nodes.SelectedIds());
        Assert.Equal(["e2"], Edges.SelectedIds());
        Assert.Equal([Nodes[1], Nodes[2]], Nodes.SelectedItems());
        Assert.Equal([Edges[1]], Edges.SelectedItems());
        Assert.True(Nodes.AnySelected());
        Assert.False(Array.Empty<Edge>().AnySelected());
    }

    [Fact]
    public void ManySelected_needs_two_selected_nodes()
    {
        Assert.True(Nodes.ManySelected());
        Assert.False(new[] { Nodes[0], Nodes[1] }.ManySelected());
        Assert.False(Array.Empty<Node>().ManySelected());
    }

    [Fact]
    public void DraggingChanges_marks_every_node()
    {
        var changes = ViewLogic.DraggingChanges(["a", "b"], dragging: true);
        Assert.Equal([new NodeInteractionChange("a", Dragging: true), new NodeInteractionChange("b", Dragging: true)], changes);
    }

    [Fact]
    public void ElementsOf_skips_the_unknown_ids()
    {
        var elements = GraphLists.ElementsOf(["a", "missing", "c"], id => Nodes.FindById(id));
        Assert.Equal([Nodes[0], Nodes[2]], elements);
    }
}
