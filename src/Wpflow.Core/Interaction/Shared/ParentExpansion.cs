// Compiled into Wpflow.Core and, through a link, into both views (see ViewLogic.cs).

namespace Wpflow.Core;

/// <summary>
///     <c>expandParent</c>: a child with <see cref="Node.ExpandParent" /> that overflows its parent enlarges it. On the right and at the bottom,
///     only the size changes; on the left and at the top, the parent moves back and its children are readjusted so as not to move on screen.
/// </summary>
internal static class ParentExpansion
{
    /// <summary>
    ///     The enlargement of a parent: its changes, and the move back of its corner (zero on the right and at the bottom). The relative positions
    ///     of its children are decreased by <paramref name="Shift" />, as are those kept at the start of a drag.
    /// </summary>
    internal sealed record Expansion(IReadOnlyList<NodeChange> Changes, XYPosition Shift);

    /// <summary>The parents that the moved nodes can enlarge, to be processed one by one.</summary>
    public static IReadOnlyList<string> Parents(IEnumerable<string> moved, Func<string, Node?> getNode)
    {
        // Called at every move of a drag, and most nodes have no parent to enlarge: nothing is allocated until one is found.
        List<string>? parents = null;
        foreach (var id in moved)
            if (getNode(id) is { ExpandParent: true, ParentId: { } parentId } && (parents == null || !parents.Contains(parentId)))
                (parents ??= []).Add(parentId);
        return parents ?? (IReadOnlyList<string>)Array.Empty<string>();
    }

    /// <summary>
    ///     The enlargement of <paramref name="parentId" />, or <c>null</c> if the moved children fit in it.
    ///     <paramref name="getNode" /> and <paramref name="nodes" /> give the nodes as stored (relative positions).
    /// </summary>
    public static Expansion? Compute(string parentId, IEnumerable<string> moved, Func<string, Node?> getNode,
        IReadOnlyList<Node> nodes, XYPosition nodeOrigin)
    {
        if (getNode(parentId) is not { } parent) return null;
        var pw = parent.Width ?? parent.FixedWidth ?? 0;
        var ph = parent.Height ?? parent.FixedHeight ?? 0;
        double minX = 0, minY = 0, maxX = pw, maxY = ph;
        foreach (var id in moved)
        {
            if (getNode(id) is not { ExpandParent: true } child || child.ParentId != parentId) continue;
            var offset = NodeConstraints.OriginOffset(child, nodeOrigin);
            var (x, y) = (child.Position.X - offset.X, child.Position.Y - offset.Y);
            minX = Math.Min(minX, x);
            minY = Math.Min(minY, y);
            maxX = Math.Max(maxX, x + (child.Width ?? 0));
            maxY = Math.Max(maxY, y + (child.Height ?? 0));
        }

        if (minX == 0 && minY == 0 && maxX <= pw && maxY <= ph) return null;

        var shift = new XYPosition(minX, minY);
        var changes = new List<NodeChange> { new NodeResizeChange(parentId, maxX - minX, maxY - minY, parent.Position + shift) };
        if (shift != XYPosition.Zero)
            // The children keep their place on screen: we compensate the parent's move back.
            foreach (var sibling in nodes.Where(n => n.ParentId == parentId))
                changes.Add(new NodePositionChange(sibling.Id, sibling.Position - shift));
        return new Expansion(changes, shift);
    }
}
