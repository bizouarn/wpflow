using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Wpflow.Core;

namespace Wpflow.Wpf;

// Mouse and keyboard: all the gestures go through here (Pan / DragNodes / Connect / Select modes).
public partial class FlowView
{
    private bool _panMoved, _connectMoved, _selectionStarted;
    private double _pressDistance; // the farthest the mouse went from the pressed point: beyond the threshold, no more click
    private (Edge Edge, HandleRef Fixed)? _pendingReconnect;
    private DependencyObject? _pressedSource;
    private string? _pendingSelect; // node pressed without being selected (SelectNodesOnDrag false): selected on click
    private HandleRef? _clickConnect; // first end of a "two clicks" connection
    private (FlowElementKind Kind, string? Id)? _hover;
    private DispatcherTimer? _wheelTimer;

    private static bool Has(ModifierKeys key) => key != ModifierKeys.None && Keyboard.Modifiers.HasFlag(key);

    /// <summary>The modifier keys held now, as a <see cref="FlowGesture" /> reads them.</summary>
    private static FlowModifiers HeldModifiers()
    {
        var keys = Keyboard.Modifiers;
        return (keys.HasFlag(ModifierKeys.Shift) ? FlowModifiers.Shift : 0) | (keys.HasFlag(ModifierKeys.Control) ? FlowModifiers.Control : 0)
               | (keys.HasFlag(ModifierKeys.Alt) ? FlowModifiers.Alt : 0) | (keys.HasFlag(ModifierKeys.Windows) ? FlowModifiers.Meta : 0);
    }

    /// <summary>Do the keys held now and this click count make <paramref name="gesture" /> (one of <see cref="Gestures" />)?</summary>
    private static bool Makes(FlowGesture? gesture, int clicks = 1) => gesture != null && gesture.Matches(HeldModifiers(), clicks);

