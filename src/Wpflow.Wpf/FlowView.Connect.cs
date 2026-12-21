using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Wpflow.Core;

namespace Wpflow.Wpf;

// Connections (preview, snapping, validation, reconnection) and the selection rectangle.
public partial class FlowView
{
    private ContentControl? _connectionHost; // free rendering of the preview (ConnectionLineTemplate)
    private readonly List<Handle> _statusHandles = new();
    private HandleRef? _statusTarget;
    private bool? _statusValid;

    private void UpdateConnectionLine(XYPosition mouseFlow)
    {
        if (_connectFrom is { } from) UpdateConnectionLine(from, mouseFlow);
    }

    /// <summary>Redraws the preview of a connection starting from <paramref name="from" />, snapped to the closest handle if there is one.</summary>
    private void UpdateConnectionLine(HandleRef from, XYPosition mouseFlow)
    {
        if (_connectionPath == null || !_nodeIndex.TryGetValue(from.NodeId, out var node)) return;
        var start = GraphUtils.GetHandlePosition(node, from.Info.Position, from.Info);
        var target = FindCandidate(from, mouseFlow);
        var valid = ResolveValidity(from, target);

        var end = mouseFlow;
        var startSide = GraphUtils.GetHandleSide(node, from.Info.Position);
        var endSide = ViewLogic.Opposite(startSide);
        if (target != null && _nodeIndex.TryGetValue(target.NodeId, out var targetNode))
        {
            end = GraphUtils.GetHandleCenter(targetNode, target.Info); // the wire snaps to the handle
            endSide = GraphUtils.GetHandleSide(targetNode, target.Info.Position);
        }

        var path = ViewLogic.ConnectionLine(ConnectionLineType, start, startSide, end, endSide);

        var state = new FlowConnectionState(from.NodeId, from.Info.Id, from.Info.Type, startSide, start, end,
            target?.NodeId, target?.Info.Id, valid, _reconnecting != null);
        SetConnectionState(state);
        ApplyHandleStatus(from, target, valid);

        var geometry = Geometry.Parse(path.Path);
        if (ConnectionLineTemplate is { } template)
        {
            if (_connectionHost == null)
            {
                _connectionHost = new ContentControl { IsHitTestVisible = false, Focusable = false, IsTabStop = false };
                _viewportGrid?.Children.Add(_connectionHost);
            }

            geometry.Freeze();
            _connectionPath.Data = null;
            _connectionHost.Visibility = Visibility.Visible;
            if (!ReferenceEquals(_connectionHost.ContentTemplate, template)) _connectionHost.ContentTemplate = template;
            _connectionHost.Content = new ConnectionLineContext(geometry, path.Path, new Point(start.X, start.Y),
                new Point(end.X, end.Y), from.Info.Position, endSide, valid, state);
        }
        else
        {
            if (_connectionHost != null) _connectionHost.Visibility = Visibility.Collapsed;
            _connectionPath.Data = geometry;
        }
    }

    /// <summary>Clears the preview, the connection state and the visual states of the handles.</summary>
    private void ClearConnectionLine()
    {
        if (_clickConnect != null) return; // a click-to-connect stays displayed until the second click
        if (_connectionPath != null) _connectionPath.Data = null;
        if (_connectionHost != null)
        {
            _connectionHost.Content = null;
            _connectionHost.Visibility = Visibility.Collapsed;
        }

        SetConnectionState(null);
        ApplyHandleStatus(null, null, null);
    }

    /// <summary>Marks the handles concerned (origin, valid or refused target); does nothing as long as the target does not change.</summary>
    private void ApplyHandleStatus(HandleRef? origin, HandleRef? target, bool? valid)
    {
        if (origin != null && _statusHandles.Count > 0 && _statusTarget == target && _statusValid == valid) return;
        foreach (var h in _statusHandles) h.ConnectionStatus = HandleConnectionStatus.None;
        _statusHandles.Clear();
        _statusTarget = target;
        _statusValid = valid;
        if (origin == null) return;
        Mark(origin, HandleConnectionStatus.Origin);
        if (target != null)
            Mark(target, valid switch
            {
                true => HandleConnectionStatus.Valid,
                false => HandleConnectionStatus.Invalid,
                null => HandleConnectionStatus.Pending
            });
    }

