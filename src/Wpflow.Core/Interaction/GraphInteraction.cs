namespace Wpflow.Core;

/// <summary>A handle of a node (the node is designated by its id).</summary>
public sealed record HandleRef(string NodeId, HandleInfo Info);

/// <summary>Search and validation of the handle targeted while a wire is being dragged.</summary>
public static class ConnectionSearch
{
    /// <summary>
    ///     The accepted handle closest to the pointer (within <paramref name="radius" />, in flow units), or <c>null</c>.
    ///     <paramref name="getNode" /> gives a node with its absolute position.
    /// </summary>
    public static HandleRef? FindCandidate(HandleRef from, XYPosition flow, double radius, ConnectionMode mode,
        IEnumerable<KeyValuePair<string, IReadOnlyList<HandleInfo>>> handles, Func<string, Node?> getNode) =>
        FindCandidate(from, flow, radius, mode, handles, getNode, false);

    /// <inheritdoc cref="FindCandidate(HandleRef,XYPosition,double,ConnectionMode,IEnumerable{KeyValuePair{string,IReadOnlyList{HandleInfo}}},Func{string,Node?})" />
    /// <param name="anywhereOnNode">
    ///     When no handle lies within <paramref name="radius" />: a pointer over the box of a node (the innermost one, for nested
    ///     nodes) targets the compatible handle of that node that makes the shortest link: the one closest to the handle the wire
    ///     starts from. The box is the node's measured rectangle, without its rotation.
    /// </param>
    public static HandleRef? FindCandidate(HandleRef from, XYPosition flow, double radius, ConnectionMode mode,
        IEnumerable<KeyValuePair<string, IReadOnlyList<HandleInfo>>> handles, Func<string, Node?> getNode, bool anywhereOnNode)
    {
        var near = FindNear(from, flow, radius, mode, handles, getNode);
        return near != null || !anywhereOnNode ? near : FindOnNode(from, flow, mode, handles, getNode);
    }

    private static HandleRef? FindNear(HandleRef from, XYPosition flow, double radius, ConnectionMode mode,
        IEnumerable<KeyValuePair<string, IReadOnlyList<HandleInfo>>> handles, Func<string, Node?> getNode)
    {
        // Called on every move while a wire is being dragged: a single pass, without a list of candidates.
        string? bestNode = null;
        HandleInfo? best = null;
        var min = double.MaxValue;
        var bestSameType = false;
        foreach (var (nodeId, list) in handles)
        {
            if (nodeId == from.NodeId || getNode(nodeId) is not { Connectable: true, Hidden: false } node) continue;
            for (var i = 0; i < list.Count; i++)
            {
                var h = list[i];
                if (h is not { Connectable: true, ConnectableEnd: true } || !Connections.AreTypesCompatible(from.Info.Type, h.Type, mode))
                    continue;
                var distance = GraphUtils.Distance(flow, GraphUtils.GetHandleCenter(node, h));
                var sameType = h.Type == from.Info.Type;
                // At equal distance we prefer the handle of the opposite type (as in xyflow), otherwise the first one met.
                if (distance <= radius && (distance < min || (distance == min && bestSameType && !sameType)))
                    (bestNode, best, min, bestSameType) = (nodeId, h, distance, sameType);
            }
        }

        return best == null ? null : new HandleRef(bestNode!, best);
    }

    /// <summary>The innermost node whose box holds the pointer, then its compatible handle that makes the shortest link.</summary>
    private static HandleRef? FindOnNode(HandleRef from, XYPosition flow, ConnectionMode mode,
        IEnumerable<KeyValuePair<string, IReadOnlyList<HandleInfo>>> handles, Func<string, Node?> getNode)
    {
        string? bestNode = null;
        HandleInfo? best = null;
        var smallest = double.MaxValue;
        // The link is measured from the handle the wire starts from; without its node (not measured yet), from the pointer.
        var origin = getNode(from.NodeId) is { } start ? GraphUtils.GetHandleCenter(start, from.Info) : flow;
        foreach (var (nodeId, list) in handles)
        {
            if (nodeId == from.NodeId || getNode(nodeId) is not { Connectable: true, Hidden: false, Rect: { } box } node) continue;
            if (!box.Contains(flow) || box.Width * box.Height >= smallest) continue;
            if (ClosestHandle(from, origin, mode, node, list) is not { } handle) continue;
            (bestNode, best, smallest) = (nodeId, handle, box.Width * box.Height);
        }

        return best == null ? null : new HandleRef(bestNode!, best);
    }

