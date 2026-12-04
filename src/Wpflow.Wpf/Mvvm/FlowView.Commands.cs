using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using Wpflow.Core;

namespace Wpflow.Wpf;

// MVVM part of FlowView: commands (ICommand), bindable state (zoom, connection, history), controller and the ViewModel's history.
public partial class FlowView
{
    #region Commandes

    private static DependencyProperty CommandProperty(string name) =>
        DependencyProperty.Register(name, typeof(ICommand), typeof(FlowView), new PropertyMetadata(null));

    /// <summary>
    ///     When a connection is made between two handles. Parameter: the <see cref="Connection" />. If it is
    ///     set, <b>it replaces the creation of the edge</b> (the ViewModel adds its link); <c>CanExecute</c> false refuses the
    ///     connection — it is the validator on the ViewModel side. An edge reconnection is only subject to <c>CanExecute</c>.
    /// </summary>
    public static readonly DependencyProperty ConnectCommandProperty = CommandProperty(nameof(ConnectCommand));

    /// <summary>End of a node move. Parameter: the list of the moved elements (ViewModels or <see cref="Node" />). Notification: the position is already written.</summary>
    public static readonly DependencyProperty NodeDragStopCommandProperty = CommandProperty(nameof(NodeDragStopCommand));

    /// <summary>
    ///     Deletion (Delete) of nodes. Parameter: the list of the deleted elements (descendants included). If it is
    ///     set, <b>it replaces the automatic deletion</b> of the nodes and of their edges; <c>CanExecute</c> false cancels
    ///     the whole deletion.
    /// </summary>
    public static readonly DependencyProperty NodesDeleteCommandProperty = CommandProperty(nameof(NodesDeleteCommand));

    /// <summary>Deletion of selected edges. Parameter: the list of the edges; replaces the automatic deletion of these edges.</summary>
    public static readonly DependencyProperty EdgesDeleteCommandProperty = CommandProperty(nameof(EdgesDeleteCommand));

    /// <summary>Drop on the surface. Parameter: a <see cref="FlowDropEventArgs" />.</summary>
    public static readonly DependencyProperty DropCommandProperty = CommandProperty(nameof(DropCommand));

    /// <summary>Click (without movement) on a node. Parameter: the element (ViewModel or <see cref="Node" />).</summary>
    public static readonly DependencyProperty NodeClickCommandProperty = CommandProperty(nameof(NodeClickCommand));

    /// <summary>Click on an edge. Parameter: the element (ViewModel or <see cref="Edge" />).</summary>
    public static readonly DependencyProperty EdgeClickCommandProperty = CommandProperty(nameof(EdgeClickCommand));

    /// <summary>Click on the background. Parameter: the position in flow coordinates (<see cref="XYPosition" />).</summary>
    public static readonly DependencyProperty PaneClickCommandProperty = CommandProperty(nameof(PaneClickCommand));

    public ICommand? ConnectCommand
    {
        get => (ICommand?)GetValue(ConnectCommandProperty);
        set => SetValue(ConnectCommandProperty, value);
    }

    public ICommand? NodeDragStopCommand
    {
        get => (ICommand?)GetValue(NodeDragStopCommandProperty);
        set => SetValue(NodeDragStopCommandProperty, value);
    }

    public ICommand? NodesDeleteCommand
    {
        get => (ICommand?)GetValue(NodesDeleteCommandProperty);
        set => SetValue(NodesDeleteCommandProperty, value);
    }

    public ICommand? EdgesDeleteCommand
    {
        get => (ICommand?)GetValue(EdgesDeleteCommandProperty);
        set => SetValue(EdgesDeleteCommandProperty, value);
    }

    public ICommand? DropCommand
    {
        get => (ICommand?)GetValue(DropCommandProperty);
        set => SetValue(DropCommandProperty, value);
    }

    public ICommand? NodeClickCommand
    {
        get => (ICommand?)GetValue(NodeClickCommandProperty);
        set => SetValue(NodeClickCommandProperty, value);
    }

    public ICommand? EdgeClickCommand
    {
        get => (ICommand?)GetValue(EdgeClickCommandProperty);
        set => SetValue(EdgeClickCommandProperty, value);
    }

    public ICommand? PaneClickCommand
    {
        get => (ICommand?)GetValue(PaneClickCommandProperty);
        set => SetValue(PaneClickCommandProperty, value);
    }

    /// <summary>Executes the command if it exists and accepts it; returns <c>true</c> if it was executed.</summary>
    private static bool Run(ICommand? command, object? parameter)
    {
        if (command == null || !command.CanExecute(parameter)) return false;
        command.Execute(parameter);
        return true;
    }

    private IReadOnlyList<object> ElementsOfNodes(IEnumerable<string> ids) =>
        ids.Select(NodeElement).Where(e => e != null).ToList();

    private IReadOnlyList<object> ElementsOfEdges(IEnumerable<string> ids) =>
        ids.Select(EdgeElement).Where(e => e != null).ToList();

