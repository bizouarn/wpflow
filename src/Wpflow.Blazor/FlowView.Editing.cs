using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;

namespace Wpflow.Blazor;

/// <summary>Changes, selection, deletion, clipboard, history and keyboard.</summary>
public partial class FlowView
{
    private GraphHistory? _history;
    private ClipboardData? _clipboard;
    private int _pasteCount;
    private string? _focusedNode;
    private string? _focusedEdge;
    // The edges drawn, and those of the previous render: the two are swapped rather than copied.
    private Dictionary<string, EdgeRenderContext> _edgeContexts = new(), _drawnContexts = new();

    // ---------- Changes ----------

    public async Task ApplyNodeChanges(IReadOnlyList<NodeChange> changes)
    {
        if (changes.Count == 0) return;
        if (Debug) Console.WriteLine(ViewLogic.DescribeChanges(changes, "node"));
        await OnNodesChange.InvokeAsync(changes);
        if (!AutoApplyChanges) return;
        _forceLayer = true;
        var before = Nodes;
        Nodes = Changes.Apply(changes, Nodes);
        // Changes that select nothing leave the selection as it was: the parent that gives the list back does not have it looked
        // for again in every node (each step of a drag).
        if (!ChangesSelection(changes) && ReferenceEquals(_selectionNodes, before)) _selectionNodes = Nodes;
        RebuildIndex(changes);
        _nodeSource?.WriteBack(changes); // a ViewModel that adjusts or refuses a value is read back
        await NodesChanged.InvokeAsync(Nodes);
        if (ChangesSelection(changes)) await AfterSelectionMaybeChanged();
    }

    // A loop and not Any(): this runs at every step of a drag, whose changes are all positions.
    private static bool ChangesSelection(IReadOnlyList<NodeChange> changes)
    {
        for (var i = 0; i < changes.Count; i++)
            if (changes[i] is NodeSelectChange or NodeRemoveChange or NodeAddChange or NodeReplaceChange)
                return true;
        return false;
    }

    private static bool ChangesSelection(IReadOnlyList<EdgeChange> changes)
    {
        for (var i = 0; i < changes.Count; i++)
            if (changes[i] is EdgeSelectChange or EdgeRemoveChange or EdgeAddChange or EdgeReplaceChange)
                return true;
        return false;
    }

    public async Task ApplyEdgeChanges(IReadOnlyList<EdgeChange> changes)
    {
        if (changes.Count == 0) return;
        if (Debug) Console.WriteLine(ViewLogic.DescribeChanges(changes, "edge"));
        await OnEdgesChange.InvokeAsync(changes);
        if (!AutoApplyChanges) return;
        _forceLayer = true;
        var before = Edges;
        Edges = Changes.Apply(changes, Edges);
        if (!ChangesSelection(changes) && ReferenceEquals(_selectionEdges, before)) _selectionEdges = Edges;
        _edgeSource?.WriteBack(changes);
        await EdgesChanged.InvokeAsync(Edges);
        if (ChangesSelection(changes)) await AfterSelectionMaybeChanged();
    }

    // ---------- Selection ----------

    public IReadOnlyList<Node> SelectedNodes => Nodes.SelectedItems();

    public IReadOnlyList<Edge> SelectedEdges => Edges.SelectedItems();

    private async Task AfterSelectionMaybeChanged()
    {
        var hadSelection = _selectionTracker.HasSelection;
        if (!_selectionTracker.Update(Nodes, Edges)) return;
        var nodes = SelectedNodes;
        var edges = SelectedEdges;
        if (AnnounceSelection)
            _announce = (nodes.Count, edges.Count) switch
            {
                (0, 0) => hadSelection ? "Selection cleared" : null,
                (1, 0) => SelectionOps.AnnounceNode(nodes[0], NodeAriaLabelProvider),
                (0, 1) => SelectionOps.AnnounceEdge(edges[0], EdgeAriaLabelProvider),
                _ => $"{nodes.Count + edges.Count} elements selected"
            };
        await OnSelectionChange.InvokeAsync(new SelectionChangeArgs(nodes, edges));
        await ReportBoundSelection();
    }