    /// <summary>The compatible handle of <paramref name="node" /> closest to <paramref name="origin" />.</summary>
    private static HandleInfo? ClosestHandle(HandleRef from, XYPosition origin, ConnectionMode mode, Node node, IReadOnlyList<HandleInfo> list)
    {
        HandleInfo? best = null;
        var min = double.MaxValue;
        var bestSameType = false;
        for (var i = 0; i < list.Count; i++)
        {
            var h = list[i];
            if (h is not { Connectable: true, ConnectableEnd: true } || !Connections.AreTypesCompatible(from.Info.Type, h.Type, mode))
                continue;
            var distance = GraphUtils.Distance(origin, GraphUtils.GetHandleCenter(node, h));
            var sameType = h.Type == from.Info.Type;
            if (distance < min || (distance == min && bestSameType && !sameType))
                (best, min, bestSameType) = (h, distance, sameType);
        }

        return best;
    }

    /// <summary>
    ///     Is the connection allowed (duplicate, validators of the view and of the handles)? With
    ///     <paramref name="reconnectingEdgeId" />, the moved edge is not a duplicate of itself.
    /// </summary>
    public static bool Validate(HandleRef from, HandleRef target, IEnumerable<Edge> edges, string? reconnectingEdgeId,
        Func<Connection, bool>? viewValidator, out Connection connection) =>
        Validate(from, target, edges, reconnectingEdgeId, viewValidator, null, out connection);

    /// <inheritdoc cref="Validate(HandleRef,HandleRef,IEnumerable{Edge},string?,Func{Connection,bool}?,out Connection)" />
    /// <param name="nodes">
    ///     The node adapter of the view (<c>NodesSource</c>): gives <see cref="Connection.SourceModel" />, <see cref="Connection.TargetModel" />,
    ///     <see cref="Connection.SourcePort" /> and <see cref="Connection.TargetPort" /> before the validators run. <c>null</c> = none.
    /// </param>
    public static bool Validate(HandleRef from, HandleRef target, IEnumerable<Edge> edges, string? reconnectingEdgeId,
        Func<Connection, bool>? viewValidator, NodeSourceAdapter? nodes, out Connection connection)
    {
        connection = Connections.Create(from.NodeId, from.Info.Id, from.Info.Type, target.NodeId, target.Info.Id);
        if (nodes != null)
        {
            var (s, t) = (connection.Source, connection.Target);
            connection = connection with
            {
                SourceModel = nodes.ModelOf(s), TargetModel = nodes.ModelOf(t),
                SourcePort = connection.SourceHandle is { } sh ? nodes.PortAt(s, sh) : null,
                TargetPort = connection.TargetHandle is { } th ? nodes.PortAt(t, th) : null
            };
        }

        var c = connection;
        var others = reconnectingEdgeId == null ? edges : edges.Where(e => e.Id != reconnectingEdgeId);
        if (GraphUtils.ConnectionExists(c, others)) return false;
        return Connections.IsValid(c, viewValidator)
               && from.Info.IsValidConnection?.Invoke(c) != false
               && target.Info.IsValidConnection?.Invoke(c) != false;
    }

    /// <summary>
    ///     <see cref="Validate" /> followed by the asynchronous validator: the synchronous checks (duplicate, validators) run
    ///     first, and the asynchronous validator is only called for a connection that passed them. Returns the connection, or
    ///     <c>null</c> if it is refused (or if the validation is canceled).
    /// </summary>
    public static async Task<Connection?> ValidateAsync(HandleRef from, HandleRef target, IEnumerable<Edge> edges,
        string? reconnectingEdgeId, Func<Connection, bool>? viewValidator,
        Func<Connection, CancellationToken, Task<bool>>? asyncValidator, CancellationToken cancellationToken = default)
    {
        if (!Validate(from, target, edges, reconnectingEdgeId, viewValidator, out var connection)) return null;
        return await Connections.IsValidAsync(connection, asyncValidator, cancellationToken).ConfigureAwait(true) ? connection : null;
    }
}

/// <summary>Ends of an edge: attachment points and sides of the handles (flow coordinates).</summary>
public readonly record struct EdgeEnds(XYPosition Source, Position SourcePosition, XYPosition Target, Position TargetPosition);

