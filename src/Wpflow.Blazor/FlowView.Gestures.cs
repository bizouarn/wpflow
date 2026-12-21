using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;

namespace Wpflow.Blazor;

/// <summary>Pointer gestures: pan, drag, connection, reconnection, resize, rotation, selection rectangle.</summary>
public partial class FlowView
{
    private enum Mode
    {
        None,
        Pan,
        DragNodes,
        Connect,
        Box,
        Cut,
        Resize,
        Rotate,
        Reconnect
    }

    private Mode _mode;
    private XYPosition _startPointer; // pixels, relative to the container
    private XYPosition _pointer;
    private XYPosition _startFlow;
    private Viewport _startViewport;
    private double _threshold = 1;
    private bool _moved;
    private double _pressDistance; // the farthest the pointer went from the pressed point: beyond the threshold, no more click
    private bool _noClick; // the press has already been used (second click of a connection)
    private string? _pendingSelect; // node pressed without being selected (SelectNodesOnDrag false): selected on click
    private bool _rightDragged; // the right button moved the view: the context menu that follows is ignored
    private string? _pressedNode;
    private string? _pressedEdge;
    private bool _pressedMulti;
    private long _pressedButton;
    private bool _secondPress; // second press of a double-click, reported by the JS bridge
    private Dictionary<string, XYPosition> _dragStart = new();
    private (string NodeId, HandleInfo Handle)? _from;
    private (string NodeId, HandleInfo Handle)? _candidate;
    private bool _candidateValid;
    private bool _candidatePending; // the asynchronous validator has not answered yet for the candidate
    private AsyncValidation? _asyncValidation;
    private bool _clickMode;
    private XYPosition _cursorFlow;
    private XYPosition _boxEnd;
    private ConnectStartEventArgs? _connectArgs;

    private (string NodeId, ResizeDirection Direction, Rect Start, ResizeOptions Options)? _resize;
    private (string NodeId, XYPosition Center, double Snap)? _rotate;
    private (Edge Edge, HandleType Moving)? _reconnect;

    // Flags of the current press, set by the JS bridge (`nodrag` element, `nopan`, HTML control).
    private bool _pressNoDrag, _pressNoPan, _pressUntracked, _pressOutsideHandle;

    // The current press is on a control, a panel or a toolbar: its double-click does not concern the graph.
    private bool _lastPressUntracked;

    private bool CanDrag => NodesDraggable && !IsLocked;
    private bool CanConnect => NodesConnectable && !IsLocked;
    private bool CanSelect => ElementsSelectable && !IsLocked;

    private bool Held(string key, bool shift, bool ctrl, bool alt, bool meta) => key switch
    {
        "Shift" => shift,
        "Control" or "Ctrl" => ctrl || meta,
        "Meta" => meta,
        "Alt" => alt,
        "Space" => _space,
        _ => false
    };

    [JSInvokable]
    public Task OnPressInfo(int flags)
    {
        _pressNoDrag = (flags & 1) != 0;
        _pressNoPan = (flags & 2) != 0;
        _pressUntracked = _lastPressUntracked = (flags & 4) != 0;
        _pressOutsideHandle = (flags & 8) != 0;
        _rightDragged = false;
        return Task.CompletedTask;
    }

    // data-* attributes of the pressed element: "pending" comes from the JS bridge, just before the Blazor press event.
    private (string NodeId, Dictionary<string, string> Data)? _pendingData, _pressData;

    [JSInvokable]
    public Task OnPressData(string nodeId, Dictionary<string, string> data)
    {
        _pendingData = (nodeId, data);
        return Task.CompletedTask;
    }

    [JSInvokable]
    public Task OnSecondPress()
    {
        _secondPress = true;
        return Task.CompletedTask;
    }

    private NodeEventArgs NodeArgs(Node n, FlowPointer pointer) =>
        _pressData is { } p && p.NodeId == n.Id ? new NodeEventArgs(n, pointer) { TargetData = p.Data } : new NodeEventArgs(n, pointer);

    private (bool NoDrag, bool NoPan, bool Untracked, bool OutsideHandle) BeginGesture(MouseEventArgs e)
    {
        var flags = (_pressNoDrag, _pressNoPan, _pressUntracked, _pressOutsideHandle);
        _pressNoDrag = _pressNoPan = _pressUntracked = _pressOutsideHandle = false;
        _pressDistance = 0;
        _noClick = false;
        _pendingSelect = null;
        _rightDragged = false;
        _pressData = _pendingData;
        _pendingData = null;
        _startPointer = _pointer = Rel(e.ClientX, e.ClientY);
        _startFlow = ScreenToFlow(_startPointer);
        _startViewport = Viewport;
        _moved = false;
        _mode = Mode.None;
        _pressedNode = _pressedEdge = null;
        _pressedMulti = e.ShiftKey || Held(MultiSelectionKey, e.ShiftKey, e.CtrlKey, e.AltKey, e.MetaKey);
        _secondPress = false;
        _tabbed = false;
        _pressedButton = e.Button;
        _dragStart = new();
        _resize = null;
        _rotate = null;
        _reconnect = null;
        _threshold = 1;
        if (!_clickMode)
        {
            _from = null;
            _candidate = null;
        }

        return flags;
    }

    // ---------- Presses (Blazor events) ----------

