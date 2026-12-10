// Logic shared by both views that is not part of the public API. This file is compiled into Wpflow.Core
// (for its tests) and, through a link in their csproj, into Wpflow.Wpf and Wpflow.Blazor: each assembly has its own copy, so
// no InternalsVisibleTo between packages (which would break with mixed package versions).

namespace Wpflow.Core;

/// <summary>Small computations of the gestures: click, opposite side, connection wire, scrolling to an element.</summary>
internal static class ViewLogic
{
    /// <summary>Below this (in pixels), a tremor remains a click, whatever the drag thresholds.</summary>
    public const double ClickTolerance = 4;

    /// <summary>
    ///     Is a press released after travelling at most <paramref name="travelled" /> pixels a click? A drag threshold
    ///     larger than the tolerance keeps the click up to it.
    /// </summary>
    public static bool IsClick(double travelled, double dragThreshold) => travelled < Math.Max(ClickTolerance, dragThreshold);

    /// <summary>The keys, copied into an array of the right size (the dictionary changes while they are walked).</summary>
    public static string[] KeysOf(Dictionary<string, XYPosition> source)
    {
        if (source.Count == 0) return [];
        var keys = new string[source.Count];
        source.Keys.CopyTo(keys, 0);
        return keys;
    }

    /// <summary>Marks the nodes <paramref name="ids" /> as dragged (start of a drag) or no longer dragged (its end).</summary>
    public static NodeChange[] DraggingChanges(IReadOnlyCollection<string> ids, bool dragging)
    {
        var changes = new NodeChange[ids.Count];
        var i = 0;
        foreach (var id in ids) changes[i++] = new NodeInteractionChange(id, Dragging: dragging);
        return changes;
    }

    /// <summary>
    ///     The nodes of <paramref name="start" /> (id → position at the start) moved by (<paramref name="dx" />,
    ///     <paramref name="dy" />), each kept within its bounds by <paramref name="constrain" /> (a move with the arrow keys).
    /// </summary>
    public static NodeChange[] MovesBy(Dictionary<string, XYPosition> start, double dx, double dy,
        Func<string, XYPosition, XYPosition> constrain)
    {
        var moves = new NodeChange[start.Count];
        var i = 0;
        foreach (var kv in start)
            moves[i++] = new NodePositionChange(kv.Key, constrain(kv.Key, new XYPosition(kv.Value.X + dx, kv.Value.Y + dy)));
        return moves;
    }

    /// <summary>The line written by <c>Debug</c> for a batch of changes: how many, and of which kinds.</summary>
    public static string DescribeChanges<T>(IReadOnlyList<T> changes, string elements) =>
        $"[wpflow] {changes.Count} {elements} change(s): {string.Join(", ", changes.Select(c => c!.GetType().Name).Distinct())}";

