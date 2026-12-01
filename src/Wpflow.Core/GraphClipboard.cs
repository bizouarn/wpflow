namespace Wpflow.Core;

/// <summary>Copied content: nodes (absolute positions for the roots) and the edges that link them.</summary>
public sealed record ClipboardData(IReadOnlyList<Node> Nodes, IReadOnlyList<Edge> Edges);

/// <summary>Copy / cut / paste of nodes and edges (absent from <c>@xyflow/system</c>: the "Copy Paste" example does it by hand).</summary>
public static class GraphClipboard
{
    /// <summary>Offset of the n-th consecutive paste (20 px more each time), so that the copies do not overlap.</summary>
    public static XYPosition PasteOffset(int pasteCount) => new(20 * pasteCount, 20 * pasteCount);

    /// <summary>
    ///     Copies the selected nodes with their descendants and the edges whose two ends are copied.
    ///     A node whose parent is not copied becomes a root, at its absolute position. <c>null</c> if nothing is selected.
    /// </summary>
    public static ClipboardData? Copy(IReadOnlyList<Node> nodes, IReadOnlyList<Edge> edges)
    {
        var selected = nodes.Where(n => n.Selected && !n.Hidden).Select(n => n.Id).ToList();
        if (selected.Count == 0) return null;
        var ids = new HashSet<string>(selected);
        ids.UnionWith(NodeTree.DescendantsOf(selected, nodes));

        var abs = NodeTree.AbsolutePositions(nodes);
        var copied = nodes.Where(n => ids.Contains(n.Id)).Select(n =>
            n.ParentId != null && ids.Contains(n.ParentId)
                ? n
                : n with { Position = abs[n.Id], ParentId = null, ExtentParent = false }).ToList();
        var links = edges.Where(e => ids.Contains(e.Source) && ids.Contains(e.Target)).ToList();
        return new ClipboardData(copied, links);
    }

    /// <summary>
    ///     Copies ready to add: new ids (<c>{id}-copy</c>, <c>-copy2</c>… absent from <paramref name="existingNodes" /> and
    ///     <paramref name="existingEdges" />), roots shifted by <paramref name="offset" />, parents and edge ends remapped,
    ///     pasted nodes selected (the pasted edges not).
    /// </summary>
    public static ClipboardData Paste(ClipboardData data, IEnumerable<Node> existingNodes, IEnumerable<Edge> existingEdges,
        XYPosition offset)
    {
        var usedNodes = existingNodes.Select(n => n.Id).ToHashSet();
        var usedEdges = existingEdges.Select(e => e.Id).ToHashSet();
        var map = new Dictionary<string, string>();
        foreach (var n in data.Nodes)
        {
            var id = n.Id + "-copy";
            for (var i = 2; usedNodes.Contains(id); i++) id = $"{n.Id}-copy{i}";
            usedNodes.Add(id);
            map[n.Id] = id;
        }

        var nodes = data.Nodes.Select(n => n with
        {
            Id = map[n.Id],
            ParentId = n.ParentId != null && map.TryGetValue(n.ParentId, out var p) ? p : null,
            Position = n.ParentId != null && map.ContainsKey(n.ParentId) ? n.Position : n.Position + offset,
            Selected = true
        }).ToList();

        var edges = data.Edges.Select(e =>
        {
            var id = e.Id + "-copy";
            for (var i = 2; usedEdges.Contains(id); i++) id = $"{e.Id}-copy{i}";
            usedEdges.Add(id);
            return e with { Id = id, Source = map[e.Source], Target = map[e.Target], Selected = false };
        }).ToList();
        return new ClipboardData(nodes, edges);
    }
}