    private readonly HandleLinks _handleLinks = new();

    /// <summary>Sets <see cref="Handle.IsConnected" /> on the handles of every node shown (after edges were added or removed).</summary>
    private void ShowHandleLinks()
    {
        foreach (var host in _hosts.Values) ShowHandleLinks(host);
    }

    private void ShowHandleLinks(NodeHost host)
    {
        if (host.Node is not { } node) return;
        var elements = host.HandleElements;
        for (var i = 0; i < elements.Count; i++)
        {
            var h = elements[i];
            var connected = _handleLinks.IsConnected(node.Id, h.Id, h.Type, host.Handles);
            if (h.IsConnected != connected) h.SetCurrentValue(Handle.IsConnectedProperty, connected);
        }
    }

    private void Mark(HandleRef reference, HandleConnectionStatus status)
    {
        if (FindHandleElement(reference) is not { } handle) return;
        handle.ConnectionStatus = status;
        _statusHandles.Add(handle);
    }

    /// <summary>Ends the gesture: makes the connection if possible, then notifies <see cref="ConnectEnded" /> (successful or not).</summary>
    private void FinishConnection(XYPosition mouseFlow)
    {
        if (_connectFrom is not { } from) return;
        var reconnecting = _reconnecting;
        var connection = TryConnect(from, mouseFlow, out var target);
        if (reconnecting != null) ReconnectEnded?.Invoke(this, new ReconnectEndEventArgs(reconnecting, connection, mouseFlow));
        RaiseConnectEnded(from, target, connection, mouseFlow);
    }

    /// <summary>Accepted handle closest to the mouse (within <see cref="ConnectionRadius" />), or <c>null</c>.</summary>
    private HandleRef? FindCandidate(HandleRef from, XYPosition mouseFlow) =>
        ConnectionSearch.FindCandidate(from, mouseFlow, ConnectionRadius, ConnectionMode,
            _handleMap, NodeLookup, ConnectAnywhereOnNode);

    /// <summary>Is the connection allowed (duplicate, validators of the view and of the handles)?</summary>
    private bool Validate(HandleRef from, HandleRef target, out Connection connection) =>
        ConnectionSearch.Validate(from, target, Edges, _reconnecting?.Id, IsValidConnection, _nodeSource,
            out connection);

    // ---------- Asynchronous validation (IsValidConnectionAsync) ----------

    private AsyncValidation? _asyncValidation;
    private bool _finishingConnect; // a release is waiting for the asynchronous validator: no new gesture meanwhile

    /// <summary>
    ///     Validity of the connection towards <paramref name="target" />: <c>null</c> without a target or while the
    ///     asynchronous validator has not answered (the target is then <see cref="HandleConnectionStatus.Pending" />).
    /// </summary>
    private bool? ResolveValidity(HandleRef from, HandleRef? target)
    {
        if (target == null || !Validate(from, target, out var connection))
        {
            CancelAsyncValidation();
            return target == null ? null : false;
        }

        if (IsValidConnectionAsync == null)
        {
            CancelAsyncValidation();
            return true;
        }

        return BeginAsyncValidation(connection).Result;
    }

    /// <summary>Starts (or keeps, if it is the same connection) the asynchronous validation of <paramref name="connection" />.</summary>
    private AsyncValidation BeginAsyncValidation(Connection connection) =>
        AsyncValidation.Begin(ref _asyncValidation, connection, RunAsyncValidator);

    private async Task<bool> RunAsyncValidator(AsyncValidation validation)
    {
        var token = validation.Cts.Token;
        var ok = await Connections.IsValidAsync(validation.Connection, IsValidConnectionAsync, token);
        if (token.IsCancellationRequested) return false;
        validation.Result = ok;
        // The answer arrives while the wire still hovers the handle: the handle changes from pending to valid or refused.
        if (!_finishingConnect && ReferenceEquals(_asyncValidation, validation) && (_connectFrom ?? _clickConnect) is { } from)
            UpdateConnectionLine(from, ScreenToFlow(System.Windows.Input.Mouse.GetPosition(this)));
        return ok;
    }