    /// <summary>
    ///     The end that a press on an edge can move: the closest of the two within reach (the target at equal distance), or
    ///     <c>null</c> if neither is.
    /// </summary>
    public static HandleType? ReconnectedEnd(XYPosition press, XYPosition source, XYPosition target, double reach)
    {
        var (toSource, toTarget) = (Distance(press, source), Distance(press, target));
        if (Math.Min(toSource, toTarget) > reach) return null;
        return toTarget <= toSource ? HandleType.Target : HandleType.Source;
        static double Distance(XYPosition a, XYPosition b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
    }

    /// <summary>
    ///     Zoom factor of a scroll on the minimap: that of the surface, raised to <c>zoomStep</c> / 10 (10 = like the
    ///     surface). <paramref name="deltaY" /> follows the convention of <see cref="WheelInput.Resolve" />.
    /// </summary>
    public static double MiniMapZoomFactor(double deltaY, double zoomStep) =>
        Math.Pow(ViewportMath.WheelZoomFactor(deltaY), zoomStep / 10);

    public static Position Opposite(Position side) => side switch
    {
        Position.Left => Position.Right,
        Position.Right => Position.Left,
        Position.Top => Position.Bottom,
        _ => Position.Top
    };

    /// <summary>Path of the connection wire in progress (<c>connectionLineType</c>).</summary>
    public static EdgePath ConnectionLine(ConnectionLineType type, XYPosition start, Position startSide, XYPosition end, Position endSide) =>
        EdgePathProviders.ForType(type switch
        {
            ConnectionLineType.Straight => "straight",
            ConnectionLineType.Step => "step",
            ConnectionLineType.SmoothStep => "smoothstep",
            ConnectionLineType.SimpleBezier => "simplebezier",
            _ => "default"
        }).GetPath(new EdgeGeometry(start, startSide, end, endSide));

    /// <summary>
    ///     The viewport moved as little as possible so that <paramref name="flow" /> is visible at <paramref name="margin" /> pixels
    ///     from the edges; the same one if it already is.
    /// </summary>
    public static Viewport PanToShow(Viewport viewport, Rect flow, double width, double height, double margin)
    {
        var topLeft = ViewportMath.FlowToScreen(viewport, new XYPosition(flow.X, flow.Y));
        var bottomRight = ViewportMath.FlowToScreen(viewport, new XYPosition(flow.Right, flow.Bottom));
        return ViewportMath.PanBy(viewport, Shift(topLeft.X, bottomRight.X, width, margin),
            Shift(topLeft.Y, bottomRight.Y, height, margin));

        static double Shift(double near, double far, double size, double margin) =>
            near < margin ? margin - near : far > size - margin ? size - margin - far : 0;
    }

    /// <summary>
    ///     A ViewModel changed by itself: the change is reported into the states kept by the history, so that undoing a
    ///     gesture does not revert it.
    /// </summary>
    public static void Rebase(GraphHistory? history, NodeSourceAdapter adapter, Node before, Node after) =>
        history?.Rewrite(s => s with { Nodes = s.Nodes.Select(n => n.Id == before.Id ? adapter.Rebase(n, before, after) : n).ToList() });

    /// <inheritdoc cref="Rebase(GraphHistory?,NodeSourceAdapter,Node,Node)" />
    public static void Rebase(GraphHistory? history, EdgeSourceAdapter adapter, Edge before, Edge after) =>
        history?.Rewrite(s => s with { Edges = s.Edges.Select(e => e.Id == before.Id ? adapter.Rebase(e, before, after) : e).ToList() });
}

/// <summary>Tells whether the selection changed, allocating nothing when it is the same (called on every change of the nodes).</summary>
internal sealed class SelectionTracker
{
    private readonly List<string> _nodes = new();
    private readonly List<string> _edges = new();

    /// <summary>True if something was selected in the last kept state.</summary>
    public bool HasSelection => _nodes.Count > 0 || _edges.Count > 0;

    /// <summary>Keeps the selection of these lists; true if it differs from the previous one (at the start: nothing selected).</summary>
    public bool Update(IReadOnlyList<Node> nodes, IReadOnlyList<Edge> edges)
    {
        // Both are always updated.
        var changed = Store<Node, NodePick>(_nodes, nodes);
        return Store<Edge, EdgePick>(_edges, edges) || changed;
    }

    // Accessors as structs and not delegates: the loop is compiled for each of them, with the reads inlined (it walks every
    // node at every step of a drag).
    private interface IPick<in T>
    {
        bool Selected(T item);
        string Id(T item);
    }

    private readonly struct NodePick : IPick<Node>
    {
        public bool Selected(Node item) => item.Selected;
        public string Id(Node item) => item.Id;
    }

    private readonly struct EdgePick : IPick<Edge>
    {
        public bool Selected(Edge item) => item.Selected;
        public string Id(Edge item) => item.Id;
    }

    private static bool Store<T, TPick>(List<string> kept, IReadOnlyList<T> items) where TPick : struct, IPick<T>
    {
        var pick = default(TPick);
        var count = 0;
        var same = true;
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            if (!pick.Selected(item)) continue;
            same = count < kept.Count && kept[count] == pick.Id(item);
            if (!same) break;
            count++;
        }

        if (same && count == kept.Count) return false;
        kept.Clear();
        for (var i = 0; i < items.Count; i++)
            if (pick.Selected(items[i]))
                kept.Add(pick.Id(items[i]));
        return true;
    }
}