    /// <summary>
    ///     Selects only this node and/or this edge; <c>null</c>, <c>null</c> clears the selection. Without
    ///     <see cref="ElementsSelectable" />, one can only deselect.
    /// </summary>
    public Task SelectOnly(string? nodeId, string? edgeId) =>
        SelectElements(nodeId == null ? [] : [nodeId], edgeId == null ? [] : [edgeId], false);

    public Task ClearSelection() => SelectOnly(null, null);

    /// <summary>Selects all the nodes and all the edges, as in WPF.</summary>
    public Task SelectAll() =>
        CanSelect ? SelectElements(Nodes.Select(n => n.Id), Edges.Select(e => e.Id), false) : Task.CompletedTask;

    // ---------- Suppression ----------

    /// <summary>Deletes the selected nodes and edges (and the edges connected to the deleted nodes).</summary>
    public Task<bool> DeleteSelected() =>
        DeleteElements(Nodes.SelectedIds(), Edges.SelectedIds());

    /// <summary>
    ///     Deletes elements (<c>deleteElements</c>): non-deletable nodes are ignored, the descendants and the
    ///     connected edges follow. <see cref="OnBeforeDelete" /> can refuse. Returns true if something was deleted.
    /// </summary>
    public async Task<bool> DeleteElements(IEnumerable<string>? nodeIds, IEnumerable<string>? edgeIds = null)
    {
        if (GraphDeletion.Plan(Nodes, Edges, nodeIds, edgeIds) is not { } plan) return false;
        var nodeSet = plan.Nodes;
        var edges = Edges.Where(e => plan.Edges.Contains(e.Id) || plan.EdgesOfNodes.Contains(e.Id)).ToList();
        var request = new DeleteRequest(Nodes.Where(n => nodeSet.Contains(n.Id)).ToList(), edges);
        if (OnBeforeDelete != null && !await OnBeforeDelete(request)) return false;

        PushHistory();
        await ApplyEdgeChanges(edges.Select(EdgeChange (e) => new EdgeRemoveChange(e.Id)).ToList());
        await ApplyNodeChanges(nodeSet.Select(NodeChange (id) => new NodeRemoveChange(id)).ToList());
        // Controlled mode: during a browser event, Blazor defers the render of the parent; we let it happen,
        // so that the new selection is announced before OnDelete, as in WPF.
        if (!AutoApplyChanges) await Task.Yield();
        await OnDelete.InvokeAsync(request);
        return true;
    }

    /// <summary>
    ///     Deletes the edges that end at a handle (as Nodify disconnects a connector; the gesture is Alt+click on the handle), like
    ///     <see cref="DeleteElements" />: non-deletable edges stay and <see cref="OnBeforeDelete" /> can refuse. A <c>null</c>
    ///     <paramref name="handleId" /> is the handle without id. Returns <c>false</c> if nothing is deleted.
    /// </summary>
    public Task<bool> DisconnectHandle(string nodeId, string? handleId, HandleType type)
    {
        var edges = HandleLinks.EdgesAt(Edges, nodeId, handleId, type, HandlesOf(nodeId));
        return edges.Count == 0 ? Task.FromResult(false) : DeleteElements(null, edges);
    }

    /// <summary>
    ///     Puts a reroute point on an edge, as the <c>KnotNode</c> of Nodify: adds a node of type <c>knot</c> centered on <paramref name="at" />
    ///     (flow coordinates, drawn by <see cref="FlowKnotNode" />) and replaces the edge with one that ends at it and one that starts from
    ///     it (<see cref="EdgeSplitting.Split" />), as one step of the history. With sources, <see cref="NodeFactory" /> and
    ///     <see cref="EdgeFactory" /> make the new ViewModels. Returns the id of the new node, or <c>null</c> (unknown edge, locked view).
    /// </summary>
    public async Task<string?> SplitEdge(string edgeId, XYPosition at)
    {
        if (IsLocked || Edges.FindById(edgeId) is not { } edge) return null;
        var (knot, into, outOf) = EdgeSplitting.Split(edge, at, Nodes, Edges);
        PushHistory();
        await ApplyNodeChanges([new NodeAddChange(knot)]);
        await ApplyEdgeChanges([new EdgeReplaceChange(edge.Id, into), new EdgeAddChange(outOf)]);
        return knot.Id;
    }

