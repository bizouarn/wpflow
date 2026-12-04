using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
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

    // Virtualization starts away from the graph: no node has an element, held or not (see FlowView.Retention).
    private async Task<Harness> OpenAway()
    {
        var h = RenderHarness(Nodes(), Edges(), (_, p) => p.Add(f => f.OnlyRenderVisibleElements, true)
            .Add(f => f.Viewport, new Viewport(-50000, -50000, 1)), false);
        await Measure(h);
        return h;
    }

    [Fact]
    public async Task With_virtualization_the_nodes_and_edges_come_by_batches_until_all_are_drawn()
    {
        var h = await OpenAway();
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
    public async Task The_first_batch_is_the_one_around_the_center_of_the_view()
    {
        var h = await OpenAway();
        await h.Cut.InvokeAsync(() => h.Flow.SetViewport(new Viewport(-50000, -50000, 1)));
        string[] first = [], edges = [];

        // The graph (25 columns and 10 rows, 20 apart) in the middle of the 800×600 view: its center is at (240, 90).
        await h.Cut.InvokeAsync(() =>
        {
            var done = h.Flow.SetViewport(new Viewport(155, 205, 1));
            first = h.Cut.FindAll("[data-node-id]").Select(e => e.GetAttribute("data-node-id")!).ToArray();
            edges = h.Cut.FindAll(".wf-edge").Select(e => e.GetAttribute("aria-label")!).ToArray();
            return done;
        });

        Assert.InRange(first.Length, 1, 249);
        Assert.Contains("n112", first); // column 12, row 4
        Assert.DoesNotContain("n0", first);
        Assert.DoesNotContain("n249", first);
        Assert.Contains("Edge from n111 to n112", edges);
        Assert.DoesNotContain("Edge from n0 to n1", edges);
        // Chosen by distance, drawn in the order of the list.
        Assert.Equal(first.OrderBy(id => int.Parse(id[1..])), first);
    }

    /// <summary>Counts its instances: one per element of the page created for an edge.</summary>
    private sealed class Witness : ComponentBase
    {
        [Parameter] public Action Created { get; set; } = null!;

        protected override void OnInitialized() => Created();

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenElement(0, "path");
            builder.AddAttribute(1, "class", "witness");
            builder.CloseElement();
        }
    }

    [Fact]
    public async Task The_next_batches_do_not_create_again_the_edges_already_drawn()
    {
        var created = 0;
        Action count = () => created++;
        var templates = new Dictionary<string, RenderFragment<EdgeRenderContext>>
        {
            ["witness"] = _ => builder =>
            {
                builder.OpenComponent<Witness>(0);
                builder.AddAttribute(1, nameof(Witness.Created), count);
                builder.CloseComponent();
            }
        };
        var h = RenderHarness(Nodes(), Edges().Select(e => e with { Type = "witness" }).ToList(), (_, p) => p
            .Add(f => f.OnlyRenderVisibleElements, true)
            .Add(f => f.EdgeTemplates, templates), false);
        await Measure(h);
        await h.Cut.InvokeAsync(() => h.Flow.SetViewport(new Viewport(-50000, -50000, 1)));
        created = 0;

        // From the middle outwards: the next batches come before and after the first one in the list.
        await h.Cut.InvokeAsync(() => h.Flow.SetViewport(new Viewport(155, 205, 1)));

        h.Cut.WaitForAssertion(() => Assert.Equal(249, Count(h.Cut, ".witness")), TimeSpan.FromSeconds(10));
        Assert.Equal(249, created);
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
