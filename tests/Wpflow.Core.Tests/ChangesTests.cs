namespace Wpflow.Core.Tests;

public class ChangesTests
{
    private static readonly IReadOnlyList<Node> Nodes =
    [
        new("a", new XYPosition(0, 0)),
        new("b", new XYPosition(10, 10))
    ];

    [Fact]
    public void Position_change_updates_only_the_target_node_and_keeps_the_input_immutable()
    {
        var result = Changes.Apply([new NodePositionChange("b", new XYPosition(5, 6))], Nodes);

        Assert.Equal(new XYPosition(5, 6), result[1].Position);
        Assert.Equal(new XYPosition(0, 0), result[0].Position);
        Assert.Equal(new XYPosition(10, 10), Nodes[1].Position);
    }

    [Fact]
    public void Dimensions_and_select_changes_apply()
    {
        var result = Changes.Apply(
            new NodeChange[] { new NodeDimensionsChange("a", 120, 40), new NodeSelectChange("a", true) }, Nodes);

        Assert.Equal(120, result[0].Width);
        Assert.Equal(40, result[0].Height);
        Assert.True(result[0].Selected);
    }

    [Fact]
    public void Resize_change_sets_explicit_and_measured_size_and_optionally_the_position()
    {
        var result = Changes.Apply([new NodeResizeChange("a", 300, 120, new XYPosition(-5, -6))], Nodes);

        Assert.Equal((300d, 120d), (result[0].FixedWidth, result[0].FixedHeight));
        Assert.Equal((300d, 120d), (result[0].Width, result[0].Height));
        Assert.Equal(new XYPosition(-5, -6), result[0].Position);

        var keep = Changes.Apply([new NodeResizeChange("b", 50, 40)], Nodes);
        Assert.Equal(new XYPosition(10, 10), keep[1].Position);
    }

    [Fact]
    public void Add_remove_and_replace_nodes()
    {
        var added = Changes.Apply([new NodeAddChange(new Node("c", XYPosition.Zero))], Nodes);
        Assert.Equal(3, added.Count);

        var removed = Changes.Apply([new NodeRemoveChange("a")], added);
        Assert.Equal(["b", "c"], removed.Select(n => n.Id));

        var replaced = Changes.Apply([new NodeReplaceChange("b", new Node("b", new XYPosition(1, 1)))], removed);
        Assert.Equal(new XYPosition(1, 1), replaced[0].Position);
    }

    [Fact]
    public void Unknown_id_is_ignored()
    {
        var result = Changes.Apply([new NodeSelectChange("zzz", true)], Nodes);
        Assert.Equal(Nodes, result);
    }

    [Fact]
    public void Edge_changes_apply()
    {
        IReadOnlyList<Edge> edges = [new Edge("e1", "a", "b")];

        var result = Changes.Apply(new EdgeChange[]
        {
            new EdgeSelectChange("e1", true),
            new EdgeAddChange(new Edge("e2", "b", "a"))
        }, edges);

        Assert.True(result[0].Selected);
        Assert.Equal(2, result.Count);
        Assert.Empty(Changes.Apply([new EdgeRemoveChange("e1"), new EdgeRemoveChange("e2")], result));
    }
}

public class BatchedChangesTests
{
    private static List<Node> Many(int n) =>
        Enumerable.Range(0, n).Select(i => new Node($"n{i}", new XYPosition(i, 0))).ToList();

    [Fact]
    public void Large_batches_give_the_same_result_as_one_by_one()
    {
        var nodes = Many(50);
        var changes = Enumerable.Range(0, 50)
            .Select(NodeChange (i) => new NodeDimensionsChange($"n{i}", 100 + i, 40))
            .Append(new NodeRemoveChange("n3"))
            .Append(new NodeSelectChange("n10", true))       // the index must stay valid after a removal
            .Append(new NodeAddChange(new Node("new", XYPosition.Zero)))
            .Append(new NodePositionChange("new", new XYPosition(5, 5)))   // ... and after an addition
            .Append(new NodeReplaceChange("n7", new Node("n7b", XYPosition.Zero)))
            .Append(new NodeSelectChange("n7b", true))        // ... and after a replacement that changes the id
            .ToList();

        var batched = Changes.Apply(changes, nodes);
        var oneByOne = changes.Aggregate((IReadOnlyList<Node>)nodes, (acc, c) => Changes.Apply([c], acc));

        Assert.Equal(oneByOne, batched);
        Assert.DoesNotContain(batched, n => n.Id == "n3");
        Assert.True(batched.First(n => n.Id == "n10").Selected);
        Assert.Equal(new XYPosition(5, 5), batched.First(n => n.Id == "new").Position);
        Assert.True(batched.First(n => n.Id == "n7b").Selected);
    }

