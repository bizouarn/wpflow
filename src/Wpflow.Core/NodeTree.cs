namespace Wpflow.Core;

/// <summary>
///     Node hierarchy (<c>parentId</c>): the <see cref="Node.Position" /> of a child is relative to its parent.
///     These utilities compute absolute positions (flow coordinates).
/// </summary>
public static class NodeTree
{
    /// <summary>Absolute position of each node. A parent that cannot be found, or a cycle, makes the node be treated as a root.</summary>
    public static Dictionary<string, XYPosition> AbsolutePositions(IEnumerable<Node> nodes)
    {
        var byId = new Dictionary<string, Node>();
        foreach (var n in nodes) byId[n.Id] = n;

        var result = new Dictionary<string, XYPosition>(byId.Count);
        var visiting = new HashSet<string>(); // cleared for each node: one set instead of one per node
        foreach (var n in byId.Values)
        {
            visiting.Clear();
            Resolve(n, byId, result, visiting);
        }

        return result;
    }

    private static XYPosition Resolve(Node node, IReadOnlyDictionary<string, Node> byId,
        IDictionary<string, XYPosition> done, ISet<string> visiting)
    {
        if (done.TryGetValue(node.Id, out var known)) return known;

        var pos = node.Position;
        if (node.ParentId is { } pid && byId.TryGetValue(pid, out var parent) && visiting.Add(node.Id))
            pos += Resolve(parent, byId, done, visiting);

        done[node.Id] = pos;
        return pos;
    }

    /// <summary>Depth in the hierarchy (0 for a root); used to order the stacking (parents below their children).</summary>
    public static Dictionary<string, int> Depths(IEnumerable<Node> nodes)
    {
        var byId = new Dictionary<string, Node>();
        foreach (var n in nodes) byId[n.Id] = n;

        var result = new Dictionary<string, int>(byId.Count);
        var seen = new HashSet<string>();
        foreach (var n in byId.Values)
        {
            var depth = 0;
            var current = n;
            seen.Clear();
            seen.Add(n.Id);
            while (current.ParentId is { } pid && byId.TryGetValue(pid, out var p) && seen.Add(pid))
            {
                depth++;
                current = p;
            }

            result[n.Id] = depth;
        }

        return result;
    }

    /// <summary>Ids of all descendants (children, grandchildren…) of a node.</summary>
    public static HashSet<string> Descendants(string id, IEnumerable<Node> nodes)
    {
        var result = DescendantsOf([id], nodes);
        result.Remove(id); // a cycle must not make this node its own descendant
        return result;
    }

    /// <summary>Ancestors of a node (parent, grandparent…), from the nearest to the farthest; a cycle is cut.</summary>
    public static List<string> Ancestors(string id, IEnumerable<Node> nodes)
    {
        var byId = new Dictionary<string, Node>();
        foreach (var n in nodes) byId[n.Id] = n;
        var result = new List<string>();
        var seen = new HashSet<string> { id };
        while (byId.TryGetValue(id, out var node) && node.ParentId is { } parent && seen.Add(parent))
        {
            result.Add(parent);
            id = parent;
        }

        return result;
    }

    /// <summary>Descendants of a set of nodes in a single pass (the parent → children index is built only once).</summary>
    public static HashSet<string> DescendantsOf(IEnumerable<string> ids, IEnumerable<Node> nodes)
    {
        var children = nodes.Where(n => n.ParentId != null).ToLookup(n => n.ParentId!, n => n.Id);
        var result = new HashSet<string>();
        var queue = new Queue<string>(ids);
        while (queue.Count > 0)
            foreach (var child in children[queue.Dequeue()])
                if (result.Add(child))
                    queue.Enqueue(child);
        return result;
    }

    /// <summary>
    ///     Constrains the (relative) position of a child inside its parent when <see cref="Node.ExtentParent" /> is active
    ///     (<c>extent: 'parent'</c>). Without a known parent size, the position is returned as is.
    /// </summary>
    public static XYPosition ClampToParent(Node child, XYPosition relativePosition, Node? parent)
    {
        if (!child.ExtentParent || parent is not { Width: { } pw, Height: { } ph }) return relativePosition;
        return GraphUtils.ClampToExtent(relativePosition, child.Width ?? 0, child.Height ?? 0, new Rect(0, 0, pw, ph));
    }
}
