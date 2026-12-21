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

    /// <summary>
    ///     Keeps an undo/redo history (Ctrl+Z, Ctrl+Y). Has no effect on <see cref="History" />, which is the ViewModel's.
    ///     True by default; false by default with <see cref="NodesSource" /> or <see cref="EdgesSource" />: an undo writes into the
    ///     ViewModels, so a view bound to them only does it when the application asks for it (a value set locally, by a style or a
    ///     binding). The same goes for <see cref="DeleteKeyEnabled" /> and <see cref="ClipboardShortcutsEnabled" />.
    /// </summary>
    public bool HistoryEnabled
    {
        get => (bool)GetValue(HistoryEnabledProperty);
        set => SetValue(HistoryEnabledProperty, value);
    }

    public static readonly DependencyProperty DeleteKeyEnabledProperty = DependencyProperty.Register(
        nameof(DeleteKeyEnabled), typeof(bool), typeof(FlowView), new PropertyMetadata(true));

    /// <summary>
    ///     The keys of <see cref="DeleteKeys" /> delete the selection. True by default; false by default with
    ///     <see cref="NodesSource" /> or <see cref="EdgesSource" /> (deleting removes ViewModels; see <see cref="HistoryEnabled" />).
    ///     <see cref="FlowCommands.DeleteSelection" /> and <see cref="IFlowController.DeleteSelection" /> still work.
    /// </summary>
    public bool DeleteKeyEnabled
    {
        get => (bool)GetValue(DeleteKeyEnabledProperty);
        set => SetValue(DeleteKeyEnabledProperty, value);
    }

    public static readonly DependencyProperty ClipboardShortcutsEnabledProperty = DependencyProperty.Register(
        nameof(ClipboardShortcutsEnabled), typeof(bool), typeof(FlowView),
        new PropertyMetadata(true));

    /// <summary>
    ///     Ctrl+C, Ctrl+X and Ctrl+V copy, cut and paste the selection. True by default; false by default with
    ///     <see cref="NodesSource" /> or <see cref="EdgesSource" /> (cutting and pasting remove and add ViewModels). The methods
    ///     <see cref="Copy" />, <see cref="Cut" />, <see cref="Paste" /> and the <see cref="FlowCommands" /> still work.
    /// </summary>
    public bool ClipboardShortcutsEnabled
    {
        get => (bool)GetValue(ClipboardShortcutsEnabledProperty);
        set => SetValue(ClipboardShortcutsEnabledProperty, value);
    }

    public static readonly DependencyProperty HistoryLimitProperty = DependencyProperty.Register(
        nameof(HistoryLimit), typeof(int), typeof(FlowView),
        new PropertyMetadata(100, (d, e) => ((FlowView)d)._editor.History.Limit = (int)e.NewValue));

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
            new FlowSelectionEventArgs(Nodes.SelectedItems(), Edges.SelectedItems()));
    }

    private void RaiseNodesReadyOnce()
    {
        if (_nodesReadyRaised) return;
        _nodesReadyRaised = true;
        NodesReady?.Invoke(this, EventArgs.Empty);
    }
}