    /// <summary>
    ///     Deletes the edges that the straight line from <paramref name="from" /> to <paramref name="to" /> (flow coordinates) crosses, as
    ///     they are drawn: the cutting line of Nodify, drawn with Alt + drag on the background. It deletes like <see cref="DeleteElements" />
    ///     (non-deletable edges stay, <see cref="OnBeforeDelete" /> can refuse). Returns <c>false</c> if nothing is deleted.
    /// </summary>
    public Task<bool> CutEdges(XYPosition from, XYPosition to)
    {
        var crossed = new List<string>();
        foreach (var drawn in EdgeViews())
            if (EdgeCutting.Crosses(drawn.View.Context.Path.Path, from, to))
                crossed.Add(drawn.View.Edge.Id);
        return crossed.Count == 0 ? Task.FromResult(false) : DeleteElements(null, crossed);
    }

    // ---------- Addition and update ----------

    public Task AddNodes(IEnumerable<Node> nodes) => ApplyNodeChanges(nodes.Select(NodeChange (n) => new NodeAddChange(n)).ToList());

    public Task AddEdges(IEnumerable<Edge> edges) => ApplyEdgeChanges(edges.Select(EdgeChange (e) => new EdgeAddChange(e)).ToList());

    public async Task UpdateNode(string id, Func<Node, Node> update)
    {
        if (_nodeIndex.TryGetValue(id, out var n)) await ApplyNodeChanges([new NodeReplaceChange(id, update(n))]);
    }

    public Task UpdateNodeData(string id, object? data) => UpdateNode(id, n => n with { Data = data });

    public Task UpdateNodeData(string id, Func<object?, object?> update) => UpdateNode(id, n => n with { Data = update(n.Data) });

    public async Task UpdateEdge(string id, Func<Edge, Edge> update)
    {
        var e = Edges.FindById(id);
        if (e != null) await ApplyEdgeChanges([new EdgeReplaceChange(id, update(e))]);
    }

    public Task UpdateEdgeData(string id, object? data) => UpdateEdge(id, e => e with { Data = data });

    public Task UpdateEdgeData(string id, Func<object?, object?> update) => UpdateEdge(id, e => e with { Data = update(e.Data) });

    // ---------- Presse-papier ----------

    /// <summary>Copies the selection (nodes, descendants, internal edges) into the component's clipboard.</summary>
    public bool Copy()
    {
        _clipboard = GraphClipboard.Copy(Nodes, Edges);
        _pasteCount = 0;
        return _clipboard != null;
    }

    public async Task<bool> Cut()
    {
        if (!Copy()) return false;
        return await DeleteSelected();
    }

    /// <summary>Pastes the clipboard: selected copies, offset by 20 px at each paste.</summary>
    public async Task<bool> Paste()
    {
        if (_clipboard == null || IsLocked) return false;
        _pasteCount++;
        var offset = GraphClipboard.PasteOffset(_pasteCount);
        var pasted = GraphClipboard.Paste(_clipboard, Nodes, Edges, offset);
        PushHistory();
        var deselect = Nodes.Where(n => n.Selected).Select(NodeChange (n) => new NodeSelectChange(n.Id, false));
        await ApplyNodeChanges(deselect.Concat(pasted.Nodes.Select(NodeChange (n) => new NodeAddChange(n))).ToList());
        await ApplyEdgeChanges(Edges.Where(e => e.Selected).Select(EdgeChange (e) => new EdgeSelectChange(e.Id, false))
            .Concat(pasted.Edges.Select(EdgeChange (e) => new EdgeAddChange(e))).ToList());
        return true;
    }

    // ---------- Historique ----------

    public bool CanUndo => History?.CanUndo ?? _history?.CanUndo == true;

    public bool CanRedo => History?.CanRedo ?? _history?.CanRedo == true;

    /// <summary>Records the current state before a undoable change.</summary>
    private void PushHistory()
    {
        if (History is { } own) // the application's history records what it wants
        {
            own.Checkpoint();
            return;
        }

        if (!HistoryEnabled || !AutoApplyChanges) return; // in controlled mode, the history belongs to the application
        (_history ??= new GraphHistory(HistoryLimit)).Push(Nodes, Edges);
    }

