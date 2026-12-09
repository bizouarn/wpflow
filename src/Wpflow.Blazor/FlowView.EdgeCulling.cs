namespace Wpflow.Blazor;

/// <summary>
///     The edges that are off the view, remembered from one pass to the next. On a large graph almost every edge is off the view,
///     and looking at each of them at every step of a drag cost more than all the rest of the edge pass. As long as the view has
///     not travelled (<see cref="VirtualizationRule.NeedsRecheck" />) and the list of edges and the nodes at their ends are as they
///     were, such an edge is not looked at again.
/// </summary>
public partial class FlowView
{
    // By index in Edges: true = outside the display zone at the last complete pass, both nodes present. Only a complete pass
    // adds to it: an edge left out in between could be missing when the view comes back within reach of it.
    private bool[] _culled = [];
    private IReadOnlyList<Edge>? _culledFor; // the list of edges that mask was made for; null = none
    private (Rect View, double Zoom) _culledView; // the view of that complete pass
    private bool _culledStale = true; // something that this class does not follow may have changed
    private readonly HashSet<string> _movedNodes = new(); // changed by ApplyNodeChanges since the last pass
    private Dictionary<string, List<int>>? _edgesOfNode; // node id -> indexes in Edges
    private IReadOnlyList<Edge>? _edgesOfFor;

    /// <summary>
    ///     The nodes were replaced. With <paramref name="changes" />, only these nodes changed; without, anything may have
    ///     (parameters, a ViewModel that adjusts a value, a source that is pushed).
    /// </summary>
    private void NoteNodesChanged(IReadOnlyList<NodeChange>? changes)
    {
        if (changes == null)
        {
            _culledStale = true;
            _movedOnly = false;
            return;
        }

        foreach (var change in changes)
        {
            var id = change switch
            {
                NodePositionChange c => c.Id,
                NodeDimensionsChange c => c.Id,
                NodeResizeChange c => c.Id,
                NodeSelectChange c => c.Id,
                NodeInteractionChange c => c.Id,
                NodeRemoveChange c => c.Id,
                NodeReplaceChange c => c.Id,
                NodeAddChange c => c.Item.Id,
                _ => null // a kind of change this class does not know
            };
            if (id == null)
            {
                _culledStale = true;
                _movedOnly = false;
            }
            else _movedNodes.Add(id);
        }
    }

    /// <summary>The edges were replaced, or modified in place: what was remembered about them is worthless.</summary>
    private void NoteEdgesChanged()
    {
        _culledStale = true;
        _movedOnly = false; // see DrawnEdgeViews
        _edgesOfFor = null;
        _markerDefsFor = null; // an edge modified in place may use another marker
        _stackedFor = null; // or another place in the stacking order
    }

    /// <summary>
    ///     Can the edges that were off the view at the last complete pass be skipped? Not with a parent (moving it moves its
    ///     children, which are not in the changes), nor once the view has travelled, nor if the list of edges is not the same.
    /// </summary>
    private bool CanSkipCulled(Rect view) =>
        Virtualizes && !_culledStale && !_useAbs && ReferenceEquals(_culledFor, Edges) && _culled.Length == Edges.Count
        && !VirtualizationRule.NeedsRecheck(_culledView.View, _culledView.Zoom, view, Viewport.Zoom);

    /// <summary>The edges of the nodes that changed are looked at again.</summary>
    private void UncullEdgesOfMovedNodes()
    {
        if (_movedNodes.Count == 0) return;
        if (_edgesOfNode == null || !ReferenceEquals(_edgesOfFor, Edges))
        {
            _edgesOfNode = new Dictionary<string, List<int>>();
            for (var i = 0; i < Edges.Count; i++)
            {
                AddEdgeOf(Edges[i].Source, i);
                if (Edges[i].Target != Edges[i].Source) AddEdgeOf(Edges[i].Target, i);
            }

            _edgesOfFor = Edges;
        }

        foreach (var id in _movedNodes)
            if (_edgesOfNode.TryGetValue(id, out var indexes))
                foreach (var i in indexes)
                    _culled[i] = false;
        return;

        void AddEdgeOf(string node, int index)
        {
            if (!_edgesOfNode!.TryGetValue(node, out var list)) _edgesOfNode[node] = list = [];
            list.Add(index);
        }
    }

    /// <summary>Starts a pass: with what can be kept, the mask is brought up to date; otherwise it starts again from nothing.</summary>
    private void BeginCullingPass(bool reuse, bool tracked)
    {
        _culledStale = true; // until the pass has ended: an exception in the middle must not leave a mask that is no longer true
        if (!tracked) return;
        if (reuse) UncullEdgesOfMovedNodes();
        else if (_culled.Length != Edges.Count) _culled = new bool[Edges.Count];
        else Array.Clear(_culled);
    }

    /// <summary>
    ///     Empties <see cref="_movedNodes" />. After a change of every node (their first measurement) it would keep room for all of
    ///     them, and emptying it clears that room again at every step of a drag.
    /// </summary>
    private void ClearMovedNodes()
    {
        var large = _movedNodes.Count > 64;
        _movedNodes.Clear();
        if (large) _movedNodes.TrimExcess();
    }

    private void EndCullingPass(Rect view, bool reuse, bool tracked)
    {
        ClearMovedNodes();
        _culledFor = tracked ? Edges : null;
        if (!tracked) return;
        if (!reuse) _culledView = (view, Viewport.Zoom);
        _culledStale = false;
    }
}
