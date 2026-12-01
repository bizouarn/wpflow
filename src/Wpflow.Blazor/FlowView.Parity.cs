using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

namespace Wpflow.Blazor;

/// <summary>The wheel above the graph (<c>onPaneScroll</c>).</summary>
public sealed record PaneScrollEventArgs(FlowPointer Pointer, double DeltaX, double DeltaY);

// Events, settings and states that the WPF view had on its own.
public partial class FlowView
{
    private const double DefaultEdgeHitWidth = 20;

    [Parameter] public EventCallback<NodeEventArgs> OnNodeMouseMove { get; set; }

    [Parameter] public EventCallback<EdgeEventArgs> OnEdgeMouseMove { get; set; }

    /// <summary>The wheel turned above the graph, whether it zooms, scrolls or does nothing.</summary>
    [Parameter] public EventCallback<PaneScrollEventArgs> OnPaneScroll { get; set; }

    /// <summary>After a render that changed the nodes, the edges, the viewport, the lock, the theme or the size.</summary>
    [Parameter] public EventCallback OnStateChange { get; set; }

    /// <summary>A node reached with the keyboard (Tab, arrows) is brought back into the view.</summary>
    [Parameter] public bool AutoPanOnNodeFocus { get; set; } = true;

    /// <summary>Width (graph units) of the clickable area of an edge; <c>Edge.InteractionWidth</c> takes precedence.</summary>
    [Parameter] public double EdgeHitWidth { get; set; } = DefaultEdgeHitWidth;

    /// <summary>True when all the nodes have been measured (see <see cref="OnNodesInitialized" />).</summary>
    public bool NodesInitialized => _nodesInitialized;

    /// <summary>The clipboard has content and the view is not locked.</summary>
    public bool CanPaste => _clipboard != null && !IsLocked;

    public bool IsViewportAnimating => _animating > 0;

    /// <summary>A connection is being drawn.</summary>
    public bool IsConnecting => CurrentConnection.InProgress;

    public double Zoom => Viewport.Zoom;

    /// <summary>The displayable nodes, in absolute coordinates (the sub-nodes are no longer relative to their parent).</summary>
    public IEnumerable<Node> AbsoluteNodes => VisibleAbsoluteNodes();

    private int _animating;
    private bool _tabbed; // the last action is a tab: the focus that follows comes from the keyboard

    private (IReadOnlyList<Node>, IReadOnlyList<Edge>, Viewport, bool, bool, double, double)? _state;

    private Task RaiseStateChangeIfNeeded()
    {
        if (!OnStateChange.HasDelegate) return Task.CompletedTask;
        var state = (Nodes, Edges, Viewport, IsLocked, Dark, _width, _height);
        if (_state == state) return Task.CompletedTask;
        // Only the view moved: the parent that redraws on learning it does not make the layer redone.
        var viewportOnly = _state is { } was && was with { Item3 = state.Viewport } == state;
        _state = state;
        return viewportOnly ? NotifyKeepingLayer(() => OnStateChange.InvokeAsync()) : OnStateChange.InvokeAsync();
    }

    private string? EdgeHitStyle(Edge edge)
    {
        var width = edge.InteractionWidth ?? (EdgeHitWidth == DefaultEdgeHitWidth ? null : EdgeHitWidth);
        return width is { } w ? $"stroke-width:{F(w)}px" : null;
    }

    internal EventCallback<PointerEventArgs> NodeMoveHandler(Node n) =>
        OnNodeMouseMove.HasDelegate ? Cb(e => OnNodeMouseMove.InvokeAsync(new NodeEventArgs(n, MakePointer(e)))) : default;

    private EventCallback<PointerEventArgs> EdgeMoveHandler(Edge edge) =>
        OnEdgeMouseMove.HasDelegate ? Cb(e => OnEdgeMouseMove.InvokeAsync(new EdgeEventArgs(edge, MakePointer(e)))) : default;

    /// <summary>Moves the view as little as possible so that this node is entirely visible.</summary>
    private async Task EnsureVisible(string nodeId, double margin = 30)
    {
        if (_width <= 0 || _height <= 0 || !_absNodes.TryGetValue(nodeId, out var n) || n.Width is not { } w || n.Height is not { } h) return;
        var shown = ViewLogic.PanToShow(Viewport, new Rect(n.Position.X, n.Position.Y, w, h), _width, _height, margin);
        if (shown != Viewport) await SetViewport(shown);
    }
}
