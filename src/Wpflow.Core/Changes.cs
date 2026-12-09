namespace Wpflow.Core;

/// <summary>Atomic modification of a node (equivalent of <c>NodeChange</c> in xyflow).</summary>
public abstract record NodeChange;

public sealed record NodePositionChange(string Id, XYPosition Position) : NodeChange;

public sealed record NodeDimensionsChange(string Id, double Width, double Height) : NodeChange;

/// <summary>Resize: sets the explicit size of the node (and its position if the left/top edge moved).</summary>
public sealed record NodeResizeChange(string Id, double Width, double Height, XYPosition? Position = null) : NodeChange;

public sealed record NodeSelectChange(string Id, bool Selected) : NodeChange;

/// <summary>A move or a resize starts or ends (<c>node.dragging</c>, <c>node.resizing</c>); <c>null</c> keeps the value.</summary>
public sealed record NodeInteractionChange(string Id, bool? Dragging = null, bool? Resizing = null) : NodeChange;

public sealed record NodeRemoveChange(string Id) : NodeChange;

public sealed record NodeAddChange(Node Item) : NodeChange;

public sealed record NodeReplaceChange(string Id, Node Item) : NodeChange;

/// <summary>Atomic modification of an edge.</summary>
public abstract record EdgeChange;

public sealed record EdgeSelectChange(string Id, bool Selected) : EdgeChange;

public sealed record EdgeRemoveChange(string Id) : EdgeChange;

public sealed record EdgeAddChange(Edge Item) : EdgeChange;

public sealed record EdgeReplaceChange(string Id, Edge Item) : EdgeChange;

/// <summary>Applies changes to an immutable list (equivalent of <c>applyNodeChanges</c> / <c>applyEdgeChanges</c>).</summary>
public static class Changes
{
    // Beyond this number of changes, we build an id -> position index: otherwise each change costs O(n)
    // (loading N nodes emits N NodeDimensionsChange at once).
    private const int IndexThreshold = 8;

    public static IReadOnlyList<Node> Apply(IEnumerable<NodeChange> changes, IReadOnlyList<Node> nodes)
    {
        var list = changes as IReadOnlyList<NodeChange> ?? changes.ToList();
        if (list.Count == 0) return nodes;

        var items = new IdList<Node>(nodes, NodeId, list.Count >= IndexThreshold);
        if (list.Count >= IndexThreshold && UpdatedIds(list) is { } targets) items.IndexOnly(targets);
        foreach (var change in list)
        {
            switch (change)
            {
                case NodeAddChange add:
                    items.Add(add.Item);
                    break;
                case NodeRemoveChange remove:
                    items.Remove(remove.Id);
                    break;
                case NodeReplaceChange replace:
                    items.Update(replace.Id, replace.Item, static (_, item) => item);
                    break;
                case NodePositionChange pos:
                    items.Update(pos.Id, pos, static (n, c) => n with { Position = c.Position });
                    break;
                case NodeDimensionsChange dim:
                    items.Update(dim.Id, dim, static (n, c) => n with { Width = c.Width, Height = c.Height });
                    break;
                case NodeResizeChange resize:
                    items.Update(resize.Id, resize, static (n, c) => n with
                    {
                        FixedWidth = c.Width, FixedHeight = c.Height,
                        Width = c.Width, Height = c.Height,
                        Position = c.Position ?? n.Position
                    });
                    break;
                case NodeInteractionChange act:
                    items.Update(act.Id, act, static (n, c) => n with { Dragging = c.Dragging ?? n.Dragging, Resizing = c.Resizing ?? n.Resizing });
                    break;
                case NodeSelectChange sel:
                    items.Update(sel.Id, sel, static (n, c) => n with { Selected = c.Selected });
                    break;
            }
        }

        return items.Items;
    }

    public static IReadOnlyList<Edge> Apply(IEnumerable<EdgeChange> changes, IReadOnlyList<Edge> edges)
    {
        var list = changes as IReadOnlyList<EdgeChange> ?? changes.ToList();
        if (list.Count == 0) return edges;

        var items = new IdList<Edge>(edges, EdgeId, list.Count >= IndexThreshold);
        if (list.Count >= IndexThreshold && UpdatedIds(list) is { } targets) items.IndexOnly(targets);
        foreach (var change in list)
        {
            switch (change)
            {
                case EdgeAddChange add:
                    items.Add(add.Item);
                    break;
                case EdgeRemoveChange remove:
                    items.Remove(remove.Id);
                    break;
                case EdgeReplaceChange replace:
                    items.Update(replace.Id, replace.Item, static (_, item) => item);
                    break;
                case EdgeSelectChange sel:
                    items.Update(sel.Id, sel, static (e, c) => e with { Selected = c.Selected });
                    break;
            }
        }

        return items.Items;
    }

