using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Wpflow.Core;

namespace Wpflow.Wpf;

// Instance API (equivalent of useReactFlow): viewport transitions, search and update of elements,
// copier-coller, export d'image.
public partial class FlowView
{
    #region Animated viewport

    private DispatcherTimer? _animTimer;
    private Viewport _animFrom, _animTo;
    private DateTime _animStart;
    private TimeSpan _animDuration;

    /// <summary>
    ///     Moves the view to <paramref name="target" />, with a transition if <paramref name="duration" /> is positive
    ///     (<c>setViewport(viewport, { duration })</c>). A user gesture interrupts the transition.
    /// </summary>
    public void SetViewport(Viewport target, TimeSpan duration = default)
    {
        StopViewportAnimation(false);
        if (duration <= TimeSpan.Zero || ActualWidth <= 0 || target == Viewport)
        {
            Viewport = target;
            return;
        }

        _animFrom = Viewport;
        _animTo = target;
        _animDuration = duration;
        _animStart = DateTime.UtcNow;
        ViewportMoveStarted?.Invoke(this, new ViewportMoveEventArgs(Viewport));
        _animTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Render, (_, _) => AnimationTick(), Dispatcher);
        _animTimer.Start();
    }

    /// <summary>True during a viewport transition.</summary>
    public bool IsViewportAnimating => _animTimer != null;

    private void AnimationTick()
    {
        var t = (DateTime.UtcNow - _animStart).TotalMilliseconds / _animDuration.TotalMilliseconds;
        if (t >= 1)
        {
            StopViewportAnimation(true);
            return;
        }

        Viewport = ViewportMath.Interpolate(_animFrom, _animTo, ViewportMath.EaseInOut(t));
    }

    /// <summary>Stops the transition; with <paramref name="complete" />, the view reaches its destination.</summary>
    internal void StopViewportAnimation(bool complete)
    {
        if (_animTimer == null) return;
        _animTimer.Stop();
        _animTimer = null;
        if (complete) Viewport = _animTo;
        ViewportMoveEnded?.Invoke(this, new ViewportMoveEventArgs(Viewport));
    }

    /// <summary>Centers the view on the given flow point (<c>setCenter</c>); <paramref name="zoom" /> <c>null</c> keeps the current zoom.</summary>
    public void SetCenter(double x, double y, double? zoom = null, TimeSpan duration = default)
    {
        if (ActualWidth <= 0 || ActualHeight <= 0) return;
        var z = ViewportMath.Clamp(zoom ?? Viewport.Zoom, MinZoom, MaxZoom);
        SetViewport(ViewportMath.GetViewportForCenter(x, y, z, ActualWidth, ActualHeight), duration);
    }

    /// <summary>Fits a rectangle in flow coordinates (<c>fitBounds</c>).</summary>
    public void FitBounds(Core.Rect bounds, double? padding = null, TimeSpan duration = default,
        double? minZoom = null, double? maxZoom = null)
    {
        if (ActualWidth <= 0 || ActualHeight <= 0 || bounds.Width <= 0 || bounds.Height <= 0) return;
        SetViewport(ViewportMath.GetViewportForBounds(bounds, ActualWidth, ActualHeight, minZoom ?? MinZoom,
            maxZoom ?? MaxZoom, padding ?? FitViewPadding), duration);
    }

    /// <summary>Absolute zoom centered on the view (<c>zoomTo</c>).</summary>
    public void ZoomTo(double zoom, TimeSpan duration = default)
    {
        var center = new XYPosition(ActualWidth / 2, ActualHeight / 2);
        SetViewport(ViewportMath.ZoomAt(Viewport, center, zoom, MinZoom, MaxZoom), duration);
    }

    public void ZoomIn(TimeSpan duration) => ZoomTo(Viewport.Zoom * ViewportMath.ZoomStep, duration);
    public void ZoomOut(TimeSpan duration) => ZoomTo(Viewport.Zoom / ViewportMath.ZoomStep, duration);

    /// <summary>Makes a flow rectangle visible by scrolling the minimum necessary.</summary>
    internal void EnsureVisible(Core.Rect rect, double margin = 30)
    {
        if (ActualWidth <= 0 || ActualHeight <= 0) return;
        var shown = ViewLogic.PanToShow(Viewport, rect, ActualWidth, ActualHeight, margin);
        if (shown != Viewport) Viewport = shown;
    }

    /// <summary>
    ///     Fits the nodes (<c>fitView</c>): all the visible and measured nodes, or those of <see cref="FitViewOptions.NodeIds" />.
    ///     Sans <paramref name="options" />, utilise <see cref="FitViewOptions" /> puis <see cref="FitViewPadding" />.
    ///     Returns <c>false</c> if there is nothing to fit.
    /// </summary>
    public bool FitView(FitViewOptions? options)
    {
        FlushSources();
        options ??= FitViewOptions;
        if (ViewFitting.Compute(_nodeIndex.Values, ActualWidth, ActualHeight, MinZoom, MaxZoom, FitViewPadding, options) is not { } viewport) return false;
        SetViewport(viewport, options?.Duration ?? TimeSpan.Zero);
        return true;
    }

    /// <summary>Fits all the measured nodes in the view.</summary>
    public void FitView() => FitView(null);

    #endregion

    #region Search and update

    /// <summary>Node by its id (<c>getNode</c>); <c>null</c> if it does not exist.</summary>
    public Node? GetNode(string id)
    {
        FlushSources();
        return RawNode(id) ?? GraphQueries.GetNode(id, Nodes);
    }

    public Edge? GetEdge(string id) => GraphQueries.GetEdge(id, Edges);

    /// <summary>Nodes in absolute coordinates with their measured size (<c>getInternalNode</c>), or <c>null</c>.</summary>
    public Node? GetInternalNode(string id)
    {
        FlushSources();
        return _nodeIndex.GetValueOrDefault(id);
    }

    public void AddNodes(IEnumerable<Node> nodes) =>
        ApplyNodeChanges(nodes.Select(NodeChange (n) => new NodeAddChange(n)).ToList());

    /// <summary>Adds edges without duplicates (<c>addEdges</c> + <c>addEdge</c>).</summary>
    public void AddEdges(IEnumerable<Edge> edges)
    {
        var known = Edges;
        var add = new List<EdgeChange>();
        foreach (var edge in edges)
        {
            var next = GraphQueries.AddEdge(edge, known);
            if (ReferenceEquals(next, known)) continue;
            known = next;
            add.Add(new EdgeAddChange(next[^1]));
        }

        ApplyEdgeChanges(add);
    }

    public void UpdateNode(string id, Func<Node, Node> update)
    {
        FlushSources();
        // The index only exists once the template is applied: before the first display, the list is read.
        if ((RawNode(id) ?? Nodes.FindById(id)) is { } node) ApplyNodeChanges([new NodeReplaceChange(id, update(node))]);
    }

    /// <summary>
    ///     Measures a node and its handles again (<c>useUpdateNodeInternals</c>). The view does it by itself when the node changes
    ///     size or when a handle appears, disappears or changes property. Call it after having <b>moved</b> handles
    ///     without any of that (margin or order changed by a style trigger, animation…), otherwise the edges stay at
    ///     their old place. Has no effect on an unknown or undisplayed node.
    /// </summary>
    public void UpdateNodeInternals(string id)
    {
        if (!_hosts.TryGetValue(id, out var host)) return;
        host.UpdateLayout();
        host.RequestMeasure();
    }

    /// <summary>Converts flow coordinates into a point of the view, in pixels (inverse of <see cref="ScreenToFlow" />).</summary>
    public Point FlowToScreen(XYPosition position)
    {
        var s = ViewportMath.FlowToScreen(Viewport, position);
        return new Point(s.X, s.Y);
    }

    /// <summary>Centers the view on a flow point, without changing the zoom.</summary>
    public void CenterOn(XYPosition position) => SetCenter(position.X, position.Y);

    /// <summary>The nodes that have an edge to this node (<c>getIncomers</c>); empty if the id is unknown.</summary>
    public IReadOnlyList<Node> GetIncomers(string nodeId) =>
        GetNode(nodeId) is { } node ? GraphQueries.GetIncomers(node, Nodes, Edges) : [];

    /// <summary>The nodes to which this node has an edge (<c>getOutgoers</c>); empty if the id is unknown.</summary>
    public IReadOnlyList<Node> GetOutgoers(string nodeId) =>
        GetNode(nodeId) is { } node ? GraphQueries.GetOutgoers(node, Nodes, Edges) : [];

    /// <summary>Selects only this node, or only this edge; with two <c>null</c>, deselects everything.</summary>
    public void SelectOnly(string? nodeId, string? edgeId) =>
        Select(nodeId == null ? [] : [nodeId], edgeId == null ? [] : [edgeId], false);

    /// <summary>
    ///     Deletes the selected nodes and edges, like <see cref="DeleteElementsAsync" /> (whether the view is locked or
    ///     not, unlike the Delete key). The task is already complete without <see cref="BeforeDeleteAsync" />.
    /// </summary>
    public Task<bool> DeleteSelected() =>
        DeleteElementsAsync(Nodes.SelectedIds(), Edges.SelectedIds());

    /// <summary>Locks or unlocks the view; a binding on <see cref="IsLocked" /> is kept.</summary>
    public void SetLocked(bool locked) => SetCurrentValue(IsLockedProperty, locked);

    /// <summary>Remplace <see cref="Node.Data" /> (<c>updateNodeData</c>).</summary>
    public void UpdateNodeData(string id, object? data) => UpdateNode(id, n => n with { Data = data });

    public void UpdateNodeData(string id, Func<object?, object?> update) => UpdateNode(id, n => n with { Data = update(n.Data) });

    public void UpdateEdge(string id, Func<Edge, Edge> update)
    {
        if (GetEdge(id) is { } edge) ApplyEdgeChanges([new EdgeReplaceChange(id, update(edge))]);
    }

    public void UpdateEdgeData(string id, object? data) => UpdateEdge(id, e => e with { Data = data });

    public void UpdateEdgeData(string id, Func<object?, object?> update) => UpdateEdge(id, e => e with { Data = update(e.Data) });

    /// <summary>Nodes that touch <paramref name="node" /> (<c>getIntersectingNodes</c>), in absolute coordinates.</summary>
    public IReadOnlyList<Node> GetIntersectingNodes(Node node, bool partially = true)
    {
        FlushSources();
        return _nodeIndex.TryGetValue(node.Id, out var abs)
            ? GraphQueries.GetIntersectingNodes(abs, _nodeIndex.Values, partially)
            : [];
    }

    /// <summary>Nodes that touch an area in flow coordinates.</summary>
    public IReadOnlyList<Node> GetIntersectingNodes(Core.Rect area, bool partially = true)
    {
        FlushSources();
        return GraphQueries.GetIntersectingNodes(area, _nodeIndex.Values, partially);
    }

    public bool IsNodeIntersecting(Node node, Core.Rect area, bool partially = true)
    {
        FlushSources();
        return GraphQueries.IsNodeIntersecting(_nodeIndex.GetValueOrDefault(node.Id) ?? node, area, partially);
    }

    public IReadOnlyList<GraphQueries.NodeConnection> GetNodeConnections(string nodeId, HandleType? type = null,
        string? handleId = null) => GraphQueries.GetNodeConnections(nodeId, Edges, type, handleId);

    /// <summary>Bounding rectangle of measured nodes, in absolute coordinates (<c>getNodesBounds</c>); all of them if <paramref name="nodeIds" /> is <c>null</c>.</summary>
    public Core.Rect? GetNodesBounds(IEnumerable<string>? nodeIds = null)
    {
        FlushSources();
        var ids = nodeIds?.ToHashSet();
        return GraphUtils.GetNodesBounds(_nodeIndex.Values.Where(n => !n.Hidden && (ids == null || ids.Contains(n.Id))));
    }

    #endregion

    #region Suppression

    /// <summary>
    ///     Asynchronous check before deletion (<c>onBeforeDelete</c> is a promise in React Flow): returns <c>false</c>
    ///     to cancel. Used by <see cref="DeleteElementsAsync" /> and by the delete key; <see cref="DeleteElements" />
    ///     (synchronous) only knows <see cref="BeforeDelete" />.
    /// </summary>
    public Func<BeforeDeleteEventArgs, Task<bool>>? BeforeDeleteAsync { get; set; }

    private sealed record DeletePlan(HashSet<string> Nodes, HashSet<string> Edges, HashSet<string> EdgesOfNodes, BeforeDeleteEventArgs Args);

    private DeletePlan? PlanDelete(IEnumerable<string>? nodeIds, IEnumerable<string>? edgeIds)
    {
        if (GraphDeletion.Plan(Nodes, Edges, nodeIds, edgeIds) is not { } plan) return null;
        var all = new HashSet<string>(plan.Edges);
        all.UnionWith(plan.EdgesOfNodes);
        var args = new BeforeDeleteEventArgs(Nodes.Where(n => plan.Nodes.Contains(n.Id)).ToList(), Edges.Where(e => all.Contains(e.Id)).ToList());
        return new DeletePlan(plan.Nodes, plan.Edges, plan.EdgesOfNodes, args);
    }

    /// <summary>
    ///     Deletes nodes and edges by identifier (<c>deleteElements</c>): with their descendants and the edges
    ///     connected to them, excluding non-deletable elements, after <see cref="BeforeDelete" />. Returns <c>false</c> if nothing is deleted.
    /// </summary>
    public bool DeleteElements(IEnumerable<string>? nodeIds, IEnumerable<string>? edgeIds)
    {
        if (PlanDelete(nodeIds, edgeIds) is not { } plan) return false;
        BeforeDelete?.Invoke(this, plan.Args);
        return !plan.Args.Cancel && ExecuteDelete(plan);
    }

    /// <summary>Like <see cref="DeleteElements" />, waiting for <see cref="BeforeDeleteAsync" /> (then <see cref="BeforeDelete" />).</summary>
    public async Task<bool> DeleteElementsAsync(IEnumerable<string>? nodeIds, IEnumerable<string>? edgeIds)
    {
        if (PlanDelete(nodeIds, edgeIds) is not { } plan) return false;
        BeforeDelete?.Invoke(this, plan.Args);
        if (plan.Args.Cancel) return false;
        if (BeforeDeleteAsync is { } ask && !await ask(plan.Args)) return false;
        // The state may have changed while waiting: we recompute the plan.
        return PlanDelete(plan.Nodes, plan.Edges) is { } fresh && ExecuteDelete(fresh);
    }

    /// <summary>
    ///     Deletes the edges that end at a handle (as Nodify disconnects a connector; the gesture is Alt+click on the handle), like
    ///     <see cref="DeleteElementsAsync" />: non-deletable edges stay, <see cref="BeforeDelete" /> can cancel and an
    ///     <see cref="EdgesDeleteCommand" /> removes the link ViewModels. A <c>null</c> <paramref name="handleId" /> is the handle without id.
    ///     Returns <c>false</c> if nothing is deleted.
    /// </summary>
    public Task<bool> DisconnectHandle(string nodeId, string? handleId, HandleType type)
    {
        FlushSources();
        var handles = _handleMap.TryGetValue(nodeId, out var measured) ? measured : GetNode(nodeId)?.Handles;
        var edges = HandleLinks.EdgesAt(Edges, nodeId, handleId, type, handles);
        return edges.Count == 0 ? Task.FromResult(false) : DeleteElementsAsync(null, edges);
    }

    /// <summary>
    ///     Puts a reroute point on an edge, as the <c>KnotNode</c> of Nodify: adds a node of type <c>knot</c> centered on <paramref name="at" />
    ///     (flow coordinates, drawn by <see cref="KnotNode" />) and replaces the edge with one that ends at it and one that starts from it
    ///     (<see cref="EdgeSplitting.Split" />), as one step of the history. With sources, <see cref="NodeFactory" /> and
    ///     <see cref="EdgeFactory" /> make the new ViewModels. Returns the id of the new node, or <c>null</c> (unknown edge, locked view).
    /// </summary>
    public string? SplitEdge(string edgeId, XYPosition at)
    {
        FlushSources();
        if (IsLocked || Edges.FindById(edgeId) is not { } edge) return null;
        var (knot, into, outOf) = EdgeSplitting.Split(edge, at, Nodes, Edges);
        PushHistory();
        ApplyNodeChanges([new NodeAddChange(knot)]);
        ApplyEdgeChanges([new EdgeReplaceChange(edge.Id, into), new EdgeAddChange(outOf)]);
        return knot.Id;
    }

    /// <summary>
    ///     Deletes the edges that the straight line from <paramref name="from" /> to <paramref name="to" /> (flow coordinates) crosses, as
    ///     drawn by their path provider: the cutting line of Nodify, drawn with Alt + drag on the background. It deletes like
    ///     <see cref="DeleteElementsAsync" /> (non-deletable edges stay, <see cref="BeforeDelete" /> can cancel). Returns <c>false</c> if
    ///     nothing is deleted.
    /// </summary>
    public Task<bool> CutEdges(XYPosition from, XYPosition to)
    {
        FlushSources();
        var crossed = new List<string>();
        foreach (var edge in Edges)
        {
            if (edge.Hidden || GetEdgeEnds(edge) is not var (s, sp, t, tp)) continue;
            var provider = TryFindResource("wpflow-edge-" + edge.Type) as IEdgePathProvider ?? EdgePathProviders.ForType(edge.Type);
            if (EdgeCutting.Crosses(provider.GetPath(new EdgeGeometry(s, sp, t, tp, edge)).Path, from, to)) crossed.Add(edge.Id);
        }

        return crossed.Count == 0 ? Task.FromResult(false) : DeleteElementsAsync(null, crossed);
    }

    private bool ExecuteDelete(DeletePlan plan)
    {
        var (nodeSet, edgeSet, byNode) = (plan.Nodes, plan.Edges, plan.EdgesOfNodes);

        // The ViewModel's commands, if any, replace the automatic deletion of their part;
        // if one refuses (CanExecute false), nothing is deleted.
        var nodeElements = ElementsOfNodes(nodeSet);
        var edgeElements = ElementsOfEdges(edgeSet);
        var nodesByCommand = NodesDeleteCommand != null && nodeElements.Count > 0;
        var edgesByCommand = EdgesDeleteCommand != null && edgeElements.Count > 0;
        if (nodesByCommand && !NodesDeleteCommand!.CanExecute(nodeElements)) return false;
        if (edgesByCommand && !EdgesDeleteCommand!.CanExecute(edgeElements)) return false;

        var gone = new DeletedEventArgs(Nodes.Where(n => nodeSet.Contains(n.Id)).ToList(),
            Edges.Where(e => edgeSet.Contains(e.Id) || byNode.Contains(e.Id)).ToList());
        PushHistory();
        if (edgesByCommand) EdgesDeleteCommand!.Execute(edgeElements);
        if (nodesByCommand) NodesDeleteCommand!.Execute(nodeElements);

        // Still to delete by the view: the requested edges and those of the deleted nodes, then the nodes.
        var byView = Edges.Where(e => (!edgesByCommand && edgeSet.Contains(e.Id)) ||
                                      (!nodesByCommand && byNode.Contains(e.Id)))
            .Select(EdgeChange (e) => new EdgeRemoveChange(e.Id)).ToList();
        ApplyEdgeChanges(byView);
        if (!nodesByCommand) ApplyNodeChanges(nodeSet.Select(NodeChange (id) => new NodeRemoveChange(id)).ToList());
        Deleted?.Invoke(this, gone);
        return true;
    }

    #endregion

    #region Copier-coller

    // Shared between the views: one can paste into another FlowView.
    private static ClipboardData? _clipboard;
    private int _pasteCount;

    /// <summary>True if <see cref="Paste" /> has something to paste.</summary>
    public bool CanPaste => _clipboard != null && !IsLocked;

    /// <summary>Copies the selected nodes, their descendants and the edges that connect them.</summary>
    public bool Copy()
    {
        if (GraphClipboard.Copy(Nodes, Edges) is not { } data) return false;
        _clipboard = data;
        _pasteCount = 0;
        return true;
    }

    /// <summary>Copies then deletes the selection.</summary>
    public bool Cut()
    {
        if (IsLocked || !Copy()) return false;
        DeleteSelection();
        return true;
    }

    /// <summary>Pastes the clipboard, offset by 20 px at each paste; the pasted elements become the selection.</summary>
    public bool Paste()
    {
        if (_clipboard is not { } data || IsLocked) return false;
        _pasteCount++;
        var pasted = GraphClipboard.Paste(data, Nodes, Edges, GraphClipboard.PasteOffset(_pasteCount));
        PushHistory();
        Select([], [], false);
        ApplyNodeChanges(pasted.Nodes.Select(NodeChange (n) => new NodeAddChange(n)).ToList());
        ApplyEdgeChanges(pasted.Edges.Select(EdgeChange (e) => new EdgeAddChange(e)).ToList());
        return true;
    }

    #endregion

    #region Export d'image

    /// <summary>
    ///     Renders the whole graph (nodes and edges) as a bitmap (<c>toPng</c> of the "Download Image" example).
    ///     With <see cref="OnlyRenderVisibleElements" />, only the elements already created appear.
    /// </summary>
    public RenderTargetBitmap? RenderToBitmap(double padding = 20, double scale = 1, Brush? background = null)
    {
        if (_viewportGrid == null || GetNodesBounds() is not { } bounds) return null;
        UpdateLayout();
        var area = new System.Windows.Rect(bounds.X - padding, bounds.Y - padding, bounds.Width + 2 * padding, bounds.Height + 2 * padding);
        var width = Math.Max(1, (int)Math.Ceiling(area.Width * scale));
        var height = Math.Max(1, (int)Math.Ceiling(area.Height * scale));

        var saved = _viewportGrid.RenderTransform;
        _viewportGrid.RenderTransform = Transform.Identity;
        try
        {
            // A new RenderTransform is applied to the render tree only at the next layout pass: without it,
            // the image is taken with the current viewport (shifted, truncated, or even empty).
            _viewportGrid.InvalidateArrange();
            UpdateLayout();
            var brush = new VisualBrush(_viewportGrid)
            {
                Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top,
                ViewboxUnits = BrushMappingMode.Absolute, Viewbox = area,
                ViewportUnits = BrushMappingMode.Absolute, Viewport = new System.Windows.Rect(0, 0, width, height)
            };
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(background ?? ThemeBrush("Flow.Background"), null, new System.Windows.Rect(0, 0, width, height));
                dc.DrawRectangle(brush, null, new System.Windows.Rect(0, 0, width, height));
            }

            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            return bitmap;
        }
        finally
        {
            _viewportGrid.RenderTransform = saved;
        }
    }

    /// <summary>Saves the graph as PNG (<see cref="RenderToBitmap" />); returns <c>false</c> if there is nothing to render.</summary>
    public bool SaveImage(string path, double padding = 20, double scale = 1)
    {
        if (RenderToBitmap(padding, scale) is not { } bitmap) return false;
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
        return true;
    }

    #endregion

    #region Initialization and errors

    private bool _initRaised;
    private readonly HashSet<string> _reportedErrors = new();

    internal void RaiseInitializedIfReady()
    {
        if (_initRaised || ActualWidth <= 0 || ActualHeight <= 0 || _nodeCanvas == null) return;
        _initRaised = true;
        FlowInitialized?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Reports an anomaly only once per <paramref name="key" />.</summary>
    internal void ReportError(string key, string code, string message)
    {
        if (ErrorOccurred == null || !_reportedErrors.Add(key)) return;
        ErrorOccurred(this, new FlowErrorEventArgs(code, message));
    }

    // Runs at every change of the nodes: a loop on the struct enumerator, not LINQ (boxed enumerator, delegate calls).
    private void UpdateNodesInitialized()
    {
        var all = Nodes.Count > 0 && (!_virtualized || _hosts.Count > 0);
        if (all)
            foreach (var n in _nodeIndex.Values)
                if (!n.Hidden && (n.Width == null || n.Height == null))
                {
                    all = false;
                    break;
                }

        SetNodesInitialized(all);
    }

    #endregion
}
