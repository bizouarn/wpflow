namespace Wpflow.Core;

/// <summary>Graph utilities: bounds, handle positions, connections.</summary>
public static class GraphUtils
{
    /// <summary>Bounding rectangle of the measured nodes; <c>null</c> if there is none.</summary>
    public static Rect? GetNodesBounds(IEnumerable<Node> nodes)
    {
        var col = nodes as IReadOnlyCollection<Node> ?? nodes.ToList();
        Rect? bounds = null;
        foreach (var n in col)
        {
            if (n.ParentId != null)
                return GetNodesBoundsWithTree(col);
            if (n.Width is not { } w || n.Height is not { } h) continue;
            var r = new Rect(n.Position.X, n.Position.Y, w, h);
            bounds = bounds is { } b ? Rect.Union(b, r) : r;
        }

        return bounds;
    }

    private static Rect? GetNodesBoundsWithTree(IReadOnlyCollection<Node> nodes)
    {
        // Children have a relative position: we work in absolute coordinates.
        var abs = NodeTree.AbsolutePositions(nodes);
        Rect? bounds = null;
        foreach (var n in nodes)
        {
            if (n.Width is not { } w || n.Height is not { } h) continue;
            var p = abs[n.Id];
            var r = new Rect(p.X, p.Y, w, h);
            bounds = bounds is { } b ? Rect.Union(b, r) : r;
        }

        return bounds;
    }

    private static readonly Position[] Clockwise = [Position.Top, Position.Right, Position.Bottom, Position.Left];

    /// <summary>Center of a handle (used for the connection distance, like <c>getHandlePosition(..., center = true)</c>).</summary>
    public static XYPosition GetHandleCenter(Node node, HandleInfo handle) =>
        Turn(node, new XYPosition(node.Position.X + handle.X + handle.Width / 2, node.Position.Y + handle.Y + handle.Height / 2));

    /// <summary>
    ///     The side a handle on the <paramref name="position" /> side faces once the node is rotated
    ///     (<see cref="Node.Rotation" />), to the nearest quarter turn: this is the direction edges take.
    /// </summary>
    public static Position GetHandleSide(Node node, Position position)
    {
        var quarters = (int)Math.Round(node.Rotation / 90, MidpointRounding.AwayFromZero) % 4;
        if (quarters == 0) return position;
        return Clockwise[(Array.IndexOf(Clockwise, position) + quarters + 4) % 4];
    }

    // A point given in the unrotated node, where it is displayed: the node rotates around its center. Handles are
    // measured without the rotation.
    private static XYPosition Turn(Node node, XYPosition point)
    {
        if (node.Rotation == 0 || node.Width is not { } width || node.Height is not { } height) return point;
        var (cx, cy) = (node.Position.X + width / 2, node.Position.Y + height / 2);
        var angle = node.Rotation * Math.PI / 180;
#if NET8_0_OR_GREATER
        var (sin, cos) = Math.SinCos(angle);
#else
        var (sin, cos) = (Math.Sin(angle), Math.Cos(angle));
#endif
        var (dx, dy) = (point.X - cx, point.Y - cy);
        return new XYPosition(cx + dx * cos - dy * sin, cy + dx * sin + dy * cos);
    }

    /// <summary>
    ///     An edge is visible if the bounding rectangle of its two nodes intersects the visible area
    ///     (port of <c>isEdgeVisible</c>, used for <c>onlyRenderVisibleElements</c>).
    /// </summary>
    public static bool IsEdgeVisible(Rect sourceNode, Rect targetNode, Rect visible)
    {
        var box = Rect.Union(sourceNode, targetNode);
        // A degenerate segment (zero width or height) must remain testable.
        box = new Rect(box.X, box.Y, Math.Max(box.Width, 1), Math.Max(box.Height, 1));
        return box.Overlaps(visible);
    }

    /// <summary>
    ///     Absolute position (flow coordinates) of the attachment point of a handle. Without an explicit handle,
    ///     the middle of the node side matching <paramref name="position" /> is used.
    /// </summary>
    public static XYPosition GetHandlePosition(Node node, Position position, HandleInfo? handle = null)
    {
        var width = handle?.Width ?? node.Width ?? 0;
        var height = handle?.Height ?? node.Height ?? 0;
        var offsetX = handle?.X ?? 0;
        var offsetY = handle?.Y ?? 0;

        var (dx, dy) = position switch
        {
            Position.Top => (offsetX + width / 2, offsetY),
            Position.Bottom => (offsetX + width / 2, offsetY + height),
            Position.Left => (offsetX, offsetY + height / 2),
            Position.Right => (offsetX + width, offsetY + height / 2),
            _ => throw new ArgumentOutOfRangeException(nameof(position))
        };

        return Turn(node, new XYPosition(node.Position.X + dx, node.Position.Y + dy));
    }

    /// <summary>Distance between two points.</summary>
    internal static double Distance(XYPosition a, XYPosition b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    /// <summary>The handle closest to <paramref name="point" /> within the given radius (<c>connectionRadius</c>), otherwise <c>null</c>.</summary>
    public static T? GetClosestHandle<T>(XYPosition point, double radius, IEnumerable<(T Handle, XYPosition Position)> candidates)
        where T : class
    {
        T? closest = null;
        var min = double.MaxValue;
        foreach (var (handle, pos) in candidates)
        {
            var dist = Distance(point, pos);
            if (dist <= radius && dist < min)
            {
                min = dist;
                closest = handle;
            }
        }

        return closest;
    }

    /// <summary>Constrains the position of a node of the given size inside <paramref name="extent" /> (<c>nodeExtent</c>).</summary>
    public static XYPosition ClampToExtent(XYPosition position, double width, double height, Rect extent) =>
        new(ViewportMath.Clamp(position.X, extent.X, Math.Max(extent.X, extent.Right - width)),
            ViewportMath.Clamp(position.Y, extent.Y, Math.Max(extent.Y, extent.Bottom - height)));

    /// <summary>Does an identical edge (same ends and handles) already exist?</summary>
    public static bool ConnectionExists(Connection c, IEnumerable<Edge> edges) =>
        edges.Any(e => e.Source == c.Source && e.Target == c.Target
                       && SameHandle(e.SourceHandle, c.SourceHandle) && SameHandle(e.TargetHandle, c.TargetHandle));

    // null and "" both designate the default handle (as in xyflow).
    private static bool SameHandle(string? a, string? b) => string.IsNullOrEmpty(a) && string.IsNullOrEmpty(b) || a == b;
}