    /// <summary>True if the clicked point is on the declared drag handle area (<see cref="NodeHost.DragHandleProperty" />) of the node.</summary>
    private static bool IsOnDragHandle(DependencyObject? source, NodeHost host)
    {
        var key = host.Node?.DragHandle;
        if (key == null) return true;
        for (var d = source; d != null && !ReferenceEquals(d, host); d = ParentOf(d))
            if (NodeHost.GetDragHandle(d) == key)
                return true;
        return false;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (_finishingConnect)
        {
            e.Handled = true; // a connection is waiting for its asynchronous validation
            return;
        }

        Focus();
        StopViewportAnimation(false);
        var (host, handle, edgeId) = HitTarget(e.OriginalSource as DependencyObject);
        var pos = e.GetPosition(this);
        var additive = Has(MultiSelectionKey) || Has(SelectionKey);

        _mouseStart = pos;
        _mouseStartFlow = ScreenToFlow(pos);
        _viewportStart = Viewport;
        _pressedNode = host?.Node?.Id;
        _pressedEdge = host == null && handle == null ? edgeId : null;
        _pressedPane = host == null && handle == null && edgeId == null;
        _pressedSource = e.OriginalSource as DependencyObject; // on release, the capture has replaced the source by the view
        _pendingSelect = null;
        _pendingReconnect = null;
        _pressDistance = 0;

        if (e.ClickCount == 2)
        {
            if (host?.Node != null) RaiseElementEvent(FlowElementKind.Node, host.Node.Id, _mouseStartFlow, true, _pressedSource);
            else if (edgeId != null) RaiseElementEvent(FlowElementKind.Edge, edgeId, _mouseStartFlow, true, _pressedSource);

            // A handler opened a dialog: it received the release, no gesture starts.
            if (e.LeftButton == MouseButtonState.Released && (host?.Node != null || edgeId != null))
            {
                EndMode();
                e.Handled = true;
                return;
            }

            if (host?.Node == null && edgeId == null && ZoomOnDoubleClick && handle == null)
            {
                SetViewport(ViewportMath.ZoomAt(Viewport, new XYPosition(pos.X, pos.Y), Viewport.Zoom * 2, MinZoom, MaxZoom),
                    TimeSpan.FromMilliseconds(200));
                e.Handled = true;
                return;
            }
        }

        // Two-click connection: the second click, on a handle, ends it; elsewhere, it cancels it.
        if (_clickConnect is { } armed)
        {
            _clickConnect = null;
            // With an asynchronous validator that has not answered, the connection ends once it has (the preview stays meanwhile).
            if (handle != null && PendingValidation(armed, _mouseStartFlow) is { } waiting)
            {
                EndClickConnectDeferred(armed, waiting);
                _pressedNode = null;
                e.Handled = true;
                return;
            }

            EndClickConnect(armed, handle != null);
            if (handle != null)
            {
                _pressedNode = null; // this click ended the connection: it is not also a click on the node
                e.Handled = true;
                return;
            }
        }

        // Activation key held: dragging moves the view, even above a node.
        if (Keyboard.IsKeyDown(PanActivationKey))
        {
            _mode = Mode.Pan;
            CaptureMouse();
            e.Handled = true;
            return;
        }

        // Alt+click on a handle (Gestures.DisconnectHandle) deletes its edges, as Nodify disconnects a connector; it is not a click on the node.
        if (handle != null && host?.Node is { } owner && !IsLocked && Makes(Gestures?.DisconnectHandle, e.ClickCount))
        {
            _pressedNode = null;
            _ = DisconnectHandle(owner.Id, handle.Id, handle.Type);
            e.Handled = true;
            return;
        }

        var handleInfo = handle != null && host?.Node != null && !IsLocked && NodesConnectable && host.Node.Connectable
            ? host.Handles.FirstOrDefault(h => h.Id == handle.Id && h.Type == handle.Type && h.Position == handle.Position)
            : null;
        if (handleInfo is { Connectable: true, ConnectableStart: true })
        {
            _connectFrom = new HandleRef(host!.Node!.Id, handleInfo);
            _mode = Mode.Connect;
            RaiseConnectStarted(_connectFrom, false);
        }
        else if (handle != null && host?.Node != null)
        {
            // Handle that does not accept a connection start (locked view, node or handle not connectable): dragging
            // on it moves neither the node nor the view, like the nodrag and nopan classes of React Flow's handles.
        }
        else if (host?.Node != null)
        {
            var node = host.Node;
            if (IsLocked || !node.Selectable || !IsOnDragHandle(e.OriginalSource as DependencyObject, host))
            {
                // Outside the drag handle area, the node stays in place but gets selected; dragging moves the view.
                if (!IsLocked && node.Selectable && !node.Selected) Select([node.Id], [], additive);
                _mode = CanPanWith(FlowMouseButtons.Left) ? Mode.Pan : Mode.None;
            }
            else if (node.Selected && additive)
            {
                // Ctrl/Shift + click on an already selected node: it is deselected, without drag.
                ApplyNodeChanges([new NodeSelectChange(node.Id, false)]);
            }
            else
            {
                if (!node.Selected)
                {
                    if (SelectNodesOnDrag) Select([node.Id], [], additive);
                    else _pendingSelect = node.Id;
                }

                _dragStart = CollectDragStart(node.Id, additive);
                if (_dragStart.Count > 0) _mode = Mode.DragNodes;
            }
        }
        else if (edgeId != null && !IsLocked)
        {
            var edge = Edges.FindById(edgeId);
            if (edge is { Selectable: true }) Select([], [edgeId], additive);
            if (edge is { Reconnectable: true } && EdgesReconnectable) PrepareReconnect(edgeId, ScreenToFlow(pos));
        }
        else if (Makes(Gestures?.CutEdges, e.ClickCount) && !IsLocked)
        {
            // Alt + drag on the background (Gestures.CutEdges): a cutting line, as in Nodify. Without a move, it stays a click on the background (which
            // deselects on release, as in Blazor).
            _mode = Mode.Cut;
        }
        else if ((Has(SelectionKey) || SelectionOnDrag) && !IsLocked && ElementsSelectable)
        {
            _mode = Mode.Select;
        }
        else
        {
            if (!additive) Select([], [], false);
            _mode = CanPanWith(FlowMouseButtons.Left) ? Mode.Pan : Mode.None;
        }

        var src = e.OriginalSource as DependencyObject;
        if (_mode == Mode.DragNodes && src != null && GetNoDrag(src)) _mode = Mode.None;
        if (_mode == Mode.Pan && src != null && GetNoPan(src)) _mode = Mode.None;
        if (_mode == Mode.Connect) SetConnecting(true);
        if (_mode != Mode.None) CaptureMouse();
        StartAutoPanIfEnabled();
        // A handler (selection, start of a connection…) opened a dialog: the release is lost.
        if (_mode != Mode.None && e.LeftButton == MouseButtonState.Released) AbortGesture();
        e.Handled = true;
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.ChangedButton != MouseButton.Middle || !CanPanWith(FlowMouseButtons.Middle)) return;
        BeginPan(e);
        e.Handled = true;
    }

    /// <summary>Starts panning the view with another button than the left one (middle, right).</summary>
    private void BeginPan(MouseButtonEventArgs e)
    {
        Focus();
        StopViewportAnimation(false);
        _mouseStart = e.GetPosition(this);
        _viewportStart = Viewport;
        _mode = Mode.Pan;
        CaptureMouse();
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.ChangedButton == MouseButton.Middle && _mode == Mode.Pan) FinishPan();
    }

    private void FinishPan()
    {
        var moved = _panMoved;
        EndMode();
        if (moved) ViewportMoveEnded?.Invoke(this, new ViewportMoveEventArgs(Viewport));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var pos = e.GetPosition(this);
        if (_mode == Mode.None)
        {
            UpdateHover(e, pos);
            if (_clickConnect is { } armed) UpdateConnectionLine(armed, ScreenToFlow(pos));
            return;
        }

        var distance = Math.Abs(pos.X - _mouseStart.X) + Math.Abs(pos.Y - _mouseStart.Y);
        _pressDistance = Math.Max(_pressDistance, distance);
        switch (_mode)
        {
            case Mode.ReconnectPending:
                if (ViewLogic.IsClick(distance, ConnectionDragThreshold)) break;
                BeginReconnect();
                UpdateConnectionLine(ScreenToFlow(pos));
                break;

            case Mode.Pan:
                if (!_panMoved)
                {
                    if (distance < PaneDragThreshold) break;
                    _panMoved = true;
                    ViewportMoveStarted?.Invoke(this, new ViewportMoveEventArgs(Viewport));
                    if (_mode != Mode.Pan) break; // a handler interrupted the gesture
                }

                Viewport = ViewportMath.PanBy(_viewportStart, pos.X - _mouseStart.X, pos.Y - _mouseStart.Y);
                break;

            case Mode.DragNodes:
                UpdateDrag(pos);
                break;

            case Mode.Connect:
                if (!_connectMoved && distance < ConnectionDragThreshold) break;
                _connectMoved = true;
                UpdateConnectionLine(ScreenToFlow(pos));
                break;

            case Mode.Select:
                UpdateSelectionBox(pos);
                break;

            case Mode.Cut:
                UpdateCutLine(pos);
                break;
        }
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hover is { } old) RaiseHover(old.Kind, old.Id, ScreenToFlow(e.GetPosition(this)), HoverPhase.Leave);
        _hover = null;
    }

    private enum HoverPhase
    {
        Enter,
        Move,
        Leave
    }

    private bool HasHoverHandlers => NodeMouseEnter != null || NodeMouseMove != null || NodeMouseLeave != null ||
                                     EdgeMouseEnter != null || EdgeMouseMove != null || EdgeMouseLeave != null ||
                                     PaneMouseEnter != null || PaneMouseMove != null || PaneMouseLeave != null;

    private void UpdateHover(RoutedEventArgs e, Point pos)
    {
        if (!HasHoverHandlers) return;
        var (host, _, edgeId) = HitTarget(e.OriginalSource as DependencyObject);
        var current = host?.Node != null
            ? (FlowElementKind.Node, host.Node.Id)
            : edgeId != null
                ? (FlowElementKind.Edge, edgeId)
                : (FlowElementKind.Pane, null);
        var flow = ScreenToFlow(pos);
        if (_hover != current)
        {
            if (_hover is { } old) RaiseHover(old.Kind, old.Id, flow, HoverPhase.Leave);
            _hover = current;
            RaiseHover(current.Item1, current.Item2, flow, HoverPhase.Enter);
        }

        RaiseHover(current.Item1, current.Item2, flow, HoverPhase.Move);
    }

    private void RaiseHover(FlowElementKind kind, string? id, XYPosition position, HoverPhase phase)
    {
        var handler = (kind, phase) switch
        {
            (FlowElementKind.Node, HoverPhase.Enter) => NodeMouseEnter,
            (FlowElementKind.Node, HoverPhase.Move) => NodeMouseMove,
            (FlowElementKind.Node, _) => NodeMouseLeave,
            (FlowElementKind.Edge, HoverPhase.Enter) => EdgeMouseEnter,
            (FlowElementKind.Edge, HoverPhase.Move) => EdgeMouseMove,
            (FlowElementKind.Edge, _) => EdgeMouseLeave,
            (_, HoverPhase.Enter) => PaneMouseEnter,
            (_, HoverPhase.Move) => PaneMouseMove,
            _ => PaneMouseLeave
        };
        if (handler == null) return;
        handler(this, new ElementEventArgs(kind, id, ElementOf(kind, id), position));
    }

    private NodeDragEventArgs? DragArgs(Point pos)
    {
        var ids = ViewLogic.KeysOf(_dragStart);
        return new NodeDragEventArgs(ids, ElementsOfNodes(ids), ScreenToFlow(pos));
    }

    /// <summary>Moves the nodes for the given mouse position; the delta is measured in flow coordinates, so it stays correct when the view scrolls.</summary>
    private void UpdateDrag(Point pos)
    {
        var zoom = Viewport.Zoom;
        var m = ScreenToFlow(pos);
        var dx = m.X - _mouseStartFlow.X;
        var dy = m.Y - _mouseStartFlow.Y;
        if (!_dragMoved && (Math.Abs(dx) + Math.Abs(dy)) * zoom < NodeDragThreshold) return;
        if (!_dragMoved)
        {
            _dragMoved = true;
            PushHistory();
            _pendingSelect = null; // SelectNodesOnDrag false: a dragged node stays unselected

            ApplyNodeChanges(ViewLogic.DraggingChanges(_dragStart.Keys, dragging: true));
            RaiseDrag(NodeDragStarted, SelectionDragStarted, pos);
            if (_mode != Mode.DragNodes) return; // a handler interrupted the gesture
        }

        // One change per dragged node, in an array of the right size: this runs at every mouse move.
        var moves = new NodeChange[_dragStart.Count];
        var i = 0;
        foreach (var kv in _dragStart)
        {
            var p = new XYPosition(kv.Value.X + dx, kv.Value.Y + dy);
            if (SnapToGrid) p = ViewportMath.SnapPosition(p, SnapGrid, SnapGrid);
            moves[i++] = new NodePositionChange(kv.Key, ConstrainPosition(kv.Key, p));
        }

        ApplyNodeChanges(moves);
        ExpandParents();
        if (_mode != Mode.DragNodes) return;
        RaiseDrag(NodeDragging, SelectionDragging, pos);
    }

    // The node event, then the selection event when several nodes move: one set of arguments for both, built only if listened to.
    private void RaiseDrag(EventHandler<NodeDragEventArgs>? node, EventHandler<NodeDragEventArgs>? selection, Point pos)
    {
        if (_dragStart.Count < 2) selection = null;
        if (node == null && selection == null) return;
        var args = DragArgs(pos)!;
        node?.Invoke(this, args);
        selection?.Invoke(this, args);
    }

    /// <summary>Enlarges the parents that the moved children overflow (<see cref="ParentExpansion" />).</summary>
    internal void ExpandParents()
    {
        if (!_hasTree) return;
        ExpandParents(ViewLogic.KeysOf(_dragStart));
    }

    private Func<string, Node?>? _rawNodeLookup;

    internal void ExpandParents(IReadOnlyCollection<string> moved)
    {
        var rawNode = _rawNodeLookup ??= RawNode; // one delegate for the view, not one per move of the drag
        foreach (var parentId in ParentExpansion.Parents(moved, rawNode))
        {
            if (ParentExpansion.Compute(parentId, moved, rawNode, Nodes, NodeOrigin) is not { } expansion) continue;
            if (expansion.Shift != XYPosition.Zero)
                foreach (var id in ViewLogic.KeysOf(_dragStart)) // without a gesture in progress, _dragStart is empty
                    if (RawNode(id)?.ParentId == parentId)
                        _dragStart[id] -= expansion.Shift; // the movement in progress is measured in the new frame

            ApplyNodeChanges(expansion.Changes);
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        var pos = e.GetPosition(this);
        // A drag threshold larger than the tolerance keeps the click up to it; the largest distance travelled
        // counts, not the one at release: a drag that came back to its start is not a click.
        var moved = !ViewLogic.IsClick(Math.Max(_pressDistance, Math.Abs(pos.X - _mouseStart.X) + Math.Abs(pos.Y - _mouseStart.Y)),
            _mode switch
            {
                Mode.DragNodes => NodeDragThreshold,
                Mode.Pan => PaneDragThreshold,
                _ => 0
            });
        var dragged = _mode == Mode.DragNodes && _dragMoved ? DragArgs(pos) : null;
        var (nodeId, edgeId, pane) = (_pressedNode, _pressedEdge, _pressedPane);
        var pendingSelect = _pendingSelect;
        var source = _pressedSource;
        var wasConnect = _mode == Mode.Connect;
        var wasSelect = _mode == Mode.Select;
        var wasCut = _mode == Mode.Cut;
        var wasPan = _mode == Mode.Pan && _panMoved;
        var flow = ScreenToFlow(pos);

        // The gesture is over: if a handler now releases the capture (dialog), there is nothing to
        // interrupt, and the rest must not be notified twice.
        _mode = Mode.None;

        HandleRef? armed = null;
        Core.Rect? box;
        Task<bool>? waiting = null;
        try
        {
            if (wasConnect)
            {
                if (ConnectOnClick && !moved && _reconnecting == null && _connectFrom != null) armed = _connectFrom;
                // Asynchronous validator that has not answered: the gesture ends once it has (state and capture kept meanwhile).
                else if (_connectFrom is { } pending && PendingValidation(pending, flow) is { } task) waiting = task;
                else FinishConnection(flow);
            }

            box = wasSelect ? SelectionArea(pos) : null;
        }
        finally
        {
            // Even if an application handler throws an exception: the capture is released, the view stays usable.
            if (waiting == null) EndMode();
        }

        if (waiting != null)
        {
            FinishConnectionDeferred(flow, waiting);
            return;
        }

        if (armed != null)
        {
            _clickConnect = armed;
            SetConnecting(true);
            UpdateConnectionLine(armed, flow);
            ClickConnectStarted?.Invoke(this, StartArgs(armed, false));
        }

        if (wasCut && moved) _ = CutEdges(_mouseStartFlow, flow);
        if (wasPan) ViewportMoveEnded?.Invoke(this, new ViewportMoveEventArgs(Viewport));
        if (box is { } area) SelectionEnded?.Invoke(this, new SelectionBoxEventArgs(area));

        // ViewModel commands, once the state of the view is back at rest.
        if (dragged != null) FinishDrag(dragged);

        if (wasConnect || moved) return;
        if (pendingSelect != null) Select([pendingSelect], [], false);
        if (nodeId != null)
        {
            var args = PressArgs(FlowElementKind.Node, nodeId, flow, source);
            NodeClick?.Invoke(this, args);
            RunElementCommand(NodeClickCommand, args, NodeElement(nodeId));
        }
        else if (edgeId != null)
        {
            var args = PressArgs(FlowElementKind.Edge, edgeId, flow, source);
            EdgeClick?.Invoke(this, args);
            RunElementCommand(EdgeClickCommand, args, EdgeElement(edgeId));
            if (Gestures?.SplitEdge is { Clicks: 1 } split && Makes(split)) SplitEdge(edgeId, flow); // after the click, as in Blazor
        }
        else if (pane)
        {
            if (wasCut) Select([], [], false);
            var args = PressArgs(FlowElementKind.Pane, null, flow, source);
            PaneClick?.Invoke(this, args);
            RunElementCommand(PaneClickCommand, args, flow);
        }
    }

    private void FinishDrag(NodeDragEventArgs dragged)
    {
        ApplyNodeChanges(ViewLogic.DraggingChanges(dragged.NodeIds, dragging: false));
        NodeDragStopped?.Invoke(this, dragged);
        if (dragged.NodeIds.Count > 1) SelectionDragStopped?.Invoke(this, dragged);
        Run(NodeDragStopCommand, dragged.Elements);
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        // The event also bubbles up from the children; as long as the view keeps the capture, its gesture continues.
        if (!IsMouseCaptured) AbortGesture();
    }

    /// <summary>
    ///     The capture is lost in the middle of a gesture (dialog, other application): the release will not arrive.
    ///     Everything that started ends, as with a release in the void: neither connection nor click.
    /// </summary>
    private void AbortGesture()
    {
        var mode = _mode;
        if (mode == Mode.None) return;
        var pos = Mouse.GetPosition(this);
        var flow = ScreenToFlow(pos);
        var drag = mode == Mode.DragNodes && _dragMoved ? DragArgs(pos) : null;
        var panned = mode == Mode.Pan && _panMoved;
        var from = mode == Mode.Connect ? _connectFrom : null;
        var reconnecting = _reconnecting;
        var box = mode == Mode.Select && _selectionStarted ? SelectionArea(pos) : (Core.Rect?)null;
        _rightPan = false;
        EndMode(); // the state returns to rest BEFORE the notifications

        if (panned) ViewportMoveEnded?.Invoke(this, new ViewportMoveEventArgs(Viewport));
        if (box is { } area) SelectionEnded?.Invoke(this, new SelectionBoxEventArgs(area));
        if (from != null)
        {
            if (reconnecting != null) ReconnectEnded?.Invoke(this, new ReconnectEndEventArgs(reconnecting, null, flow));
            RaiseConnectEnded(from, null, null, flow);
        }

        if (drag != null) FinishDrag(drag);
    }

    private void EndMode()
    {
        _mode = Mode.None;
        _connectFrom = null;
        _reconnecting = null;
        _pendingReconnect = null;
        _dragMoved = false;
        _panMoved = _connectMoved = _selectionStarted = false;
        _pendingSelect = null;
        _pressedNode = _pressedEdge = null;
        _pressedPane = false;
        _pressedSource = null;
        SetConnecting(false);
        _dragStart = new Dictionary<string, XYPosition>();
        StopAutoPan();
        CancelAsyncValidation();
        ClearConnectionLine();
        if (_selectionBox != null) _selectionBox.Visibility = Visibility.Collapsed;
        if (_cutLine != null) _cutLine.Visibility = Visibility.Collapsed;
        if (IsMouseCaptured) ReleaseMouseCapture();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (e.OriginalSource is DependencyObject wheelSource && GetNoWheel(wheelSource)) return;
        StopViewportAnimation(false);
        var (host, _, edgeId) = HitTarget(e.OriginalSource as DependencyObject);
        if (host == null && edgeId == null) PaneScroll?.Invoke(this, e);

        var p = e.GetPosition(this);
        var wheel = WheelInput.Resolve(0, -e.Delta, Has(ZoomActivationKey), Keyboard.Modifiers.HasFlag(ModifierKeys.Shift), ZoomOnScroll,
            PanOnScroll, PanOnScrollSpeed, PanOnScrollMode, PreventScrolling);
        switch (wheel.Kind)
        {
            case WheelKind.Pan:
                MarkWheelMove();
                Viewport = ViewportMath.PanBy(Viewport, wheel.PanX, wheel.PanY);
                break;
            case WheelKind.Zoom:
                MarkWheelMove();
                Viewport = ViewportMath.ZoomAt(Viewport, new XYPosition(p.X, p.Y), Viewport.Zoom * wheel.ZoomFactor, MinZoom, MaxZoom);
                break;
        }

        e.Handled = wheel.Handled;
    }

    // A burst of wheel notches forms a single movement: start at the first one, end 150 ms after the last one.
    private void MarkWheelMove()
    {
        if (_wheelTimer == null)
        {
            ViewportMoveStarted?.Invoke(this, new ViewportMoveEventArgs(Viewport));
            _wheelTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(150), DispatcherPriority.Input, (_, _) =>
            {
                _wheelTimer!.Stop();
                _wheelTimer = null;
                ViewportMoveEnded?.Invoke(this, new ViewportMoveEventArgs(Viewport));
            }, Dispatcher);
        }
        else _wheelTimer.Stop();

        _wheelTimer.Start();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        if (DeleteKeyEnabled && DeleteKeys.Contains(e.Key))
        {
            DeleteSelection();
            e.Handled = true;
        }
        else if (ctrl && e.Key == Key.C && ClipboardShortcutsEnabled)
        {
            e.Handled = Copy();
        }
        else if (ctrl && e.Key == Key.X && ClipboardShortcutsEnabled)
        {
            e.Handled = Cut();
        }
        else if (ctrl && e.Key == Key.V && ClipboardShortcutsEnabled)
        {
            e.Handled = Paste();
        }
        else if (ctrl && e.Key == Key.Z && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            Undo();
            e.Handled = true;
        }
        else if (ctrl && (e.Key == Key.Y || (e.Key == Key.Z && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))))
        {
            Redo();
            e.Handled = true;
        }
        else if (ctrl && e.Key == Key.A)
        {
            Select(Nodes.Where(n => !n.Hidden).Select(n => n.Id), Edges.Where(x => !x.Hidden).Select(x => x.Id), false);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            if (_clickConnect is { } armed)
            {
                _clickConnect = null;
                ClearConnectionLine();
                SetConnecting(false);
                ClickConnectEnded?.Invoke(this, EndArgs(_mouseStartFlow, armed, null, null));
            }

            Select([], [], false);
            e.Handled = true;
        }
        else if (!DisableKeyboardA11y && e.Key is Key.Left or Key.Right or Key.Up or Key.Down)
        {
            MoveSelectionByKeyboard(e.Key, Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
            e.Handled = true;
        }
    }

    // Tab / Shift+Tab: selects the next / previous element (keyboard accessibility).
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key != Key.Tab || IsLocked || DisableKeyboardA11y) return;
        // If the focus is in a node (TextBox…), we leave the standard navigation.
        if (e.OriginalSource is DependencyObject src && FindAncestor<NodeHost>(src) != null) return;

        var items = new List<(bool IsNode, string Id, bool Selected)>();
        if (NodesFocusable) items.AddRange(Nodes.Where(n => !n.Hidden).Select(n => (true, n.Id, n.Selected)));
        if (EdgesFocusable) items.AddRange(Edges.Where(x => !x.Hidden).Select(x => (false, x.Id, x.Selected)));
        if (items.Count == 0) return;

        var back = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        var current = items.FindIndex(i => i.Selected);
        var next = current < 0 ? back ? items.Count - 1 : 0 : (current + (back ? -1 : 1) + items.Count) % items.Count;
        var target = items[next];
        if (target.IsNode) Select([target.Id], [], false);
        else Select([], [target.Id], false);
        if (AutoPanOnNodeFocus && target.IsNode && _nodeIndex.TryGetValue(target.Id, out var node) && node.Rect is { } rect)
            EnsureVisible(rect);
        e.Handled = true;
    }

    /// <summary>Arrows: moves the selected nodes by 5 px (20 with Shift), as in React Flow.</summary>
    internal void MoveSelectionByKeyboard(Key key, bool shift)
    {
        if (IsLocked) return;
        var (dx, dy) = KeyboardMove.Delta(key switch
        {
            Key.Left => KeyboardMove.Arrow.Left,
            Key.Right => KeyboardMove.Arrow.Right,
            Key.Up => KeyboardMove.Arrow.Up,
            _ => KeyboardMove.Arrow.Down
        }, shift);

        var start = CollectDragStart();
        if (start.Count == 0) return;
        PushHistory();
        ApplyNodeChanges(ViewLogic.MovesBy(start, dx, dy, ConstrainPosition));
        if (AutoPanOnNodeFocus && start.Keys.FirstOrDefault() is { } first && _nodeIndex.TryGetValue(first, out var moved) && moved.Rect is { } r)
            EnsureVisible(r);
    }

    // Right click: context menu of the node, the edge, the selection or the background (see FlowView.Interaction.cs).
    private bool IsSelectionMenu(string nodeId) => Nodes.FindById(nodeId) is { Selected: true } && Nodes.ManySelected();

    // Called by OnMouseRightButtonUp.
    private void RaiseSelectionContextMenu(XYPosition position, DependencyObject? source)
    {
        var args = PressArgs(FlowElementKind.Node, null, position, source);
        SelectionContextMenuRequested?.Invoke(this, args);
        RunElementCommand(SelectionContextMenuCommand, args, ElementsOfNodes(Nodes.SelectedIds()));
    }
}