    public Task<bool> Undo() => StepHistory(undo: true);

    public Task<bool> Redo() => StepHistory(undo: false);

    private async Task<bool> StepHistory(bool undo)
    {
        if (History is { } own)
        {
            if (!(undo ? own.CanUndo : own.CanRedo)) return false;
            if (undo) own.Undo();
            else own.Redo();
            return true;
        }

        if (!AutoApplyChanges || _history == null) return false; // in controlled mode, the history belongs to the application
        GraphHistory.Snapshot snapshot;
        if (!(undo ? _history.TryUndo(Nodes, Edges, out snapshot) : _history.TryRedo(Nodes, Edges, out snapshot))) return false;
        await Restore(snapshot);
        return true;
    }

    private async Task Restore(GraphHistory.Snapshot snapshot)
    {
        var edges = Changesets.Diff(Edges, snapshot.Edges);
        var nodes = Changesets.Diff(Nodes, snapshot.Nodes);
        await ApplyEdgeChanges(edges);
        await ApplyNodeChanges(nodes);
        StateHasChanged();
    }

    /// <summary>Clears the history (after a load, for example).</summary>
    public void ClearHistory()
    {
        _history?.Clear();
    }

    // ---------- Clavier ----------

    private bool _keyFromField;

    /// <summary>The JS bridge says, just before each key, whether it comes from an input field of the graph.</summary>
    [JSInvokable]
    public Task OnKeyOrigin(bool inField)
    {
        _keyFromField = inField;
        return Task.CompletedTask;
    }

    private async Task OnKeyDown(KeyboardEventArgs e)
    {
        if (_keyFromField) return; // the key belongs to the field: no deletion, no undo, no movement
        _tabbed = e.Key == "Tab";
        if (e.Key == " " && PanActivationKey == "Space")
        {
            _space = true;
            // Holding Space repeats the key: the drawing is not redone (a keyboard selection reports it through its changes).
            _keepsNextRender = true;
        }
        var ctrl = e.CtrlKey || e.MetaKey;
        var key = e.Key;

        if (ctrl && !e.AltKey)
        {
            switch (key.ToLowerInvariant())
            {
                case "a" when !DisableKeyboardA11y:
                    await SelectAll();
                    return;
                case "c":
                    Copy();
                    return;
                case "x":
                    await Cut();
                    return;
                case "v":
                    await Paste();
                    return;
                case "z" when e.ShiftKey:
                case "y":
                    await Redo();
                    return;
                case "z":
                    await Undo();
                    return;
            }

            return;
        }

        if (DeleteKeyEnabled && DeleteKeys.Contains(key))
        {
            if (CanSelect) await DeleteSelected();
            return;
        }

        if (DisableKeyboardA11y) return;
        switch (key)
        {
            case "Escape":
                if (_clickMode) await CancelClickConnect();
                else await ClearSelection();
                break;
            case "Enter" or " " when _focusedNode != null && _nodeIndex.TryGetValue(_focusedNode, out var fn) && CanSelect && fn.Selectable:
                if (e.ShiftKey || ctrl) await ApplyNodeChanges([new NodeSelectChange(fn.Id, !fn.Selected)]);
                else await SelectOnly(fn.Id, null);
                break;
            case "Enter" or " " when _focusedEdge != null && CanSelect:
                await SelectOnly(null, _focusedEdge);
                break;
            case "ArrowLeft" or "ArrowRight" or "ArrowUp" or "ArrowDown":
                await MoveSelectedByKey(key, e.ShiftKey);
                break;
        }
    }

    private Task OnKeyUp(KeyboardEventArgs e)
    {
        if (e.Key == " ")
        {
            _space = false;
            _keepsNextRender = true;
        }

        return Task.CompletedTask;
    }

    private async Task MoveSelectedByKey(string key, bool fast)
    {
        if (!CanDrag) return;
        var (dx, dy) = KeyboardMove.Delta(key switch
        {
            "ArrowLeft" => KeyboardMove.Arrow.Left,
            "ArrowRight" => KeyboardMove.Arrow.Right,
            "ArrowUp" => KeyboardMove.Arrow.Up,
            _ => KeyboardMove.Arrow.Down
        }, fast);
        var start = WithGroupContents(DragSelection.CollectStart(Nodes, CanDrag, CanSelect, SelectNodesOnDrag));
        if (start.Count == 0) return;
        PushHistory();
        await ApplyNodeChanges(ViewLogic.MovesBy(start, dx, dy, (id, to) => ConstrainPosition(_nodeIndex[id], to)));
        if (AutoPanOnNodeFocus) await EnsureVisible(start.Keys.First());
    }

