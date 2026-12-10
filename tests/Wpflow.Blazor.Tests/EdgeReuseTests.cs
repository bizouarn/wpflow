using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Web;
using Wpflow.Core;

namespace Wpflow.Blazor.Tests;

/// <summary>
///     As for the nodes, an edge is only redrawn if what draws it has changed: itself, its ends, its two nodes
///     or the settings of the view. Redrawing all the edges of a large graph at each step of a gesture makes it unusable.
///     The witness is the edge template, called at each drawing of an edge.
/// </summary>
public sealed class EdgeReuseTests : FlowViewTestContext
{
    /// <summary>A parent like an application's: it keeps the data and redraws at each event received.</summary>
    private sealed class Host : ComponentBase
    {
        [Parameter] public Dictionary<string, object> Settings { get; set; } = new();
        public FlowView View = null!;

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<FlowView>(0);
            builder.AddMultipleAttributes(1, Settings);
            builder.AddAttribute(2, nameof(FlowView.NodesChanged),
                EventCallback.Factory.Create<IReadOnlyList<Node>>(this, n => Settings[nameof(FlowView.Nodes)] = n));
            builder.AddAttribute(3, nameof(FlowView.EdgesChanged),
                EventCallback.Factory.Create<IReadOnlyList<Edge>>(this, e => Settings[nameof(FlowView.Edges)] = e));
            builder.AddAttribute(4, nameof(FlowView.OnNodeDrag), EventCallback.Factory.Create<NodeDragEventArgs>(this, _ => { }));
            builder.AddAttribute(5, nameof(FlowView.OnPaneMouseMove), EventCallback.Factory.Create<PaneEventArgs>(this, _ => { }));
            builder.AddComponentReferenceCapture(6, view => View = (FlowView)view);
            builder.CloseComponent();
        }
    }

    private static readonly Node C = new("c", new XYPosition(600, 0), Data: "C");
    private static readonly Node D = new("d", new XYPosition(600, 200), Data: "D");
    private static readonly Edge First = new("e-ab", "a", "b") { Type = "counted" };
    private static readonly Edge Second = new("e-cd", "c", "d") { Type = "counted" };

    private readonly List<string> _drawn = [];

    private Dictionary<string, RenderFragment<EdgeRenderContext>> Templates(string css = "counted") => new()
    {
        ["counted"] = context => builder =>
        {
            _drawn.Add(context.Edge.Id);
            builder.OpenElement(0, "path");
            builder.AddAttribute(1, "class", css);
            builder.AddAttribute(2, "d", context.Path.Path);
            // What the template reads from the edge and its nodes must stay up to date.
            builder.AddAttribute(3, "data-edge", context.Edge.Id);
            builder.CloseElement();
        }
    };

    private async Task<IRenderedComponent<Host>> Open(Action<Dictionary<string, object>>? more = null)
    {
        var settings = new Dictionary<string, object>
        {
            [nameof(FlowView.Nodes)] = (IReadOnlyList<Node>)[A, B, C, D],
            [nameof(FlowView.Edges)] = (IReadOnlyList<Edge>)[First, Second],
            [nameof(FlowView.EdgeTemplates)] = Templates(),
            [nameof(FlowView.FitViewOnInit)] = false
        };
        more?.Invoke(settings);
        var host = Render<Host>(p => p.Add(h => h.Settings, settings));
        await host.InvokeAsync(() => host.Instance.View.OnRootRect(0, 0, 800, 600));
        await host.InvokeAsync(() => host.Instance.View.OnMeasured([Measured("a"), Measured("b"), Measured("c"), Measured("d")]));
        _drawn.Clear();
        return host;
    }

    private static Task Move(IRenderedComponent<Host> host, double x, double y) =>
        host.InvokeAsync(() => host.Instance.View.OnPointerMove(x, y, false, false));

    private static Task Release(IRenderedComponent<Host> host, double x, double y) =>
        host.InvokeAsync(() => host.Instance.View.OnPointerUp(x, y, false, false));

    [Fact]
    public async Task Dragging_a_node_redraws_only_its_edges()
    {
        // The pointer stays within the auto-pan band of the top edge: when the suite runs slowly, the timer of the auto-pan moved
        // the node between two steps and drew the edge once more. Only the steps are counted here.
        var host = await Open(s => s[nameof(FlowView.AutoPanOnNodeDrag)] = false);
        await host.Find(Css.OfNode("a")).TriggerEventAsync("onpointerdown", new PointerEventArgs { Button = 0, ClientX = 20, ClientY = 20 });
        await Move(host, 40, 20);
        _drawn.Clear();
        var path = host.Find("[data-edge='e-ab']").GetAttribute("d");

        for (var i = 1; i <= 5; i++) await Move(host, 40 + i * 6, 20);

        Assert.DoesNotContain("e-cd", _drawn);
        Assert.Equal(5, _drawn.Count(id => id == "e-ab")); // once per step, despite the renders of the parent
        Assert.NotEqual(path, host.Find("[data-edge='e-ab']").GetAttribute("d"));
    }

    [Fact]
    public async Task After_a_drag_an_edge_whose_node_goes_is_no_longer_drawn()
    {
        var host = await Open();
        await host.Find(Css.OfNode("a")).TriggerEventAsync("onpointerdown", new PointerEventArgs { Button = 0, ClientX = 20, ClientY = 20 });
        for (var i = 1; i <= 3; i++) await Move(host, 30 + i * 6, 20);
        await Release(host, 48, 20);

        // Only the edges of the changed nodes are looked at after a drag: one that can no longer be drawn changes the list.
        await host.InvokeAsync(() => host.Instance.View.ApplyNodeChanges([new NodeRemoveChange("c")]));

        Assert.Single(host.FindAll("[data-edge]"));
        Assert.NotNull(host.Find("[data-edge='e-ab']"));

        // Then the drag of another node still redraws its edge.
        var path = host.Find("[data-edge='e-ab']").GetAttribute("d");
        await host.Find(Css.OfNode("b")).TriggerEventAsync("onpointerdown", new PointerEventArgs { Button = 0, ClientX = 320, ClientY = 120 });
        for (var i = 1; i <= 3; i++) await Move(host, 330 + i * 6, 120);
        Assert.NotEqual(path, host.Find("[data-edge='e-ab']").GetAttribute("d"));
    }

    // After a drag, a render only looks at the nodes that are new objects: what else changes must still be drawn.

    private static async Task DragA(IRenderedComponent<Host> host)
    {
        await host.Find(Css.OfNode("a")).TriggerEventAsync("onpointerdown", new PointerEventArgs { Button = 0, ClientX = 20, ClientY = 20 });
        for (var i = 1; i <= 3; i++) await Move(host, 30 + i * 6, 20);
        await Release(host, 48, 20);
    }

    [Fact]
    public async Task After_a_drag_a_node_that_is_hidden_disappears_with_its_edge()
    {
        var host = await Open();
        await DragA(host);

        await host.InvokeAsync(() => host.Instance.View.ApplyNodeChanges([new NodeReplaceChange("c", C with { Hidden = true })]));

        Assert.Empty(host.FindAll(Css.OfNode("c")));
        Assert.Empty(host.FindAll("[data-edge='e-cd']"));
        Assert.NotEmpty(host.FindAll(Css.OfNode("d")));
    }

    [Fact]
    public async Task After_a_drag_a_new_node_template_is_used()
    {
        var host = await Open();
        await DragA(host);

        RenderFragment<Node> template = n => builder =>
        {
            builder.OpenElement(0, "span");
            builder.AddAttribute(1, "class", "templated");
            builder.AddContent(2, n.Id);
            builder.CloseElement();
        };
        host.Instance.Settings[nameof(FlowView.NodeTemplate)] = template;
        host.Render();

        Assert.Equal(4, host.FindAll(".templated").Count);
    }

    [Fact]
    public async Task After_a_drag_a_node_replaced_in_place_in_the_list_is_drawn_again()
    {
        var host = await Open();
        await DragA(host);
        var nodes = (List<Node>)host.Instance.Settings[nameof(FlowView.Nodes)];

        var at = nodes.FindIndex(n => n.Id == "d");
        nodes[at] = nodes[at] with { Position = new XYPosition(640, 260) };
        host.Render();

        Assert.Contains("translate(640px,260px)", host.Find(Css.OfNode("d")).GetAttribute("style"));
    }

    [Fact]
    public async Task Hovering_the_pane_redraws_no_edge()
    {
        var host = await Open();

        for (var i = 1; i <= 5; i++)
            await host.Find(Css.Flow).TriggerEventAsync("onpointermove", new PointerEventArgs { ClientX = 500 + i, ClientY = 400 });

        Assert.Empty(_drawn);
    }

    [Fact]
    public async Task A_selection_box_redraws_only_what_it_selects()
    {
        var host = await Open(s => s[nameof(FlowView.SelectionOnDrag)] = true);
        await host.Find(Css.Flow).TriggerEventAsync("onpointerdown", new PointerEventArgs { Button = 0, ClientX = 450, ClientY = 500 });
        await Move(host, 460, 510);
        for (var i = 1; i <= 5; i++) await Move(host, 460 + i * 3, 520);

        Assert.Empty(_drawn); // nothing is selected

        await Move(host, -10, -10); // the rectangle takes a and b, hence their edge

        Assert.DoesNotContain("e-cd", _drawn);
        Assert.Contains(Css.ClassName(Css.Selected), host.Find(Css.OfNode("a")).ClassName);
        await Release(host, -10, -10);
    }

    [Fact]
    public async Task Pulling_a_wire_redraws_no_edge()
    {
        var host = await Open();
        await host.Find($"{Css.OfNode("a")} {Css.HandleBottom}").TriggerEventAsync("onpointerdown",
            new PointerEventArgs { Button = 0, ClientX = 50, ClientY = 40 });
        await Move(host, 200, 200);
        _drawn.Clear();
        var wire = host.Find(Css.ConnectionLine).GetAttribute("d");

        for (var i = 1; i <= 5; i++) await Move(host, 200 + i * 6, 200);

        Assert.Empty(_drawn);
        Assert.NotEqual(wire, host.Find(Css.ConnectionLine).GetAttribute("d"));
        await Release(host, 230, 200);
        Assert.Empty(host.FindAll(Css.ConnectionLine));
    }

    // The witness of a walk through the layer: the accessible name is requested for each node every time.
    private int _walked;

    private void CountWalks(Dictionary<string, object> settings)
    {
        Func<Node, string?> label = n =>
        {
            _walked++;
            return n.Id;
        };
        settings[nameof(FlowView.NodeAriaLabelProvider)] = label;
    }

    [Fact]
    public async Task Pulling_a_wire_does_not_walk_the_layer()
    {
        var host = await Open(CountWalks);
        await host.Find($"{Css.OfNode("a")} {Css.HandleBottom}").TriggerEventAsync("onpointerdown",
            new PointerEventArgs { Button = 0, ClientX = 50, ClientY = 40 });
        await Move(host, 200, 200);
        _walked = 0;

        for (var i = 1; i <= 5; i++) await Move(host, 200 + i * 6, 200);

        Assert.Equal(0, _walked);
        await Release(host, 230, 200);
    }

    [Fact]
    public async Task A_render_of_the_parent_that_changes_nothing_does_not_walk_the_layer()
    {
        var host = await Open(CountWalks);
        _walked = 0;

        for (var i = 0; i < 5; i++) host.Render(p => p.Add(h => h.Settings, host.Instance.Settings));

        Assert.Equal(0, _walked);
    }

    /// <summary>The list is the same, not its content: the application modified it in place before redrawing.</summary>
    [Fact]
    public async Task A_list_changed_in_place_is_still_drawn()
    {
        var edges = new List<Edge> { First, Second };
        var host = await Open(s => s[nameof(FlowView.Edges)] = (IReadOnlyList<Edge>)edges);

        edges[0] = First with { Animated = true };
        host.Render(p => p.Add(h => h.Settings, host.Instance.Settings));

        Assert.Single(host.FindAll(Css.EdgeAnimated));

        edges.RemoveAt(1);
        host.Render(p => p.Add(h => h.Settings, host.Instance.Settings));

        Assert.Single(host.FindAll(Css.Edge));
    }

    /// <summary>
    ///     The JS bridge splits the measurements of a large graph into dozens of messages (Blazor Server limit). Applying them
    ///     one by one would traverse the graph at each message: they are only applied once, with the last one.
    /// </summary>
    [Fact]
    public async Task Measures_sent_in_several_messages_are_applied_once()
    {
        var applied = 0;
        var host = await Open(s =>
        {
            CountWalks(s);
            s[nameof(FlowView.OnNodesChange)] = EventCallback.Factory.Create<IReadOnlyList<NodeChange>>(this, _ => applied++);
        });
        (applied, _walked) = (0, 0);
        var view = host.Instance.View;
        var split = Measured("c", 130); // a node with many handles, split between two messages
        var start = new MeasuredNode { Id = "c", Width = 130, Height = 40, Handles = [split.Handles[0]], Partial = true, More = true };
        var first = Measured("a", 110);
        first.More = true;
        split.Handles.RemoveAt(0);

        await host.InvokeAsync(() => view.OnMeasured([first]));
        await host.InvokeAsync(() => view.OnMeasured([start]));

        Assert.Equal((0, 0), (applied, _walked));

        await host.InvokeAsync(() => view.OnMeasured([split, Measured("b", 120)]));

        Assert.Equal(1, applied);
        Assert.Equal([110, 120, 130], view.Nodes.Take(3).Select(n => n.Width!.Value));
        Assert.Equal(2, host.FindAll(Css.Edge).Count);
    }

    [Fact]
    public async Task Changing_a_node_redraws_the_edges_that_read_it()
    {
        var host = await Open();

        await host.InvokeAsync(() => host.Instance.View.ApplyNodeChanges(
            [new NodeReplaceChange("c", host.Instance.View.Nodes.Single(n => n.Id == "c") with { Data = "other" })]));

        Assert.Equal(["e-cd"], _drawn.Distinct());
    }

    [Fact]
    public async Task Changing_an_edge_redraws_it_alone()
    {
        var host = await Open();

        await host.InvokeAsync(() => host.Instance.View.ApplyEdgeChanges([new EdgeSelectChange("e-ab", true)]));

        Assert.Equal(["e-ab"], _drawn.Distinct());
        Assert.Contains(Css.ClassName(Css.Selected), host.FindAll(Css.Edge)[1].ClassName + host.FindAll(Css.Edge)[0].ClassName);
        Assert.Equal(2, host.FindAll(Css.EdgeAnchor).Count); // the reconnection anchors of the selected edge
    }

    [Fact]
    public async Task A_new_setting_of_the_view_redraws_the_edges()
    {
        var host = await Open();
        await host.InvokeAsync(() => host.Instance.View.ApplyEdgeChanges([new EdgeSelectChange("e-ab", true)]));

        await host.InvokeAsync(() => host.Instance.View.SetLocked(true));

        Assert.Empty(host.FindAll(Css.EdgeAnchor));

        await host.InvokeAsync(() => host.Instance.View.SetLocked(false));
        _drawn.Clear();
        host.Instance.Settings[nameof(FlowView.EdgeHitWidth)] = 37.0;
        host.Render(p => p.Add(h => h.Settings, host.Instance.Settings));

        Assert.Equal(2, _drawn.Distinct().Count());
        Assert.All(host.FindAll(Css.EdgeHit), hit => Assert.Contains("37", hit.GetAttribute("style")));
    }

    [Fact]
    public async Task A_redeclared_template_redraws_every_edge()
    {
        var host = await Open();
        host.Instance.Settings[nameof(FlowView.EdgeTemplates)] = Templates("other");

        host.Render(p => p.Add(h => h.Settings, host.Instance.Settings));

        Assert.Equal(2, host.FindAll("path.other").Count);
    }

    [Fact]
    public async Task A_label_follows_its_edge()
    {
        var host = await Open(s => s[nameof(FlowView.Edges)] = (IReadOnlyList<Edge>)[First with { Label = "one" }, Second]);

        await host.InvokeAsync(() => host.Instance.View.ApplyEdgeChanges(
            [new EdgeReplaceChange("e-ab", host.Instance.View.Edges[0] with { Label = "deux" })]));

        Assert.Equal("deux", host.Find(Css.EdgeLabel).TextContent.Trim());

        await host.InvokeAsync(() => host.Instance.View.ApplyEdgeChanges([new EdgeRemoveChange("e-ab")]));

        Assert.Empty(host.FindAll(Css.EdgeLabel));
        Assert.Single(host.FindAll(Css.Edge));
    }
}
