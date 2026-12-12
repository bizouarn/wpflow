namespace Wpflow.Core;

/// <summary>Drag constraints and absolute positions (origin, parent, extents).</summary>
public static class NodeConstraints
{
    /// <summary>Offset between the stored position of a node and its top-left corner: origin × size.</summary>
    public static XYPosition OriginOffset(Node node, XYPosition nodeOrigin)
    {
        var o = node.Origin ?? nodeOrigin;
        if (o == XYPosition.Zero) return XYPosition.Zero;
        return new XYPosition(o.X * (node.Width ?? node.FixedWidth ?? 0), o.Y * (node.Height ?? node.FixedHeight ?? 0));
    }

    /// <summary>
    ///     Absolute top-left corners when origins are involved: parent (already shifted) + relative position − offset of the node.
    /// </summary>
    public static Dictionary<string, XYPosition> AbsoluteWithOrigin(IReadOnlyList<Node> nodes, XYPosition nodeOrigin)
    {
        var byId = nodes.ToDictionary(n => n.Id);
        var result = new Dictionary<string, XYPosition>(nodes.Count);

        foreach (var n in nodes) Of(n, 0);
        return result;

        XYPosition Of(Node n, int depth)
        {
            if (result.TryGetValue(n.Id, out var known)) return known;
            var parent = depth < 64 && n.ParentId != null && byId.TryGetValue(n.ParentId, out var p) ? Of(p, depth + 1) : XYPosition.Zero;
            return result[n.Id] = parent + n.Position - OriginOffset(n, nodeOrigin);
        }
    }

    /// <summary>Absolute positions (top-left corner) of all nodes, with or without origin.</summary>
    public static Dictionary<string, XYPosition> Absolute(IReadOnlyList<Node> nodes, XYPosition nodeOrigin)
    {
        var hasTree = nodes.Any(n => n.ParentId != null);
        var shifted = nodeOrigin != XYPosition.Zero || nodes.Any(n => n.Origin != null);
        if (shifted) return AbsoluteWithOrigin(nodes, nodeOrigin);
        return hasTree ? NodeTree.AbsolutePositions(nodes) : nodes.ToDictionary(n => n.Id, n => n.Position);
    }

    /// <summary>
    ///     Applies drag constraints to a position <b>relative to the parent</b>: <c>extent: parent</c> then the extent of the
    ///     node or <paramref name="nodeExtent" /> (evaluated in absolute coordinates).
    ///     <paramref name="parentAbsolute" /> is the parent with its absolute position (top-left corner) and its size.
    /// </summary>
    public static XYPosition Constrain(Node node, XYPosition relative, Node? parentAbsolute, Rect? nodeExtent, XYPosition nodeOrigin)
    {
        // The constraints apply to the top-left corner; the origin of the node shifts the position we store.
        var shift = OriginOffset(node, nodeOrigin);
        relative -= shift;
        var parentAbs = XYPosition.Zero;
        if (parentAbsolute != null)
        {
            relative = NodeTree.ClampToParent(node, relative, parentAbsolute);
            parentAbs = parentAbsolute.Position;
        }

        // The node's own extent takes precedence over the global extent; relative to the parent if it has one.
        var extent = node.Extent is { } own ? own with { X = own.X + parentAbs.X, Y = own.Y + parentAbs.Y } : nodeExtent;
        if (extent is { } limit)
        {
            var abs = GraphUtils.ClampToExtent(relative + parentAbs, node.Width ?? 0, node.Height ?? 0, limit);
            relative = abs - parentAbs;
        }

        return relative + shift;
    }
}

/// <summary>Which nodes follow the pointer when one is grabbed.</summary>
public static class DragSelection
{
    /// <summary>
    ///     Selected draggable nodes (start positions); a child whose ancestor is also selected already follows its
    ///     parent. Without a possible selection (or without a selection when dragging an unselected node), only the grabbed node moves.
    ///     A grabbed node that does not appear selected in <paramref name="nodes" /> (controlled mode: the requested selection
    ///     is not applied yet) is moved alone.
    /// </summary>
    public static Dictionary<string, XYPosition> CollectStart(IReadOnlyList<Node> nodes, bool nodesDraggable, bool elementsSelectable,
        bool selectNodesOnDrag, string? pressedId = null) =>
        CollectStart(nodes, nodesDraggable, elementsSelectable, selectNodesOnDrag, pressedId, false);

