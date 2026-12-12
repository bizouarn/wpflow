// Logic shared by both views that is not part of the public API (see ViewLogic.cs).

namespace Wpflow.Core;

/// <summary>
///     Depths and absolute positions of the nodes, recomputed into the same collections at every pass. A drag in a tree
///     rebuilds the index at every mouse move: once the collections have grown, a pass allocates nothing.
/// </summary>
internal sealed class TreeIndex
{
    private readonly Dictionary<string, Node> _byId = new();
    private readonly HashSet<string> _seen = new();
    private XYPosition _origin;
    private bool _shifted;

    /// <summary>Depth in the hierarchy (0 for a root), as <see cref="NodeTree.Depths" />; empty without a tree.</summary>
    public Dictionary<string, int> Depths { get; } = new();

    /// <summary>
    ///     Absolute top-left corners, as <see cref="NodeConstraints.Absolute" />: parent (already shifted) + relative position,
    ///     minus the origin offset of the node when <c>shifted</c>.
    /// </summary>
    public Dictionary<string, XYPosition> Absolute { get; } = new();

    public void Clear()
    {
        Depths.Clear();
        Absolute.Clear();
    }

    public void Compute(IReadOnlyList<Node> nodes, XYPosition nodeOrigin, bool hasTree, bool shifted)
    {
        Clear();
        _byId.Clear();
        for (var i = 0; i < nodes.Count; i++) _byId[nodes[i].Id] = nodes[i];
        _origin = nodeOrigin;
        _shifted = shifted;

        foreach (var n in _byId.Values)
        {
            if (hasTree) Depths[n.Id] = DepthOf(n);
            _seen.Clear();
            Resolve(n);
        }

        _byId.Clear(); // the nodes are not kept alive until the next pass
    }

    private int DepthOf(Node node)
    {
        var depth = 0;
        _seen.Clear();
        _seen.Add(node.Id);
        while (node.ParentId is { } pid && _byId.TryGetValue(pid, out var parent) && _seen.Add(pid))
        {
            depth++;
            node = parent;
        }

        return depth;
    }

    private XYPosition Resolve(Node node)
    {
        if (Absolute.TryGetValue(node.Id, out var known)) return known;
        var pos = node.Position;
        if (_shifted) pos -= NodeConstraints.OriginOffset(node, _origin);
        // A cycle is cut where it closes: that node counts as a root.
        if (node.ParentId is { } pid && _byId.TryGetValue(pid, out var parent) && _seen.Add(node.Id)) pos += Resolve(parent);
        return Absolute[node.Id] = pos;
    }
}