/// <summary>Resolution of the ends of an edge from the nodes (absolute positions) and the measured handles.</summary>
public static class EdgeEndpoints
{
    /// <summary>
    ///     <c>null</c> if the edge is hidden, if a node is missing or hidden, or if an end is not yet measured.
    ///     Size and handles announced by the node (<c>initialWidth</c>, <c>handles</c>): the edge is drawn before the first measure.
    ///     Without a handle, the end is the middle of the side <paramref name="sourceFallback" /> / <paramref name="targetFallback" />.
    /// </summary>
    public static EdgeEnds? Resolve(Edge edge, Func<string, Node?> getNode, Func<string, IReadOnlyList<HandleInfo>?> getHandles,
        Position sourceFallback, Position targetFallback)
    {
        if (edge.Hidden || getNode(edge.Source) is not { } sn || getNode(edge.Target) is not { } tn) return null;
        if (sn.Hidden || tn.Hidden) return null;
        (sn, tn) = (Virtualization.WithInitialSize(sn), Virtualization.WithInitialSize(tn));
        var s = ResolveHandle(sn, edge.SourceHandle, HandleType.Source, sourceFallback, getHandles);
        var t = ResolveHandle(tn, edge.TargetHandle, HandleType.Target, targetFallback, getHandles);
        return s is null || t is null ? null : new EdgeEnds(s.Value.Pos, s.Value.Side, t.Value.Pos, t.Value.Side);
    }

    /// <summary>The id of the node of an end that cannot be found (to report the error), or <c>null</c> if both exist.</summary>
    public static string? MissingNode(Edge edge, Func<string, Node?> getNode) =>
        getNode(edge.Source) == null ? edge.Source : getNode(edge.Target) == null ? edge.Target : null;

    private static (XYPosition Pos, Position Side)? ResolveHandle(Node node, string? handleId, HandleType type, Position fallback,
        Func<string, IReadOnlyList<HandleInfo>?> getHandles)
    {
        var list = getHandles(node.Id) ?? node.Handles;
        if (list != null)
        {
            var anyId = string.IsNullOrEmpty(handleId);
            for (var i = 0; i < list.Count; i++)
            {
                var h = list[i];
                if (h.Type == type && (anyId || h.Id == handleId))
                    return (GraphUtils.GetHandlePosition(node, h.Position, h), GraphUtils.GetHandleSide(node, h.Position));
            }
        }

        return node.Rect is null ? null : (GraphUtils.GetHandlePosition(node, fallback), GraphUtils.GetHandleSide(node, fallback));
    }
}

/// <summary>Undo / redo history by snapshots (immutable nodes and edges: no copy).</summary>
public class GraphHistory(int limit = 100)
{
    /// <summary>Number of states kept; when reduced, the oldest ones go at the next modification.</summary>
    public int Limit { get; set; } = limit;

    public readonly record struct Snapshot(IReadOnlyList<Node> Nodes, IReadOnlyList<Edge> Edges);

    private readonly List<Snapshot> _undo = new();
    private readonly List<Snapshot> _redo = new();

    public virtual bool CanUndo => _undo.Count > 0;

    public virtual bool CanRedo => _redo.Count > 0;

    /// <summary>Remembers the current state before a modification; clears the redo stack.</summary>
    public virtual void Push(IReadOnlyList<Node> nodes, IReadOnlyList<Edge> edges)
    {
        _undo.Add(new Snapshot(nodes, edges));
        while (_undo.Count > Math.Max(0, Limit)) _undo.RemoveAt(0);
        _redo.Clear();
    }

    /// <summary>Pops the previous state (the current state becomes redoable); false if there is none.</summary>
    public virtual bool TryUndo(IReadOnlyList<Node> currentNodes, IReadOnlyList<Edge> currentEdges, out Snapshot snapshot) =>
        Pop(_undo, _redo, currentNodes, currentEdges, out snapshot);

    public virtual bool TryRedo(IReadOnlyList<Node> currentNodes, IReadOnlyList<Edge> currentEdges, out Snapshot snapshot) =>
        Pop(_redo, _undo, currentNodes, currentEdges, out snapshot);

    // Takes the last state of one stack, and keeps the current one on the other.
    private static bool Pop(List<Snapshot> from, List<Snapshot> to, IReadOnlyList<Node> currentNodes,
        IReadOnlyList<Edge> currentEdges, out Snapshot snapshot)
    {
        snapshot = default;
        if (from.Count == 0) return false;
        snapshot = from[^1];
        from.RemoveAt(from.Count - 1);
        to.Add(new Snapshot(currentNodes, currentEdges));
        return true;
    }

    /// <summary>
    ///     Rewrites all the kept states: used to report into them a change that must not be undone (made by the
    ///     application, not by a gesture).
    /// </summary>
    public virtual void Rewrite(Func<Snapshot, Snapshot> rewrite)
    {
        for (var i = 0; i < _undo.Count; i++) _undo[i] = rewrite(_undo[i]);
        for (var i = 0; i < _redo.Count; i++) _redo[i] = rewrite(_redo[i]);
    }

    public virtual void Clear()
    {
        _undo.Clear();
        _redo.Clear();
    }
}