    internal async Task NodeFocused(Node n)
    {
        _focusedNode = n.Id;
        if (!AutoPanOnNodeFocus || !_tabbed) return; // a click also gives focus: the view must not move
        _tabbed = false;
        await EnsureVisible(n.Id);
    }

    private void EdgeFocused(Edge e) => _focusedEdge = e.Id;

    // ---------- Double-click, context menu, hover, drop ----------

    internal async Task NodeDoubleClick(Node n, MouseEventArgs e)
    {
        if (_lastPressUntracked) return; // double-click in a control of the node: it belongs to it, as in WPF
        await OnNodeDoubleClick.InvokeAsync(NodeArgs(n, MakePointer(Rel(e.ClientX, e.ClientY), e.ShiftKey, e.CtrlKey, e.AltKey, e.MetaKey)));
        await ReleaseHeldClick();
    }

    private async Task EdgeDoubleClick(Edge edge, MouseEventArgs e)
    {
        if (_lastPressUntracked) return;
        await OnEdgeDoubleClick.InvokeAsync(new EdgeEventArgs(edge, MakePointer(Rel(e.ClientX, e.ClientY), e.ShiftKey, e.CtrlKey, e.AltKey, e.MetaKey)));
        if (Gestures?.SplitEdge is { } split && split.Matches(Modifiers(e.ShiftKey, e.CtrlKey, e.AltKey, e.MetaKey), 2))
            await SplitEdge(edge.Id, ScreenToFlow(Rel(e.ClientX, e.ClientY)));
        await ReleaseHeldClick();
    }

    // In WPF, a double-click gives: click, double-click, click. The browser sends its "dblclick" after the second click:
    // the latter is held until then.
    private Func<Task>? _heldClick;

    private Task RaiseClick(Func<Task> click, bool awaitsDoubleClick)
    {
        if (!_secondPress || !awaitsDoubleClick) return click();
        _heldClick = click;
        _ = ReleaseUnlessDoubleClicked(click);
        return Task.CompletedTask;
    }

    // An element of the model can stop the "dblclick": the held click must not be lost.
    private async Task ReleaseUnlessDoubleClicked(Func<Task> click)
    {
        await Task.Delay(500);
        if (ReferenceEquals(_heldClick, click)) await InvokeAsync(ReleaseHeldClick);
    }

    private Task ReleaseHeldClick()
    {
        var click = _heldClick;
        _heldClick = null;
        return click?.Invoke() ?? Task.CompletedTask;
    }

    private async Task PaneDoubleClick(MouseEventArgs e)
    {
        if (!ZoomOnDoubleClick || _lastPressUntracked) return; // neither on a panel, nor on a button placed over the graph
        var p = Rel(e.ClientX, e.ClientY);
        await AnimateTo(ViewportMath.ZoomAt(Viewport, p, Viewport.Zoom * 2, MinZoom, MaxZoom), TimeSpan.FromMilliseconds(200));
    }

    internal async Task NodeContextMenu(Node n, MouseEventArgs e)
    {
        if (_rightDragged) return; // the right button just moved the view: this is not a right click
        var pointer = MakePointer(Rel(e.ClientX, e.ClientY), e.ShiftKey, e.CtrlKey, e.AltKey, e.MetaKey);
        // As in WPF: the selection's menu, then the one of the targeted node.
        var args = NodeArgs(n, pointer);
        if (n.Selected && Nodes.ManySelected()) await OnSelectionContextMenu.InvokeAsync(new PaneEventArgs(pointer));
        await OnNodeContextMenu.InvokeAsync(args);
    }

    private async Task EdgeContextMenu(Edge edge, MouseEventArgs e)
    {
        if (_rightDragged) return;
        await OnEdgeContextMenu.InvokeAsync(new EdgeEventArgs(edge, MakePointer(Rel(e.ClientX, e.ClientY), e.ShiftKey, e.CtrlKey, e.AltKey, e.MetaKey)));
    }