    private void CancelAsyncValidation() => AsyncValidation.Cancel(ref _asyncValidation);

    /// <summary>
    ///     The validation to wait for before ending a connection released at <paramref name="mouseFlow" />, or <c>null</c> if
    ///     the answer is already known (or there is nothing asynchronous to ask): the release then stays synchronous.
    /// </summary>
    private Task<bool>? PendingValidation(HandleRef from, XYPosition mouseFlow)
    {
        if (IsValidConnectionAsync == null) return null;
        if (FindCandidate(from, mouseFlow) is not { } target || !Validate(from, target, out var connection)) return null;
        var validation = BeginAsyncValidation(connection);
        return validation.Result == null ? validation.Task : null;
    }

    /// <summary>Ends the gesture once the asynchronous validator has answered (the state of the gesture is kept until then).</summary>
    private async void FinishConnectionDeferred(XYPosition mouseFlow, Task validation)
    {
        _finishingConnect = true;
        try
        {
            await validation;
            _finishingConnect = false;
            FinishConnection(mouseFlow);
        }
        finally
        {
            _finishingConnect = false;
            EndMode();
        }
    }

    /// <summary>Second click of a two-click connection (on a handle or elsewhere): makes the connection, then ends the preview.</summary>
    private void EndClickConnect(HandleRef armed, bool onHandle)
    {
        HandleRef? target = null;
        Connection? connection = null;
        if (onHandle) connection = TryConnect(armed, _mouseStartFlow, out target);
        CancelAsyncValidation();
        ClearConnectionLine();
        SetConnecting(false);
        ClickConnectEnded?.Invoke(this, EndArgs(_mouseStartFlow, armed, target, connection));
    }

    private async void EndClickConnectDeferred(HandleRef armed, Task validation)
    {
        _finishingConnect = true;
        try
        {
            await validation;
        }
        finally
        {
            _finishingConnect = false;
        }

        EndClickConnect(armed, true);
    }

    private Connection? TryConnect(HandleRef from, XYPosition mouseFlow, out HandleRef? target)
    {
        var connection = TryConnectCore(from, mouseFlow, out target);
        if (connection != null)
        {
            FindHandleElement(from)?.RaiseConnected(connection);
            if (target != null) FindHandleElement(target)?.RaiseConnected(connection);
        }

        return connection;
    }

    private Handle? FindHandleElement(HandleRef reference) =>
        _hosts.TryGetValue(reference.NodeId, out var host)
            ? FindDescendants<Handle>(host).FirstOrDefault(h => h.Id == reference.Info.Id && h.Type == reference.Info.Type
                                                                 && h.Position == reference.Info.Position)
            : null;

    private Connection? TryConnectCore(HandleRef from, XYPosition mouseFlow, out HandleRef? target)
    {
        target = FindCandidate(from, mouseFlow);
        if (target is null || !Validate(from, target, out var connection)) return null;
        // The release has already waited for the asynchronous validator (PendingValidation): its answer is known.
        if (IsValidConnectionAsync != null && BeginAsyncValidation(connection).Result != true) return null;

        if (ConnectCommand is { } command)
        {
            if (!command.CanExecute(connection)) return null; // the ViewModel refuses (validator)
            if (_reconnecting == null)
            {
                PushHistory();
                command.Execute(connection); // it is the one that adds the link
                return connection;
            }
        }

        if (_reconnecting is { } old)
        {
            // Reconnection: the edge keeps its identity, only its ends change.
            PushHistory();
            ApplyEdgeChanges([new EdgeReplaceChange(old.Id, old with
            {
                Source = connection.Source, Target = connection.Target,
                SourceHandle = connection.SourceHandle, TargetHandle = connection.TargetHandle
            })]);
            EdgeReconnected?.Invoke(this, new ReconnectEventArgs(old, connection));
            return connection;
        }

        ConnectRequested?.Invoke(this, new ConnectEventArgs(connection));
        if (AutoApplyChanges && AutoConnect)
        {
            PushHistory();
            var id = GraphQueries.ConnectionId(connection.Source, connection.SourceHandle, connection.Target, connection.TargetHandle);
            var edge = DefaultEdgeOptions is { } defaults
                ? defaults with
                {
                    Id = id, Source = connection.Source, Target = connection.Target,
                    SourceHandle = connection.SourceHandle, TargetHandle = connection.TargetHandle, Selected = false
                }
                : new Edge(id, connection.Source, connection.Target, connection.SourceHandle, connection.TargetHandle);
            ApplyEdgeChanges([new EdgeAddChange(edge)]);
        }

        return connection;
    }