/// <summary>What a deletion takes with it.</summary>
public sealed record DeletionPlan(HashSet<string> Nodes, HashSet<string> Edges, HashSet<string> EdgesOfNodes);

public static class GraphDeletion
{
    /// <summary>
    ///     The nodes and edges to delete: only the deletable elements, the descendants of a deleted parent and the edges
    ///     of these nodes. <c>null</c> if there is nothing to delete.
    /// </summary>
    public static DeletionPlan? Plan(IReadOnlyList<Node> nodes, IReadOnlyList<Edge> edges, IEnumerable<string>? nodeIds, IEnumerable<string>? edgeIds)
    {
        var wantNodes = nodeIds?.ToHashSet() ?? [];
        var wantEdges = edgeIds?.ToHashSet() ?? [];
        var nodeSet = nodes.Where(n => wantNodes.Contains(n.Id) && n.Deletable).Select(n => n.Id).ToHashSet();
        var edgeSet = edges.Where(e => wantEdges.Contains(e.Id) && e.Deletable).Select(e => e.Id).ToHashSet();
        if (nodeSet.Count == 0 && edgeSet.Count == 0) return null;

        // Deleting a parent deletes its descendants; the edges of these nodes go with them.
        nodeSet.UnionWith(NodeTree.DescendantsOf(nodeSet.ToList(), nodes));
        var byNode = edges.Where(e => nodeSet.Contains(e.Source) || nodeSet.Contains(e.Target)).Select(e => e.Id).ToHashSet();
        return new DeletionPlan(nodeSet, edgeSet, byNode);
    }
}

/// <summary>Selection changes (click, rectangle, select all) and announcement texts.</summary>
public static class SelectionOps
{
    /// <summary>
    ///     The changes that make the selection equal to the given ids (with <paramref name="additive" />, the current selection
    ///     is kept). Without <paramref name="elementsSelectable" />, everything is deselected.
    /// </summary>
    public static (IReadOnlyList<NodeChange> Nodes, IReadOnlyList<EdgeChange> Edges) Select(IReadOnlyList<Node> nodes,
        IReadOnlyList<Edge> edges, IEnumerable<string> nodeIds, IEnumerable<string> edgeIds, bool additive, bool elementsSelectable = true)
    {
        var (nSet, singleNode) = elementsSelectable ? PrepareIds(nodeIds) : (null, null);
        var (eSet, singleEdge) = elementsSelectable ? PrepareIds(edgeIds) : (null, null);
        additive &= elementsSelectable;

        var nodeChanges = new List<NodeChange>();
        for (var i = 0; i < nodes.Count; i++)
        {
            var x = nodes[i];
            if (!x.Selectable) continue;
            var want = (additive && x.Selected) || ContainsId(nSet, singleNode, x.Id);
            if (x.Selected != want) nodeChanges.Add(new NodeSelectChange(x.Id, want));
        }

        var edgeChanges = new List<EdgeChange>();
        for (var i = 0; i < edges.Count; i++)
        {
            var x = edges[i];
            if (!x.Selectable || x.Hidden) continue;
            var want = (additive && x.Selected) || ContainsId(eSet, singleEdge, x.Id);
            if (x.Selected != want) edgeChanges.Add(new EdgeSelectChange(x.Id, want));
        }

        return (nodeChanges, edgeChanges);
    }

    private static (ISet<string>? Set, string? Single) PrepareIds(IEnumerable<string> ids)
    {
        if (ids is ISet<string> set) return (set, null);
        if (ids is IReadOnlyList<string> list)
        {
            if (list.Count == 0) return (null, null);
            if (list.Count == 1) return (null, list[0]);
        }

        var hs = ids.ToHashSet();
        return hs.Count == 0 ? (null, null) : (hs, null);
    }

    private static bool ContainsId(ISet<string>? set, string? single, string id) =>
        set != null ? set.Contains(id) : single != null && single == id;

    /// <summary>
    ///     Nodes caught by a selection rectangle (flow coordinates; <paramref name="absolute" /> gives the nodes with their
    ///     absolute position) and, as in xyflow, the edges whose two ends are caught.
    /// </summary>
    public static (HashSet<string> Nodes, List<string> Edges) Box(Rect box, IEnumerable<Node> absolute, IReadOnlyList<Edge> edges,
        FlowSelectionMode mode)
    {
        var picked = new HashSet<string>();
        var pickedEdges = new HashSet<string>();
        Box(box, absolute, edges, mode, picked, pickedEdges);
        return (picked, pickedEdges.ToList());
    }

