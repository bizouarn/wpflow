using System.Windows;
using System.Windows.Input;
using Wpflow.Core;

namespace Wpflow.Wpf;

/// <summary>The nodes and edges removed by a deletion (<c>onDelete</c>).</summary>
public sealed class DeletedEventArgs(IReadOnlyList<Node> nodes, IReadOnlyList<Edge> edges) : EventArgs
{
    public IReadOnlyList<Node> Nodes { get; } = nodes;
    public IReadOnlyList<Edge> Edges { get; } = edges;
}

/// <summary>The selection after it changed (<c>onSelectionChange</c>).</summary>
public sealed class FlowSelectionEventArgs(IReadOnlyList<Node> nodes, IReadOnlyList<Edge> edges) : EventArgs
{
    public IReadOnlyList<Node> Nodes { get; } = nodes;
    public IReadOnlyList<Edge> Edges { get; } = edges;
}

// Events and settings that the Blazor view had on its own.
public partial class FlowView
{
    /// <summary>A deletion requested from the view (Delete key, <see cref="DeleteElements" />) has just taken place.</summary>
    public event EventHandler<DeletedEventArgs>? Deleted;

    /// <summary>The selection (nodes or edges) changed.</summary>
    public event EventHandler<FlowSelectionEventArgs>? SelectionChanged;

    /// <summary>Raised once, when all the nodes have been measured (see <see cref="NodesInitialized" />).</summary>
    public event EventHandler? NodesReady;

    public static readonly DependencyProperty DeletedCommandProperty = Notification<DeletedEventArgs>(nameof(DeletedCommand),
        (v, h) => v.Deleted += h, (v, h) => v.Deleted -= h);

    public static readonly DependencyProperty SelectionChangedCommandProperty = Notification<FlowSelectionEventArgs>(
        nameof(SelectionChangedCommand), (v, h) => v.SelectionChanged += h, (v, h) => v.SelectionChanged -= h);

    public static readonly DependencyProperty NodesReadyCommandProperty = Notification(nameof(NodesReadyCommand),
        (v, h) => v.NodesReady += h, (v, h) => v.NodesReady -= h);

    public ICommand? DeletedCommand
    {
        get => (ICommand?)GetValue(DeletedCommandProperty);
        set => SetValue(DeletedCommandProperty, value);
    }

    public ICommand? SelectionChangedCommand
    {
        get => (ICommand?)GetValue(SelectionChangedCommandProperty);
        set => SetValue(SelectionChangedCommandProperty, value);
    }

    public ICommand? NodesReadyCommand
    {
        get => (ICommand?)GetValue(NodesReadyCommandProperty);
        set => SetValue(NodesReadyCommandProperty, value);
    }

    public static readonly DependencyProperty AutoConnectProperty = DependencyProperty.Register(
        nameof(AutoConnect), typeof(bool), typeof(FlowView), new PropertyMetadata(true));

    /// <summary>
    ///     False: a mouse connection raises <see cref="ConnectRequested" /> without creating an edge; it is up to the application to
    ///     do it. The rest is still applied by the view, unlike <see cref="AutoApplyChanges" />.
    /// </summary>
    public bool AutoConnect
    {
        get => (bool)GetValue(AutoConnectProperty);
        set => SetValue(AutoConnectProperty, value);
    }

    public static readonly DependencyProperty HistoryEnabledProperty = DependencyProperty.Register(
        nameof(HistoryEnabled), typeof(bool), typeof(FlowView), new PropertyMetadata(true, (d, e) =>
        {
            if (!(bool)e.NewValue) ((FlowView)d).ClearHistory();
        }));

    /// <summary>Keeps an undo/redo history. Has no effect on <see cref="History" />, which is the ViewModel's.</summary>
    public bool HistoryEnabled
    {
        get => (bool)GetValue(HistoryEnabledProperty);
        set => SetValue(HistoryEnabledProperty, value);
    }

    public static readonly DependencyProperty HistoryLimitProperty = DependencyProperty.Register(
        nameof(HistoryLimit), typeof(int), typeof(FlowView),
        new PropertyMetadata(100, (d, e) => ((FlowView)d)._history.Limit = (int)e.NewValue));

    /// <summary>Number of states kept by the view's history.</summary>
    public int HistoryLimit
    {
        get => (int)GetValue(HistoryLimitProperty);
        set => SetValue(HistoryLimitProperty, value);
    }

    private readonly SelectionTracker _selectionTracker = new();
    private bool _nodesReadyRaised;

    private void RaiseSelectionChangedIfNeeded()
    {
        if (!_selectionTracker.Update(Nodes, Edges)) return;
        SelectionChanged?.Invoke(this,
            new FlowSelectionEventArgs(Nodes.Where(n => n.Selected).ToList(), Edges.Where(e => e.Selected).ToList()));
    }

    private void RaiseNodesReadyOnce()
    {
        if (_nodesReadyRaised) return;
        _nodesReadyRaised = true;
        NodesReady?.Invoke(this, EventArgs.Empty);
    }
}
