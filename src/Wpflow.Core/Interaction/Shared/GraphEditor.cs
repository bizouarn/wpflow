// Logic shared by both views that is not part of the public API (compiled into Wpflow.Core for its tests, linked into Wpflow.Wpf and
// Wpflow.Blazor). See ViewLogic.cs.

namespace Wpflow.Core;

/// <summary>What a view gives <see cref="GraphEditor" />: its graph and the settings of its history and editing.</summary>
internal interface IEditHost
{
    IReadOnlyList<Node> Nodes { get; }
    IReadOnlyList<Edge> Edges { get; }
    bool IsLocked { get; }
    bool AutoApplyChanges { get; }
    bool HistoryEnabled { get; }
    int HistoryLimit { get; }

    /// <summary>The application's history, which replaces the view's own when set.</summary>
    IFlowHistory? History { get; }
}

/// <summary>The content of a clipboard; WPF shares one between its views, Blazor keeps one per view (one per user on a server).</summary>
internal sealed class ClipboardSlot
{
    public ClipboardData? Data;
}

/// <summary>How a step of the history went: nothing to do, done by the application's history, or a snapshot for the view to restore.</summary>
internal enum HistoryStep
{
    None,
    ByApplication,
    Restore
}

/// <summary>
///     The editing operations of a view (history, clipboard, deletion, reroute points) that both views share. It computes the changes; the
///     view applies them (WPF at once, Blazor awaiting each) and records the history with <see cref="Checkpoint" /> first.
/// </summary>
internal sealed class GraphEditor(IEditHost host, ClipboardSlot clipboard)
{
    private int _pasteCount;

    /// <summary>The view's own history, used without <see cref="IEditHost.History" />.</summary>
    public GraphHistory History { get; } = new(host.HistoryLimit);

    public bool CanUndo => host.History?.CanUndo ?? History.CanUndo;

    public bool CanRedo => host.History?.CanRedo ?? History.CanRedo;

    public bool CanPaste => clipboard.Data != null && !host.IsLocked;

    /// <summary>
    ///     Records the current state before an undoable change: in the application's history if any, else in the view's own, which does
    ///     nothing in controlled mode (the history belongs to the application, and the view could not apply it). True if recorded.
    /// </summary>
    public bool Checkpoint()
    {
        if (host.History is { } own)
        {
            own.Checkpoint();
            return true;
        }

        if (!host.HistoryEnabled || !host.AutoApplyChanges) return false;
        History.Limit = host.HistoryLimit;
        History.Push(host.Nodes, host.Edges);
        return true;
    }

    /// <summary>Undoes or redoes one step; with <see cref="HistoryStep.Restore" />, the view restores <paramref name="snapshot" />.</summary>
    public HistoryStep Step(bool undo, out GraphHistory.Snapshot snapshot)
    {
        snapshot = default;
        if (host.History is { } own) // the application decides, whatever its CanUndo / CanRedo say
        {
            if (undo) own.Undo();
            else own.Redo();
            return HistoryStep.ByApplication;
        }

        if (!host.AutoApplyChanges) return HistoryStep.None; // in controlled mode, the history belongs to the application
        var (nodes, edges) = (host.Nodes, host.Edges);
        var done = undo ? History.TryUndo(nodes, edges, out snapshot) : History.TryRedo(nodes, edges, out snapshot);
        return done ? HistoryStep.Restore : HistoryStep.None;
    }

    /// <summary>Copies the selected nodes, their descendants and the edges between them; an empty selection keeps the clipboard.</summary>
    public bool Copy()
    {
        if (GraphClipboard.Copy(host.Nodes, host.Edges) is not { } data) return false;
        clipboard.Data = data;
        _pasteCount = 0;
        return true;
    }

    /// <summary>The next copies to paste (selected, 20 px further at each paste), or <c>null</c> (empty clipboard, locked view).</summary>
    public ClipboardData? NextPaste()
    {
        if (clipboard.Data is not { } data || host.IsLocked) return null;
        _pasteCount++;
        return GraphClipboard.Paste(data, host.Nodes, host.Edges, GraphClipboard.PasteOffset(_pasteCount));
    }

    /// <summary>The nodes and edges that a deletion takes, in the order of the graph.</summary>
    public (List<Node> Nodes, List<Edge> Edges) Deleted(DeletionPlan plan)
    {
        var nodes = new List<Node>(plan.Nodes.Count);
        foreach (var n in host.Nodes)
            if (plan.Nodes.Contains(n.Id))
                nodes.Add(n);
        var edges = new List<Edge>(plan.Edges.Count + plan.EdgesOfNodes.Count);
        foreach (var e in host.Edges)
            if (plan.Edges.Contains(e.Id) || plan.EdgesOfNodes.Contains(e.Id))
                edges.Add(e);
        return (nodes, edges);
    }

    /// <summary>
    ///     The changes that put a reroute point on an edge (<see cref="EdgeSplitting.Split" />), or <c>null</c> (unknown edge, locked view).
    /// </summary>
    public (NodeChange[] Nodes, EdgeChange[] Edges, string KnotId)? Split(string edgeId, XYPosition at)
    {
        if (host.IsLocked || host.Edges.FindById(edgeId) is not { } edge) return null;
        var (knot, into, outOf) = EdgeSplitting.Split(edge, at, host.Nodes, host.Edges);
        return ([new NodeAddChange(knot)], [new EdgeReplaceChange(edge.Id, into), new EdgeAddChange(outOf)], knot.Id);
    }

    public static NodeChange[] Additions(IReadOnlyList<Node> nodes)
    {
        var changes = new NodeChange[nodes.Count];
        for (var i = 0; i < changes.Length; i++) changes[i] = new NodeAddChange(nodes[i]);
        return changes;
    }

    public static EdgeChange[] Additions(IReadOnlyList<Edge> edges)
    {
        var changes = new EdgeChange[edges.Count];
        for (var i = 0; i < changes.Length; i++) changes[i] = new EdgeAddChange(edges[i]);
        return changes;
    }

    /// <summary>The additions of <c>addEdges</c>: an edge whose id or connection already exists is skipped (<see cref="GraphQueries.AddEdge" />).</summary>
    public List<EdgeChange> AdditionsWithoutDuplicates(IEnumerable<Edge> edges)
    {
        var known = host.Edges;
        var add = new List<EdgeChange>();
        foreach (var edge in edges)
        {
            var next = GraphQueries.AddEdge(edge, known);
            if (ReferenceEquals(next, known)) continue;
            known = next;
            add.Add(new EdgeAddChange(next[^1]));
        }

        return add;
    }
}
