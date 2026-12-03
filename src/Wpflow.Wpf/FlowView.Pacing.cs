using System.Windows.Threading;

namespace Wpflow.Wpf;

/// <summary>
///     With virtualization, zooming out can bring thousands of elements into the view at once, and creating them in one go freezes the
///     window for seconds. A pass only creates a batch of them; the others follow once the window has drawn and handled the input.
/// </summary>
public partial class FlowView
{
    private const int NodeBatch = 100; // new nodes per pass
    internal const int EdgeBatch = 200; // new edges per pass

    private int _nodesToCreate; // what is left of the batch of the current pass
    private bool _batchQueued;

    private void QueueNextBatch()
    {
        if (_batchQueued) return;
        _batchQueued = true;
        // Background: below the layout, the rendering, the measurements (Loaded) and the input.
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(CreateNextBatch));
    }

    private void CreateNextBatch()
    {
        _batchQueued = false;
        if (_virtualized) UpdateVirtualization();
    }
}
