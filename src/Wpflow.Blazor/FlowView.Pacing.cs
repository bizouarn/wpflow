namespace Wpflow.Blazor;

/// <summary>
///     With virtualization, zooming out can bring thousands of elements into the view at once, and creating them in one render
///     freezes the page for seconds. A render only creates a batch of them; the others follow in the next renders, between which
///     the browser paints and handles the input.
/// </summary>
public partial class FlowView
{
    private const int NodeBatch = 100; // new nodes per render
    private const int EdgeBatch = 200; // new edges per render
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
                await Task.Delay(BatchPause);
                // While the wheel zooms, nothing is created (see KeepsLayer): the batches resume once it stops.
                if (_batchPending && !_wheelZooming && !_disposed) await InvokeAsync(StateHasChanged);
            }
        }
        finally
        {
            _creating = false;
        }
    }
}