    private async Task PaneContextMenu(MouseEventArgs e)
    {
        if (_rightDragged) return;
        await OnPaneContextMenu.InvokeAsync(new PaneEventArgs(MakePointer(Rel(e.ClientX, e.ClientY), e.ShiftKey, e.CtrlKey, e.AltKey, e.MetaKey)));
    }

    // Hover. As in WPF, the "background" is what is neither a node nor an edge: the browser, for its part, does not leave the
    // container when the pointer moves onto one of its children. The hovered element is therefore tracked here.
    private string? _hoverElement; // "n:id" or "e:id"; null on the background
    private bool _paneHovered;

    private bool PaneHoverWanted => OnPaneMouseEnter.HasDelegate || OnPaneMouseLeave.HasDelegate || OnPaneMouseMove.HasDelegate;

    private Task SetPaneHover(bool over, MouseEventArgs e)
    {
        if (_paneHovered == over) return Task.CompletedTask;
        _paneHovered = over;
        return (over ? OnPaneMouseEnter : OnPaneMouseLeave).InvokeAsync(new PaneEventArgs(MakePointer(e)));
    }

    private async Task EnterElement(string key, PointerEventArgs e, Func<Task> enter)
    {
        _hoverElement = key;
        await SetPaneHover(false, e);
        await enter();
    }

    private async Task LeaveElement(PointerEventArgs e, Func<Task> leave)
    {
        _hoverElement = null;
        await leave();
        var p = Rel(e.ClientX, e.ClientY);
        if (p.X >= 0 && p.Y >= 0 && p.X < _width && p.Y < _height) await SetPaneHover(true, e);
    }

    internal EventCallback<PointerEventArgs> NodeEnterHandler(Node n) => OnNodeMouseEnter.HasDelegate || PaneHoverWanted
        ? Cb(e => EnterElement("n:" + n.Id, e, () => OnNodeMouseEnter.InvokeAsync(new NodeEventArgs(n, MakePointer(e)))))
        : default;

    internal EventCallback<PointerEventArgs> NodeLeaveHandler(Node n) => OnNodeMouseLeave.HasDelegate || PaneHoverWanted
        ? Cb(e => LeaveElement(e, () => OnNodeMouseLeave.InvokeAsync(new NodeEventArgs(n, MakePointer(e)))))
        : default;

    private EventCallback<PointerEventArgs> EdgeEnterHandler(Edge edge) => OnEdgeMouseEnter.HasDelegate || PaneHoverWanted
        ? Cb(e => EnterElement("e:" + edge.Id, e, () => OnEdgeMouseEnter.InvokeAsync(new EdgeEventArgs(edge, MakePointer(e)))))
        : default;

    private EventCallback<PointerEventArgs> EdgeLeaveHandler(Edge edge) => OnEdgeMouseLeave.HasDelegate || PaneHoverWanted
        ? Cb(e => LeaveElement(e, () => OnEdgeMouseLeave.InvokeAsync(new EdgeEventArgs(edge, MakePointer(e)))))
        : default;

    private EventCallback<PointerEventArgs> PaneEnterHandler => PaneHoverWanted
        ? Cb(e => _hoverElement == null ? SetPaneHover(true, e) : Task.CompletedTask)
        : default;

    private EventCallback<PointerEventArgs> PaneLeaveHandler => PaneHoverWanted
        ? Cb(e =>
        {
            _hoverElement = null;
            return SetPaneHover(false, e);
        })
        : default;

    // A hover changes nothing in the drawing: neither the render that follows its event, nor that of a parent that listens to it. What the
    // hover really changes (wire of a click-to-connect, data, redeclared templates) is reported as elsewhere.
    private EventCallback<PointerEventArgs> Cb(Func<PointerEventArgs, Task> f) => EventCallback.Factory.Create<PointerEventArgs>(this,
        async e =>
        {
            await NotifyKeepingLayer(() => f(e));
            _keepsNextRender = true;
        });

    private async Task OnDropped(DragEventArgs e) =>
        await OnDrop.InvokeAsync(new FlowDropEventArgs(ClientToFlow(e.ClientX, e.ClientY), e));
}