    /// <summary>
    ///     As the other overload; with <paramref name="additive" /> (Ctrl/Shift held), a grabbed node whose selection is
    ///     not applied yet is moved with the current selection.
    /// </summary>
    // Overload and not an optional parameter: the signature published in 1.0 must stay (binary compatibility).
    public static Dictionary<string, XYPosition> CollectStart(IReadOnlyList<Node> nodes, bool nodesDraggable, bool elementsSelectable,
        bool selectNodesOnDrag, string? pressedId, bool additive)
    {
        if (!nodesDraggable) return new Dictionary<string, XYPosition>();
        // Runs at every press on a node: the whole graph is walked, but only indexed by id if a selected node has a parent to look up.
        Node? pressed = null;
        var selected = new HashSet<string>();
        for (var i = 0; i < nodes.Count; i++)
        {
            var n = nodes[i];
            if (pressed == null && pressedId != null && n.Id == pressedId) pressed = n;
            if (n.Selected) selected.Add(n.Id);
        }

        var pending = pressed is { Selected: false };
        if (pressedId != null && (!elementsSelectable || (pending && (!selectNodesOnDrag || !additive))))
            return pressed is { Draggable: true } one
                ? new Dictionary<string, XYPosition> { [one.Id] = one.Position }
                : new Dictionary<string, XYPosition>();
        if (pending) selected.Add(pressedId!);
        var result = new Dictionary<string, XYPosition>();
        Dictionary<string, Node>? byId = null;
        foreach (var n in nodes)
        {
            if (!n.Draggable || !selected.Contains(n.Id)) continue;
            var covered = false;
            if (n.ParentId != null)
            {
                byId ??= Index(nodes);
                for (var p = n.ParentId; p != null && byId.TryGetValue(p, out var parent); p = parent.ParentId)
                    if (selected.Contains(p)) { covered = true; break; }
            }

            if (!covered) result[n.Id] = n.Position;
        }

        return result;

        static Dictionary<string, Node> Index(IReadOnlyList<Node> all)
        {
            var map = new Dictionary<string, Node>(all.Count);
            foreach (var n in all) map[n.Id] = n;
            return map;
        }
    }

    /// <summary>
    ///     Adds to a drag the nodes that lie entirely inside a dragged grouping node (<c>GroupNode</c>, <c>FlowGroupNode</c>), as the
    ///     grouping node of Nodify carries what it holds without being its parent. Hidden and non-draggable nodes stay; a node whose
    ///     ancestor moves already follows it. Runs once at the start of a drag.
    /// </summary>
    /// <param name="start">The nodes the drag moves (start positions), completed in place.</param>
    /// <param name="nodes">All the nodes.</param>
    /// <param name="absolute">A node with its absolute position and its measured size, or <c>null</c>.</param>
    /// <param name="isGroup">Is this node a grouping node?</param>
    public static void AddGroupContents(Dictionary<string, XYPosition> start, IReadOnlyList<Node> nodes, Func<string, Node?> absolute,
        Func<string, bool> isGroup)
    {
        List<Rect>? areas = null;
        foreach (var id in start.Keys)
            if (isGroup(id) && absolute(id)?.Rect is { } area)
                (areas ??= []).Add(area);
        if (areas == null) return;

        var inside = new Dictionary<string, Node>();
        for (var i = 0; i < nodes.Count; i++)
        {
            var n = nodes[i];
            if (n.Hidden || !n.Draggable || start.ContainsKey(n.Id) || absolute(n.Id)?.Rect is not { } r) continue;
            foreach (var a in areas)
                if (r.X >= a.X && r.Y >= a.Y && r.Right <= a.Right && r.Bottom <= a.Bottom)
                {
                    inside[n.Id] = n;
                    break;
                }
        }

        if (inside.Count == 0) return;
        Dictionary<string, Node>? byId = null;
        foreach (var n in inside.Values)
        {
            var covered = false;
            if (n.ParentId != null)
            {
                byId ??= Index(nodes);
                for (var p = n.ParentId; p != null && byId.TryGetValue(p, out var parent); p = parent.ParentId)
                    if (start.ContainsKey(p) || inside.ContainsKey(p)) { covered = true; break; }
            }

            if (!covered) start[n.Id] = n.Position;
        }

        static Dictionary<string, Node> Index(IReadOnlyList<Node> all)
        {
            var map = new Dictionary<string, Node>(all.Count);
            foreach (var n in all) map[n.Id] = n;
            return map;
        }
    }
}

/// <summary>Stacking of nodes (<c>zIndexMode</c>).</summary>
public static class NodeZOrder
{
    /// <summary>Foreground given to a selected or elevated node.</summary>
    public const int Elevation = 1000;

