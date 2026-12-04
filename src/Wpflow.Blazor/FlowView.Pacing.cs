using Microsoft.JSInterop;

namespace Wpflow.Blazor;

/// <summary>
///     With virtualization, zooming out can bring thousands of elements into the view at once, and creating them in one render
///     freezes the page for seconds. A render only creates a batch of them; the others follow in the next renders, each one after
///     the browser has painted a frame: it handles the input there, and sends the measurements of the previous batch. A timer
///     alone does not wait for that, and the measurements of hundreds of nodes piled up into a single render. The elements closest
///     to the center of the view come first (<see cref="NearestBatch" />).
/// </summary>
public partial class FlowView
{
    private const int NodeBatch = 50; // new nodes per render
    private const int EdgeBatch = 100; // new edges per render
    private static readonly TimeSpan BatchPause = TimeSpan.FromMilliseconds(16);

    private bool _batchPending; // the last render of the layer left elements to create
    private bool _pacingEdges; // new edges may have to wait: looking for them is only worth it when many can appear
    private bool _creating; // the loop that renders the next batches is running
    private bool _disposed;
    private readonly NearestBatch _nearest = new();

    /// <summary>Beyond <see cref="NodeBatch" />, the nodes about to be drawn that were not drawn wait for a next render.</summary>
    private void KeepOneBatchOfNewNodes()
    {
        if (_renderNodes.Count <= NodeBatch || DrawsTheSameNodes()) return;
        _nearest.Clear(VisibleRect().Center);
        for (var i = 0; i < _renderNodes.Count; i++)
        {
            var n = _renderNodes[i];
            // A held node still has its element: displaying it again costs too little to wait.
            if (!_renderedIds.Contains(n.Id) && !_held.Contains(n.Id)) _nearest.Add(i,Virtualization.AssumedRect(n, _useAbs ? AbsolutePosition(n.Id) : null));
        }

        _nearest.Take(NodeBatch);
        if (!_nearest.LeavesSome) return;
        WaitForNextBatch();
        var kept = 0;
        for (var i = 0; i < _renderNodes.Count; i++)
        {
            if (_nearest.Leaves(i)) continue;
            _renderNodes[kept] = _renderNodes[i]; // still in the order of Nodes
            _renderIndex[kept++] = _renderIndex[i];
        }

        _renderNodes.RemoveRange(kept, _renderNodes.Count - kept);
        _renderIndex.RemoveRange(kept, _renderIndex.Count - kept);
    }

    /// <summary>
    ///     The new edges of this render, of which only the <see cref="EdgeBatch" /> closest to the center of the view are created.
    /// </summary>
    private void ChooseNewEdges(IReadOnlyList<Edge> ordered, (Rect Show, Rect Keep) zones, bool reuse)
    {
        _nearest.Clear(VisibleRect().Center);
        for (var i = 0; i < ordered.Count; i++)
        {
            var e = ordered[i];
            if (e.Hidden || (reuse && _culled[i]) || _drawnContexts.ContainsKey(e.Id)
                || !_absNodes.ContainsKey(e.Source) || !_absNodes.ContainsKey(e.Target)) continue;
            Rect source = ViewRect(e.Source), target = ViewRect(e.Target);
            if (VirtualizationRule.OfEdge(source, target, zones.Show, zones.Keep) == VirtualizationRule.Presence.Shown)
                _nearest.Add(i, Rect.Union(source, target));
        }

        if (_nearest.TakeAllIfNoMoreThan(EdgeBatch)) return;
        for (var places = EdgeBatch; places > 0 && _nearest.TryTakeNext(out var i);)
            // An edge without ends (a handle that does not exist) takes no place.
            if (EdgeEndpoints.Resolve(ordered[i], _absoluteLookup!, _handleLookup!, Position.Bottom, Position.Top) != null)
                places--;

        if (_nearest.LeavesSome) WaitForNextBatch();
    }

    private void WaitForNextBatch()
    {
        _batchPending = true;
        _checkedView = null; // not everything to display is drawn
    }

    private async Task CreateRemainingBatches()
    {
        _creating = true;
        try
        {
            while (_batchPending && !_disposed)
            {
                var layer = _layerRevision;
                await Task.Delay(BatchPause);
                await WaitForFrame();
                // A render that redid the layer meanwhile (the measurements of the previous batch) already created a batch.
                // While the wheel zooms, nothing is created (see KeepsLayer): the batches resume once it stops.
                if (_batchPending && layer == _layerRevision && !_wheelZooming && !_disposed) await InvokeAsync(StateHasChanged);
            }
        }
        finally
        {
            _creating = false;
        }
    }

    /// <summary>Waits until the browser has painted what was just rendered, and run what it does with a frame (measurements).</summary>
    private async Task WaitForFrame()
    {
        if (!_attached || _module == null || _disposed) return;
        try
        {
            await _module.InvokeVoidAsync("nextFrame");
        }
        catch (Exception e) when (e is JSDisconnectedException or ObjectDisposedException or OperationCanceledException)
        {
            // The page or the circuit is going away: nothing to wait for.
        }
    }
}
