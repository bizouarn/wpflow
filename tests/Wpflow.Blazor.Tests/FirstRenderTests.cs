using Bunit;
using Wpflow.Core;

namespace Wpflow.Blazor.Tests;

/// <summary>
///     With virtualization and nodes that announce their size, the first render does not create every node: nothing is drawn until
///     the size of the view is known, and then the nodes that are in the view after the fitting.
/// </summary>
public sealed class FirstRenderTests : FlowViewTestContext
{
    private static List<Node> Grid(int count, bool announced) => Enumerable.Range(0, count)
        .Select(i => new Node($"n{i}", new XYPosition(i % 12 * 300, i / 12 * 200),
            InitialWidth: announced ? 100 : null, InitialHeight: announced ? 40 : null)).ToList();

    private IRenderedComponent<FlowView> Open(List<Node> nodes) => Render<FlowView>(b =>
    {
        b.Add(f => f.Nodes, nodes);
        b.Add(f => f.Edges, nodes.Skip(1).Select(n => new Edge($"e{n.Id}", "n0", n.Id)).ToList());
        b.Add(f => f.OnlyRenderVisibleElements, true);
        b.Add(f => f.FitViewOptions, new FitViewOptions(MinZoom: 1, MaxZoom: 1));
    });

    [Fact]
    public async Task Nodes_with_an_announced_size_are_only_created_once_the_view_is_fitted()
    {
        var cut = Open(Grid(144, announced: true));
        Assert.Empty(cut.FindAll(Css.Node));
        Assert.Empty(cut.FindAll(Css.Edge));

        await cut.InvokeAsync(() => cut.Instance.OnRootRect(0, 0, 800, 600));

        var drawn = cut.FindAll(Css.Node).Count;
        Assert.InRange(drawn, 1, 143);
        Assert.NotEqual(new Viewport(0, 0, 1), cut.Instance.Viewport);
    }

    [Fact]
    public async Task Nodes_without_a_size_are_all_created_to_be_measured()
    {
        var nodes = Grid(30, announced: false);
        var cut = Open(nodes);

        Assert.Equal(nodes.Count, cut.FindAll(Css.Node).Count);
        await cut.InvokeAsync(() => cut.Instance.OnRootRect(0, 0, 800, 600));
        Assert.Equal(new Viewport(0, 0, 1), cut.Instance.Viewport); // nothing to fit before the nodes are measured
    }
}

/// <summary>While the wheel zooms, the nodes that come into the view are created once the zoom stops, not at each step.</summary>
public sealed class WheelZoomTests : FlowViewTestContext
{
    [Fact]
    public async Task The_nodes_that_come_into_the_view_are_created_once_the_wheel_stops()
    {
        var nodes = Enumerable.Range(0, 144)
            .Select(i => new Node($"n{i}", new XYPosition(i % 12 * 300, i / 12 * 200), InitialWidth: 100, InitialHeight: 40)).ToList();
        var cut = Render<FlowView>(b =>
        {
            b.Add(f => f.Nodes, nodes);
            b.Add(f => f.OnlyRenderVisibleElements, true);
            b.Add(f => f.FitViewOnInit, false);
            b.Add(f => f.MinZoom, 0.05);
        });
        await cut.InvokeAsync(() => cut.Instance.OnRootRect(0, 0, 800, 600));
        var before = cut.FindAll(Css.Node).Count;
        Assert.InRange(before, 1, 143);

        for (var i = 0; i < 40 && cut.Instance.Viewport.Zoom >= 0.5; i++)
            await cut.InvokeAsync(() => cut.Instance.OnWheel(400, 300, 0, 400, false, false, false, 0)); // zooms out

        Assert.True(cut.Instance.Viewport.Zoom < 0.5);
        Assert.Equal(before, cut.FindAll(Css.Node).Count); // still the same nodes: only the transform moved

        cut.WaitForAssertion(() => Assert.True(cut.FindAll(Css.Node).Count > before), TimeSpan.FromSeconds(3));
    }

    [Fact]
    public async Task Zooming_back_in_keeps_what_was_drawn_until_something_else_moves_or_changes()
    {
        var nodes = Enumerable.Range(0, 144)
            .Select(i => new Node($"n{i}", new XYPosition(i % 12 * 300, i / 12 * 200), InitialWidth: 100, InitialHeight: 40)).ToList();
        var edges = Enumerable.Range(1, 143).Where(i => i % 12 != 0).Select(i => new Edge($"e{i}", $"n{i - 1}", $"n{i}")).ToList();
        var cut = Render<FlowView>(b =>
        {
            b.Add(f => f.Nodes, nodes);
            b.Add(f => f.Edges, edges);
            b.Add(f => f.OnlyRenderVisibleElements, true);
            b.Add(f => f.FitViewOnInit, false);
            b.Add(f => f.MinZoom, 0.05);
        });
        await cut.InvokeAsync(() => cut.Instance.OnRootRect(0, 0, 800, 600));
        var near = cut.FindAll(Css.Node).Count;

        await Wheel(400, () => cut.Instance.Viewport.Zoom < 0.2); // out
        // The whole graph is in that view; it comes by batches (see FlowView.Pacing).
        cut.WaitForAssertion(() =>
        {
            Assert.Equal(nodes.Count, cut.FindAll(Css.Node).Count);
            Assert.Equal(edges.Count, cut.FindAll(Css.Edge).Count);
        }, TimeSpan.FromSeconds(10));
        var everything = cut.FindAll(Css.Node).Count;
        var edgesDrawn = cut.FindAll(Css.Edge).Count;

        await Wheel(-400, () => cut.Instance.Viewport.Zoom > 1); // and back in
        await Task.Delay(400);
        cut.Render();
        Assert.Equal(everything, cut.FindAll(Css.Node).Count);
        Assert.Equal(edgesDrawn, cut.FindAll(Css.Edge).Count);

        // A pan is not a zoom: what is far from the view goes.
        await cut.InvokeAsync(() => cut.Instance.SetViewport(cut.Instance.Viewport with { X = cut.Instance.Viewport.X - 300 }));
        Assert.True(cut.FindAll(Css.ShownNode).Count < everything);
        return;

        async Task Wheel(double deltaY, Func<bool> stop)
        {
            for (var i = 0; i < 60 && !stop(); i++)
                await cut.InvokeAsync(() => cut.Instance.OnWheel(400, 300, 0, deltaY, false, false, false, 0));
        }
    }
}
