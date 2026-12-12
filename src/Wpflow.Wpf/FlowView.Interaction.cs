using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Wpflow.Core;

namespace Wpflow.Wpf;

/// <summary>A connection gesture starts (the wire leaves a handle): <see cref="FlowView.ConnectStarted" />.</summary>
public sealed class ConnectStartEventArgs(string nodeId, string? handleId, HandleType handleType, bool isReconnection) : EventArgs
{
    public string NodeId { get; } = nodeId;
    public string? HandleId { get; } = handleId;
    public HandleType HandleType { get; } = handleType;

    /// <summary>True when the end of an existing edge is caught (reconnection) rather than a new wire.</summary>
    public bool IsReconnection { get; } = isReconnection;

    /// <summary>The ViewModel of the node the wire leaves (with <c>NodesSource</c>), else <c>null</c>.</summary>
    public object? Model { get; init; }

    /// <summary>The port the wire leaves (<see cref="FlowPorts" />), else <c>null</c>: the pending connection of Nodify.</summary>
    public object? Port { get; init; }
}

/// <summary>
///     The wire is released: <see cref="FlowView.ConnectEnded" />. <see cref="Connection" /> is filled in if a connection
///     was made; otherwise (released in the void, on a refused handle…) <see cref="IsValid" /> is false and
///     <see cref="Position" /> says where — this is what makes it possible to "create a node by releasing the wire in the void".
/// </summary>
public sealed class ConnectEndEventArgs(XYPosition position, string fromNodeId, string? fromHandleId, HandleType fromHandleType,
    string? toNodeId, string? toHandleId, Connection? connection) : EventArgs
{
    /// <summary>Release position, in flow coordinates.</summary>
    public XYPosition Position { get; } = position;

    public string FromNodeId { get; } = fromNodeId;
    public string? FromHandleId { get; } = fromHandleId;
    public HandleType FromHandleType { get; } = fromHandleType;

    /// <summary>The ViewModel of the node the wire left (with <c>NodesSource</c>), else <c>null</c>.</summary>
    public object? FromModel { get; init; }

    /// <summary>The port the wire left, else <c>null</c>; with a connection, also <see cref="Connection.SourcePort" /> or <see cref="Connection.TargetPort" />.</summary>
    public object? FromPort { get; init; }

    /// <summary>Node of the closest accepted handle, or <c>null</c> if the wire fell in the void.</summary>
    public string? ToNodeId { get; } = toNodeId;

    public string? ToHandleId { get; } = toHandleId;
    public Connection? Connection { get; } = connection;
    public bool IsValid => Connection != null;
}

public enum FlowElementKind
{
    Node,
    Edge,
    Pane
}

/// <summary>Double-click or right click on a node, an edge or the background.</summary>
public sealed class ElementEventArgs(FlowElementKind kind, string? id, object? element, XYPosition position) : EventArgs
{
    public FlowElementKind Kind { get; } = kind;

    /// <summary>Id of the node or the edge; <c>null</c> for the background.</summary>
    public string? Id { get; } = id;

    /// <summary>The ViewModel (with a source) or the <see cref="Node" /> / <see cref="Edge" />; <c>null</c> for the background.</summary>
    public object? Element { get; } = element;

    /// <summary>Position of the click in flow coordinates.</summary>
    public XYPosition Position { get; } = position;

    /// <summary>
    ///     The WPF element actually pressed (for example the <c>TextBlock</c> of a column). Filled in for the click, the
    ///     double-click and the context menu; <c>null</c> on hover.
    /// </summary>
    public DependencyObject? OriginalSource { get; init; }

    /// <summary>
    ///     The <see cref="FlowView.TargetDataProperty" /> value closest to <see cref="OriginalSource" />, searched on
    ///     it and its parents up to the <see cref="FlowView" />: it tells which part of a node was targeted.
    ///     <c>null</c> without a mark, and on hover.
    /// </summary>
    public object? TargetData { get; init; }
}

// Global interaction options, connection events, double-click, context menu and auto-scrolling.
public partial class FlowView
{
    #region Options globales

