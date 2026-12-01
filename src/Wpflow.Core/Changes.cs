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

        var items = new IdList<Node>(nodes, n => n.Id, list.Count >= IndexThreshold);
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
                    items.Update(replace.Id, _ => replace.Item);
                    break;
                case NodePositionChange pos:
                    items.Update(pos.Id, n => n with { Position = pos.Position });
                    break;
                case NodeDimensionsChange dim:
                    items.Update(dim.Id, n => n with { Width = dim.Width, Height = dim.Height });
                    break;
                case NodeResizeChange resize:
                    items.Update(resize.Id, n => n with
                    {
                        FixedWidth = resize.Width, FixedHeight = resize.Height,
                        Width = resize.Width, Height = resize.Height,
                        Position = resize.Position ?? n.Position
                    });
                    break;
                case NodeInteractionChange act:
                    items.Update(act.Id, n => n with { Dragging = act.Dragging ?? n.Dragging, Resizing = act.Resizing ?? n.Resizing });
                    break;
                case NodeSelectChange sel:
                    items.Update(sel.Id, n => n with { Selected = sel.Selected });
                    break;
            }
        }

        return items.Items;
    }

    public static IReadOnlyList<Edge> Apply(IEnumerable<EdgeChange> changes, IReadOnlyList<Edge> edges)
    {
        var list = changes as IReadOnlyList<EdgeChange> ?? changes.ToList();
        if (list.Count == 0) return edges;

        var items = new IdList<Edge>(edges, e => e.Id, list.Count >= IndexThreshold);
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
                    items.Update(replace.Id, _ => replace.Item);
                    break;
                case EdgeSelectChange sel:
                    items.Update(sel.Id, e => e with { Selected = sel.Selected });
                    break;
            }
        }

        return items.Items;
    }

    /// <summary>Mutable copy of a list, with lookup by id (linear, or indexed for large batches).</summary>
    private sealed class IdList<T>(IReadOnlyList<T> source, Func<T, string> idOf, bool indexed) where T : class
    {
        private Dictionary<string, int>? _index;

        public List<T> Items { get; } = source.ToList();

        private int Find(string id)
        {
            if (!indexed) return Items.FindIndex(item => idOf(item) == id);
            if (_index == null)
            {
                // The first element wins on a duplicate, as with FindIndex.
                _index = new Dictionary<string, int>(Items.Count);
                for (var i = 0; i < Items.Count; i++) _index.TryAdd(idOf(Items[i]), i);
            }

            return _index.TryGetValue(id, out var found) ? found : -1;
        }

        public void Add(T item)
        {
            Items.Add(item);
            _index?.TryAdd(idOf(item), Items.Count - 1);
        }

        public void Remove(string id)
        {
            if (Items.RemoveAll(item => idOf(item) == id) > 0) _index = null; // positions have changed
        }

        public void Update(string id, Func<T, T> update)
        {
            var i = Find(id);
            if (i < 0) return;
            var updated = update(Items[i]);
            if (_index != null && idOf(updated) != id) _index = null; // a replacement may change the id
            Items[i] = updated;
        }
    }
}