    /// <summary>The modifier keys of an event, as a <see cref="FlowGesture" /> reads them.</summary>
    private static FlowModifiers Modifiers(bool shift, bool ctrl, bool alt, bool meta) =>
        (shift ? FlowModifiers.Shift : 0) | (ctrl ? FlowModifiers.Control : 0) | (alt ? FlowModifiers.Alt : 0) | (meta ? FlowModifiers.Meta : 0);

    /// <summary>Does this press make <paramref name="gesture" /> (one of <see cref="Gestures" />)? A press of the left button only.</summary>
    private static bool Makes(FlowGesture? gesture, MouseEventArgs e) =>
        gesture != null && e.Button == 0 && gesture.Matches(Modifiers(e.ShiftKey, e.CtrlKey, e.AltKey, e.MetaKey), (int)Math.Max(1, e.Detail));

    private async Task OnPanePointerDown(PointerEventArgs e)
    {
        var flags = BeginGesture(e);
        if (_clickMode) await CancelClickConnect();
        if (flags.Untracked) return;
        var button = (int)e.Button;
        var panKey = _space && PanActivationKey == "Space" || Held(PanActivationKey, e.ShiftKey, e.CtrlKey, e.AltKey, e.MetaKey);
        var selKey = Held(SelectionKey, e.ShiftKey, e.CtrlKey, e.AltKey, e.MetaKey);
        _threshold = PaneDragThreshold;
        if (button == 0 && Makes(Gestures?.CutEdges, e) && !IsLocked && !panKey)
        {
            // Alt + drag on the background (Gestures.CutEdges): a cutting line, as in Nodify. Without a move, it stays a click on the background.
            _mode = Mode.Cut;
            _cutEnd = _startPointer;
        }
        else if (button == 0 && CanSelect && !panKey && !flags.NoPan && (SelectionOnDrag || selKey))
        {
            _mode = Mode.Box;
            _boxEnd = _startPointer;
            _boxBase = _pressedMulti ? new HashSet<string>(Nodes.SelectedIds()) : new HashSet<string>();
            if (AutoPanOnSelection) StartAutoPan();
        }
        else if (!flags.NoPan && (PanOnDrag && PanOnDragButtons.Contains(button) || panKey && button == 0))
        {
            _mode = Mode.Pan;
            _keepsNextRender = true; // grabbing the background changes nothing in the drawing
        }
    }

    internal async Task OnNodePointerDown(Node n, PointerEventArgs e)
    {
        var flags = BeginGesture(e);
        if (_clickMode) await CancelClickConnect();
        var button = (int)e.Button;
        var panKey = _space && PanActivationKey == "Space" || Held(PanActivationKey, e.ShiftKey, e.CtrlKey, e.AltKey, e.MetaKey);
        if (!flags.Untracked && !flags.NoPan && (button == 1 || panKey && button == 0))
        {
            _threshold = PaneDragThreshold;
            _mode = Mode.Pan;
            return;
        }

        // An HTML control of the node keeps the press, as in WPF: no selection and no click.
        if (button != 0 || flags.Untracked) return;
        _pressedNode = n.Id;

        // Locked, not selectable or outside the drag handle area: the node stays in place, dragging moves the view.
        if (IsLocked || !n.Selectable || flags.OutsideHandle)
        {
            if (!IsLocked && n.Selectable && !n.Selected) await SelectElements([n.Id], [], _pressedMulti);
            if (!flags.NoPan && PanOnDrag && PanOnDragButtons.Contains(0))
            {
                _threshold = PaneDragThreshold;
                _mode = Mode.Pan;
            }

            return;
        }

        if (n.Selected && _pressedMulti) // deselected: no dragging
        {
            await ApplyNodeChanges([new NodeSelectChange(n.Id, false)]);
            return;
        }

        if (!n.Selected)
        {
            if (SelectNodesOnDrag) await SelectElements([n.Id], [], _pressedMulti);
            else _pendingSelect = n.Id;
        }

        if (flags.NoDrag || !CanDrag || !n.Draggable) return;
        _dragStart = WithGroupContents(DragSelection.CollectStart(Nodes, CanDrag, CanSelect, SelectNodesOnDrag, n.Id, _pressedMulti));
        // Controlled mode: the requested selection is not applied yet, only the grabbed node follows the pointer.
        if (_dragStart.Count == 0) _dragStart[n.Id] = n.Position;
        _mode = Mode.DragNodes;
        _threshold = NodeDragThreshold;
        if (AutoPanOnNodeDrag) StartAutoPan();
    }

    private async Task OnEdgePointerDown(Edge edge, MouseEventArgs e)
    {
        var flags = BeginGesture(e);
        if (_clickMode) await CancelClickConnect();
        if ((int)e.Button != 0 || flags.Untracked) return;
        _pressedEdge = edge.Id;

        if (CanSelect && edge.Selectable) await SelectElements([], [edge.Id], _pressedMulti);

        // A press near an end, followed by a drag, moves it (reconnection); without a drag, it is a click.
        if (EdgesReconnectable && !IsLocked && edge.Reconnectable && _edgeContexts.TryGetValue(edge.Id, out var ctx))
        {
            var g = ctx.Geometry;
            if (ViewLogic.ReconnectedEnd(_startFlow, g.Source, g.Target, ReconnectRadius / Viewport.Zoom) is { } m)
            {
                var fixedHandle = m == HandleType.Source
                    ? FindHandle(edge.Target, edge.TargetHandle, HandleType.Target)
                    : FindHandle(edge.Source, edge.SourceHandle, HandleType.Source);
                if (fixedHandle != null)
                {
                    _reconnect = (edge, m);
                    _from = (m == HandleType.Source ? edge.Target : edge.Source, fixedHandle);
                    _cursorFlow = _startFlow;
                    _mode = Mode.Reconnect;
                    _threshold = Math.Max(ViewLogic.ClickTolerance, ConnectionDragThreshold);
                }
            }
        }
    }

