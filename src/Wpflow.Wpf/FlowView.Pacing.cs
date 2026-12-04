using System.Windows.Threading;
using Wpflow.Core;

namespace Wpflow.Wpf;

/// <summary>
///     With virtualization, zooming out can bring thousands of elements into the view at once, and creating them in one go freezes the
///     window for seconds. A pass only creates a batch of them; the others follow once the window has drawn and handled the input.
///     The elements closest to the center of the view come first (<see cref="NearestBatch" />).
/// </summary>
public partial class FlowView
{
    private const int NodeBatch = 100; // new nodes per pass
    internal const int EdgeBatch = 200; // new edges per pass

    /// <summary>A node without an element yet: as supplied, and with its absolute position.</summary>
    private readonly record struct NewNode(Node Raw, Node Absolute);

    private readonly List<NewNode> _newNodes = []; // those of the current pass
    private readonly NearestBatch _nearestNodes = new();
    private bool _batchQueued;

    /// <summary>Creates the elements of the nodes that <see cref="SyncHost" /> set aside during this pass, or a batch of them.</summary>
    private void CreateNewHosts()
    {
        var paced = _newNodes.Count > NodeBatch;
        if (paced)
        {
            _nearestNodes.Clear(_showRect.Center); // the zones surround the view evenly
            for (var i = 0; i < _newNodes.Count; i++) _nearestNodes.Add(i, Virtualization.AssumedRect(_newNodes[i].Absolute));
            _nearestNodes.Take(NodeBatch);
        }

        for (var i = 0; i < _newNodes.Count; i++)
        {
            if (paced && _nearestNodes.Leaves(i)) continue;
            var (raw, absolute) = _newNodes[i];
            UpdateHost(CreateHost(raw.Id), raw, absolute, PresenceOf(absolute));
        }

        if (paced) QueueNextBatch();
        _newNodes.Clear();
    }

    private void QueueNextBatch()
    {
        _checkedView = null; // not everything is drawn yet: every move of the view is looked at until it is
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