    /// <summary>Nodes can be moved (in addition to <see cref="Node.Draggable" />).</summary>
    public static readonly DependencyProperty NodesDraggableProperty = DependencyProperty.Register(
        nameof(NodesDraggable), typeof(bool), typeof(FlowView), new PropertyMetadata(true));

    /// <summary>A connection can be started or ended on the handles (in addition to <see cref="Node.Connectable" />).</summary>
    public static readonly DependencyProperty NodesConnectableProperty = DependencyProperty.Register(
        nameof(NodesConnectable), typeof(bool), typeof(FlowView), new PropertyMetadata(true));

    /// <summary>Nodes and edges can be selected (in addition to <see cref="Node.Selectable" />).</summary>
    public static readonly DependencyProperty ElementsSelectableProperty = DependencyProperty.Register(
        nameof(ElementsSelectable), typeof(bool), typeof(FlowView), new PropertyMetadata(true));

    /// <summary>The ends of an edge can be caught to reconnect it.</summary>
    public static readonly DependencyProperty EdgesReconnectableProperty = DependencyProperty.Register(
        nameof(EdgesReconnectable), typeof(bool), typeof(FlowView), new PropertyMetadata(true));

    public bool NodesDraggable
    {
        get => (bool)GetValue(NodesDraggableProperty);
        set => SetValue(NodesDraggableProperty, value);
    }

    public bool NodesConnectable
    {
        get => (bool)GetValue(NodesConnectableProperty);
        set => SetValue(NodesConnectableProperty, value);
    }

    public bool ElementsSelectable
    {
        get => (bool)GetValue(ElementsSelectableProperty);
        set => SetValue(ElementsSelectableProperty, value);
    }

    public bool EdgesReconnectable
    {
        get => (bool)GetValue(EdgesReconnectableProperty);
        set => SetValue(EdgesReconnectableProperty, value);
    }

    #endregion

    #region Auto-scrolling

    /// <summary>The view scrolls when approaching an edge while moving nodes.</summary>
    public static readonly DependencyProperty AutoPanOnNodeDragProperty = DependencyProperty.Register(
        nameof(AutoPanOnNodeDrag), typeof(bool), typeof(FlowView), new PropertyMetadata(true));

    /// <summary>The view scrolls when approaching an edge while dragging a connection.</summary>
    public static readonly DependencyProperty AutoPanOnConnectProperty = DependencyProperty.Register(
        nameof(AutoPanOnConnect), typeof(bool), typeof(FlowView), new PropertyMetadata(true));

    /// <summary>The view scrolls when approaching an edge while drawing a selection rectangle.</summary>
    public static readonly DependencyProperty AutoPanOnSelectionProperty = DependencyProperty.Register(
        nameof(AutoPanOnSelection), typeof(bool), typeof(FlowView), new PropertyMetadata(true));

    /// <summary>Maximum scroll speed, in pixels per frame (≈ 16 ms); 15 as in React Flow.</summary>
    public static readonly DependencyProperty AutoPanSpeedProperty = DependencyProperty.Register(
        nameof(AutoPanSpeed), typeof(double), typeof(FlowView), new PropertyMetadata(15.0));

    public bool AutoPanOnNodeDrag
    {
        get => (bool)GetValue(AutoPanOnNodeDragProperty);
        set => SetValue(AutoPanOnNodeDragProperty, value);
    }

    public bool AutoPanOnConnect
    {
        get => (bool)GetValue(AutoPanOnConnectProperty);
        set => SetValue(AutoPanOnConnectProperty, value);
    }

    public bool AutoPanOnSelection
    {
        get => (bool)GetValue(AutoPanOnSelectionProperty);
        set => SetValue(AutoPanOnSelectionProperty, value);
    }

    public double AutoPanSpeed
    {
        get => (double)GetValue(AutoPanSpeedProperty);
        set => SetValue(AutoPanSpeedProperty, value);
    }

    private DispatcherTimer? _autoPanTimer;
    private XYPosition _mouseStartFlow; // flow position of the pressed button: the gestures (move, box) are independent of the automatic scrolling