    /// <summary>Selects these elements; <paramref name="additive" /> adds them to the selection.</summary>
    private async Task SelectElements(IEnumerable<string> nodeIds, IEnumerable<string> edgeIds, bool additive)
    {
        var (nodeChanges, edgeChanges) = SelectionOps.Select(Nodes, Edges, nodeIds, edgeIds, additive, ElementsSelectable);
        await ApplyNodeChanges(nodeChanges);
        await ApplyEdgeChanges(edgeChanges);
    }

    internal async Task StartConnect(string nodeId, HandleInfo handle, PointerEventArgs e)
    {
        var wasClick = _clickMode;
        var previous = _from;
        BeginGesture(e);
        if ((int)e.Button != 0) return;

        // Second click of the click-to-connect: the clicked handle is the target, and it is not another click.
        if (wasClick && previous is { } from && CanConnect && handle.Connectable)
        {
            _noClick = true;
            _from = from;
            _cursorFlow = _startFlow;
            _candidate = FindCandidate(_startFlow);
            await FinishConnect();
            return;
        }

        // Alt+click on a handle (Gestures.DisconnectHandle) deletes its edges, as Nodify disconnects a connector; it is not a click on the node or
        // the pane.
        if (Makes(Gestures?.DisconnectHandle, e) && !IsLocked)
        {
            _noClick = true;
            await DisconnectHandle(nodeId, handle.Id, handle.Type);
            return;
        }

        // A handle from which no connection can start: dragging it moves nothing; a click remains a click on the node.
        if (!CanConnect || !handle.Connectable || !handle.ConnectableStart ||
            Extras(nodeId, handle.Id, handle.Type) is { ConnectableStart: false } or { Connectable: false } ||
            _nodeIndex.TryGetValue(nodeId, out var n) && !n.Connectable)
        {
            _pressedNode = nodeId;
            return;
        }
        _from = (nodeId, handle);
        _cursorFlow = _startFlow;
        _mode = Mode.Connect;
        _threshold = ConnectionDragThreshold;
        _connectArgs = StartArgs(nodeId, handle);
        if (AutoPanOnConnect) StartAutoPan();
        await OnConnectStart.InvokeAsync(_connectArgs);
    }

    // The start of a wire, with the ViewModels of its end (with NodesSource): its node and its port.
    private ConnectStartEventArgs StartArgs(string nodeId, HandleInfo handle) =>
        new(nodeId, handle.Id, handle.Type)
        {
            Model = _nodeSource?.ModelOf(nodeId), Port = handle.Id is { } id ? _nodeSource?.PortAt(nodeId, id) : null
        };

    internal void StartResize(string nodeId, ResizeDirection direction, ResizeOptions options, PointerEventArgs e)
    {
        BeginGesture(e);
        if ((int)e.Button != 0 || IsLocked || !_nodeIndex.TryGetValue(nodeId, out var n) || n.Width is not { } w || n.Height is not { } h) return;
        _resize = (nodeId, direction, new Rect(n.Position.X, n.Position.Y, n.FixedWidth ?? w, n.FixedHeight ?? h), options);
        _mode = Mode.Resize;
        _threshold = 0;
        PushHistory();
        _ = ApplyNodeChanges([new NodeInteractionChange(nodeId, Resizing: true)]);
        options.Started?.Invoke(new ResizeInfo(nodeId, direction, _resize.Value.Start, _resize.Value.Start));
    }

    internal void StartRotate(string nodeId, double snap, PointerEventArgs e)
    {
        BeginGesture(e);
        if ((int)e.Button != 0 || IsLocked || !_nodeIndex.TryGetValue(nodeId, out var n) || n.Width is not { } w || n.Height is not { } h) return;
        var p = AbsolutePosition(nodeId);
        var center = new XYPosition(p.X + w / 2, p.Y + h / 2);
        _rotate = (nodeId, center, snap);
        _mode = Mode.Rotate;
        _threshold = 0;
        PushHistory();
    }

    // ---------- Pointer tracking (called by the JS bridge) ----------

    [JSInvokable]
    public Task OnPointerMove(double clientX, double clientY, bool shift, bool ctrl) => InvokeAsync(async () =>
    {
        _pointer = Rel(clientX, clientY);
        var dx = _pointer.X - _startPointer.X;
        var dy = _pointer.Y - _startPointer.Y;
        _pressDistance = Math.Max(_pressDistance, Math.Abs(dx) + Math.Abs(dy));
        if (_mode == Mode.None) return;
        var first = false;
        if (!_moved)
        {
            if (Math.Sqrt(dx * dx + dy * dy) <= _threshold) return;
            _moved = true;
            first = true;
        }

        // A call from the JS bridge renders nothing by itself. A bound list (@bind-Nodes), a parent that redraws on a notification,
        // the viewport, the wire or the rectangle already drew the step; otherwise (a NodesSource whose ViewModels do not notify X
        // and Y, Nodes without a binding) the node would only move on release.
        var renders = _renderCount;
        await ApplyGesture(first, shift);
        if (_renderCount == renders) StateHasChanged();
    });