    private HandleRef? FindHandle(string nodeId, string? handleId, HandleType type)
    {
        if (!_handleMap.TryGetValue(nodeId, out var list)) return null;
        foreach (var h in list)
            if (h.Type == type && (handleId == null || h.Id == handleId))
                return new HandleRef(nodeId, h);
        return null;
    }

    /// <summary>If the press falls near an end of the edge, prepares the reconnection of that end.</summary>
    private void PrepareReconnect(string edgeId, XYPosition mouseFlow)
    {
        var edge = Edges.FindById(edgeId);
        if (edge == null || GetEdgeEnds(edge) is not { } ends) return;
        if (ViewLogic.ReconnectedEnd(mouseFlow, ends.Source, ends.Target, ReconnectRadius / Viewport.Zoom) is not { } moving) return;
        var fixedEnd = moving == HandleType.Target
            ? FindHandle(edge.Source, edge.SourceHandle, HandleType.Source)
            : FindHandle(edge.Target, edge.TargetHandle, HandleType.Target);

        if (fixedEnd == null) return;
        _pendingReconnect = (edge, fixedEnd);
        _mode = Mode.ReconnectPending;
    }

    /// <summary>The mouse moved away from the pressed point: the prepared reconnection starts.</summary>
    private void BeginReconnect()
    {
        if (_pendingReconnect is not var (edge, fixedEnd)) return;
        _pendingReconnect = null;
        _reconnecting = edge;
        _connectFrom = fixedEnd;
        _mode = Mode.Connect;
        _connectMoved = true;
        SetConnecting(true);
        StartAutoPanIfEnabled();
        RaiseConnectStarted(fixedEnd, true);
        if (_mode == Mode.Connect) // a handler may have interrupted the gesture
            ReconnectStarted?.Invoke(this,
                new ElementEventArgs(FlowElementKind.Edge, edge.Id, EdgeElement(edge.Id), _mouseStartFlow));
    }

    /// <summary>Area of the selection rectangle in progress, in flow coordinates.</summary>
    private Core.Rect SelectionArea(Point pos) => SelectionOps.Area(_mouseStartFlow, ScreenToFlow(pos));

    private void UpdateSelectionBox(Point pos)
    {
        if (_selectionBox == null) return;
        var origin = FlowToScreen(_mouseStartFlow); // the start point follows the background when the view scrolls
        var x = Math.Min(origin.X, pos.X);
        var y = Math.Min(origin.Y, pos.Y);
        var w = Math.Abs(pos.X - origin.X);
        var h = Math.Abs(pos.Y - origin.Y);
        _selectionBox.Margin = new Thickness(x, y, 0, 0);
        _selectionBox.Width = w;
        _selectionBox.Height = h;
        _selectionBox.Visibility = Visibility.Visible;

        var rect = SelectionArea(pos);
        if (!_selectionStarted)
        {
            _selectionStarted = true;
            SelectionStarted?.Invoke(this, new SelectionBoxEventArgs(rect));
            if (_mode != Mode.Select) return; // a handler interrupted the gesture
        }

        SelectionOps.Box(rect, _nodeIndex.Values, Edges, SelectionMode, _boxNodes, _boxEdges);
        Select(_boxNodes, _boxEdges, false);
    }

    private void UpdateCutLine(Point pos)
    {
        if (_cutLine == null) return;
        var origin = FlowToScreen(_mouseStartFlow); // the start point follows the background when the view scrolls
        (_cutLine.X1, _cutLine.Y1, _cutLine.X2, _cutLine.Y2) = (origin.X, origin.Y, pos.X, pos.Y);
        _cutLine.Visibility = Visibility.Visible;
    }

    // Reused at each move of the selection rectangle.
    private readonly HashSet<string> _boxNodes = new(), _boxEdges = new();
}
