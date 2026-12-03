namespace Wpflow.Core;

/// <summary>Simple automatic layout (equivalent of xyflow's "layouting" examples, without a dagre/elk dependency).</summary>
public enum LayoutDirection
{
    LeftToRight,
    RightToLeft,
    TopToBottom,
    BottomToTop
}

public static class GraphLayout
{
    /// <summary>
    ///     Layered layout in the wanted direction (equivalent of dagre's <c>rankdir</c> option):
    ///     <paramref name="rankGap" /> separates the layers, <paramref name="nodeGap" /> the nodes of the same layer.
    ///     Returns the positions (top-left corner).
    /// </summary>
    public static Dictionary<string, XYPosition> Layered(IReadOnlyList<Node> nodes, IReadOnlyList<Edge> edges,
        LayoutDirection direction = LayoutDirection.LeftToRight, double rankGap = 80, double nodeGap = 30,
        double defaultWidth = 150, double defaultHeight = 40)
    {
        var horizontal = direction is LayoutDirection.LeftToRight or LayoutDirection.RightToLeft;
        // We always compute "left to right" along axes (layer, position within the layer), then map them back to the screen.
        var basis = nodes.Select(n => n with
        {
            Width = horizontal ? n.Width ?? defaultWidth : n.Height ?? defaultHeight,
            Height = horizontal ? n.Height ?? defaultHeight : n.Width ?? defaultWidth
        }).ToList();
        var local = LayeredLeftToRight(basis, edges, rankGap, nodeGap, defaultWidth, defaultHeight);

        var result = new Dictionary<string, XYPosition>();
        var max = local.Count == 0 ? 0 : basis.Max(n => local[n.Id].X + n.Width!.Value);
        foreach (var n in basis)
        {
            var p = local[n.Id];
            var (w, h) = (n.Width!.Value, n.Height!.Value);
            result[n.Id] = direction switch
            {
                LayoutDirection.LeftToRight => p,
                LayoutDirection.RightToLeft => p with { X = max - p.X - w },
                LayoutDirection.TopToBottom => new XYPosition(p.Y, p.X),
                _ => new XYPosition(p.Y, max - p.X - w)
            };
        }

        return result;
    }

    // Order of the nodes in each layer: sort by the barycenter of their neighbors (Sugiyama heuristic), forward then backward sweeps.
    // The sort is stable: without neighbors or with equal barycenters, the input order is kept.
    private static void ReduceCrossings(List<List<Node>> layers, IReadOnlyDictionary<string, List<string>> incoming,
        IReadOnlyDictionary<string, List<string>> outgoing)
    {
        if (layers.Count < 2) return;
        var index = new Dictionary<string, double>();

        Reindex();
        for (var sweep = 0; sweep < 4; sweep++)
        {
            for (var l = 1; l < layers.Count; l++)
            {
                layers[l] = layers[l].OrderBy(n => Bary(n, incoming)).ToList();
                Reindex();
            }

            for (var l = layers.Count - 2; l >= 0; l--)
            {
                layers[l] = layers[l].OrderBy(n => Bary(n, outgoing)).ToList();
                Reindex();
            }
        }

        return;

        void Reindex()
        {
            foreach (var layer in layers)
                for (var i = 0; i < layer.Count; i++)
                    index[layer[i].Id] = i;
        }

        double Bary(Node n, IReadOnlyDictionary<string, List<string>> links) =>
            links.TryGetValue(n.Id, out var l) && l.Count > 0 ? l.Average(id => index[id]) : index[n.Id];
    }

    /// <summary>
    ///     Left-to-right layered layout: the layer of a node is the length of the longest path leading to it
    ///     (cycles are ignored), the nodes of a layer are stacked and vertically centered.
    ///     Returns the new positions; nodes without dimensions use <paramref name="defaultWidth" />/<paramref name="defaultHeight" />.
    /// </summary>
    public static Dictionary<string, XYPosition> LayeredLeftToRight(IReadOnlyList<Node> nodes, IReadOnlyList<Edge> edges,
        double horizontalGap = 80, double verticalGap = 30, double defaultWidth = 150, double defaultHeight = 40)
    {
        var ids = nodes.Select(n => n.Id).ToHashSet();
        var incoming = nodes.ToDictionary(n => n.Id, _ => new List<string>());
        foreach (var e in edges)
            if (ids.Contains(e.Source) && ids.Contains(e.Target) && e.Source != e.Target)
                incoming[e.Target].Add(e.Source);

        var layer = new Dictionary<string, int>();

        foreach (var n in nodes) LayerOf(n.Id, new HashSet<string>());

        var result = new Dictionary<string, XYPosition>();
        var x = 0.0;
        var layers = nodes.GroupBy(n => layer[n.Id]).OrderBy(g => g.Key).Select(g => g.ToList()).ToList();
        ReduceCrossings(layers, incoming, edges.Where(e => ids.Contains(e.Source) && ids.Contains(e.Target) && e.Source != e.Target)
            .GroupBy(e => e.Source).ToDictionary(g => g.Key, g => g.Select(e => e.Target).ToList()));
        foreach (var members in layers)
        {
            var width = members.Max(n => n.Width ?? defaultWidth);
            var totalHeight = members.Sum(n => n.Height ?? defaultHeight) + verticalGap * (members.Count - 1);
            var y = -totalHeight / 2;
            foreach (var n in members)
            {
                result[n.Id] = new XYPosition(x, y);
                y += (n.Height ?? defaultHeight) + verticalGap;
            }

            x += width + horizontalGap;
        }

        return result;

        int LayerOf(string id, ISet<string> path)
        {
            if (layer.TryGetValue(id, out var known)) return known;
            if (!path.Add(id)) return 0; // cycle: we cut it
            var l = incoming[id].Count == 0 ? 0 : incoming[id].Max(s => LayerOf(s, path) + 1);
            path.Remove(id);
            layer[id] = l;
            return l;
        }
    }
}