    private async Task ApplyGesture(bool first, bool shift = false)
    {
        var flow = ScreenToFlow(_pointer);
        switch (_mode)
        {
            case Mode.Pan:
                if (first) await NotifyKeepingLayer(() => OnMoveStart.InvokeAsync(Viewport));
                await SetViewport(new Viewport(_startViewport.X + _pointer.X - _startPointer.X,
                    _startViewport.Y + _pointer.Y - _startPointer.Y, _startViewport.Zoom));
                break;
            case Mode.DragNodes:
                await DragTo(flow.X - _startFlow.X, flow.Y - _startFlow.Y, first);
                break;
            case Mode.Connect:
            case Mode.Reconnect:
                if (first && _mode == Mode.Reconnect && _reconnect is { } started && _from is { } anchor)
                {
                    // The reconnection starts at the first movement, with the same events as in WPF.
                    _connectArgs = StartArgs(anchor.NodeId, anchor.Handle) with { IsReconnection = true };
                    if (AutoPanOnConnect) StartAutoPan();
                    await OnConnectStart.InvokeAsync(_connectArgs);
                    await OnReconnectStart.InvokeAsync(started.Edge);
                }

                _cursorFlow = flow;
                _candidate = FindCandidate(flow);
                _keepsNextRender = true; // the wire is outside the layer
                StateHasChanged();
                break;
            case Mode.Box:
                if (first) await OnSelectionStart.InvokeAsync();
                _boxEnd = _pointer;
                UpdateBoxSelection();
                _keepsNextRender = true; // the rectangle is outside the layer; a changed selection is reported by its changes
                StateHasChanged();
                break;
            case Mode.Cut:
                _cutEnd = _pointer;
                _keepsNextRender = true; // the line is outside the layer
                StateHasChanged();
                break;
            case Mode.Resize:
                await ResizeTo(flow.X - _startFlow.X, flow.Y - _startFlow.Y);
                break;
            case Mode.Rotate:
                await RotateTo(flow, shift);
                break;
        }
    }

    /// <summary>
    ///     The JS bridge got no answer to a release (connection cut): the gesture still in progress is abandoned.
    ///     Has no effect if the release did arrive.
    /// </summary>
    [JSInvokable]
    public Task OnGestureLost() => _mode == Mode.None
        ? Task.CompletedTask
        : OnPointerUp(_left + _pointer.X * _scaleX, _top + _pointer.Y * _scaleY, false, true);

    [JSInvokable]
    public Task OnPointerUp(double clientX, double clientY, bool shift, bool cancelled) => InvokeAsync(async () =>
    {
        _pointer = Rel(clientX, clientY);
        var mode = _mode;
        _mode = Mode.None;
        StopAutoPan();
        var pointer = MakePointer(_pointer, shift);
        // The largest distance travelled counts: a drag that came back to its start is not a click; a drag threshold
        // larger than the tolerance keeps the click up to it.
        var distance = Math.Max(_pressDistance, Math.Abs(_pointer.X - _startPointer.X) + Math.Abs(_pointer.Y - _startPointer.Y));
        var clicked = ViewLogic.IsClick(distance, mode switch
        {
            Mode.DragNodes => NodeDragThreshold,
            Mode.Pan => PaneDragThreshold,
            _ => 0
        });
        _rightDragged = _pressedButton == 2 && mode == Mode.Pan && _moved;
        switch (mode)
        {
            case Mode.Pan when _moved:
                await NotifyKeepingLayer(() => OnMoveEnd.InvokeAsync(Viewport));
                break;
            case Mode.DragNodes when _moved:
                await FinishDrag(pointer);
                break;
            case Mode.Connect:
                if (cancelled)
                {
                    _candidate = null; // abandoned: the gesture ends without a connection
                    await FinishConnect();
                }
                else if (!clicked || !ConnectOnClick) await FinishConnect();
                else await BeginClickConnect();

                break;
            case Mode.Reconnect when _moved:
                if (cancelled) _candidate = null;
                await FinishReconnect();
                break;
            case Mode.Box when _moved:
                await OnSelectionEnd.InvokeAsync();
                break;
            case Mode.Cut when !clicked && !cancelled:
                await CutEdges(_startFlow, ScreenToFlow(_pointer));
                break;
            case Mode.Resize:
                await FinishResize();
                break;
            case Mode.Rotate:
                await ApplyNodeChanges(_rotate is { } r ? [new NodeInteractionChange(r.NodeId, Resizing: false)] : []);
                break;
        }

        // Only the left button clicks: a right or middle click does not deselect and does not raise OnPaneClick.
        if (clicked && !cancelled && !_noClick && _pressedButton == 0 && mode is not (Mode.Resize or Mode.Rotate or Mode.Connect))
            await HandleClick(mode, pointer);

        if (!_clickMode)
        {
            _from = null;
            _candidate = null;
        }

        _dragStart = new();
        _pressedNode = _pressedEdge = null;
        _resize = null;
        _rotate = null;
        _reconnect = null;
        _moved = false;
        // The end of a pan changes nothing in the drawing; what a click changes (selection) is reported by the changes.
        if (mode == Mode.Pan && !_clickMode) _keepsNextRender = true;
        else _forceLayer = true;
        StateHasChanged();
    });

