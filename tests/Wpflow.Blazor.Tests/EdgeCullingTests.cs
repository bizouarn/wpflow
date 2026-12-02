using Bunit;
using Microsoft.AspNetCore.Components;
using Wpflow.Blazor;
using Wpflow.Core;

namespace Wpflow.Blazor.Tests;

/// <summary>
///     With virtualization, the edges that are off the view are not looked at again at each step of a drag. What is drawn must stay
///     what a view that looks at every edge would draw: the witness is a second view, made from scratch with the same graph and the
///     same viewport. While the view moves a little, an edge within 200 pixels of it must be there all the same.
/// </summary>
public sealed class EdgeCullingTests : FlowViewTestContext
{
    private const int Columns = 12;

    private sealed class Probe
    {
        public IReadOnlyList<Node> Nodes = [];
        public IReadOnlyList<Edge> Edges = [];
        public IRenderedComponent<FlowView> Cut = default!;
    }

    private static List<Node> Grid(int count) => Enumerable.Range(0, count)
        .Select(i => new Node($"n{i}", new XYPosition(i % Columns * 300, i / Columns * 200), Width: 100, Height: 40)).ToList();

    private static List<Edge> Links(int count) => Enumerable.Range(0, count).SelectMany(i => new[] { (i, i + 1), (i, i + Columns) })
        .Where(p => p.Item2 < count && (p.Item2 != p.Item1 + 1 || p.Item2 % Columns != 0))
        .Select(p => new Edge($"e{p.Item1}-{p.Item2}", $"n{p.Item1}", $"n{p.Item2}")).ToList();

    private async Task<Probe> Open(IReadOnlyList<Node> nodes, IReadOnlyList<Edge> edges, Viewport? viewport = null)
    {
        var probe = new Probe { Nodes = nodes, Edges = edges };
        probe.Cut = Render<FlowView>(b =>
        {
            b.Add(f => f.Nodes, probe.Nodes);
            b.Add(f => f.Edges, probe.Edges);
            b.Add(f => f.OnlyRenderVisibleElements, true);
            b.Add(f => f.FitViewOnInit, false);
            if (viewport is { } v) b.Add(f => f.Viewport, v);
            b.Add(f => f.NodesChanged, EventCallback.Factory.Create<IReadOnlyList<Node>>(this, n => probe.Nodes = n));
            b.Add(f => f.EdgesChanged, EventCallback.Factory.Create<IReadOnlyList<Edge>>(this, e => probe.Edges = e));
        });
        await probe.Cut.InvokeAsync(() => probe.Cut.Instance.OnRootRect(0, 0, 800, 600));
        return probe;
    }

    private static string[] Drawn(Probe p) => p.Cut.FindAll(".wf-edge").Select(e => e.GetAttribute("aria-label")!).Order().ToArray();

    // The parent that listens to the view renders again with what it received.
    private static void ParentRenders(Probe p) => p.Cut.Render(b => b.Add(f => f.Nodes, p.Nodes).Add(f => f.Edges, p.Edges));

    private static async Task Change(Probe p, params NodeChange[] changes)
    {
        await p.Cut.InvokeAsync(() => p.Cut.Instance.ApplyNodeChanges(changes));
        ParentRenders(p);
    }

    private async Task AssertLooksLikeAFreshView(Probe p, string step)
    {
        var fresh = await Open(p.Nodes, p.Edges, p.Cut.Instance.Viewport);
        Assert.True(Drawn(fresh).SequenceEqual(Drawn(p)),
            $"{step}: expected [{string.Join(", ", Drawn(fresh))}] but drawn [{string.Join(", ", Drawn(p))}]");
    }

    [Fact]
    public async Task Moving_nodes_in_and_out_of_the_view_draws_what_a_fresh_view_draws()
    {
        var p = await Open(Grid(144), Links(144));
        Assert.NotEmpty(Drawn(p));
        Assert.True(Drawn(p).Length < p.Edges.Count, "most of the edges are off the view");
        await AssertLooksLikeAFreshView(p, "start");

        await Change(p, new NodePositionChange("n100", new XYPosition(400, 100))); // a node from far away comes in
        Assert.Contains("Edge from n99 to n100", Drawn(p));
        await AssertLooksLikeAFreshView(p, "a far node comes into the view");

        for (var i = 0; i < 5; i++) // a few steps of a drag: the same edges are looked at again and again
            await Change(p, new NodePositionChange("n100", new XYPosition(400 + i * 3, 100 + i * 3)));
        await AssertLooksLikeAFreshView(p, "a drag inside the view");

        await Change(p, new NodePositionChange("n100", new XYPosition(1200, 1600))); // and goes back
        Assert.DoesNotContain("Edge from n99 to n100", Drawn(p));
        await AssertLooksLikeAFreshView(p, "the node leaves");

        // A visible node goes far away: its edge to n0 now crosses the view, and so must still be drawn.
        await Change(p, new NodePositionChange("n1", new XYPosition(9000, 9000)));
        Assert.Contains("Edge from n0 to n1", Drawn(p));
        await AssertLooksLikeAFreshView(p, "a visible node leaves");
    }

