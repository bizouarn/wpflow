using Microsoft.JSInterop;

namespace Wpflow.Blazor;

/// <summary>
///     With virtualization, zooming out can bring thousands of elements into the view at once, and creating them in one render
///     freezes the page for seconds. A render only creates a batch of them; the others follow in the next renders, each one after
///     the browser has painted a frame: it handles the input there, and sends the measurements of the previous batch. A timer
///     alone does not wait for that, and the measurements of hundreds of nodes piled up into a single render.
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

    /// <summary>Beyond <see cref="NodeBatch" />, the nodes about to be drawn that were not drawn wait for a next render.</summary>
    private void KeepOneBatchOfNewNodes()
    {
        if (_renderNodes.Count <= NodeBatch || DrawsTheSameNodes()) return;
        int fresh = 0, kept = 0;
        for (var i = 0; i < _renderNodes.Count; i++)
        {
            var n = _renderNodes[i];
            if (!_renderedIds.Contains(n.Id))
            {
                if (fresh == NodeBatch)
                {
                    WaitForNextBatch();
                    continue;
                }

                fresh++;
            }

            _renderNodes[kept] = n;
            _renderIndex[kept++] = _renderIndex[i];
        }

        _renderNodes.RemoveRange(kept, _renderNodes.Count - kept);
        _renderIndex.RemoveRange(kept, _renderIndex.Count - kept);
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
