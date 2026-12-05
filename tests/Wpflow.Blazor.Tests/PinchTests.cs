using Bunit;
using Wpflow.Core;

namespace Wpflow.Blazor.Tests;

/// <summary>The end of a two-finger pinch, as the JS bridge reports it: only the viewport where it stopped.</summary>
public sealed class PinchTests : FlowViewTestContext
{
    [Fact]
    public async Task The_view_takes_the_viewport_of_the_pinch_and_says_it_once()
    {
        var changes = new List<Viewport>();
        var h = RenderHarness([new Node("a", new XYPosition(0, 0))], [],
            (r, p) => p.Add(f => f.ViewportChanged, Microsoft.AspNetCore.Components.EventCallback.Factory.Create<Viewport>(r, changes.Add)), false);
        await Measure(h);
        changes.Clear();

        await h.Cut.InvokeAsync(() => h.Flow.OnPinchView(12.5, -8, 0.75));

        Assert.Equal(new Viewport(12.5, -8, 0.75), h.Flow.Viewport);
        Assert.Equal([new Viewport(12.5, -8, 0.75)], changes);
        Assert.Contains("translate(12.5px,-8px) scale(0.75)", h.Cut.Find(".wf-viewport").GetAttribute("style"));
    }

    [Fact]
    public async Task ZoomOnPinch_false_ignores_the_end_of_a_pinch()
    {
        var h = RenderHarness([new Node("a", new XYPosition(0, 0))], [], (_, p) => p.Add(f => f.ZoomOnPinch, false), false);
        await Measure(h);

        await h.Cut.InvokeAsync(() => h.Flow.OnPinchView(12, 8, 0.75));

        Assert.Equal(Viewport.Identity, h.Flow.Viewport);
    }

    [Fact]
    public async Task With_virtualization_the_nodes_that_came_into_view_are_drawn_after_the_pinch()
    {
        // 250 small nodes, all within the view of the harness.
        var nodes = Enumerable.Range(0, 250)
            .Select(i => new Node("n" + i, new XYPosition(i % 25 * 20, i / 25 * 20), InitialWidth: 10, InitialHeight: 10)).ToList();
        const string shown = "[data-node-id]:not(.wf-held)";
        var h = RenderHarness(nodes, [], (_, p) => p.Add(f => f.OnlyRenderVisibleElements, true), false);
        await Measure(h);
        await h.Cut.InvokeAsync(() => h.Flow.SetViewport(new Viewport(-50000, -50000, 1)));
        Assert.Empty(h.Cut.FindAll(shown));

        await h.Cut.InvokeAsync(() => h.Flow.OnPinchView(0, 0, 1));

        h.Cut.WaitForAssertion(() => Assert.Equal(250, h.Cut.FindAll(shown).Count), TimeSpan.FromSeconds(10));
    }
}