    private static readonly Func<Node, string> NodeId = n => n.Id;
    private static readonly Func<Edge, string> EdgeId = e => e.Id;

    /// <summary>
    ///     The ids that a batch updates, when it only updates nodes in place (no addition, no removal, no replacement under
    ///     another id): then no position moves while the batch is applied, and an index of these ids alone is enough.
    ///     <c>null</c> otherwise.
    /// </summary>
    private static Dictionary<string, int>? UpdatedIds(IReadOnlyList<NodeChange> list)
    {
        var ids = new Dictionary<string, int>(list.Count);
        for (var i = 0; i < list.Count; i++)
        {
            var id = list[i] switch
            {
                NodePositionChange c => c.Id,
                NodeDimensionsChange c => c.Id,
                NodeResizeChange c => c.Id,
                NodeInteractionChange c => c.Id,
                NodeSelectChange c => c.Id,
                NodeReplaceChange c when c.Item.Id == c.Id => c.Id,
                _ => null
            };
            if (id == null) return null;
            ids[id] = -1;
        }

        return ids;
    }

    private static Dictionary<string, int>? UpdatedIds(IReadOnlyList<EdgeChange> list)
    {
        var ids = new Dictionary<string, int>(list.Count);
        for (var i = 0; i < list.Count; i++)
        {
            var id = list[i] switch
            {
                EdgeSelectChange c => c.Id,
                EdgeReplaceChange c when c.Item.Id == c.Id => c.Id,
                _ => null
            };
            if (id == null) return null;
            ids[id] = -1;
        }

        return ids;
    }

    /// <summary>Mutable copy of a list, with lookup by id (linear, or indexed for large batches).</summary>
    private sealed class IdList<T>(IReadOnlyList<T> source, Func<T, string> idOf, bool indexed) where T : class
    {
        private Dictionary<string, int>? _index;

        public List<T> Items { get; } = source.ToList();

        private int Find(string id)
        {
            // A loop and not FindIndex(lambda): a lambda capturing id would allocate its closure on entry, even when the index is used.
            if (!indexed)
            {
                for (var i = 0; i < Items.Count; i++)
                    if (idOf(Items[i]) == id)
                        return i;
                return -1;
            }

            if (_index == null)
            {
                // The first element wins on a duplicate, as with FindIndex.
                _index = new Dictionary<string, int>(Items.Count);
                for (var i = 0; i < Items.Count; i++) _index.TryAdd(idOf(Items[i]), i);
            }

            return _index.TryGetValue(id, out var found) ? found : -1;
        }

        /// <summary>
        ///     Indexes only <paramref name="ids" /> (values -1 on entry), in one pass that stops once they are all found: a step
        ///     of a drag that moves 50 nodes of 2000 no longer builds an index of 2000 entries. Only for a batch that neither
        ///     adds, removes nor renames (<see cref="UpdatedIds(IReadOnlyList{NodeChange})" />): every lookup is then one of
        ///     these ids, and no position changes.
        /// </summary>
        public void IndexOnly(Dictionary<string, int> ids)
        {
            var missing = ids.Count;
            for (var i = 0; i < Items.Count && missing > 0; i++)
            {
                var id = idOf(Items[i]);
                if (!ids.TryGetValue(id, out var at) || at >= 0) continue; // the first element wins on a duplicate
                ids[id] = i;
                missing--;
            }

            _index = ids;
        }

        public void Add(T item)
        {
            Items.Add(item);
            _index?.TryAdd(idOf(item), Items.Count - 1);
        }

        public void Remove(string id)
        {
            // In place and not RemoveAll(lambda): the lambda would capture id, an allocation per removal.
            var kept = 0;
            for (var i = 0; i < Items.Count; i++)
                if (idOf(Items[i]) != id)
                    Items[kept++] = Items[i];
            if (kept == Items.Count) return;
            Items.RemoveRange(kept, Items.Count - kept);
            _index = null; // positions have changed
        }

        /// <summary>
        ///     Replaces the element <paramref name="id" /> by <paramref name="update" /> of it. The change travels as an argument so that
        ///     the lambda captures nothing: this runs for every node moved by a step of a drag.
        /// </summary>
        public void Update<TArg>(string id, TArg arg, Func<T, TArg, T> update)
        {
            var i = Find(id);
            if (i < 0) return;
            var updated = update(Items[i], arg);
            if (_index != null && idOf(updated) != id) _index = null; // a replacement may change the id
            Items[i] = updated;
        }
    }
}