    private async Task HandleClick(Mode mode, FlowPointer pointer)
    {
        if (_pressedNode != null && _nodeIndex.TryGetValue(_pressedNode, out var n))
        {
            // The selection is made on press; a click within a multiple selection keeps it, as in WPF.
            if (_pendingSelect == n.Id && CanSelect) await SelectOnly(n.Id, null);

            var args = NodeArgs(_nodeIndex[n.Id], pointer);
            await RaiseClick(() => OnNodeClick.InvokeAsync(args), OnNodeDoubleClick.HasDelegate);
        }
        else if (_pressedEdge != null)
        {
            var edge = Edges.FindById(_pressedEdge);
            if (edge != null)
                await RaiseClick(async () =>
                {
                    await OnEdgeClick.InvokeAsync(new EdgeEventArgs(edge, pointer));
                    // After the click, as in WPF.
                    if (Gestures?.SplitEdge is { Clicks: 1 } split && split.Matches(Modifiers(pointer.Shift, pointer.Ctrl, pointer.Alt, pointer.Meta)))
                        await SplitEdge(edge.Id, pointer.Flow);
                }, OnEdgeDoubleClick.HasDelegate);
        }
        else if (mode is Mode.Pan or Mode.None or Mode.Box or Mode.Cut)
        {
            if (!_pressedMulti && !(_clickMode && mode == Mode.None)) await ClearSelection();
            await OnPaneClick.InvokeAsync(new PaneEventArgs(pointer));
        }
    }

    // ---------- Drag ----------

    private IReadOnlyList<Node> DraggedNodes()
    {
        // At every move of a drag: an array of the right size, no enumerator chain.
        var nodes = new Node[_dragStart.Count];
        var i = 0;
        foreach (var id in _dragStart.Keys) nodes[i++] = _nodeIndex[id];
        return nodes;
    }

    private async Task DragTo(double dx, double dy, bool first)
    {
        if (first)
        {
            _pendingSelect = null; // SelectNodesOnDrag false: a dragged node stays unselected
            PushHistory();
            var start = DraggedNodes();
            var args = new NodeDragEventArgs(_nodeIndex[_pressedNode ?? start[0].Id], start, MakePointer(_pointer));
            await OnNodeDragStart.InvokeAsync(args);
            if (start.Count > 1) await OnSelectionDragStart.InvokeAsync(args);
            // A node dragged without a prior selection (SelectNodesOnDrag false) stays unselected.
        }

        // One array of the right size: this runs at every mouse move.
        var changes = new NodeChange[first ? _dragStart.Count * 2 : _dragStart.Count];
        var i = 0;
        foreach (var (id, start) in _dragStart)
        {
            if (first) changes[i++] = new NodeInteractionChange(id, true);
            var pos = new XYPosition(start.X + dx, start.Y + dy);
            if (SnapGrid is { } g and > 0) pos = ViewportMath.SnapPosition(pos, g, g);
            pos = ConstrainPosition(_nodeIndex[id], pos);
            changes[i++] = new NodePositionChange(id, pos);
        }

        await ApplyNodeChanges(changes);
        await ExpandParents();
        if (!OnNodeDrag.HasDelegate && !OnSelectionDrag.HasDelegate) return; // arguments only when listened to, as in WPF
        var moved = DraggedNodes();
        var drag = new NodeDragEventArgs(_nodeIndex[_pressedNode ?? moved[0].Id], moved, MakePointer(_pointer));
        await OnNodeDrag.InvokeAsync(drag);
        if (moved.Count > 1) await OnSelectionDrag.InvokeAsync(drag);
    }

    /// <summary>Enlarges the parents that the moved children overflow (<see cref="ParentExpansion" />).</summary>
    private async Task ExpandParents()
    {
        if (_tree.Depths.Count == 0) return;
        _rawLookup ??= id => _nodeIndex.GetValueOrDefault(id);
        var moved = ViewLogic.KeysOf(_dragStart);
        foreach (var parentId in ParentExpansion.Parents(moved, _rawLookup))
        {
            if (ParentExpansion.Compute(parentId, moved, _rawLookup, Nodes, NodeOrigin) is not { } expansion) continue;
            if (expansion.Shift != XYPosition.Zero)
                foreach (var id in ViewLogic.KeysOf(_dragStart)) // a gesture that ended in the meantime emptied _dragStart
                    if (_nodeIndex.GetValueOrDefault(id)?.ParentId == parentId)
                        _dragStart[id] -= expansion.Shift; // the movement in progress is measured in the new frame

            await ApplyNodeChanges(expansion.Changes);
        }
    }

    /// <summary>Applies <c>Node.Extent</c>, <c>ExtentParent</c> and <see cref="NodeExtent" /> to a stored position.</summary>
    private XYPosition ConstrainPosition(Node n, XYPosition pos) =>
        NodeConstraints.Constrain(n, pos, n.ParentId != null ? _absNodes.GetValueOrDefault(n.ParentId) : null, NodeExtent, NodeOrigin);

