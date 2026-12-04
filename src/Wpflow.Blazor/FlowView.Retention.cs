namespace Wpflow.Blazor;

/// <summary>
///     With virtualization, a node that is no longer displayed keeps its element for a while, out of the layout
///     (<c>display: none</c>, class <c>wf-held</c>), so that coming back to it creates no component, no element and no
///     measurement (<see cref="RetentionPool{T}" />, as in the WPF view). Not the edges. The size of the pool is
///     <see cref="RetentionLimit" />.
/// </summary>
public partial class FlowView
{
    // Held elements weigh on the page: fewer than in WPF.
    private const int DefaultRetentionLimit = 500;

    private readonly RetentionPool<string> _held = new(DefaultRetentionLimit);
    private readonly List<string> _drawnBefore = [];
    private bool _drawnVirtualized; // was the last change of the displayed set made with virtualization?
    private readonly List<string> _toMeasure = []; // back without a size: the application replaced their records meanwhile

    // What has an element: the nodes to display and those that are held, by position in Nodes.
    private readonly List<Node> _elementNodes = [];
    private readonly List<int> _elementIndex = [];
    private readonly List<bool> _elementHeld = [];
    private (int Rendered, int Count) _elementsFor = (-1, -1);

    private void ApplyRetentionLimit()
    {
        if (_held.Capacity == RetentionLimit) return;
        _held.Capacity = RetentionLimit;
        var removed = false;
        while (_held.TakeExcess() != null) removed = true;
        if (!removed) return;
        _elementsFor = (-1, -1);
        _renderedVersion++; // the elements that go are no longer observed (see OnAfterRenderAsync)
        _forceLayer = true;
    }

    /// <summary>The set of displayed nodes changed: those that left it are held, those that came back are no longer.</summary>
    private void HoldNodesThatLeft()
    {
        // What was drawn without virtualization (everything, before the size of the view is known) did not leave the view.
        var virtualized = _drawnVirtualized;
        _drawnVirtualized = Virtualizes;
        if (!Virtualizes)
        {
            while (_held.TakeOldest() != null) { }

            return;
        }

        if (!virtualized) return;
        foreach (var id in _renderedOrder)
            if (_held.Take(id) != null && _nodeIndex.TryGetValue(id, out var back) && back.Width == null)
                _toMeasure.Add(id);
        foreach (var id in _drawnBefore)
            // A node that was removed or hidden did not leave the view: its element goes.
            if (!_renderedIds.Contains(id) && _nodeIndex.TryGetValue(id, out var left) && !left.Hidden)
                _held.Add(id, id);
    }

    /// <summary>
    ///     The nodes that have an element, in the order of <see cref="Nodes" />, and which of them are held (<c>null</c>: none).
    /// </summary>
    private (List<Node> Nodes, List<int> Index, List<bool>? Held) ElementNodes()
    {
        if (_held.Count == 0) return (_renderNodes, _renderIndex, null);
        // A drag step has the same ones in the same places: only the records are read again, without hashing every id.
        var same = _elementsFor == (_renderedVersion, Nodes.Count);
        for (var i = 0; same && i < _elementIndex.Count; i++)
        {
            var n = Nodes[_elementIndex[i]];
            same = n.Id == _elementNodes[i].Id && !n.Hidden;
            _elementNodes[i] = n;
        }

        if (same) return (_elementNodes, _elementIndex, _elementHeld);
        _elementNodes.Clear();
        _elementIndex.Clear();
        _elementHeld.Clear();
        var next = 0; // in _renderNodes, which is in the same order
        for (var i = 0; i < Nodes.Count; i++)
        {
            var n = Nodes[i];
            var held = next >= _renderIndex.Count || _renderIndex[next] != i;
            if (!held)
            {
                next++;
            }
            else if (!_held.Contains(n.Id))
            {
                continue;
            }
            else if (n.Hidden)
            {
                _held.Take(n.Id);
                continue;
            }

            _elementNodes.Add(n);
            _elementIndex.Add(i);
            _elementHeld.Add(held);
        }

        _elementsFor = (_renderedVersion, Nodes.Count);
        return (_elementNodes, _elementIndex, _elementHeld);
    }
}