    private void StartAutoPanIfEnabled()
    {
        var enabled = _mode switch
        {
            Mode.DragNodes => AutoPanOnNodeDrag,
            Mode.Connect => AutoPanOnConnect,
            Mode.Select => AutoPanOnSelection,
            _ => false
        };
        if (!enabled) return;
        _autoPanTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Input, (_, _) => AutoPanTick(), Dispatcher);
        _autoPanTimer.Start();
    }

    private void StopAutoPan() => _autoPanTimer?.Stop();

    private void AutoPanTick()
    {
        if (_mode is not (Mode.DragNodes or Mode.Connect or Mode.Select) || !IsMouseCaptured)
        {
            StopAutoPan();
            return;
        }

        var pos = Mouse.GetPosition(this);
        var (dx, dy) = AutoPan.Delta(pos.X, pos.Y, ActualWidth, ActualHeight, AutoPanSpeed);
        if (dx == 0 && dy == 0) return;
        var before = Viewport;
        Viewport = new Viewport(before.X + dx, before.Y + dy, before.Zoom);
        if (Viewport == before) return; // TranslateExtent reached

        // The cursor did not move but the content did: the gesture is recomputed for the new background position.
        switch (_mode)
        {
            case Mode.DragNodes:
                UpdateDrag(pos);
                break;
            case Mode.Connect:
                UpdateConnectionLine(ScreenToFlow(pos));
                break;
            case Mode.Select:
                UpdateSelectionBox(pos);
                break;
        }
    }

    #endregion

    #region Connection events and commands

    /// <summary>A wire is dragged from a handle.</summary>
    public event EventHandler<ConnectStartEventArgs>? ConnectStarted;

    /// <summary>The wire is released: on a handle (connection made or refused) or in the void.</summary>
    public event EventHandler<ConnectEndEventArgs>? ConnectEnded;

    /// <summary>Start of a wire. Parameter: <see cref="ConnectStartEventArgs" />.</summary>
    public static readonly DependencyProperty ConnectStartCommandProperty = CommandProperty(nameof(ConnectStartCommand));

    /// <summary>End of a wire, whether it succeeded or not. Parameter: <see cref="ConnectEndEventArgs" />.</summary>
    public static readonly DependencyProperty ConnectEndCommandProperty = CommandProperty(nameof(ConnectEndCommand));

    public ICommand? ConnectStartCommand
    {
        get => (ICommand?)GetValue(ConnectStartCommandProperty);
        set => SetValue(ConnectStartCommandProperty, value);
    }

    public ICommand? ConnectEndCommand
    {
        get => (ICommand?)GetValue(ConnectEndCommandProperty);
        set => SetValue(ConnectEndCommandProperty, value);
    }

    // The ViewModels of the end a wire leaves (with NodesSource): its node and its port.
    private (object? Model, object? Port) ModelsOf(HandleRef end) =>
        _nodeSource is { } nodes ? (nodes.ModelOf(end.NodeId), end.Info.Id is { } id ? nodes.PortAt(end.NodeId, id) : null) : (null, null);

    private ConnectStartEventArgs StartArgs(HandleRef from, bool reconnection)
    {
        var (model, port) = ModelsOf(from);
        return new ConnectStartEventArgs(from.NodeId, from.Info.Id, from.Info.Type, reconnection) { Model = model, Port = port };
    }

    private ConnectEndEventArgs EndArgs(XYPosition position, HandleRef from, HandleRef? target, Connection? connection)
    {
        var (model, port) = ModelsOf(from);
        return new ConnectEndEventArgs(position, from.NodeId, from.Info.Id, from.Info.Type, target?.NodeId, target?.Info.Id, connection)
            { FromModel = model, FromPort = port };
    }

    private void RaiseConnectStarted(HandleRef from, bool reconnection)
    {
        var args = StartArgs(from, reconnection);
        ConnectStarted?.Invoke(this, args);
        Run(ConnectStartCommand, args);
    }

    private void RaiseConnectEnded(HandleRef from, HandleRef? target, Connection? connection, XYPosition position)
    {
        var args = EndArgs(position, from, target, connection);
        ConnectEnded?.Invoke(this, args);
        Run(ConnectEndCommand, args);
    }

    #endregion

    #region Double-click and context menu

    public event EventHandler<ElementEventArgs>? NodeDoubleClick;
    public event EventHandler<ElementEventArgs>? EdgeDoubleClick;
    public event EventHandler<ElementEventArgs>? NodeContextMenuRequested;
    public event EventHandler<ElementEventArgs>? EdgeContextMenuRequested;
    public event EventHandler<ElementEventArgs>? PaneContextMenuRequested;

    /// <summary>Double-click on a node. Parameter: the element (ViewModel or <see cref="Node" />).</summary>
    public static readonly DependencyProperty NodeDoubleClickCommandProperty = CommandProperty(nameof(NodeDoubleClickCommand));

    public static readonly DependencyProperty EdgeDoubleClickCommandProperty = CommandProperty(nameof(EdgeDoubleClickCommand));

    /// <summary>Right click on a node. Parameter: the element. The view does not mark the event: a WPF <c>ContextMenu</c> also opens.</summary>
    public static readonly DependencyProperty NodeContextMenuCommandProperty = CommandProperty(nameof(NodeContextMenuCommand));

    public static readonly DependencyProperty EdgeContextMenuCommandProperty = CommandProperty(nameof(EdgeContextMenuCommand));

    /// <summary>Right click on the background. Parameter: the position in flow coordinates (<see cref="XYPosition" />).</summary>
    public static readonly DependencyProperty PaneContextMenuCommandProperty = CommandProperty(nameof(PaneContextMenuCommand));

    /// <summary>Right click on a selection of several nodes. Parameter: the list of the selected elements (ViewModels or <see cref="Node" />).</summary>
    public static readonly DependencyProperty SelectionContextMenuCommandProperty = CommandProperty(nameof(SelectionContextMenuCommand));

    public ICommand? SelectionContextMenuCommand
    {
        get => (ICommand?)GetValue(SelectionContextMenuCommandProperty);
        set => SetValue(SelectionContextMenuCommandProperty, value);
    }

    public ICommand? NodeDoubleClickCommand
    {
        get => (ICommand?)GetValue(NodeDoubleClickCommandProperty);
        set => SetValue(NodeDoubleClickCommandProperty, value);
    }

    public ICommand? EdgeDoubleClickCommand
    {
        get => (ICommand?)GetValue(EdgeDoubleClickCommandProperty);
        set => SetValue(EdgeDoubleClickCommandProperty, value);
    }

    public ICommand? NodeContextMenuCommand
    {
        get => (ICommand?)GetValue(NodeContextMenuCommandProperty);
        set => SetValue(NodeContextMenuCommandProperty, value);
    }

    public ICommand? EdgeContextMenuCommand
    {
        get => (ICommand?)GetValue(EdgeContextMenuCommandProperty);
        set => SetValue(EdgeContextMenuCommandProperty, value);
    }

    public ICommand? PaneContextMenuCommand
    {
        get => (ICommand?)GetValue(PaneContextMenuCommandProperty);
        set => SetValue(PaneContextMenuCommandProperty, value);
    }

    /// <summary>
    ///     Marks an element of a node template (or of an edge label): the value closest to the clicked element arrives
    ///     in <see cref="ElementEventArgs.TargetData" />. Example: <c>flow:FlowView.TargetData="{Binding Column}"</c>.
    /// </summary>
    public static readonly DependencyProperty TargetDataProperty = DependencyProperty.RegisterAttached(
        "TargetData", typeof(object), typeof(FlowView), new PropertyMetadata(null));

    public static object? GetTargetData(DependencyObject element) => element.GetValue(TargetDataProperty);
    public static void SetTargetData(DependencyObject element, object? value) => element.SetValue(TargetDataProperty, value);

    /// <summary>
    ///     False by default. True: the click, double-click and context menu commands receive
    ///     the <see cref="ElementEventArgs" /> (element, position, <see cref="ElementEventArgs.TargetData" />) instead of
    ///     the element alone (or the position for the background).
    /// </summary>
    public static readonly DependencyProperty CommandsReceiveEventArgsProperty = DependencyProperty.Register(
        nameof(CommandsReceiveEventArgs), typeof(bool), typeof(FlowView), new PropertyMetadata(false));

    public bool CommandsReceiveEventArgs
    {
        get => (bool)GetValue(CommandsReceiveEventArgsProperty);
        set => SetValue(CommandsReceiveEventArgsProperty, value);
    }

    /// <summary>The arguments of an event raised by a press on <paramref name="source" />.</summary>
    private ElementEventArgs PressArgs(FlowElementKind kind, string? id, XYPosition position, DependencyObject? source)
    {
        object? data = null;
        for (var d = source; d != null && !ReferenceEquals(d, this) && data == null; d = ParentOf(d))
            data = GetTargetData(d);
        return new ElementEventArgs(kind, id, ElementOf(kind, id), position) { OriginalSource = source, TargetData = data };
    }

    /// <summary>The element (ViewModel or record) of a node or an edge; <c>null</c> for the background.</summary>
    private object? ElementOf(FlowElementKind kind, string? id) => id == null ? null
        : kind == FlowElementKind.Node ? NodeElement(id)
        : kind == FlowElementKind.Edge ? EdgeElement(id)
        : null;

    private void RunElementCommand(ICommand? command, ElementEventArgs args, object? parameter) =>
        Run(command, CommandsReceiveEventArgs ? args : parameter);

    /// <summary>Notifies a double-click or a right click on the designated element (or the background).</summary>
    private void RaiseElementEvent(FlowElementKind kind, string? id, XYPosition position, bool doubleClick, DependencyObject? source)
    {
        var args = PressArgs(kind, id, position, source);
        var element = args.Element;
        switch (kind, doubleClick)
        {
            case (FlowElementKind.Node, true):
                NodeDoubleClick?.Invoke(this, args);
                RunElementCommand(NodeDoubleClickCommand, args, element);
                break;
            case (FlowElementKind.Edge, true):
                EdgeDoubleClick?.Invoke(this, args);
                RunElementCommand(EdgeDoubleClickCommand, args, element);
                if (id != null && Makes(Gestures?.SplitEdge, 2)) SplitEdge(id, position);
                break;
            case (FlowElementKind.Node, false):
                NodeContextMenuRequested?.Invoke(this, args);
                RunElementCommand(NodeContextMenuCommand, args, element);
                break;
            case (FlowElementKind.Edge, false):
                EdgeContextMenuRequested?.Invoke(this, args);
                RunElementCommand(EdgeContextMenuCommand, args, element);
                break;
            case (FlowElementKind.Pane, false):
                PaneContextMenuRequested?.Invoke(this, args);
                RunElementCommand(PaneContextMenuCommand, args, position);
                break;
        }
    }

    private bool _rightPan, _rightPanMoved;

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonDown(e);
        if (!CanPanWith(FlowMouseButtons.Right) || _mode != Mode.None) return;
        _rightPan = true;
        BeginPan(e);
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonUp(e);
        if (_rightPan)
        {
            _rightPan = false;
            _rightPanMoved = _panMoved;
            if (_mode == Mode.Pan) FinishPan();
            if (_rightPanMoved)
            {
                e.Handled = true; // a drag is not a right click: no context menu
                return;
            }
        }

        var source = e.OriginalSource as DependencyObject;
        var (host, _, edgeId) = HitTarget(source);
        var position = ScreenToFlow(e.GetPosition(this));
        if (host?.Node != null)
        {
            if (IsSelectionMenu(host.Node.Id)) RaiseSelectionContextMenu(position, source);
            RaiseElementEvent(FlowElementKind.Node, host.Node.Id, position, false, source);
        }
        else if (edgeId != null) RaiseElementEvent(FlowElementKind.Edge, edgeId, position, false, source);
        else RaiseElementEvent(FlowElementKind.Pane, null, position, false, source);
    }

    #endregion
}