    /// <summary>
    ///     As <see cref="Box(Rect, IEnumerable{Node}, IReadOnlyList{Edge}, FlowSelectionMode)" />, but fills two sets that the caller
    ///     keeps from one call to the next (they are cleared first): a selection rectangle is recomputed on every pointer move, and
    ///     the sets are accepted as they are by <see cref="Select" />.
    /// </summary>
    public static void Box(Rect box, IEnumerable<Node> absolute, IReadOnlyList<Edge> edges, FlowSelectionMode mode,
        HashSet<string> pickedNodes, HashSet<string> pickedEdges)
    {
        var full = mode == FlowSelectionMode.Full;
        pickedNodes.Clear();
        pickedEdges.Clear();
        foreach (var n in absolute)
            if (!n.Hidden && n.Rect is { } r && (full ? box.Contains(r) : r.Overlaps(box)))
                pickedNodes.Add(n.Id);
        if (pickedNodes.Count == 0) return;
        for (var i = 0; i < edges.Count; i++)
        {
            var e = edges[i];
            if (pickedNodes.Contains(e.Source) && pickedNodes.Contains(e.Target)) pickedEdges.Add(e.Id);
        }
    }

    /// <summary>Rectangle between two flow points.</summary>
    public static Rect Area(XYPosition a, XYPosition b) => new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

    /// <summary>"… selected" for a node (accessible name, otherwise "Node {data or id}").</summary>
    public static string AnnounceNode(Node node, Func<Node, string?>? ariaLabel) =>
        $"{node.AriaLabel ?? ariaLabel?.Invoke(node) ?? "Node " + (node.Data as string ?? node.Id)} selected";

    public static string AnnounceEdge(Edge edge, Func<Edge, string?>? ariaLabel) =>
        (edge.AriaLabel ?? ariaLabel?.Invoke(edge)) is { } name ? $"{name} selected" : $"Edge {edge.Id} selected";

    /// <summary>
    ///     Accessible name of an edge: <see cref="Edge.AriaLabel" />, then <paramref name="ariaLabel" />, else
    ///     "Edge from {source} to {target}" (the default of both views).
    /// </summary>
    public static string EdgeName(Edge edge, Func<Edge, string?>? ariaLabel) =>
        edge.AriaLabel ?? ariaLabel?.Invoke(edge) ?? $"Edge from {edge.Source} to {edge.Target}";
}

/// <summary>
///     Splitting an edge with a reroute point, the <c>KnotNode</c> of Nodify: a small node of type <see cref="KnotType" /> through which
///     the edge passes, to bend it where the user wants.
/// </summary>
public static class EdgeSplitting
{
    /// <summary>The type of a reroute node, drawn by the views as a small dot (WPF <c>KnotNode</c>, Blazor <c>FlowKnotNode</c>).</summary>
    public const string KnotType = "knot";

    /// <summary>
    ///     The reroute node centered on <paramref name="at" /> (flow coordinates) and the two edges that replace <paramref name="edge" />:
    ///     <c>Into</c> keeps its id, its source, its label and its selection and ends at the knot; <c>OutOf</c> is a copy that starts at the knot and keeps
    ///     its target. The end marker goes to <c>OutOf</c> and the start marker stays on <c>Into</c>. Ids that <paramref name="nodes" /> and
    ///     <paramref name="edges" /> already use are avoided.
    /// </summary>
    public static (Node Knot, Edge Into, Edge OutOf) Split(Edge edge, XYPosition at, IReadOnlyList<Node> nodes, IReadOnlyList<Edge> edges)
    {
        var nodeIds = new HashSet<string>();
        foreach (var n in nodes) nodeIds.Add(n.Id);
        var edgeIds = new HashSet<string>();
        foreach (var e in edges) edgeIds.Add(e.Id);

        var knot = new Node(Free(KnotType, nodeIds, 1), at, KnotType, Origin: new XYPosition(0.5, 0.5));
        var into = edge with
        {
            Target = knot.Id, TargetHandle = null,
            MarkerEnd = EdgeMarker.None, MarkerEndKey = null, MarkerEndOptions = null
        };
        var outOf = edge with
        {
            Id = Free(edge.Id, edgeIds, 2), Source = knot.Id, SourceHandle = null, Selected = false, Label = null, AriaLabel = null,
            LabelStyle = null, MarkerStart = EdgeMarker.None, MarkerStartKey = null, MarkerStartOptions = null
        };
        return (knot, into, outOf);

        static string Free(string id, HashSet<string> used, int first)
        {
            for (var i = first; ; i++)
            {
                var candidate = id + "-" + i.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (!used.Contains(candidate)) return candidate;
            }
        }
    }
}