    private async Task FinishDrag(FlowPointer pointer)
    {
        var nodes = DraggedNodes();
        await ApplyNodeChanges(ViewLogic.DraggingChanges(_dragStart.Keys, dragging: false));
        var final = DraggedNodes();
        var args = new NodeDragEventArgs(_nodeIndex[_pressedNode ?? nodes[0].Id], final, pointer);
        await OnNodeDragStop.InvokeAsync(args);
        if (final.Count > 1) await OnSelectionDragStop.InvokeAsync(args);
        // Without a selection at the start (SelectNodesOnDrag false), the dragged node is not selected: nothing to do.
    }

    // ---------- Resize, rotate ----------

    private async Task ResizeTo(double dx, double dy)
    {
        if (_resize is not { } r) return;
        var o = r.Options;
        var rect = NodeResize.Resize(r.Direction, r.Start, dx, dy, o.MinWidth, o.MinHeight, o.MaxWidth, o.MaxHeight, o.KeepAspectRatio);
        if (o.ShouldResize?.Invoke(r.Direction, rect) == false) return;
        var movesOrigin = Math.Abs(rect.X - r.Start.X) > 0.001 || Math.Abs(rect.Y - r.Start.Y) > 0.001;
        await ApplyNodeChanges([new NodeResizeChange(r.NodeId, rect.Width, rect.Height, movesOrigin ? new XYPosition(rect.X, rect.Y) : null)]);
        o.Resizing?.Invoke(new ResizeInfo(r.NodeId, r.Direction, r.Start, rect));
    }

    private async Task FinishResize()
    {
        if (_resize is not { } r) return;
        await ApplyNodeChanges([new NodeInteractionChange(r.NodeId, Resizing: false)]);
        var n = _nodeIndex[r.NodeId];
        var current = new Rect(n.Position.X, n.Position.Y, n.FixedWidth ?? n.Width ?? r.Start.Width, n.FixedHeight ?? n.Height ?? r.Start.Height);
        r.Options.Ended?.Invoke(new ResizeInfo(r.NodeId, r.Direction, r.Start, current));
    }

    private async Task RotateTo(XYPosition flow, bool shift)
    {
        if (_rotate is not { } r || !_nodeIndex.TryGetValue(r.NodeId, out var n)) return;
        var angle = NodeRotation.Resolve(NodeRotation.AngleTo(r.Center, flow), shift, r.Snap);
        await ApplyNodeChanges([new NodeReplaceChange(n.Id, n with { Rotation = Math.Round(angle, 2) })]);
    }

    // ---------- Connection ----------

    private (string NodeId, HandleInfo Handle)? FindCandidate(XYPosition flow)
    {
        _candidateValid = false;
        _candidatePending = false;
        if (_from is not { } from)
        {
            CancelAsyncValidation();
            return null;
        }

        var hit = ConnectionSearch.FindCandidate(new HandleRef(from.NodeId, from.Handle), flow, ConnectionRadius / Viewport.Zoom, ConnectionMode,
            _handles, id => _absNodes.GetValueOrDefault(id), ConnectAnywhereOnNode);
        if (hit == null)
        {
            CancelAsyncValidation();
            return null;
        }

        var target = (hit.NodeId, hit.Info);
        var built = TryBuild(from, target);
        if (built == null || IsValidConnectionAsync == null)
        {
            CancelAsyncValidation();
            _candidateValid = built != null;
        }
        else
        {
            // Synchronous checks passed: the asynchronous validator decides; the answer of the hover is reused on every move.
            var validation = BeginAsyncValidation(built);
            _candidatePending = validation.Result == null;
            _candidateValid = validation.Result == true;
        }

        return target;
    }

    /// <summary>Starts (or keeps, if it is the same connection) the asynchronous validation of <paramref name="connection" />.</summary>
    private AsyncValidation BeginAsyncValidation(Connection connection) =>
        AsyncValidation.Begin(ref _asyncValidation, connection, RunAsyncValidator);

    private async Task<bool> RunAsyncValidator(AsyncValidation validation)
    {
        var connection = validation.Connection;
        var token = validation.Cts.Token;
        var ok = await Connections.IsValidAsync(connection, IsValidConnectionAsync, token);
        if (token.IsCancellationRequested) return false;
        validation.Result = ok;
        // The answer arrives while the wire still hovers the handle: the handle changes from pending to valid or refused.
        await InvokeAsync(() =>
        {
            if (token.IsCancellationRequested || _candidate is not { } c || _from is not { } f ||
                Connections.Create(f.NodeId, f.Handle.Id, f.Handle.Type, c.NodeId, c.Handle.Id)
                != connection with { SourceModel = null, TargetModel = null, SourcePort = null, TargetPort = null }) return; // the same ends, whatever the ViewModels
            _candidatePending = false;
            _candidateValid = ok;
            _keepsNextRender = true; // the wire is outside the layer
            StateHasChanged();
        });
        return ok;
    }

    private void CancelAsyncValidation() => AsyncValidation.Cancel(ref _asyncValidation);

    /// <summary>
    ///     Final decision on release: the connection if it is accepted, waiting for the asynchronous validator if it has not
    ///     answered yet (<c>null</c> if refused).
    /// </summary>
    private async Task<Connection?> ConfirmAsync(Connection? connection)
    {
        if (connection == null || IsValidConnectionAsync == null) return connection;
        var ok = await BeginAsyncValidation(connection).Task;
        return ok ? connection : null;
    }