    [Fact]
    public void Large_update_batch_matches_one_change_at_a_time()
    {
        // Duplicate ids in the list (the first wins), repeated and unknown targets, a replacement under the same id.
        var nodes = Many(40);
        nodes.Insert(20, new Node("n5", new XYPosition(-1, -1)));
        var changes = new List<NodeChange>();
        for (var i = 0; i < 12; i++) changes.Add(new NodePositionChange($"n{i * 3}", new XYPosition(i, 100 + i)));
        changes.Add(new NodeSelectChange("n5", true));
        changes.Add(new NodePositionChange("n3", new XYPosition(7, 7)));
        changes.Add(new NodeDimensionsChange("missing", 1, 1));
        changes.Add(new NodeReplaceChange("n9", new Node("n9", new XYPosition(99, 99), Selected: true)));
        changes.Add(new NodeInteractionChange("n9", Dragging: true));

        var expected = changes.Aggregate((IReadOnlyList<Node>)nodes, (list, change) => Changes.Apply([change], list));
        Assert.Equal(expected, Changes.Apply(changes, nodes));
        Assert.Equal(new XYPosition(-1, -1), Changes.Apply(changes, nodes)[20].Position); // the duplicate is untouched
    }

    [Fact]
    public void Large_batch_that_adds_removes_or_renames_still_finds_every_target()
    {
        var nodes = Many(30);
        var changes = new List<NodeChange>();
        for (var i = 0; i < 8; i++) changes.Add(new NodeSelectChange($"n{i}", true));
        changes.Add(new NodeRemoveChange("n2"));
        changes.Add(new NodeAddChange(new Node("x", XYPosition.Zero)));
        changes.Add(new NodeReplaceChange("n4", new Node("renamed", XYPosition.Zero)));
        changes.Add(new NodeSelectChange("renamed", true));
        changes.Add(new NodePositionChange("x", new XYPosition(3, 4)));
        changes.Add(new NodePositionChange("n29", new XYPosition(5, 6)));

        var expected = changes.Aggregate((IReadOnlyList<Node>)nodes, (list, change) => Changes.Apply([change], list));
        Assert.Equal(expected, Changes.Apply(changes, nodes));
    }

    [Fact]
    public void Large_edge_update_batch_matches_one_change_at_a_time()
    {
        var edges = Enumerable.Range(0, 20).Select(i => new Edge($"e{i}", "a", "b")).ToList();
        var changes = new List<EdgeChange>();
        for (var i = 0; i < 10; i++) changes.Add(new EdgeSelectChange($"e{i * 2}", true));
        changes.Add(new EdgeReplaceChange("e1", new Edge("e1", "b", "a")));
        changes.Add(new EdgeSelectChange("e0", false));

        var expected = changes.Aggregate((IReadOnlyList<Edge>)edges, (list, change) => Changes.Apply([change], list));
        Assert.Equal(expected, Changes.Apply(changes, edges));
    }

    [Fact]
    public void Empty_changes_return_the_same_list_instance()
    {
        var nodes = Many(3);
        Assert.Same(nodes, Changes.Apply(Array.Empty<NodeChange>(), nodes));
    }

    [Fact]
    public void DescendantsOf_collects_several_roots_in_one_pass()
    {
        var nodes = new List<Node>
        {
            new("a", XYPosition.Zero), new("a1", XYPosition.Zero, ParentId: "a"), new("a2", XYPosition.Zero, ParentId: "a1"),
            new("b", XYPosition.Zero), new("b1", XYPosition.Zero, ParentId: "b"), new("c", XYPosition.Zero)
        };
        Assert.Equal(new[] { "a1", "a2", "b1" }.OrderBy(x => x), NodeTree.DescendantsOf(["a", "b"], nodes).OrderBy(x => x));
        Assert.Empty(NodeTree.DescendantsOf(["c"], nodes));
    }
}
