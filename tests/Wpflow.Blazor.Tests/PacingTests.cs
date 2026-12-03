using Bunit;
using Wpflow.Core;

namespace Wpflow.Blazor.Tests;

/// <summary>
///     With virtualization, the elements that come into the view are created by batches over several renders (see
///     <c>FlowView.Pacing</c>): all of them end up drawn, and a graph without virtualization is drawn at once.
/// </summary>
public sealed class PacingTests : FlowViewTestContext
{
    // 250 small nodes in a chain, all within the view of the harness.
    private static List<Node> Nodes() =>
        Enumerable.Range(0, 250).Select(i => new Node("n" + i, new XYPosition(i % 25 * 20, i / 25 * 20), InitialWidth: 10, InitialHeight: 10)).ToList();

    private static List<Edge> Edges() => Enumerable.Range(1, 249).Select(i => new Edge("e" + i, "n" + (i - 1), "n" + i)).ToList();

    private static int Count(IRenderedComponent<FlowView> cut, string selector) => cut.FindAll(selector).Count;

    [Fact]
    public async Task With_virtualization_the_nodes_and_edges_come_by_batches_until_all_are_drawn()
    {
        var h = RenderHarness(Nodes(), Edges(), (_, p) => p.Add(f => f.OnlyRenderVisibleElements, true), false);
        await Measure(h);
        // Far from the graph, then zoomed back out onto the whole of it.
        await h.Cut.InvokeAsync(() => h.Flow.SetViewport(new Viewport(-50000, -50000, 1)));
        Assert.Equal(0, Count(h.Cut, "[data-node-id]"));

        await h.Cut.InvokeAsync(() => h.Flow.SetViewport(new Viewport(0, 0, 1)));

        Assert.InRange(Count(h.Cut, "[data-node-id]"), 1, 249); // not all in one render
        h.Cut.WaitForAssertion(() =>
        {
            Assert.Equal(250, Count(h.Cut, "[data-node-id]"));
            Assert.Equal(249, Count(h.Cut, ".wf-edge-path"));
        }, TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Without_virtualization_everything_is_drawn_at_once()
    {
        var h = RenderHarness(Nodes(), Edges(), null, false);

        await Measure(h);

        Assert.Equal(250, Count(h.Cut, "[data-node-id]"));
        Assert.Equal(249, Count(h.Cut, ".wf-edge-path"));
    }
}