    public static int Compute(Node node, int depth, FlowZIndexMode mode, bool elevateOnSelect, bool elevated) =>
        node.ZIndex ?? mode switch
        {
            FlowZIndexMode.Manual => 0, // only Node.ZIndex counts
            _ => depth + ((node.Selected && elevateOnSelect && node.Type != "group") || elevated ? Elevation : 0)
        };

    /// <summary>
    ///     As the other overload; a grouping node (<paramref name="isGroup" />: <c>GroupNode</c>, <c>FlowGroupNode</c>) stays behind the nodes of
    ///     its level, which it may hold without being their parent, and its selection does not bring it forward.
    /// </summary>
    public static int Compute(Node node, int depth, FlowZIndexMode mode, bool elevateOnSelect, bool elevated, bool isGroup) =>
        !isGroup
            ? Compute(node, depth, mode, elevateOnSelect, elevated)
            : node.ZIndex ?? (mode == FlowZIndexMode.Manual ? 0 : depth - 1 + (elevated ? Elevation : 0));

    /// <summary>
    ///     In <see cref="FlowZIndexMode.Auto" />, the ancestors of a selected node and their descendants (otherwise the parent
    ///     would come in front of its other children); <c>null</c> otherwise.
    /// </summary>
    public static HashSet<string>? ElevatedSet(IReadOnlyList<Node> nodes, FlowZIndexMode mode)
    {
        if (mode != FlowZIndexMode.Auto) return null;
        var hasTree = false;
        var hasSelectedChild = false;
        for (var i = 0; i < nodes.Count; i++)
        {
            var n = nodes[i];
            if (n.ParentId == null) continue;
            hasTree = true;
            if (n.Selected)
            {
                hasSelectedChild = true;
                break;
            }
        }

        if (!hasTree) return null;
        if (!hasSelectedChild) return new HashSet<string>();

        var byId = new Dictionary<string, Node>(nodes.Count);
        for (var i = 0; i < nodes.Count; i++) byId[nodes[i].Id] = nodes[i];

        var elevated = new HashSet<string>();
        for (var i = 0; i < nodes.Count; i++)
        {
            var selected = nodes[i];
            if (!selected.Selected) continue;
            for (var p = selected.ParentId; p != null && byId.TryGetValue(p, out var parent) && elevated.Add(p); p = parent.ParentId) { }
        }

        var followers = new List<string>();
        for (var i = 0; i < nodes.Count; i++)
        {
            var n = nodes[i];
            for (var p = n.ParentId; p != null && byId.TryGetValue(p, out var parent); p = parent.ParentId)
                if (elevated.Contains(p))
                {
                    followers.Add(n.Id);
                    break;
                }
        }

        elevated.UnionWith(followers);
        return elevated;
    }
}

/// <summary>Rotation of a node with the rotation handle.</summary>
public static class NodeRotation
{
    /// <summary>Angle (degrees, 0 = handle at the top) of the flow point <paramref name="p" /> seen from the center of the node.</summary>
    public static double AngleTo(XYPosition center, XYPosition p) => Math.Atan2(p.Y - center.Y, p.X - center.X) * 180 / Math.PI + 90;

    /// <summary>Final angle: rounded to <paramref name="snapAngle" /> with Shift, brought back into [0, 360[.</summary>
    public static double Resolve(double angle, bool snap, double snapAngle)
    {
        if (snap && snapAngle > 0) angle = Math.Round(angle / snapAngle) * snapAngle;
        return (angle % 360 + 360) % 360;
    }
}

/// <summary>Moving the selected nodes with the keyboard (arrows).</summary>
public static class KeyboardMove
{
    /// <summary>5 px (20 with Shift), as in React Flow.</summary>
    public static double Step(bool shift) => shift ? 20.0 : 5.0;

    public enum Arrow
    {
        Left,
        Right,
        Up,
        Down
    }

    public static (double X, double Y) Delta(Arrow arrow, bool shift)
    {
        var step = Step(shift);
        return arrow switch
        {
            Arrow.Left => (-step, 0.0),
            Arrow.Right => (step, 0.0),
            Arrow.Up => (0.0, -step),
            _ => (0.0, step)
        };
    }
}

/// <summary>Stacking of edges: <see cref="Edge.ZIndex" />, otherwise in the foreground if they are selected (<c>elevateEdgesOnSelect</c>).</summary>
public static class EdgeZOrder
{
    public static int Compute(Edge edge, bool elevateOnSelect) => edge.ZIndex ?? (edge.Selected && elevateOnSelect ? NodeZOrder.Elevation : 0);
}