    #endregion

    #region Validation

    /// <summary>Validation of a connection (<c>isValidConnection</c>); returning <c>false</c> refuses it. Can be bound to a property of the ViewModel.</summary>
    public static readonly DependencyProperty IsValidConnectionProperty = DependencyProperty.Register(
        nameof(IsValidConnection), typeof(Func<Connection, bool>), typeof(FlowView), new PropertyMetadata(null));

    public Func<Connection, bool>? IsValidConnection
    {
        get => (Func<Connection, bool>?)GetValue(IsValidConnectionProperty);
        set => SetValue(IsValidConnectionProperty, value);
    }

    /// <summary>
    ///     Asynchronous validation of a connection (server call, database...), consulted after the synchronous checks
    ///     (duplicate, <see cref="IsValidConnection" />, validators of the handles) and only for a connection that passed them.
    ///     While the wire hovers a handle the validation runs in the background (the handle is
    ///     <see cref="HandleConnectionStatus.Pending" />); the token is canceled when the wire leaves the handle or the gesture
    ///     ends. On release, the view waits for the result. A validator that throws refuses the connection.
    /// </summary>
    public static readonly DependencyProperty IsValidConnectionAsyncProperty = DependencyProperty.Register(
        nameof(IsValidConnectionAsync), typeof(Func<Connection, CancellationToken, Task<bool>>), typeof(FlowView), new PropertyMetadata(null));

    public Func<Connection, CancellationToken, Task<bool>>? IsValidConnectionAsync
    {
        get => (Func<Connection, CancellationToken, Task<bool>>?)GetValue(IsValidConnectionAsyncProperty);
        set => SetValue(IsValidConnectionAsyncProperty, value);
    }

    #endregion

    #region Bindable state

    private static readonly DependencyPropertyKey IsConnectingKey = DependencyProperty.RegisterReadOnly(
        nameof(IsConnecting), typeof(bool), typeof(FlowView), new PropertyMetadata(false));

    private static readonly DependencyPropertyKey CanUndoKey = DependencyProperty.RegisterReadOnly(
        nameof(CanUndo), typeof(bool), typeof(FlowView), new PropertyMetadata(false));

    private static readonly DependencyPropertyKey CanRedoKey = DependencyProperty.RegisterReadOnly(
        nameof(CanRedo), typeof(bool), typeof(FlowView), new PropertyMetadata(false));

    /// <summary>A connection is being drawn.</summary>
    public static readonly DependencyProperty IsConnectingProperty = IsConnectingKey.DependencyProperty;

    public static readonly DependencyProperty CanUndoProperty = CanUndoKey.DependencyProperty;
    public static readonly DependencyProperty CanRedoProperty = CanRedoKey.DependencyProperty;