    [Fact]
    public async Task A_node_that_becomes_large_reaches_the_view_with_its_edge()
    {
        // Two nodes alone, far up and to the left of the view: nothing links them to the rest.
        var nodes = Grid(144);
        nodes.Add(new Node("island", new XYPosition(-5000, -5000), Width: 100, Height: 40));
        nodes.Add(new Node("island2", new XYPosition(-5000, -4000), Width: 100, Height: 40));
        var edges = Links(144);
        edges.Add(new Edge("island-edge", "island", "island2"));
        var p = await Open(nodes, edges);
        await Change(p, new NodePositionChange("n7", new XYPosition(1, 1))); // a few steps first
        Assert.DoesNotContain("Edge from island to island2", Drawn(p));
        await AssertLooksLikeAFreshView(p, "out of reach");

        await Change(p, new NodeDimensionsChange("island", 6000, 6000)); // it now covers the view

        Assert.Contains("Edge from island to island2", Drawn(p));
        await AssertLooksLikeAFreshView(p, "a large node");
        await Change(p, new NodeDimensionsChange("island", 100, 40));
        Assert.DoesNotContain("Edge from island to island2", Drawn(p));
        await AssertLooksLikeAFreshView(p, "back to its size");
    }

    [Fact]
    public async Task Selecting_hiding_and_removing_nodes_draws_what_a_fresh_view_draws()
    {
        var p = await Open(Grid(144), Links(144));

        await Change(p, new NodeSelectChange("n13", true));
        await AssertLooksLikeAFreshView(p, "a selection");

        await Change(p, new NodeReplaceChange("n1", p.Nodes.Single(n => n.Id == "n1") with { Hidden = true }));
        await AssertLooksLikeAFreshView(p, "a node hidden");
        await Change(p, new NodeReplaceChange("n1", p.Nodes.Single(n => n.Id == "n1") with { Hidden = false }));
        await AssertLooksLikeAFreshView(p, "a node shown again");

        await Change(p, new NodeRemoveChange("n2"));
        await AssertLooksLikeAFreshView(p, "a node removed");
    }

    [Fact]
    public async Task Added_and_removed_edges_are_drawn_when_they_are_in_reach()
    {
        var p = await Open(Grid(144), Links(144));
        await Change(p, new NodePositionChange("n5", new XYPosition(10, 10))); // a few steps first
        await Change(p, new NodePositionChange("n5", new XYPosition(12, 12)));

        await p.Cut.InvokeAsync(() => p.Cut.Instance.ApplyEdgeChanges([new EdgeAddChange(new Edge("extra", "n0", "n3"))]));
        ParentRenders(p);
        Assert.Contains("Edge from n0 to n3", Drawn(p));
        await AssertLooksLikeAFreshView(p, "an edge added");

        await p.Cut.InvokeAsync(() => p.Cut.Instance.ApplyEdgeChanges([new EdgeRemoveChange("e0-1")]));
        ParentRenders(p);
        Assert.DoesNotContain("Edge from n0 to n1", Drawn(p));
        await AssertLooksLikeAFreshView(p, "an edge removed");
    }

    [Fact]
    public async Task Moving_a_parent_moves_the_edges_of_its_children()
    {
        // A child has a position relative to its parent: the changes name the parent, not the child. Everything is far from the
        // view to begin with, and the edge of the child is off the view.
        var nodes = new List<Node>
        {
            new("g", new XYPosition(-6000, -6000), Width: 400, Height: 300),
            new("c", new XYPosition(20, 40), Width: 100, Height: 40) { ParentId = "g" },
            new("other", new XYPosition(-6500, -6000), Width: 100, Height: 40),
            new("alone", new XYPosition(-7000, -7000), Width: 100, Height: 40)
        };
        var p = await Open(nodes, [new Edge("e", "c", "other")]);
        await Change(p, new NodePositionChange("alone", new XYPosition(-7001, -7000))); // a few steps of another node first
        await Change(p, new NodePositionChange("alone", new XYPosition(-7002, -7000)));
        Assert.Empty(Drawn(p));
        await AssertLooksLikeAFreshView(p, "start");

        await Change(p, new NodePositionChange("g", new XYPosition(0, 0))); // the child is now in the view

        Assert.Contains("Edge from c to other", Drawn(p));
        await AssertLooksLikeAFreshView(p, "the parent comes into the view");
    }

    [Fact]
    public async Task While_the_view_moves_a_little_the_edges_within_reach_stay_drawn()
    {
        var p = await Open(Grid(144), Links(144));
        var cut = p.Cut;

        // The view and a node move at each step, like an auto-scrolling drag.
        for (var step = 1; step <= 14; step++)
        {
            await cut.InvokeAsync(() => cut.Instance.SetViewport(new Viewport(-15 * step, -10 * step, 1)));
            await Change(p, new NodePositionChange("n13", new XYPosition(300 + step * 15, 200 + step * 10)));

            var viewport = cut.Instance.Viewport;
            var visible = ViewportMath.GetVisibleRect(viewport, 800, 600);
            var reach = Virtualization.Inflate(visible, 200); // what must be there
            var show = Virtualization.Inflate(visible, Virtualization.ShowMargin); // what may be there
            var drawn = Drawn(p);
            foreach (var edge in p.Edges)
            {
                var a = Box(p.Nodes.Single(n => n.Id == edge.Source));
                var b = Box(p.Nodes.Single(n => n.Id == edge.Target));
                var label = $"Edge from {edge.Source} to {edge.Target}";
                if (GraphUtils.IsEdgeVisible(a, b, reach)) Assert.Contains(label, drawn);
                if (!GraphUtils.IsEdgeVisible(a, b, show)) Assert.DoesNotContain(label, drawn);
            }
        }

        await AssertLooksLikeAFreshView(p, "after the view stopped, and the next pass");
    }

    private static Wpflow.Core.Rect Box(Node n) => new(n.Position.X, n.Position.Y, n.Width!.Value, n.Height!.Value);
}
