namespace Wpflow.Blazor;

/// <summary>
///     When the layer of the nodes and edges can be kept as it is. Rebuilding it costs hundreds of
///     milliseconds on a large graph in WebAssembly: a pan step must only change the transform of the layer.
/// </summary>
public partial class FlowView
{
    private int _keepingCallbacks; // the application is being notified of a view change
    private readonly HashSet<string> _unresolvedEdges = new(); // without ends at the last rebuild

    /// <summary>
    ///     Notifies the application of a view change. The renders that take place meanwhile, including the one caused by a
    ///     parent that listens (<c>@bind-Viewport</c>), keep the layer; what really changes it (nodes, edges, templates
    ///     redeclared, settings) makes it redo it.
    /// </summary>
    private async Task NotifyKeepingLayer(Func<Task> notify)
    {
        _keepingCallbacks++;
        try
        {
            await notify();
        }
        finally
        {
            _keepingCallbacks--;
        }
    }

    private Node[] _seenNodes = [];
    private Edge[] _seenEdges = [];

    /// <summary>
    ///     Are the nodes received, one by one, those that were last seen: at the last render of the parent, or when the view indexed
    ///     them (the view itself replaces them when it applies changes)? Comparing the elements and not the lists also takes into
    ///     account a list that the application modifies in place. The records are immutable: the same reference means the same element.
    /// </summary>
    private bool SameNodes()
    {
        if (Same(Nodes, _seenNodes)) return true;
        Remember(Nodes, ref _seenNodes);
        return false;
    }

    /// <summary>The same for the edges, as of the last render of the parent.</summary>
    private bool SameEdges()
    {
        if (Same(Edges, _seenEdges)) return true;
        Remember(Edges, ref _seenEdges);
        return false;
    }

    /// <summary>
    ///     Keeps the elements of <paramref name="list" /> in <paramref name="seen" />, which is only ever compared: an array of the
    ///     right size is filled again instead of a new one being made at every step of a gesture.
    /// </summary>
    private static void Remember<T>(IReadOnlyList<T> list, ref T[] seen)
    {
        if (seen.Length != list.Count) seen = new T[list.Count];
        if (list is ICollection<T> collection) collection.CopyTo(seen, 0);
        else
            for (var i = 0; i < seen.Length; i++)
                seen[i] = list[i];
    }

    private static bool Same<T>(IReadOnlyList<T> list, IReadOnlyList<T> seen) where T : class
    {
        if (list.Count != seen.Count) return false;
        for (var i = 0; i < seen.Count; i++)
            if (!ReferenceEquals(list[i], seen[i]))
                return false;
        return true;
    }

    /// <summary>
    ///     Decides, once per render, whether the layer is redone. While the wheel zooms, it is not for what comes into the view: creating
    ///     those nodes at each step costs far more than the steps are apart, so they are created once the zoom stops.
    /// </summary>
    private bool KeepsLayer()
    {
        if (_forceLayer) _retaining = false; // the nodes or the edges changed: what was kept only for the zoom goes
        return KeepsLayerCore();
    }

    /// <summary>
    ///     After a zoom with the wheel, what was drawn stays (until something else changes the layer): zooming back out does not
    ///     create it again, and zooming in does not remove it. Removing or creating thousands of elements takes seconds.
    /// </summary>
    private bool _retaining;

    private bool KeepsLayerCore() =>
        !_forceLayer && (_keepsNextRender || _keepingCallbacks > 0) && !(OnlyRenderVisibleElements && !_wheelZooming && VisibleSetOutdated());

    /// <summary>The part of the flow that the view shows.</summary>
    private Rect VisibleRect() => ViewportMath.GetVisibleRect(Viewport, _width, _height);

    /// <summary>The display and keep zones of the current view (virtualization).</summary>
    private (Rect Show, Rect Keep) ViewZones() => Virtualization.Zones(VisibleRect(), Viewport.Zoom);

    private VirtualizationRule.Presence NodePresence(Node n, (Rect Show, Rect Keep) zones) =>
        VirtualizationRule.OfNode(n.Selected, Virtualization.AssumedRect(n, _useAbs ? AbsolutePosition(n.Id) : null), zones.Show, zones.Keep);

    private VirtualizationRule.Presence EdgePresence(Edge e, (Rect Show, Rect Keep) zones) =>
        VirtualizationRule.OfEdge(ViewRect(e.Source), ViewRect(e.Target), zones.Show, zones.Keep);

    /// <summary>While retaining, an element that is drawn is not removed for leaving the zone.</summary>
    private VirtualizationRule.Presence Retained(bool drawn, VirtualizationRule.Presence presence) =>
        _retaining && drawn && presence == VirtualizationRule.Presence.Absent ? VirtualizationRule.Presence.Kept : presence;

    // The last view for which everything to display was known to be drawn (virtualization).
    private (Rect View, double Zoom)? _checkedView;

    /// <summary>
    ///     With virtualization, has the view moved enough to change what must be displayed
    ///     (<see cref="VirtualizationRule.IsOutdated" />) ? The whole graph is only walked once the view has travelled
    ///     (<see cref="VirtualizationRule.NeedsRecheck" />): not at each pan step, nor while a wire is pulled.
    /// </summary>
    private bool VisibleSetOutdated()
    {
        if (!Virtualizes || _batchPending) return false; // the next batch is coming (see FlowView.Pacing)
        var view = VisibleRect();
        if (_checkedView is { } known && !VirtualizationRule.NeedsRecheck(known.View, known.Zoom, view, Viewport.Zoom))
            return false;
        var zones = Virtualization.Zones(view, Viewport.Zoom);
        foreach (var n in Nodes)
        {
            if (n.Hidden) continue;
            var drawn = _renderedIds.Contains(n.Id);
            if (VirtualizationRule.IsOutdated(drawn, Retained(drawn, NodePresence(n, zones)))) return true;
        }

        foreach (var e in Edges)
        {
            if (e.Hidden || _unresolvedEdges.Contains(e.Id) || !_absNodes.ContainsKey(e.Source) || !_absNodes.ContainsKey(e.Target)) continue;
            var shown = _edgeContexts.ContainsKey(e.Id);
            if (VirtualizationRule.IsOutdated(shown, Retained(shown, EdgePresence(e, zones)))) return true;
        }

        _checkedView = (view, Viewport.Zoom);
        return false;
    }
}