    /// <summary>Zoom level (read and write, <c>TwoWay</c> by default); when written, it zooms while keeping the center of the view.</summary>
    public static readonly DependencyProperty ZoomProperty = DependencyProperty.Register(
        nameof(Zoom), typeof(double), typeof(FlowView),
        new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (d, e) => ((FlowView)d).OnZoomAssigned((double)e.NewValue)));

    public bool IsConnecting => (bool)GetValue(IsConnectingProperty);
    public bool CanUndo => (bool)GetValue(CanUndoProperty);
    public bool CanRedo => (bool)GetValue(CanRedoProperty);

    public double Zoom
    {
        get => (double)GetValue(ZoomProperty);
        set => SetValue(ZoomProperty, value);
    }

    private bool _syncingZoom;

    private void OnZoomAssigned(double zoom)
    {
        if (_syncingZoom || zoom <= 0 || double.IsNaN(zoom)) return;
        var center = new XYPosition(ActualWidth / 2, ActualHeight / 2);
        Viewport = ViewportMath.ZoomAt(Viewport, center, zoom, MinZoom, MaxZoom);
        SyncZoom(); // the requested value may have been brought back into [MinZoom, MaxZoom]
    }

    /// <summary>Aligns the <see cref="Zoom" /> property on the actual viewport.</summary>
    private void SyncZoom()
    {
        if (Math.Abs(Zoom - Viewport.Zoom) < 1e-9) return;
        _syncingZoom = true;
        try
        {
            SetCurrentValue(ZoomProperty, Viewport.Zoom);
        }
        finally
        {
            _syncingZoom = false;
        }
    }

    private void SetConnecting(bool value)
    {
        if (IsConnecting != value) SetValue(IsConnectingKey, value);
    }

    /// <summary>Recomputes <see cref="CanUndo" /> / <see cref="CanRedo" /> (own history or the ViewModel's one).</summary>
    private void UpdateHistoryState()
    {
        var (undo, redo) = History is { } h ? (h.CanUndo, h.CanRedo) : (_history.CanUndo, _history.CanRedo);
        if (CanUndo != undo) SetValue(CanUndoKey, undo);
        if (CanRedo != redo) SetValue(CanRedoKey, redo);
        CommandManager.InvalidateRequerySuggested();
    }

    #endregion

    #region Controller and the ViewModel's history

    /// <summary>
    ///     What the ViewModel can do on the view (zoom, fitting, selection, undo…) without knowing it:
    ///     <c>Controller="{Binding Flow, Mode=OneWayToSource}"</c> with an <c>IFlowController Flow</c> property in the ViewModel.
    /// </summary>
    public static readonly DependencyProperty ControllerProperty = DependencyProperty.Register(
        nameof(Controller), typeof(IFlowController), typeof(FlowView),
        new PropertyMetadata(null, (d, e) =>
        {
            // A OneWayToSource binding resets the value to null when it is installed: we republish the controller, which it then pushes to the ViewModel.
            if (e.NewValue == null) ((FlowView)d).SetCurrentValue(ControllerProperty, new FlowController((FlowView)d));
        }));

    public IFlowController? Controller
    {
        get => (IFlowController?)GetValue(ControllerProperty);
        set => SetValue(ControllerProperty, value);
    }

    /// <summary>The ViewModel's history: replaces the view's one (see <see cref="IFlowHistory" />).</summary>
    public static readonly DependencyProperty HistoryProperty = DependencyProperty.Register(
        nameof(History), typeof(IFlowHistory), typeof(FlowView),
        new PropertyMetadata(null, (d, e) => ((FlowView)d).OnHistoryChanged((IFlowHistory?)e.OldValue, (IFlowHistory?)e.NewValue)));

    public IFlowHistory? History
    {
        get => (IFlowHistory?)GetValue(HistoryProperty);
        set => SetValue(HistoryProperty, value);
    }

    private void OnHistoryChanged(IFlowHistory? old, IFlowHistory? current)
    {
        // Weak subscription: the ViewModel's history often lives longer than the view.
        if (old is INotifyPropertyChanged o) PropertyChangedEventManager.RemoveHandler(o, OnHistoryPropertyChanged, string.Empty);
        if (current is INotifyPropertyChanged c) PropertyChangedEventManager.AddHandler(c, OnHistoryPropertyChanged, string.Empty);
        UpdateHistoryState();
    }

    private void OnHistoryPropertyChanged(object? sender, PropertyChangedEventArgs e) => UpdateHistoryState();

    #endregion

    #region Routed commands and controller actions

    private void InitCommands()
    {
        SetCurrentValue(ControllerProperty, new FlowController(this));

        Bind(FlowCommands.FitView, FitView);
        Bind(FlowCommands.ZoomIn, ZoomIn, () => Zoom < MaxZoom);
        Bind(FlowCommands.ZoomOut, ZoomOut, () => Zoom > MinZoom);
        Bind(FlowCommands.Undo, Undo, () => CanUndo);
        Bind(FlowCommands.Redo, Redo, () => CanRedo);
        Bind(FlowCommands.SelectAll, SelectAll, () => Nodes.Count + Edges.Count > 0);
        Bind(FlowCommands.ClearSelection, ClearSelection, () => Nodes.Any(n => n.Selected) || Edges.Any(e => e.Selected));
        Bind(FlowCommands.DeleteSelection, DeleteSelection, () => !IsLocked && (Nodes.Any(n => n.Selected) || Edges.Any(e => e.Selected)));
        Bind(FlowCommands.ToggleLock, () => IsLocked = !IsLocked);
        Bind(FlowCommands.Copy, () => Copy(), () => Nodes.Any(n => n.Selected));
        Bind(FlowCommands.Cut, () => Cut(), () => !IsLocked && Nodes.Any(n => n.Selected));
        Bind(FlowCommands.Paste, () => Paste(), () => CanPaste);
        return;

        void Bind(ICommand command, Action execute, Func<bool>? canExecute = null) =>
            CommandBindings.Add(new CommandBinding(command, (_, e) =>
            {
                execute();
                e.Handled = true;
            }, (_, e) =>
            {
                e.CanExecute = canExecute?.Invoke() ?? true;
                e.Handled = true;
            }));
    }

    /// <summary>Selects all the nodes and all the edges.</summary>
    public void SelectAll() => Select(Nodes.Select(n => n.Id), Edges.Select(x => x.Id), false);

    /// <summary>Deselects everything.</summary>
    public void ClearSelection() => Select([], [], false);

    internal bool CenterOn(string nodeId)
    {
        FlushSources();
        if (!_nodeIndex.TryGetValue(nodeId, out var node) || node.Rect is not { } rect || ActualWidth <= 0) return false;
        var zoom = Viewport.Zoom;
        Viewport = new Viewport(ActualWidth / 2 - (rect.X + rect.Width / 2) * zoom,
            ActualHeight / 2 - (rect.Y + rect.Height / 2) * zoom, zoom);
        return true;
    }

    #endregion
}
