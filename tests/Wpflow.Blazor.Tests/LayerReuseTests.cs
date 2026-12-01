using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Web;
using Wpflow.Blazor;
using Wpflow.Core;

namespace Wpflow.Blazor.Tests;

/// <summary>
///     A pan step must not rebuild the layer of the nodes and edges, otherwise a large graph becomes unusable:
///     neither because the parent listens to the viewport (<c>@bind-Viewport</c>), nor because of virtualization. The witness is the
///     edge template: it is called for each edge at each rebuild.
/// </summary>
public sealed class LayerReuseTests : FlowViewTestContext
{
    /// <summary>A parent like an application's: it listens to the view, and redraws at each of its events.</summary>
    private sealed class Host : ComponentBase
    {
        [Parameter] public Dictionary<string, object> Settings { get; set; } = new();
        [Parameter] public bool Listens { get; set; }

        /// <summary>Called at each viewport change, before the parent redraws.</summary>
        [Parameter] public Func<Viewport, Task>? Changed { get; set; }

        public FlowView View = default!;
        public int Renders;

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            Renders++;
            builder.OpenComponent<FlowView>(0);
            builder.AddMultipleAttributes(1, Settings);
            // Like @bind-Nodes: the parent keeps the measured nodes, otherwise it would render the old ones to the view.
            builder.AddAttribute(4, nameof(FlowView.NodesChanged),
                new EventCallback<IReadOnlyList<Node>>(null, (Action<IReadOnlyList<Node>>)(n => Settings[nameof(FlowView.Nodes)] = n)));
            if (Listens)
                builder.AddAttribute(2, nameof(FlowView.ViewportChanged),
                    EventCallback.Factory.Create<Viewport>(this, v => Changed?.Invoke(v) ?? Task.CompletedTask));
            builder.AddComponentReferenceCapture(3, view => View = (FlowView)view);
            builder.CloseComponent();
        }
    }

    private int _drawn; // calls to the edge template

    private static readonly Node Far = new("far", new XYPosition(5000, 0), Data: "F");
    private static readonly Edge ToFar = new("e-far", "b", "far") { Type = "counted" };

    private Dictionary<string, object> Settings(bool virtualize, IReadOnlyList<Node> nodes, IReadOnlyList<Edge> edges)
    {
        var templates = new Dictionary<string, RenderFragment<EdgeRenderContext>>
        {
            ["counted"] = context => builder =>
            {
                _drawn++;
                builder.OpenElement(0, "path");
                builder.AddAttribute(1, "class", "counted");
                builder.AddAttribute(2, "d", context.Path.Path);
                builder.CloseElement();
            }
        };
        return new Dictionary<string, object>
        {
            [nameof(FlowView.Nodes)] = nodes, [nameof(FlowView.Edges)] = edges, [nameof(FlowView.EdgeTemplates)] = templates,
            [nameof(FlowView.OnlyRenderVisibleElements)] = virtualize, [nameof(FlowView.FitViewOnInit)] = true
        };
    }

    private async Task<IRenderedComponent<Host>> RenderHost(bool listens, bool virtualize, Func<Viewport, Task>? changed = null,
        IReadOnlyList<Node>? nodes = null, IReadOnlyList<Edge>? edges = null)
    {
        nodes ??= [A, B];
        var settings = Settings(virtualize, nodes, edges ?? [AB with { Type = "counted" }]);
        var host = Render<Host>(p =>
        {
            p.Add(h => h.Settings, settings);
            p.Add(h => h.Listens, listens);
            p.Add(h => h.Changed, changed);
        });
        await host.InvokeAsync(() => host.Instance.View.OnRootRect(0, 0, 800, 600));
        await host.InvokeAsync(() => host.Instance.View.OnMeasured(nodes.Select(n => Measured(n.Id)).ToList()));
        return host;
    }

    private static Task Pan(IRenderedComponent<Host> host, double dx, double dy = 0)
    {
        var v = host.Instance.View.Viewport;
        return host.InvokeAsync(() => host.Instance.View.SetViewport(v with { X = v.X + dx, Y = v.Y + dy }));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task A_pan_step_keeps_the_layer(bool listens, bool virtualize)
    {
        var host = await RenderHost(listens, virtualize);
        var (drawn, renders) = (_drawn, host.Instance.Renders);

        for (var i = 0; i < 5; i++) await Pan(host, 3, 1);

        Assert.Equal(drawn, _drawn);
        if (listens) Assert.True(host.Instance.Renders > renders, "the parent does redraw");
    }

    /// <summary>An asynchronous handler of the parent redraws it a second time, afterwards.</summary>
    [Fact]
    public async Task A_slow_viewport_handler_of_the_parent_keeps_the_layer()
    {
        var host = await RenderHost(listens: true, virtualize: false, changed: _ => Task.Delay(20));
        var drawn = _drawn;

        await Pan(host, 3);
        await Pan(host, 3);

        Assert.Equal(drawn, _drawn);
    }

    /// <summary>A parent that follows the state of the view (displayed zoom, grayed-out buttons) also redraws at each step.</summary>
    [Fact]
    public async Task A_parent_following_the_state_of_the_view_keeps_the_layer()
    {
        var changes = 0;
        var settings = Settings(false, [A, B], [AB with { Type = "counted" }]);
        var host = Render<Host>(p => p.Add(h => h.Settings, settings));
        settings[nameof(FlowView.OnStateChange)] = EventCallback.Factory.Create(host.Instance, () => changes++);
        host.Render(p => p.Add(h => h.Settings, settings));
        await host.InvokeAsync(() => host.Instance.View.OnRootRect(0, 0, 800, 600));
        await host.InvokeAsync(() => host.Instance.View.OnMeasured([Measured("a"), Measured("b")]));
        var (drawn, seen) = (_drawn, changes);

        for (var i = 0; i < 5; i++) await Pan(host, 3, 1);

        Assert.True(changes >= seen + 5, "the parent is notified at each step");
        Assert.Equal(drawn, _drawn);
    }

    /// <summary>
    ///     The rectangles of the minimap are in flow coordinates: a pan only moves its frame and its veil. A change
    ///     of the nodes redraws them.
    /// </summary>
    [Fact]
    public async Task The_minimap_redraws_its_nodes_only_when_they_change()
    {
        var colored = 0;
        Func<Node, string?> color = _ =>
        {
            colored++;
            return "red";
        };
        var settings = Settings(true, [A, B], [AB with { Type = "counted" }]);
        settings[nameof(FlowView.ChildContent)] = (RenderFragment)(b =>
        {
            b.OpenComponent<FlowMiniMap>(0);
            b.AddAttribute(1, nameof(FlowMiniMap.NodeColor), color);
            b.CloseComponent();
        });
        var host = Render<Host>(p =>
        {
            p.Add(h => h.Settings, settings);
            p.Add(h => h.Listens, true);
        });
        await host.InvokeAsync(() => host.Instance.View.OnRootRect(0, 0, 800, 600));
        await host.InvokeAsync(() => host.Instance.View.OnMeasured([Measured("a"), Measured("b")]));
        var before = colored;
        var frame = host.Find(".wf-minimap path").GetAttribute("d");

        for (var i = 0; i < 5; i++) await Pan(host, 3, 1);

        Assert.Equal(before, colored);
        Assert.NotEqual(frame, host.Find(".wf-minimap path").GetAttribute("d")); // the veil follows the view
        var first = host.Find(".wf-minimap-node").GetAttribute("x");

        await host.InvokeAsync(() => host.Instance.View.ApplyNodeChanges([new NodePositionChange("a", new XYPosition(-40, 0))]));
        host.Render();

        Assert.True(colored > before);
        Assert.NotEqual(first, host.Find(".wf-minimap-node").GetAttribute("x"));
    }

    /// <summary>
    ///     The graph is only walked once the view has travelled: small steps must add up, and a node must still be
    ///     drawn before it enters the view, panning or zooming out.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task With_virtualisation_a_node_reached_by_small_steps_is_drawn_before_it_is_visible(bool zooming)
    {
        var host = await RenderHost(listens: false, virtualize: true, nodes: [A, B, Far], edges: []);
        var view = host.Instance.View;
        await host.InvokeAsync(() => view.SetViewport(new Viewport(0, 0, 1)));
        bool Drawn() => host.FindAll("[data-node-id='far']").Count == 1;
        double ScreenLeft() => Far.Position.X * view.Viewport.Zoom + view.Viewport.X;
        Assert.False(Drawn());

        while (!Drawn() && ScreenLeft() > 800)
        {
            var v = view.Viewport;
            var next = zooming ? v with { Zoom = v.Zoom * 0.99 } : v with { X = v.X - 7 };
            await host.InvokeAsync(() => view.SetViewport(next));
        }

        Assert.True(Drawn(), $"still not drawn at {ScreenLeft()} px, in a view 800 px wide");
        Assert.True(ScreenLeft() > 900, $"drawn late, at {ScreenLeft()} px");
    }

    /// <summary>The minimap is drawn by blocks: a change, an addition or a removal must reach the right rectangles.</summary>
    [Fact]
    public async Task A_minimap_of_several_blocks_follows_moves_removals_and_additions()
    {
        var nodes = Enumerable.Range(0, 120)
            .Select(i => new Node($"n{i}", new XYPosition(i * 200, 0), Data: $"{i}"))
            .ToList();
        var settings = Settings(false, nodes, []);
        settings[nameof(FlowView.ChildContent)] = (RenderFragment)(b =>
        {
            b.OpenComponent<FlowMiniMap>(0);
            b.CloseComponent();
        });
        var host = Render<Host>(p => p.Add(h => h.Settings, settings));
        await host.InvokeAsync(() => host.Instance.View.OnRootRect(0, 0, 800, 600));
        await host.InvokeAsync(() => host.Instance.View.OnMeasured(nodes.Select(n => Measured(n.Id)).ToList()));

        string?[] Drawn() => host.FindAll(".wf-minimap-node").Select(r => r.GetAttribute("x")).ToArray();
        string?[] Expected() => host.Instance.View.Nodes.Select(n => (string?)n.Position.X.ToString()).ToArray();

        async Task Apply(NodeChange change)
        {
            await host.InvokeAsync(() => host.Instance.View.ApplyNodeChanges([change]));
            host.Render();
            Assert.Equal(Expected(), Drawn());
        }

        Assert.Equal(Expected(), Drawn());
        await Apply(new NodePositionChange("n75", new XYPosition(-40, 0))); // second block
        await Apply(new NodeRemoveChange("n10")); // every following block shifts
        await Apply(new NodeAddChange(new Node("added", new XYPosition(33, 0)) { Width = 150, Height = 40 }));
        foreach (var id in host.Instance.View.Nodes.Skip(50).Select(n => n.Id).ToList()) // down to a single block
            await host.InvokeAsync(() => host.Instance.View.ApplyNodeChanges([new NodeRemoveChange(id)]));
        host.Render();
        Assert.Equal(Expected(), Drawn());
    }

    /// <summary>
    ///     Virtualization redoes the layer when nodes appear: the minimap, which shows them all, has nothing to
    ///     redraw. Without <c>OnNodeClick</c>, its rectangles have no handler to renew either.
    /// </summary>
    [Fact]
    public async Task The_minimap_ignores_what_virtualisation_adds_or_removes()
    {
        var colored = 0;
        Func<Node, string?> color = _ =>
        {
            colored++;
            return "red";
        };
        var corner = new Node("corner", new XYPosition(7000, 0), Data: "C"); // the extent, hence the scale, does not change
        var settings = Settings(true, [A, B, Far, corner], [AB with { Type = "counted" }, ToFar]);
        settings[nameof(FlowView.ChildContent)] = (RenderFragment)(b =>
        {
            b.OpenComponent<FlowMiniMap>(0);
            b.AddAttribute(1, nameof(FlowMiniMap.NodeColor), color);
            b.CloseComponent();
        });
        var host = Render<Host>(p => p.Add(h => h.Settings, settings));
        await host.InvokeAsync(() => host.Instance.View.OnRootRect(0, 0, 800, 600));
        await host.InvokeAsync(() => host.Instance.View.OnMeasured([Measured("a"), Measured("b"), Measured("far"), Measured("corner")]));
        await host.InvokeAsync(() => host.Instance.View.SetViewport(new Viewport(0, 0, 1)));
        var before = colored;
        var framing = host.Find(".wf-minimap svg").GetAttribute("viewBox");

        // The view goes over to the distant node then comes back: the layer is redone, the nodes are the same.
        await host.InvokeAsync(() => host.Instance.View.SetViewport(new Viewport(-4800, 0, 1)));
        Assert.NotEmpty(host.FindAll("[data-node-id='far']"));
        await host.InvokeAsync(() => host.Instance.View.SetViewport(new Viewport(0, 0, 1)));

        Assert.Equal(before, colored);
        Assert.Equal(framing, host.Find(".wf-minimap svg").GetAttribute("viewBox"));
        Assert.DoesNotContain(host.FindAll(".wf-minimap-node"), r => r.Attributes.Any(a => a.Name == "blazor:onpointerdown"));
    }

    [Fact]
    public async Task A_listened_click_on_the_minimap_still_reaches_the_application()
    {
        var clicked = new List<string>();
        var settings = Settings(false, [A, B], [AB with { Type = "counted" }]);
        settings[nameof(FlowView.ChildContent)] = (RenderFragment)(b =>
        {
            b.OpenComponent<FlowMiniMap>(0);
            b.AddAttribute(1, nameof(FlowMiniMap.OnNodeClick), EventCallback.Factory.Create<Node>(this, n => clicked.Add(n.Id)));
            b.CloseComponent();
        });
        var host = Render<Host>(p => p.Add(h => h.Settings, settings));
        await host.InvokeAsync(() => host.Instance.View.OnRootRect(0, 0, 800, 600));
        await host.InvokeAsync(() => host.Instance.View.OnMeasured([Measured("a"), Measured("b")]));

        await host.FindAll(".wf-minimap-node")[1].TriggerEventAsync("onpointerdown", new PointerEventArgs());

        Assert.Equal(["b"], clicked);
    }

    /// <summary>The press on the background, the movement and the release: no rebuild, start and end included.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Dragging_the_pane_keeps_the_layer_from_press_to_release(bool virtualize)
    {
        var host = await RenderHost(listens: true, virtualize);
        var view = host.Instance.View;
        var drawn = _drawn;
        var start = view.Viewport;

        await host.Find(".wf-flow").TriggerEventAsync("onpointerdown", new PointerEventArgs { Button = 0, ClientX = 700, ClientY = 500 });
        for (var i = 1; i <= 5; i++) await host.InvokeAsync(() => view.OnPointerMove(700 + i * 4, 500, false, false));
        await host.InvokeAsync(() => view.OnPointerUp(720, 500, false, false));

        Assert.Equal(start.X + 20, view.Viewport.X, 3);
        Assert.Equal(drawn, _drawn);
    }

    /// <summary>With virtualization, a movement that changes what is visible does rebuild the layer.</summary>
    [Fact]
    public async Task Panning_to_other_elements_redraws_them()
    {
        var host = await RenderHost(listens: true, virtualize: true, nodes: [A, B, Far], edges: [AB with { Type = "counted" }, ToFar]);
        await host.InvokeAsync(() => host.Instance.View.SetViewport(new Viewport(0, 0, 1)));
        Assert.Empty(host.FindAll("[data-node-id='far']"));

        await host.InvokeAsync(() => host.Instance.View.SetViewport(new Viewport(-4800, 0, 1)));

        Assert.NotEmpty(host.FindAll("[data-node-id='far']"));
        Assert.Empty(host.FindAll("[data-node-id='a']"));
        Assert.Single(host.FindAll(".counted")); // the edge to the distant node, not the one of the two nodes that left the view

        await host.InvokeAsync(() => host.Instance.View.SetViewport(new Viewport(0, 0, 1)));

        Assert.NotEmpty(host.FindAll("[data-node-id='a']"));
        Assert.Empty(host.FindAll("[data-node-id='far']"));
    }

    /// <summary>A real change made by the parent during a pan step is indeed drawn.</summary>
    [Fact]
    public async Task Data_changed_by_the_parent_during_a_pan_is_drawn()
    {
        Dictionary<string, object>? settings = null;
        var host = await RenderHost(listens: true, virtualize: false, changed: _ =>
        {
            if (settings != null) settings[nameof(FlowView.Nodes)] = new[] { A, B, new Node("added", new XYPosition(100, 200), Data: "N") };
            return Task.CompletedTask;
        });
        settings = host.Instance.Settings;

        await Pan(host, 3);

        Assert.NotEmpty(host.FindAll("[data-node-id='added']"));
    }

    /// <summary>A redeclared template (new delegate) redraws, as the documentation says.</summary>
    [Fact]
    public async Task A_template_redeclared_by_the_parent_during_a_pan_is_drawn()
    {
        Dictionary<string, object>? settings = null;
        var host = await RenderHost(listens: true, virtualize: false, changed: _ =>
        {
            if (settings != null)
                settings[nameof(FlowView.NodeTemplate)] = (RenderFragment<Node>)(n => b => b.AddMarkupContent(0, "<i class='redone'></i>"));
            return Task.CompletedTask;
        });
        settings = host.Instance.Settings;

        await Pan(host, 3);

        Assert.Equal(2, host.FindAll(".redone").Count);
    }

    /// <summary>The wire being dragged follows the mouse, including when the view scrolls by itself near an edge.</summary>
    [Fact]
    public async Task A_pulled_wire_is_still_drawn()
    {
        var host = await RenderHost(listens: true, virtualize: true);
        var view = host.Instance.View;
        await host.InvokeAsync(() => view.SetViewport(new Viewport(100, 100, 1)));

        await host.Find("[data-node-id='a'] .wf-handle-bottom").TriggerEventAsync("onpointerdown",
            new PointerEventArgs { Button = 0, ClientX = 150, ClientY = 140 });
        await host.InvokeAsync(() => view.OnPointerMove(400, 300, false, false));
        var first = host.Find(".wf-connection-line").GetAttribute("d");
        await host.InvokeAsync(() => view.OnPointerMove(420, 330, false, false));

        Assert.NotEqual(first, host.Find(".wf-connection-line").GetAttribute("d"));
        await host.InvokeAsync(() => view.OnPointerUp(420, 330, false, false));
        Assert.Empty(host.FindAll(".wf-connection-line"));
    }
}