    /// <summary>The connection from <paramref name="from" /> to <paramref name="to" />, or <c>null</c> if it is refused (duplicate, validators).</summary>
    private Connection? TryBuild((string NodeId, HandleInfo Handle) from, (string NodeId, HandleInfo Handle) to) =>
        ConnectionSearch.Validate(new HandleRef(from.NodeId, from.Handle), new HandleRef(to.NodeId, to.Handle), Edges, _reconnect?.Edge.Id,
            IsValidConnection, _nodeSource, out var c)
            ? c
            : null;

    private Edge NewEdge(Connection c)
    {
        var id = GraphQueries.ConnectionId(c.Source, c.SourceHandle, c.Target, c.TargetHandle);
        var edge = new Edge(id, c.Source, c.Target, c.SourceHandle, c.TargetHandle, DefaultEdgeType);
        return DefaultEdgeOptions?.Invoke(edge) ?? edge;
    }

    private async Task FinishConnect()
    {
        var from = _from;
        var candidate = _candidate;
        var args = _connectArgs ?? (from is { } f ? StartArgs(f.NodeId, f.Handle) : null);
        Connection? connection = null;
        var wasClick = _clickMode;
        _clickMode = false;
        // With an asynchronous validator, the release waits for its answer (the gesture state stays as it is meanwhile).
        if (from is { } fr && candidate is { } to) connection = await ConfirmAsync(TryBuild(fr, to));
        CancelAsyncValidation();
        _from = null;
        _candidate = null;
        _forceLayer = true; // the wire disappears
        if (connection != null)
        {
            await OnConnect.InvokeAsync(connection);
            if (from is { } cf) await (Extras(cf.NodeId, cf.Handle.Id, cf.Handle.Type)?.Connected.InvokeAsync(connection) ?? Task.CompletedTask);
            if (candidate is { } ct) await (Extras(ct.NodeId, ct.Handle.Id, ct.Handle.Type)?.Connected.InvokeAsync(connection) ?? Task.CompletedTask);
            // In controlled mode, OnConnect is enough: requesting the addition as well would create a second edge (as in WPF).
            if (AutoApplyChanges && AutoConnect)
            {
                PushHistory();
                await ApplyEdgeChanges([new EdgeAddChange(NewEdge(connection))]);
            }
        }

        if (args != null)
        {
            var end = new ConnectEndEventArgs(args, connection, connection != null, MakePointer(_pointer));
            await (wasClick ? OnClickConnectEnd : OnConnectEnd).InvokeAsync(end);
        }

        _connectArgs = null;
    }

    private async Task BeginClickConnect()
    {
        if (_from is not { } f) return;
        _clickMode = true;
        _forceLayer = true;
        await OnClickConnectStart.InvokeAsync(StartArgs(f.NodeId, f.Handle));
    }

    private async Task CancelClickConnect()
    {
        if (!_clickMode) return;
        var args = _from is { } f ? StartArgs(f.NodeId, f.Handle) : null;
        _clickMode = false;
        _from = null;
        _candidate = null;
        CancelAsyncValidation();
        _connectArgs = null;
        if (args != null) await OnClickConnectEnd.InvokeAsync(new ConnectEndEventArgs(args, null, false, MakePointer(_pointer)));
        Refresh();
    }

    /// <summary>Movement without a button pressed: makes the click-to-connect wire follow.</summary>
    private Task OnHoverMove(PointerEventArgs e)
    {
        _pointer = Rel(e.ClientX, e.ClientY);
        if (_clickMode)
        {
            _cursorFlow = ScreenToFlow(_pointer);
            _candidate = FindCandidate(_cursorFlow);
        }

        // A hovered element may have disappeared without a "pointerleave".
        if (_hoverElement is ['n', ':', .. var gone] && !_nodeIndex.ContainsKey(gone)) _hoverElement = null;
        return _hoverElement == null ? OnPaneMouseMove.InvokeAsync(new PaneEventArgs(MakePointer(e))) : Task.CompletedTask;
    }

    private EventCallback<PointerEventArgs> HoverMoveHandler => _clickMode || OnPaneMouseMove.HasDelegate ? Cb(OnHoverMove) : default;

    private async Task FinishReconnect()
    {
        if (_reconnect is not { } r || _from is not { } from)
        {
            return;
        }

        Connection? connection = null;
        var confirmed = _candidate is { } cand ? await ConfirmAsync(TryBuild(from, cand)) : null;
        CancelAsyncValidation();
        if (confirmed is { } built)
        {
            connection = built;
            // The edge as it is now: the press selected it since the gesture retained it.
            var current = Edges.FindById(r.Edge.Id) ?? r.Edge;
            var list = GraphQueries.ReconnectEdge(current, connection, Edges, shouldReplaceId: false);
            if (!ReferenceEquals(list, Edges))
            {
                var updated = list.FindById(r.Edge.Id)!;
                PushHistory();
                await ApplyEdgeChanges([new EdgeReplaceChange(r.Edge.Id, updated)]);
                await OnReconnect.InvokeAsync(new ReconnectEventArgs(r.Edge, connection));
            }
            else connection = null;
        }

        _from = null;
        _candidate = null;
        await OnReconnectEnd.InvokeAsync(new ReconnectEndEventArgs(r.Edge, r.Moving, connection));
        if (_connectArgs is { } args)
            await OnConnectEnd.InvokeAsync(new ConnectEndEventArgs(args, connection, connection != null, MakePointer(_pointer)));
        _connectArgs = null;
    }

