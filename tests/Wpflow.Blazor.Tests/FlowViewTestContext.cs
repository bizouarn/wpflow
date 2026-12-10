using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Wpflow.Core;

namespace Wpflow.Blazor.Tests;

/// <summary>
///     Foundation of the <see cref="FlowView" /> tests without a browser: the JS bridge is simulated (soft mode) and the callbacks that
///     JS would call (<c>OnMeasured</c>, <c>OnPointerMove</c>…) are invoked directly.
/// </summary>
public abstract class FlowViewTestContext : BunitContext
{
    protected static readonly Node A = new("a", new XYPosition(0, 0), Data: "A");
    protected static readonly Node B = new("b", new XYPosition(300, 100), Data: "B");
    protected static readonly Edge AB = new("e-ab", "a", "b");

    protected FlowViewTestContext()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        // The address of the bridge ends with the version of the build.
        JSInterop.SetupModule(i => i.Arguments is [string path] && path.StartsWith("./_content/Wpflow.Blazor/wpflow.js?v=", StringComparison.Ordinal))
            .Mode = JSRuntimeMode.Loose;
    }

    /// <summary>The rendered view and the state its parent receives through <c>@bind-Nodes</c> / <c>@bind-Edges</c>.</summary>
    protected sealed class Harness
    {
        public IRenderedComponent<FlowView> Cut = null!;
        public IReadOnlyList<Node> Nodes = [];
        public IReadOnlyList<Edge> Edges = [];
        public List<IReadOnlyList<NodeChange>> NodeChanges = [];
        public List<Connection> Connections = [];
        public FlowView Flow => Cut.Instance;
        public IEnumerable<string> Selected => Nodes.Where(n => n.Selected).Select(n => n.Id);
        public Node Node(string id) => Nodes.Single(n => n.Id == id);
    }

    /// <summary>Renders the given nodes and edges (by default <see cref="A" />, <see cref="B" /> and <see cref="AB" />).</summary>
    protected Harness RenderHarness(IReadOnlyList<Node>? nodes, IReadOnlyList<Edge>? edges,
        Action<Harness, ComponentParameterCollectionBuilder<FlowView>>? configure, bool fit)
    {
        var h = new Harness { Nodes = nodes ?? [A, B], Edges = edges ?? [AB] };
        h.Cut = Render<FlowView>(p =>
        {
            p.Add(f => f.Nodes, h.Nodes);
            p.Add(f => f.Edges, h.Edges);
            p.Add(f => f.FitViewOnInit, fit);
            p.Add(f => f.NodesChanged, EventCallback.Factory.Create<IReadOnlyList<Node>>(this, n => h.Nodes = n));
            p.Add(f => f.EdgesChanged, EventCallback.Factory.Create<IReadOnlyList<Edge>>(this, e => h.Edges = e));
            configure?.Invoke(h, p);
        });
        return h;
    }

    /// <summary>The measurement of a node, with a target handle at the top and a source handle at the bottom, in the middle.</summary>
    protected static MeasuredNode Measured(string id, double width = 100, double height = 40) => new()
    {
        Id = id, Width = width, Height = height,
        Handles =
        [
            new MeasuredHandle { Type = "target", Position = "top", X = width / 2 - 4, Y = -4, Width = 8, Height = 8 },
            new MeasuredHandle { Type = "source", Position = "bottom", X = width / 2 - 4, Y = height - 4, Width = 8, Height = 8 }
        ]
    };

    /// <summary>Simulates the JS bridge: 800×600 container at (0,0), then the measurement of the given nodes (all by default).</summary>
    protected static async Task Measure(IRenderedComponent<FlowView> cut, params string[] ids)
    {
        await cut.InvokeAsync(() => cut.Instance.OnRootRect(0, 0, 800, 600));
        var measured = (ids.Length == 0 ? cut.Instance.Nodes.Select(n => n.Id) : ids).Select(id => Measured(id)).ToList();
        await cut.InvokeAsync(() => cut.Instance.OnMeasured(measured));
    }

    protected static Task Measure(Harness h, params string[] ids) =>
        Measure(h.Cut, ids.Length == 0 ? h.Nodes.Select(n => n.Id).ToArray() : ids);

    protected static Task Down(AngleSharp.Dom.IElement el, double x, double y, bool shift = false, bool ctrl = false, long button = 0) =>
        el.TriggerEventAsync("onpointerdown", new PointerEventArgs { Button = button, ClientX = x, ClientY = y, ShiftKey = shift, CtrlKey = ctrl });

    protected static Task Move(Harness h, double x, double y, bool shift = false) => h.Cut.InvokeAsync(() => h.Flow.OnPointerMove(x, y, shift, false));

    protected static Task Up(Harness h, double x, double y, bool shift = false) => h.Cut.InvokeAsync(() => h.Flow.OnPointerUp(x, y, shift, false));

    /// <summary>Press on an element, one move and release at the same place: a plain drag.</summary>
    protected static async Task Drag(Harness h, AngleSharp.Dom.IElement el, double fromX, double fromY, double toX, double toY)
    {
        await Down(el, fromX, fromY);
        await Move(h, toX, toY);
        await Up(h, toX, toY);
    }
}
