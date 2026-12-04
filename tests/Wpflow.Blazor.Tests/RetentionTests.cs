using Bunit;
using Wpflow.Core;
using Wpflow.Tests;

namespace Wpflow.Blazor.Tests;

/// <summary>
///     Virtualization: the nodes that left the view keep their element, hidden, and use it again on return (see
///     <c>FlowView.Retention</c>). The view is 800 × 600.
/// </summary>
public sealed class RetentionTests : FlowViewTestContext
{
    private static readonly Viewport Home = new(0, 0, 1);
    private static readonly Viewport Away = new(-20000, 0, 1);
    private const int Bound = 500; // the default RetentionLimit

    private async Task<Harness> Open(params Node[] nodes)
    {
        var h = RenderHarness(nodes.Length > 0 ? nodes : [A, B], [], (_, p) => p.Add(f => f.OnlyRenderVisibleElements, true), false);
        await Measure(h);
        return h;
    }

    private static Task Look(Harness h, Viewport viewport) => h.Cut.InvokeAsync(() => h.Flow.SetViewport(viewport));

    private static FlowNodeHost Component(Harness h, string id) => h.Cut.FindComponents<FlowNodeHost>().Single(c => c.Instance.Node.Id == id).Instance;

    private static int Count(Harness h, string selector) => h.Cut.FindAll(selector).Count;

    private static void Give(Harness h, params Node[] nodes) => h.Cut.Render(p => p.Add(f => f.Nodes, nodes));

    [Fact]
    public async Task A_node_that_left_the_view_is_hidden_and_its_component_used_again_on_return()
    {
        var h = await Open();
        var component = Component(h, "a");

        await Look(h, Away);

        Assert.Equal(0, Count(h, Css.ShownNode));
        Assert.Equal(2, Count(h, Css.Held));
        Assert.Contains("display:none", h.Cut.Find(Css.OfNode("a")).GetAttribute("style"));

        await Look(h, Home);

        Assert.Equal(2, Count(h, Css.ShownNode));
        Assert.Equal(0, Count(h, Css.Held));
        Assert.DoesNotContain("display:none", h.Cut.Find(Css.OfNode("a")).GetAttribute("style"));
        Assert.Same(component, Component(h, "a"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task Lowering_the_retention_limit_removes_the_elements_beyond_it(int limit)
    {
        var h = await Open();
        await Look(h, Away);

        h.Cut.Render(p => p.Add(f => f.RetentionLimit, limit));

        Assert.Equal(limit, Count(h, Css.Held));
        Assert.Equal(limit, Count(h, Css.Node));

        await Look(h, Home);

        Assert.Equal(2, Count(h, Css.ShownNode));
    }

    [Fact]
    public async Task Without_retention_the_nodes_that_left_the_view_are_removed()
    {
        var h = RenderHarness([A, B], [], (_, p) => p.Add(f => f.OnlyRenderVisibleElements, true).Add(f => f.RetentionLimit, 0), false);
        await Measure(h);
        var component = Component(h, "a");

        await Look(h, Away);

        Assert.Equal(0, Count(h, Css.Node));

        await Look(h, Home);

        Assert.Equal(2, Count(h, Css.ShownNode));
        Assert.NotSame(component, Component(h, "a"));
    }

    [Fact]
    public async Task A_node_changed_while_it_was_held_comes_back_up_to_date()
    {
        var h = await Open();
        await Look(h, Away);

        Give(h, h.Flow.Nodes[0] with { Data = "renamed", Position = new XYPosition(40, 0) }, h.Flow.Nodes[1]);
        await Look(h, Home);

        var element = h.Cut.Find(Css.OfNode("a"));
        Assert.Contains("renamed", element.TextContent);
        Assert.Contains("translate(40px,0px)", element.GetAttribute("style"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_held_node_that_is_removed_or_hidden_loses_its_element(bool hide)
    {
        var h = await Open();
        await Look(h, Away);

        Give(h, hide ? [h.Flow.Nodes[0] with { Hidden = true }, h.Flow.Nodes[1]] : [h.Flow.Nodes[1]]);

        Assert.Empty(h.Cut.FindAll(Css.OfNode("a")));
        Assert.Single(h.Cut.FindAll(Css.OfNode("b")));
    }

    [Fact]
    public async Task Turning_virtualization_off_displays_the_held_nodes_again()
    {
        var h = await Open();
        await Look(h, Away);

        h.Cut.Render(p => p.Add(f => f.OnlyRenderVisibleElements, false));

        Assert.Equal(2, Count(h, Css.ShownNode));
        Assert.Equal(0, Count(h, Css.Held));
    }

    [Fact]
    public async Task The_number_of_held_nodes_is_bounded()
    {
        var nodes = Enumerable.Range(0, Bound + 40)
            .Select(i => new Node("n" + i, new XYPosition(i % 30 * 20, i / 30 * 20), InitialWidth: 10, InitialHeight: 10)).ToArray();
        var h = await Open(nodes);
        // The nodes come by batches (see FlowView.Pacing).
        h.Cut.WaitForAssertion(() => Assert.Equal(nodes.Length, Count(h, Css.ShownNode)), TimeSpan.FromSeconds(10));

        await Look(h, Away);

        Assert.Equal(Bound, Count(h, Css.Held));
        Assert.Equal(Bound, Count(h, Css.Node));
    }

    [Fact]
    public async Task A_node_that_comes_back_without_a_size_is_measured_again()
    {
        var module = JSInterop.SetupModule(i => i.Arguments is [string path] && path.StartsWith("./_content/Wpflow.Blazor/wpflow.js?v=", StringComparison.Ordinal));
        module.Mode = JSRuntimeMode.Loose;
        var h = await Open();
        await Look(h, Away);

        Give(h, new Node("a", A.Position, Data: "A"), h.Flow.Nodes[1]); // a new record, never measured
        await Look(h, Home);

        h.Cut.WaitForAssertion(() => Assert.Equal("a", Assert.Single(module.Invocations["remeasure"]).Arguments[1]));
    }
}