    /// <summary>Path of the connection wire in progress (flow coordinates), or <c>null</c> if there is none.</summary>
    private string? ConnectionPath()
    {
        if (!ShowsConnection || _from is not { } from) return null;
        if (!_absNodes.TryGetValue(from.NodeId, out var n)) return null;
        var start = GraphUtils.GetHandlePosition(n, from.Handle.Position, from.Handle);
        var startSide = GraphUtils.GetHandleSide(n, from.Handle.Position);
        var endSide = ViewLogic.Opposite(startSide);
        var end = _cursorFlow;
        if (_candidate is { } cand && _absNodes.TryGetValue(cand.NodeId, out var cn))
        {
            end = GraphUtils.GetHandlePosition(cn, cand.Handle.Position, cand.Handle);
            endSide = GraphUtils.GetHandleSide(cn, cand.Handle.Position);
        }

        return ViewLogic.ConnectionLine(ConnectionLineType, start, startSide, end, endSide).Path;
    }

    private ConnectionState CurrentConnectionState()
    {
        var inProgress = ShowsConnection;
        return new ConnectionState(inProgress, _from?.NodeId, _from?.Handle.Id, _from?.Handle.Type,
            _candidate?.NodeId, _candidate?.Handle.Id, _candidate != null && _candidateValid, _cursorFlow, inProgress ? ConnectionPath() : null)
        {
            IsValidating = _candidate != null && _candidatePending
        };
    }

    // ---------- Cutting line ----------

    private XYPosition _cutEnd; // pixels, relative to the container

    private (XYPosition From, XYPosition To) CutLine() => (FlowToScreen(_startFlow), _cutEnd); // the start follows the background

    // ---------- Selection rectangle ----------

    private string BoxStyle()
    {
        var origin = FlowToScreen(_startFlow); // the start point follows the background when the view scrolls
        var x = Math.Min(origin.X, _boxEnd.X);
        var y = Math.Min(origin.Y, _boxEnd.Y);
        // Formatted straight into the result: one string per move of the rectangle.
        return string.Create(CultureInfo.InvariantCulture, stackalloc char[128],
            $"left:{x:0.###}px;top:{y:0.###}px;width:{Math.Abs(_boxEnd.X - origin.X):0.###}px;height:{Math.Abs(_boxEnd.Y - origin.Y):0.###}px;");
    }

    private void UpdateBoxSelection()
    {
        var area = SelectionOps.Area(_startFlow, ScreenToFlow(_boxEnd));
        SelectionOps.Box(area, _absNodes.Values, Edges, SelectionMode, _boxNodes, _boxEdges);
        if (_pressedMulti) _boxNodes.UnionWith(_boxBase);
        var (nodeChanges, edgeChanges) = SelectionOps.Select(Nodes, Edges, _boxNodes, _boxEdges, false, CanSelect);
        if (nodeChanges.Count > 0) _ = ApplyNodeChanges(nodeChanges);
        if (edgeChanges.Count > 0) _ = ApplyEdgeChanges(edgeChanges);
    }

    private HashSet<string> _boxBase = new();

    // Reused at each move of the selection rectangle.
    private readonly HashSet<string> _boxNodes = new(), _boxEdges = new();

    // ---------- Automatic scrolling near the edges ----------

    private const int AutoPanPeriod = 16; // milliseconds from one step to the next

    private CancellationTokenSource? _autoPan;
    private bool _deferViewportRender; // the auto-pan step draws the view and the gesture at once
    private int _renderCount;

    private void StartAutoPan()
    {
        if (_autoPan != null) return;
        _autoPan = new CancellationTokenSource();
        _ = AutoPanLoop(_autoPan.Token);
    }

    private void StopAutoPan()
    {
        _autoPan?.Cancel();
        _autoPan?.Dispose();
        _autoPan = null;
    }

    // A step only starts once the previous one is done: with a periodic timer, the steps of a large graph, longer than the
    // period, pile up and the browser no longer gets to paint or to read the pointer.
    private async Task AutoPanLoop(CancellationToken stop)
    {
        var step = new System.Diagnostics.Stopwatch();
        try
        {
            await Task.Delay(30, stop);
            while (!stop.IsCancellationRequested)
            {
                step.Restart();
                await InvokeAsync(AutoPanTick);
                // After a long step, a whole period without work: a shorter pause does not guarantee that a frame is painted.
                var spent = (int)step.ElapsedMilliseconds;
                await Task.Delay(spent <= AutoPanPeriod / 2 ? AutoPanPeriod - spent : AutoPanPeriod, stop);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task AutoPanTick()
    {
        if (_mode == Mode.None || !_moved || _width <= 0) return;
        var (dx, dy) = AutoPan.Delta(_pointer.X, _pointer.Y, _width, _height, AutoPanSpeed);
        if (dx == 0 && dy == 0) return;
        var renders = _renderCount;
        _deferViewportRender = true;
        try
        {
            await SetViewport(ViewportMath.PanBy(Viewport, dx, dy));
        }
        finally
        {
            _deferViewportRender = false;
        }

        if (_mode is Mode.DragNodes or Mode.Connect or Mode.Reconnect or Mode.Box) await ApplyGesture(false);
        // A bound list (@bind-Nodes), the wire or the rectangle already drew the step; otherwise it is drawn here.
        if (_renderCount != renders) return;
        _keepsNextRender = true;
        StateHasChanged();
    }
}
