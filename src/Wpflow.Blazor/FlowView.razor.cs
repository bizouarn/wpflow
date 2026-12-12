using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;

namespace Wpflow.Blazor;

/// <summary>
///     Graph editor (equivalent of <c>&lt;ReactFlow&gt;</c>). The state flows through "changes", as in React Flow:
///     interactions produce <see cref="NodeChange" />/<see cref="EdgeChange" /> values, applied automatically
///     (<see cref="AutoApplyChanges" />) then published by <see cref="NodesChanged" />/<see cref="EdgesChanged" />
///     (utilisez <c>@bind-Nodes</c> / <c>@bind-Edges</c>).
/// </summary>
public partial class FlowView : ComponentBase, IAsyncDisposable, IEditHost
{
    private readonly string _uid = Guid.NewGuid().ToString("N")[..8];
    private readonly Dictionary<string, IReadOnlyList<HandleInfo>> _handles = new();
    private Dictionary<string, Node> _absNodes = new(); // nodes with their absolute position (top-left corner), without parent
    private Dictionary<string, Node> _previousAbsNodes = new();
    private HashSet<string>? _elevated; // ancestors of a selected node (ZIndexMode.Auto)
    private readonly HashSet<string> _observed = new();
    private Dictionary<string, Node> _nodeIndex = new();
    private Dictionary<string, Node> _previousIndex = new();
    private Dictionary<string, XYPosition> _abs = new();
    private bool _useAbs;
    private Dictionary<string, int> _depth = new();
    private IReadOnlyList<Node>? _indexedNodes;
    private readonly List<Node> _renderNodes = [];
    private readonly HashSet<string> _renderedIds = [];
    private readonly List<string> _staleKeys = [];
    private readonly HashSet<string> _edgeIdSet = [];

    private ElementReference _root;
    private IJSObjectReference? _module;
    private DotNetObjectReference<FlowView>? _self;
    private bool _attached;
    private bool _didFit;
    private bool _inited;
    private bool _nodesInitialized;
    private double _left, _top, _width, _height;
    private bool _space;
    private int _layerRevision;
    private bool _forceLayer; // a change other than the viewport: the layer of the nodes and edges is redone
    private bool _keepsNextRender;// the next render only changes the viewport (pan, zoom): the layer of the nodes is kept
    private string? _announce;
    private readonly SelectionTracker _selectionTracker = new(); // initially nothing is selected: nothing to announce
    private (bool, bool, bool, bool, bool, bool, double, double, Rect?)? _jsOptions;
    private readonly HashSet<string> _reportedErrors = new();

    [Inject] private IJSRuntime Js { get; set; } = null!;

    // ---------- Data ----------

    [Parameter] public IReadOnlyList<Node> Nodes { get; set; } = Array.Empty<Node>();
    [Parameter] public EventCallback<IReadOnlyList<Node>> NodesChanged { get; set; }
    [Parameter] public IReadOnlyList<Edge> Edges { get; set; } = Array.Empty<Edge>();
    [Parameter] public EventCallback<IReadOnlyList<Edge>> EdgesChanged { get; set; }
    [Parameter] public Viewport Viewport { get; set; } = Viewport.Identity;
    [Parameter] public EventCallback<Viewport> ViewportChanged { get; set; }

    /// <summary>False: the changes are only published (controlled mode), it is up to you to apply them.</summary>
    [Parameter] public bool AutoApplyChanges { get; set; } = true;

    /// <summary>Size of the container, in pixels (0 until it is measured).</summary>
    public (double Width, double Height) Size => (_width, _height);

    /// <summary>Connexion en cours (<c>useConnection</c>).</summary>
    public ConnectionState CurrentConnection => CurrentConnectionState();

    // ---------- Cycle de vie ----------

    protected override async Task OnParametersSetAsync()
    {
        // A render of the parent that changes nothing keeps the layer: what changes it is looked up below.
        _keepsNextRender = true;
        ApplyRetentionLimit();
        ConfigureSources();
        // Not those that the view applied itself: it indexed them, and what it changed it knows (see FlowView.EdgeCulling).
        var nodesChanged = !ReferenceEquals(_indexedNodes, Nodes) || !SameNodes();
        var edgesChanged = !SameEdges();
        if (nodesChanged || edgesChanged) _forceLayer = true;
        if (edgesChanged) NoteEdgesChanged();
        if (nodesChanged) RebuildIndex();
        if (_edgeCache.Count > Edges.Count) PruneEdgeCache();
        // What changes the content of the nodes and edges layer (apart from the viewport): it is then redone.
        // The settings alone, without the lists: those change at every step of a drag, and the edges off the view need to know that
        // they have not (see FlowView.EdgeCulling).
        var settings = HashCode.Combine(HashCode.Combine(NodeTemplate, NodeTemplates, EdgeTemplates, EdgeTemplate, EdgeTypes, EdgeLabelTemplate, MarkerTemplates),
            HashCode.Combine(IsLocked, ZIndexMode, ElevateNodesOnSelect, ElevateEdgesOnSelect, NodeOrigin, DefaultMarkerColor, NodesFocusable, EdgesFocusable),
            HashCode.Combine(DisableKeyboardA11y, NodeAriaLabelProvider, EdgeAriaLabelProvider, EdgesReconnectable, ReconnectRadius, ConnectionLineTemplate, ConnectionLineType),
            HashCode.Combine(OnlyRenderVisibleElements, OnNodeContextMenu.HasDelegate, OnSelectionContextMenu.HasDelegate, OnNodeMouseEnter.HasDelegate,
                OnNodeMouseLeave.HasDelegate, HashCode.Combine(OnEdgeMouseEnter.HasDelegate, OnEdgeMouseLeave.HasDelegate),
                HashCode.Combine(OnEdgeContextMenu.HasDelegate, OnNodeMouseMove.HasDelegate, OnEdgeMouseMove.HasDelegate, EdgeHitWidth,
                    PaneHoverWanted)));
        if (settings != _settingsSignature)
        {
            _culledStale = true; // the origin, the edge elevation… may change which edges are off the view
            _movedOnly = false; // and how every edge is drawn
        }
        // The lists by reference and not by hash: a list never hashed before (a new one at every step of a drag) is given a hash code
        // by the runtime, which showed up in profiles.
        if (settings != _settingsSignature || !ReferenceEquals(Nodes, _layerNodes) || !ReferenceEquals(Edges, _layerEdges))
            _forceLayer = true;
        _settingsSignature = settings;
        (_layerNodes, _layerEdges) = (Nodes, Edges);
        await ApplyBoundSelection();

        // The selection may come from the parameters: in controlled mode, it is the application that applies the changes.
        if (!ReferenceEquals(_selectionNodes, Nodes) || !ReferenceEquals(_selectionEdges, Edges))
        {
            (_selectionNodes, _selectionEdges) = (Nodes, Edges);
            await AfterSelectionMaybeChanged();
        }
    }

    private int _settingsSignature;
    private IReadOnlyList<Node>? _layerNodes;
    private IReadOnlyList<Edge>? _layerEdges;
    private IReadOnlyList<Node>? _selectionNodes;
    private IReadOnlyList<Edge>? _selectionEdges;

    /// <summary>Also redraws the nodes and edges layer (everything except a simple pan step).</summary>
    private void Refresh()
    {
        _forceLayer = true;
        StateHasChanged();
    }

    /// <summary>Changes with the list of nodes (content, positions, sizes): the minimap then redraws its rectangles.</summary>
    internal int NodesVersion { get; private set; }

    private int _layerNodesVersion; // the NodesVersion that the layer was last redone with

    /// <param name="changes">
    ///     What changed, if the caller knows it (<see cref="ApplyNodeChanges" />): the edges off the view that are not those of
    ///     these nodes need no new look. Without it, everything is looked at again.
    /// </param>
    private void RebuildIndex(IReadOnlyList<NodeChange>? changes = null)
    {
        NoteNodesChanged(changes);
        NodesVersion++;
        _indexedNodes = Nodes;
        Remember(Nodes, ref _seenNodes); // what the application will give back, if it keeps what it was given
        if (changes == null || !TryUpdateIndex()) FullIndex();
        _elevated = NodeZOrder.ElevatedSet(Nodes, ZIndexMode);
    }

    // The nodes that the dictionaries hold, in the order of Nodes.
    private Node[] _indexedItems = [];

    /// <summary>
    ///     Only rewrites the entries of the nodes that were replaced, if the list is the same nodes in the same order and none has a
    ///     parent or an origin (a drag step on a flat graph): filling the dictionaries again hashes every id twice. Comparing references
    ///     finds every replaced node, whatever the changes said. False: the index must be rebuilt.
    /// </summary>
    private bool TryUpdateIndex()
    {
        if (_useAbs || NodeOrigin != XYPosition.Zero || _indexedItems.Length != Nodes.Count || _nodeIndex.Count != Nodes.Count) return false;
        for (var i = 0; i < _indexedItems.Length; i++)
        {
            var n = Nodes[i];
            var old = _indexedItems[i];
            if (ReferenceEquals(n, old)) continue;
            if (n.Id != old.Id || n.ParentId != null || n.Origin != null) return false;
            _nodeIndex[n.Id] = n;
            _absNodes[n.Id] = n;
            _indexedItems[i] = n;
        }

        return true;
    }

    private void FullIndex()
    {
        Remember(Nodes, ref _indexedItems);
        (_nodeIndex, _previousIndex) = (_previousIndex, _nodeIndex);
        _nodeIndex.Clear();
        (_absNodes, _previousAbsNodes) = (_previousAbsNodes, _absNodes);
        _absNodes.Clear();

        var origin = NodeOrigin;
        var hasTree = false;
        var shifted = origin != XYPosition.Zero;
        for (var i = 0; i < Nodes.Count; i++)
        {
            var n = Nodes[i];
            _nodeIndex[n.Id] = n;
            if (n.ParentId != null) hasTree = true;
            if (n.Origin != null) shifted = true;
        }

        _useAbs = hasTree || shifted;
        _depth = hasTree ? NodeTree.Depths(Nodes) : NoDepth;
        if (!_useAbs)
        {
            _abs.Clear();
            foreach (var n in Nodes) _absNodes[n.Id] = n;
        }
        else
        {
            _abs = NodeConstraints.Absolute(Nodes, origin);
            foreach (var n in Nodes)
            {
                // Without a parent or an offset, the node is its own absolute version; unchanged at the same place, the previous copy
                // is kept. Only the nodes that moved allocate a new one.
                var position = _abs[n.Id];
                _absNodes[n.Id] = n.ParentId == null && n.Position == position ? n
                    : _previousAbsNodes.GetValueOrDefault(n.Id) is { } was && was.Position == position
                                                                         && ReferenceEquals(_previousIndex.GetValueOrDefault(n.Id), n) ? was
                    : n with { Position = position, ParentId = null };
            }
        }

        if (_styles.Count > Nodes.Count)
        {
            _staleKeys.Clear();
            foreach (var k in _styles.Keys)
                if (!_nodeIndex.ContainsKey(k))
                    _staleKeys.Add(k);
            for (var i = 0; i < _staleKeys.Count; i++) _styles.Remove(_staleKeys[i]);
            _staleKeys.Clear();
        }
    }

    private void PruneEdgeCache()
    {
        _edgeIdSet.Clear();
        for (var i = 0; i < Edges.Count; i++) _edgeIdSet.Add(Edges[i].Id);
        _staleKeys.Clear();
        foreach (var k in _edgeCache.Keys)
            if (!_edgeIdSet.Contains(k))
                _staleKeys.Add(k);
        for (var i = 0; i < _staleKeys.Count; i++) _edgeCache.Remove(_staleKeys[i]);
        _staleKeys.Clear();
        _edgeIdSet.Clear();
    }

    private static readonly Dictionary<string, int> NoDepth = new();

    /// <summary>Raised after each render: the panels (minimap) refresh because Blazor skips the components without parameters.</summary>
    private event Action? Rendered;

    /// <summary>
    ///     Calls <paramref name="rendered" /> after each render of the view, until the result is disposed
    ///     (<c>Dispose</c> of the component).
    /// </summary>
    internal IDisposable Follow(Action rendered)
    {
        Rendered += rendered;
        return new Following(this, rendered);
    }

    private sealed class Following(FlowView flow, Action rendered) : IDisposable
    {
        public void Dispose() => flow.Rendered -= rendered;
    }

    // The handles, whose look only changes while a wire is drawn. A set rather than the event: thousands of handles added one by one
    // to a delegate (each += copies its list), then all called after every render, cost milliseconds at each step of a drag.
    private readonly HashSet<FlowHandle> _handleFollowers = new();
    private readonly List<FlowHandle> _handlesToCheck = [];
    private bool _checkedConnection; // a wire was drawn at the last render: the handles must also see it go

    /// <summary>Has <paramref name="handle" /> look at its state after each render while a wire is drawn, and once after.</summary>
    internal IDisposable FollowConnection(FlowHandle handle)
    {
        _handleFollowers.Add(handle);
        return new HandleFollowing(this, handle);
    }

    private sealed class HandleFollowing(FlowView flow, FlowHandle handle) : IDisposable
    {
        public void Dispose() => flow._handleFollowers.Remove(handle);
    }

    private void CheckHandles()
    {
        var showing = ShowsConnection;
        UpdateHandleLinks();
        var linksChanged = _handleLinksChanged;
        _handleLinksChanged = false;
        if (!showing && !_checkedConnection && !linksChanged) return;
        _checkedConnection = showing;
        // A copy: a handle that redraws could have others created or disposed meanwhile.
        _handlesToCheck.AddRange(_handleFollowers);
        try
        {
            foreach (var h in _handlesToCheck) h.CheckState();
        }
        finally
        {
            _handlesToCheck.Clear();
        }
    }

    // The address of the JS bridge changes with each build of the library: a browser that kept the file of an earlier version
    // (static hosting with a long cache) would otherwise give it to the new code, which calls functions it does not have.
    private static readonly string ModuleUrl =
        $"./_content/Wpflow.Blazor/wpflow.js?v={typeof(FlowView).Module.ModuleVersionId:N}";

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        Rendered?.Invoke();
        CheckHandles();
        if (_batchPending && !_creating) _ = CreateRemainingBatches();
        await RaiseStateChangeIfNeeded();

        if (firstRender)
        {
            var module = await Js.InvokeAsync<IJSObjectReference>("import", ModuleUrl);
            if (_disposed)
            {
                // Removed while the script was loading (the page changed at once): its element is gone, nothing to attach.
                try
                {
                    await module.DisposeAsync();
                }
                catch (JSDisconnectedException)
                {
                }

                return;
            }

            _module = module;
            _self = DotNetObjectReference.Create(this);
            await _module.InvokeVoidAsync("attach", _root, _self);
            _attached = true;
            await PublishController();
        }

        if (!_attached || _module == null) return;

        var options = (PreventScrolling, ZoomOnPinch, ZoomOnScroll, PanOnScroll, DisableKeyboardA11y, OnPaneScroll.HasDelegate,
            MinZoom, MaxZoom, TranslateExtent);
        if (options != _jsOptions)
        {
            _jsOptions = options;
            await _module.InvokeVoidAsync("setOptions", _root,
                new
                {
                    preventScrolling = PreventScrolling, pinch = ZoomOnPinch, zoomOnScroll = ZoomOnScroll, panOnScroll = PanOnScroll,
                    paneScroll = OnPaneScroll.HasDelegate, minZoom = MinZoom, maxZoom = MaxZoom,
                    translateExtent = TranslateExtent is { } e ? new[] { e.X, e.Y, e.Width, e.Height } : null
                });
        }

        // Nodes that appeared or disappeared from the DOM: (un)hooks the observation of their size.
        // Most renders (a drag step) draw the same nodes: nothing to look at.
        if (_observedVersion == _renderedVersion) return;
        // Everything is compared before the first await, during which a render may change _renderedIds. One call for all the
        // nodes: one per node, each looking for its element in the whole graph, cost tens of milliseconds per batch.
        _observedVersion = _renderedVersion;
        List<string>? added = null;
        foreach (var id in _renderedIds)
            if (_observed.Add(id))
                (added ??= []).Add(id);
        // A held node stays observed: observing it again on return would measure it again, and redo the layer.
        List<string>? removed = null;
        if (_observed.Count > _renderedIds.Count)
            foreach (var id in _observed)
                if (!_renderedIds.Contains(id) && !(_held.Contains(id) && _nodeIndex.ContainsKey(id)))
                    (removed ??= []).Add(id);
        if (removed != null)
            foreach (var id in removed)
            {
                _observed.Remove(id);
                if (!_nodeIndex.ContainsKey(id) && _handles.Remove(id)) _handlesVersion++;
            }

        var unmeasured = _toMeasure.Count > 0 ? _toMeasure.ToArray() : [];
        _toMeasure.Clear();
        if (added != null) await _module.InvokeVoidAsync("observeNodes", _root, added);
        if (removed != null) await _module.InvokeVoidAsync("unobserveNodes", _root, removed);
        foreach (var id in unmeasured) await _module.InvokeVoidAsync("remeasure", _root, id);
    }

    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        StopAutoPan();
        _wheelCts?.Cancel();
        DisposeSources();
        try
        {
            if (_module != null)
            {
                if (_attached) await _module.InvokeVoidAsync("detach", _root);
                await _module.DisposeAsync();
            }
        }
        catch (JSDisconnectedException)
        {
        }

        _self?.Dispose();
    }

    // ---------- JS bridge callbacks ----------

    private double _scaleX = 1, _scaleY = 1;

    /// <summary>Scale imposed by the parents (<c>transform: scale()</c>), reported by the JS bridge before the position.</summary>
    [JSInvokable]
    public Task OnRootScale(double scaleX, double scaleY) => InvokeAsync(() =>
    {
        _scaleX = scaleX > 0 ? scaleX : 1;
        _scaleY = scaleY > 0 ? scaleY : 1;
    });

    [JSInvokable]
    public Task OnRootRect(double left, double top, double width, double height) => InvokeAsync(async () =>
    {
        _left = left;
        _top = top;
        var changed = Math.Abs(_width - width) > 0.5 || Math.Abs(_height - height) > 0.5;
        _width = width;
        _height = height;
        if (changed) StateHasChanged();
        if (!_inited && width > 0)
        {
            _inited = true;
            await OnInit.InvokeAsync();
        }

        await TryFitOnInit();
    });

    private readonly Dictionary<string, List<MeasuredHandle>> _partialHandles = new();

    private readonly List<MeasuredNode> _pendingMeasures = [];

    [JSInvokable]
    public Task OnMeasured(List<MeasuredNode> measured) => InvokeAsync(async () =>
    {
        // A series split into several messages (dozens for a large graph) is applied only with the last one: a
        // change and a render per message would traverse the whole graph each time.
        if (measured.Any(m => m.More))
        {
            _pendingMeasures.AddRange(measured);
            return;
        }

        if (_pendingMeasures.Count > 0)
        {
            measured = [.. _pendingMeasures, .. measured];
            _pendingMeasures.Clear();
        }

        var changes = new List<NodeChange>();
        foreach (var m in measured)
        {
            // A node with very many handles arrives in several messages: they are joined before being applied.
            if (m.Partial)
            {
                if (!_partialHandles.TryGetValue(m.Id, out var pending)) _partialHandles[m.Id] = pending = [];
                pending.AddRange(m.Handles);
                continue;
            }

            if (_partialHandles.Remove(m.Id, out var first)) m.Handles.InsertRange(0, first);
            _handlesVersion++;
            _handleLinksChanged = true; // an edge end without handle id lands on a handle known from now on
            _handles[m.Id] = m.Handles.Select(h =>
            {
                var type = h.Type == "target" ? HandleType.Target : HandleType.Source;
                return WithExtras(new HandleInfo(h.Id, type, ParsePosition(h.Position), h.X, h.Y, h.Width, h.Height, h.Connectable,
                    h.ConnectableStart, h.ConnectableEnd), Extras(m.Id, h.Id, type));
            }).ToList();
            if (_nodeIndex.TryGetValue(m.Id, out var n)
                && (n.Width is not { } w || n.Height is not { } h || Math.Abs(w - m.Width) > 0.5 || Math.Abs(h - m.Height) > 0.5))
                changes.Add(new NodeDimensionsChange(m.Id, m.Width, m.Height));
        }

        var version = NodesVersion;
        await ApplyNodeChanges(changes);
        // The new handles need the layer to be redone. A parent that listens to the changes has usually had it done already: doing
        // it again would walk the graph for nothing, and create another batch of nodes in the same task (see FlowView.Pacing).
        if (version == NodesVersion || _layerNodesVersion != NodesVersion) Refresh();
        if (!_nodesInitialized && Nodes.Count > 0 && Nodes.All(n => n.Hidden || n.Width != null))
        {
            _nodesInitialized = true;
            await OnNodesInitialized.InvokeAsync();
        }

        await TryFitOnInit();
    });

    private CancellationTokenSource? _wheelCts;
    private bool _wheeling;
    private bool _wheelZooming; // the last wheel step was a zoom: what is displayed is only brought up to date once it stops

    [JSInvokable]
    public Task OnWheel(double clientX, double clientY, double deltaX, double deltaY, bool ctrl, bool shift, bool meta, int deltaMode)
        => InvokeAsync(async () =>
        {
            var k = deltaMode == 1 ? 20 : 1; // lignes -> pixels
            if (OnPaneScroll.HasDelegate)
                await OnPaneScroll.InvokeAsync(new PaneScrollEventArgs(
                    MakePointer(Rel(clientX, clientY), shift, ctrl, false, meta), deltaX * k, deltaY * k));
            var wheel = WheelInput.Resolve(deltaX * k, deltaY * k, Held(ZoomActivationKey, shift, ctrl, false, meta), shift, ZoomOnScroll,
                PanOnScroll, PanOnScrollSpeed, PanOnScrollMode, PreventScrolling, pinch: ctrl || meta);
            switch (wheel.Kind)
            {
                case WheelKind.Zoom:
                    await WheelMove(ViewportMath.ZoomAt(Viewport, Rel(clientX, clientY), Viewport.Zoom * wheel.ZoomFactor, MinZoom, MaxZoom), zoom: true);
                    break;
                case WheelKind.Pan:
                    await WheelMove(ViewportMath.PanBy(Viewport, wheel.PanX, wheel.PanY));
                    break;
            }
        });

    private async Task WheelMove(Viewport v, bool zoom = false)
    {
        _wheelZooming = zoom;
        if (!_wheeling)
        {
            _wheeling = true;
            await NotifyKeepingLayer(() => OnMoveStart.InvokeAsync(Viewport));
        }

        await SetViewport(v);
        _wheelCts?.Cancel();
        var cts = _wheelCts = new CancellationTokenSource();
        _ = Task.Delay(150, cts.Token).ContinueWith(async t =>
        {
            if (t.IsCanceled) return;
            await InvokeAsync(async () =>
            {
                _wheeling = false;
                var zoomed = _wheelZooming;
                _wheelZooming = false;
                await NotifyKeepingLayer(() => OnMoveEnd.InvokeAsync(Viewport));
                if (zoomed && Virtualizes && VisibleSetOutdated()) StateHasChanged(); // the nodes that came into the view
            });
        }, TaskScheduler.Default);
    }

    /// <summary>
    ///     A two-finger pinch paused or ended. The JS bridge moves the view by itself while the fingers move (limits of
    ///     <see cref="MinZoom" />, <see cref="MaxZoom" /> and <see cref="TranslateExtent" /> included) and only then says
    ///     where it is: <see cref="ViewportChanged" /> and <see cref="OnMove" /> are raised here, not at each movement.
    /// </summary>
    [JSInvokable]
    public Task OnPinchView(double x, double y, double zoom) => InvokeAsync(async () =>
    {
        if (ZoomOnPinch) await SetViewport(new Viewport(x, y, zoom));
    });

    /// <summary>One step of a pinch. The JS bridge no longer calls it (see <see cref="OnPinchView" />).</summary>
    [JSInvokable]
    public Task OnPinch(double clientX, double clientY, double factor, double dx, double dy) => InvokeAsync(async () =>
    {
        if (!ZoomOnPinch) return;
        var p = Rel(clientX, clientY);
        var v = ViewportMath.ZoomAt(Viewport, p, Viewport.Zoom * factor, MinZoom, MaxZoom);
        var pan = Unscale(dx, dy);
        await SetViewport(ViewportMath.PanBy(v, pan.X, pan.Y));
    });

    /// <summary>Is there a node, and does each one that is not hidden have a size (measured or announced)?</summary>
    private bool AllSizesKnown() =>
        Nodes.Count > 0 && !Nodes.Any(n => !n.Hidden && n.Width == null && (n.InitialWidth == null || n.InitialHeight == null));

    /// <summary>
    ///     Before the size of the view is known, nothing is rendered when the nodes can be fitted without being rendered: the first
    ///     render would otherwise create every node and edge, only for the virtualization to remove most of them right after.
    /// </summary>
    private bool WaitsForViewSize => OnlyRenderVisibleElements && FitViewOnInit && !_didFit && _width <= 0 && AllSizesKnown();

    private async Task TryFitOnInit()
    {
        // A node that announces its size (InitialWidth/InitialHeight) does not have to be rendered to be fitted: with
        // virtualization, the first render then only creates the nodes that are in the view.
        if (_didFit || !FitViewOnInit || _width <= 0 || !AllSizesKnown()) return;
        _didFit = true;
        var options = FitViewOptions;
        if (ViewFitting.Compute(Nodes.Select(Virtualization.WithInitialSize), _width, _height, MinZoom, MaxZoom, FitViewPadding, options) is { } viewport)
            await SetViewport(viewport, options?.Duration ?? TimeSpan.Zero);
    }

    // ---------- Coordinates ----------

    // Layout pixels, relative to the container: the page coordinates are brought back to the scale of the parents.
    private XYPosition Rel(double clientX, double clientY) => new((clientX - _left) / _scaleX, (clientY - _top) / _scaleY);

    /// <summary>A movement or a length of the page, in layout pixels of the view.</summary>
    internal XYPosition Unscale(double dx, double dy) => new(dx / _scaleX, dy / _scaleY);

    public XYPosition ScreenToFlow(XYPosition container) => ViewportMath.ScreenToFlow(Viewport, container);

    public XYPosition FlowToScreen(XYPosition flow) => ViewportMath.FlowToScreen(Viewport, flow);

    /// <summary>Converts page coordinates (<c>clientX</c>/<c>clientY</c>) into flow coordinates.</summary>
    public XYPosition ClientToFlow(double clientX, double clientY) => ScreenToFlow(Rel(clientX, clientY));

    internal double ContainerWidth => _width;
    internal double ContainerHeight => _height;

    private FlowPointer MakePointer(XYPosition screen, bool shift = false, bool ctrl = false, bool alt = false, bool meta = false) =>
        new(screen, ScreenToFlow(screen), shift, ctrl, alt, meta);

    private FlowPointer MakePointer(MouseEventArgs e) =>
        MakePointer(Rel(e.ClientX, e.ClientY), e.ShiftKey, e.CtrlKey, e.AltKey, e.MetaKey);

    private static Position ParsePosition(string s) => s switch
    {
        "left" => Position.Left,
        "right" => Position.Right,
        "bottom" => Position.Bottom,
        _ => Position.Top
    };

    // ---------- Rendu ----------

    internal static string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>The CSS that puts a toolbar (<see cref="NodeToolbar" />, <see cref="EdgeToolbar" />) outside its anchor, on one side, at a distance.</summary>
    internal static string ToolbarOffset(Position side, double offset) => side switch
    {
        Position.Top => $"bottom:calc(100% + {F(offset)}px);",
        Position.Bottom => $"top:calc(100% + {F(offset)}px);",
        Position.Left => $"right:calc(100% + {F(offset)}px);",
        _ => $"left:calc(100% + {F(offset)}px);"
    };

    // The transform of the content: one string per pan or zoom step, not one per number and per part.
    private (Viewport For, string Style) _viewportStyle;

    private string ViewportStyle
    {
        get
        {
            var v = Viewport;
            if (_viewportStyle.Style != null && _viewportStyle.For == v) return _viewportStyle.Style;
            var style = string.Create(CultureInfo.InvariantCulture, stackalloc char[96],
                $"transform:translate({v.X:0.###}px,{v.Y:0.###}px) scale({v.Zoom:0.###})");
            _viewportStyle = (v, style);
            return style;
        }
    }

    private string RootClass => string.Join(' ', new[]
    {
        "wf-flow", Dark ? "wf-dark" : null, IsLocked ? "wf-locked" : null,
        _mode == Mode.Pan && _moved ? "wf-panning" : PanOnDrag ? "wf-pannable" : null, Class
    }.Where(s => s != null));

    /// <summary>
    ///     Virtualization is active as soon as the size of the view is known. With <see cref="FitViewOnInit" />, it waits for the
    ///     initial fitting, which needs all the nodes to be rendered in order to be measured.
    /// </summary>
    private bool Virtualizes => OnlyRenderVisibleElements && _width > 0 && (_didFit || !FitViewOnInit);

    /// <summary>Computes the nodes to render (virtualization); called once per render.</summary>
    private List<Node> PrepareRender()
    {
        if (RedrawChangedNodesOnly())
        {
            // As the complete pass below would leave them for a flat graph without virtualization.
            _batchPending = _pacingEdges = false;
            _checkedView = null;
            _drawnVirtualized = false;
            return _renderNodes;
        }

        _preparedFlat = false;
        _renderNodes.Clear();
        _renderIndex.Clear();
        var wasPending = _batchPending;
        var drawnVersion = _renderedVersion;
        _batchPending = _pacingEdges = false;
        if (WaitsForViewSize)
        {
            NoteRenderedNodes();
            UpdateNodeBlocks();
            return _renderNodes;
        }

        var view = VisibleRect();
        (Rect, Rect)? zones = Virtualizes ? Virtualization.Zones(view, Viewport.Zoom) : null;
        // What is drawn here is up to date for this view. Without virtualization there is nothing to compare with: the
        // first check after it starts looks at everything.
        _checkedView = Virtualizes ? (view, Viewport.Zoom) : null;
        for (var i = 0; i < Nodes.Count; i++)
        {
            var n = Nodes[i];
            // While retaining (see FlowView.Layer), what was drawn stays: zooming back out does not create it again.
            if (!n.Hidden && (zones is not { } z || NodePresence(n, z) == VirtualizationRule.Presence.Shown
                              || (_retaining && _renderedIds.Contains(n.Id)))) // still those of the previous render
            {
                _renderNodes.Add(n);
                _renderIndex.Add(i);
            }
        }

        if (zones != null) KeepOneBatchOfNewNodes();
        NoteRenderedNodes();
        _pacingEdges = zones != null && (wasPending || drawnVersion != _renderedVersion);
        UpdateNodeBlocks();
        RememberFlatPass(zones == null);
        return _renderNodes;
    }

    // The ids of _renderedIds in the order they were drawn, and the number that changes with them.
    private readonly List<string> _renderedOrder = [];
    private int _renderedVersion, _observedVersion = -1;

    /// <summary>
    ///     Keeps <see cref="_renderedIds" /> in line with the nodes about to be drawn. A drag step draws the same ones: comparing them
    ///     in order is far cheaper than hashing every id into the set again.
    /// </summary>
    private void NoteRenderedNodes()
    {
        if (DrawsTheSameNodes())
        {
            _drawnVirtualized = Virtualizes;
            return;
        }

        _drawnBefore.Clear();
        _drawnBefore.AddRange(_renderedOrder);
        _renderedOrder.Clear();
        _renderedIds.Clear();
        foreach (var n in _renderNodes)
        {
            _renderedOrder.Add(n.Id);
            _renderedIds.Add(n.Id);
        }

        HoldNodesThatLeft();
        _renderedVersion++;
    }

    /// <summary>Are the nodes about to be drawn those of <see cref="_renderedOrder" />, in the same order?</summary>
    private bool DrawsTheSameNodes()
    {
        var same = _renderedOrder.Count == _renderNodes.Count;
        for (var i = 0; same && i < _renderNodes.Count; i++) same = _renderNodes[i].Id == _renderedOrder[i];
        return same;
    }

    // The eight combinations, composed once: nothing to allocate per node and per render.
    private static readonly string[] NodeClassNames = Enumerable.Range(0, 8).Select(i =>
        "wf-node" + ((i & 1) != 0 ? " wf-selected" : "") + ((i & 2) != 0 ? " wf-dragging" : "") + ((i & 4) != 0 ? " wf-has-handle" : "")).ToArray();

    internal static string NodeClasses(Node n) =>
        NodeClassNames[(n.Selected ? 1 : 0) | (n.Dragging ? 2 : 0) | (n.DragHandle != null ? 4 : 0)];

    // The style only depends on the node, its absolute position and its stacking: it is only recomposed when they change.
    private readonly Dictionary<string, (Node Node, XYPosition Position, int ZIndex, string Style)> _styles = new();

    internal string NodeStyle(Node n)
    {
        var p = _useAbs && _abs.TryGetValue(n.Id, out var a) ? a : n.Position;
        var z = NodeZIndex(n);
        if (_styles.TryGetValue(n.Id, out var known) && ReferenceEquals(known.Node, n) && known.Position == p && known.ZIndex == z)
            return known.Style;
        // Written into a stack buffer: a dragged node gets one new string per move, not one per number and per part.
        var b = new DefaultInterpolatedStringHandler(0, 0, CultureInfo.InvariantCulture, stackalloc char[160]);
        b.AppendLiteral("transform:translate(");
        b.AppendFormatted(p.X, "0.###");
        b.AppendLiteral("px,");
        b.AppendFormatted(p.Y, "0.###");
        b.AppendLiteral("px)");
        if (n.Rotation != 0)
        {
            b.AppendLiteral(" rotate(");
            b.AppendFormatted(n.Rotation, "0.###");
            b.AppendLiteral("deg)");
        }

        b.AppendLiteral(";");
        if (n.FixedWidth is { } w)
        {
            b.AppendLiteral("width:");
            b.AppendFormatted(w, "0.###");
            b.AppendLiteral("px;");
        }

        if (n.FixedHeight is { } h)
        {
            b.AppendLiteral("height:");
            b.AppendFormatted(h, "0.###");
            b.AppendLiteral("px;");
        }

        b.AppendLiteral("z-index:");
        b.AppendFormatted(z);
        b.AppendLiteral(";");
        var s = b.ToStringAndClear();
        _styles[n.Id] = (n, p, z, s);
        return s;
    }

    private int NodeZIndex(Node n) =>
        NodeZOrder.Compute(n, _depth.GetValueOrDefault(n.Id), ZIndexMode, ElevateNodesOnSelect, _elevated?.Contains(n.Id) == true,
            _groupings.Count > 0 && _groupings.ContainsKey(n.Id));

    // The FlowGroupNode shown in each node that has one: such a node stays behind its level and carries what it holds.
    private readonly Dictionary<string, FlowGroupNode> _groupings = new();
    private bool _groupingsChanged;

    internal void SetGrouping(string nodeId, FlowGroupNode grouping, bool shown)
    {
        if (shown) _groupings[nodeId] = grouping;
        else if (!_groupings.TryGetValue(nodeId, out var known) || known != grouping || !_groupings.Remove(nodeId)) return;
        _groupingsChanged = true;
        _ = InvokeAsync(StateHasChanged);
    }

    /// <summary>The start positions of a drag, completed with what the dragged grouping nodes hold.</summary>
    private Dictionary<string, XYPosition> WithGroupContents(Dictionary<string, XYPosition> start)
    {
        if (_groupings.Count > 0)
            DragSelection.AddGroupContents(start, Nodes, id => _absNodes.TryGetValue(id, out var n) ? n : null,
                id => _groupings.TryGetValue(id, out var g) && g.MovesContent);
        return start;
    }

    internal string? NodeLabel(Node n) => n.AriaLabel ?? NodeAriaLabelProvider?.Invoke(n) ?? n.Id;

    private string EdgeLabelText(EdgeView view) =>
        view.Edge.AriaLabel ?? EdgeAriaLabelProvider?.Invoke(view.Edge) ?? view.DefaultLabel;

    internal RenderFragment<Node>? TemplateFor(Node n) =>
        NodeTemplates != null && NodeTemplates.TryGetValue(n.Type, out var t) ? t : NodeTemplate;

    /// <summary>
    ///     What the drawing of an edge depends on: the edge (reference), its ends, its two nodes (an edge template can
    ///     read them) and the types. The other settings of the view are in <see cref="EdgeSettings" />.
    /// </summary>
    private readonly record struct EdgeKey(Edge Edge, EdgeEnds Ends, Node SourceNode, Node TargetNode, IReadOnlyList<HandleInfo>? SourceHandles,
        IReadOnlyList<HandleInfo>? TargetHandles, object? Types, object? Templates, object? Template, object? Model, string? MarkerColor)
    {
        public bool Equals(EdgeKey other) => ReferenceEquals(Edge, other.Edge) && Ends == other.Ends
                                             && ReferenceEquals(SourceNode, other.SourceNode) && ReferenceEquals(TargetNode, other.TargetNode)
                                             && ReferenceEquals(SourceHandles, other.SourceHandles) && ReferenceEquals(TargetHandles, other.TargetHandles)
                                             && ReferenceEquals(Types, other.Types) && ReferenceEquals(Templates, other.Templates)
                                             && ReferenceEquals(Template, other.Template) && ReferenceEquals(Model, other.Model)
                                             && MarkerColor == other.MarkerColor;

        public override int GetHashCode() => Edge.GetHashCode();
    }

    private readonly Dictionary<string, (EdgeKey Key, EdgeView View)> _edgeCache = new();

    // The settings read by the markup of an edge or its label: when one changes, all of them are redrawn.
    // A struct and not a boxed tuple: it is compared at every step of a drag.
    private EdgeMarkupSettings EdgeSettings() => new(
        (EdgesFocusable, DisableKeyboardA11y, EdgeAriaLabelProvider, EdgeLabelTemplate, EdgeHitWidth),
        (OnEdgeContextMenu.HasDelegate, OnEdgeMouseEnter.HasDelegate, OnEdgeMouseLeave.HasDelegate, OnEdgeMouseMove.HasDelegate, PaneHoverWanted),
        (EdgesReconnectable, ReconnectRadius, IsLocked));

    private readonly record struct EdgeMarkupSettings(
        (bool, bool, Func<Edge, string?>?, RenderFragment<EdgeRenderContext>?, double) Markup,
        (bool, bool, bool, bool, bool) Events,
        (bool, double, bool) Reconnect);

    private EdgeMarkupSettings? _edgeSettings;
    private int _edgeStamp;

    /// <param name="Stamp">New each time the edge must be redrawn (see <c>FlowLayer</c>).</param>
    private sealed record EdgeView(Edge Edge, EdgeRenderContext Context, string? MarkerStart, string? MarkerEnd,
        RenderFragment<EdgeRenderContext>? Template, string Style, string LabelStyle, int Stamp)
    {
        /// <summary>Accessible name when neither the edge nor the view provides one.</summary>
        public string DefaultLabel => _defaultLabel ??= $"Edge from {Edge.Source} to {Edge.Target}";

        private string? _defaultLabel;

        public void SeedDefaultLabel(string label) => _defaultLabel = label;
    }

    // Created once: otherwise resolving the ends would allocate its delegates for each edge and each render.
    private Func<string, Node?>? _rawLookup, _absoluteLookup;
    private Func<string, IReadOnlyList<HandleInfo>?>? _handleLookup;

    /// <param name="paced">The edges of a render, of which only a batch of new ones is created (see FlowView.Pacing).</param>
    private IEnumerable<DrawnEdge> EdgeViews(bool paced = false)
    {
        _rawLookup ??= id => _nodeIndex.GetValueOrDefault(id);
        _absoluteLookup ??= id => _absNodes.GetValueOrDefault(id);
        _handleLookup ??= id => _handles.GetValueOrDefault(id);
        _movedOnly = false; // also when called for an export: what is drawn is only known again at the end of a pass of DrawnEdgeViews
        if (WaitsForViewSize) yield break;
        var visible = VisibleRect();
        (Rect, Rect)? zones = Virtualizes ? Virtualization.Zones(visible, Viewport.Zoom) : null;
        _unresolvedEdges.Clear();
        (_edgeContexts, _drawnContexts) = (_drawnContexts, _edgeContexts);
        _edgeContexts.Clear();
        var pace = paced && _pacingEdges;
        var settings = EdgeSettings();
        if (_edgeSettings != settings) _edgeCache.Clear();
        _edgeSettings = settings;
        // An edge off the view is not looked at again while nothing it depends on has changed (see FlowView.EdgeCulling). A mask
        // that was kept means that no edge needed sorting: the list is the same and so are its settings.
        var reuse = !_retaining && CanSkipCulled(visible);
        var needsSort = !reuse && EdgesNeedSort();
        var tracked = zones != null && !needsSort && !_retaining; // the mask is by index in Edges, which sorting would change
        BeginCullingPass(reuse, tracked);
        var ordered = needsSort ? EdgesInStackingOrder() : Edges;
        pace &= zones != null;
        if (pace) ChooseNewEdges(ordered, zones!.Value, reuse);
        for (var i = 0; i < ordered.Count; i++)
        {
            var e = ordered[i];
            if (e.Hidden) continue;
            if (reuse && _culled[i]) continue;

            // First, because it costs much less than resolving the ends: on a large graph, almost every edge is off the view.
            // A node never measured has an assumed size, as in WPF: otherwise the edges of absent nodes would all stay.
            if (zones is { } z && _absNodes.ContainsKey(e.Source) && _absNodes.ContainsKey(e.Target)
                && EdgePresence(e, z) != VirtualizationRule.Presence.Shown && !(_retaining && _drawnContexts.ContainsKey(e.Id)))
            {
                if (tracked && !reuse) _culled[i] = true;
                continue;
            }

            if (pace && _nearest.Leaves(i)) continue; // a new edge for a next batch

            if (ViewOf(e) is { } view) yield return new DrawnEdge(i, view);
        }

        EndCullingPass(visible, reuse, tracked);
    }

    /// <summary>
    ///     The drawing of an edge, the one already made if nothing it depends on has changed; null if its ends cannot be resolved.
    ///     Keeps its context in <see cref="_edgeContexts" />.
    /// </summary>
    private EdgeView? ViewOf(Edge e)
    {
        // The same edge between the same two nodes with the same handles has the same ends: nothing to resolve (on a large graph
        // this is most of the edges that are drawn, at each step).
        var model = EdgeModelOf(e);
        if (_edgeCache.TryGetValue(e.Id, out var same) && ReferenceEquals(same.Key.Edge, e)
            && _absNodes.TryGetValue(e.Source, out var sourceNode) && ReferenceEquals(same.Key.SourceNode, sourceNode)
            && _absNodes.TryGetValue(e.Target, out var targetNode) && ReferenceEquals(same.Key.TargetNode, targetNode)
            && ReferenceEquals(same.Key.SourceHandles, _handles.GetValueOrDefault(e.Source))
            && ReferenceEquals(same.Key.TargetHandles, _handles.GetValueOrDefault(e.Target))
            && ReferenceEquals(same.Key.Types, EdgeTypes) && ReferenceEquals(same.Key.Templates, EdgeTemplates)
            && ReferenceEquals(same.Key.Template, EdgeTemplate) && ReferenceEquals(same.Key.Model, model)
            && same.Key.MarkerColor == DefaultMarkerColor)
        {
            _edgeContexts[e.Id] = same.View.Context;
            return same.View;
        }

        // Resolution shared with the WPF view: measured handles, announced handles, otherwise middle of the side.
        if (EdgeEndpoints.Resolve(e, _absoluteLookup!, _handleLookup!, Position.Bottom, Position.Top) is not { } ends)
        {
            if (EdgeEndpoints.MissingNode(e, _rawLookup!) is { } missing)
                ReportError("error008", $"Edge {e.Id}: node {missing} not found.");
            _unresolvedEdges.Add(e.Id);
            return null;
        }

        // An edge whose key has not changed keeps its path and is not redrawn (moving a node only redoes the
        // edges of that node).
        var key = new EdgeKey(e, ends, _absNodes[e.Source], _absNodes[e.Target], _handles.GetValueOrDefault(e.Source),
            _handles.GetValueOrDefault(e.Target), EdgeTypes, EdgeTemplates, EdgeTemplate, model, DefaultMarkerColor);
        if (_edgeCache.TryGetValue(e.Id, out var cached) && cached.Key.Equals(key))
        {
            _edgeContexts[e.Id] = cached.View.Context;
            return cached.View;
        }

        var geometry = new EdgeGeometry(ends.Source, ends.SourcePosition, ends.Target, ends.TargetPosition, e);
        var provider = EdgeTypes != null && EdgeTypes.TryGetValue(e.Type, out var custom) ? custom : EdgePathProviders.ForType(e.Type);
        var ctx = new EdgeRenderContext(e, provider.GetPath(geometry), geometry, e.Selected) { Model = model };
        _edgeContexts[e.Id] = ctx;
        var view = new EdgeView(e, ctx, MarkerRef(e.MarkerStart, e.MarkerStartKey, e.MarkerStartOptions, e),
            MarkerRef(e.MarkerEnd, e.MarkerEndKey, e.MarkerEndOptions, e),
            EdgeTemplates != null && EdgeTemplates.TryGetValue(e.Type, out var tpl) ? tpl : EdgeTemplate,
            EdgeStyle(e),
            // Only an edge that shows a label (see the markup) needs the style of its label.
            !string.IsNullOrEmpty(e.Label) || EdgeLabelTemplate != null ? EdgeLabelStyle(e, ctx.Path) : "", ++_edgeStamp);
        // The same edge between the same nodes: its default accessible name is already formatted.
        if (cached.View is { } before && before.Edge.Source == e.Source && before.Edge.Target == e.Target)
            view.SeedDefaultLabel(before.DefaultLabel);
        _edgeCache[e.Id] = (key, view);
        return view;
    }

    /// <summary>An edge to draw and its position in the list it comes from, which decides its block.</summary>
    private readonly record struct DrawnEdge(int Index, EdgeView View);

    // Filled again at each render of the layer rather than made again: with thousands of edges it is a large array.
    private readonly List<DrawnEdge> _edgeViews = [];

    private List<DrawnEdge> DrawnEdgeViews()
    {
        _changedEdges.Clear();
        _edgeViewsPatched = RedrawEdgesOfChangedNodes();
        if (_edgeViewsPatched) return _edgeViews;
        _edgeViews.Clear();
        _edgeViews.AddRange(EdgeViews(paced: true));
        // Without virtualization every edge that can be drawn is: until something else changes, only the nodes that change can
        // make an edge look different.
        _movedOnly = !OnlyRenderVisibleElements && !_retaining && !_useAbs && _unresolvedEdges.Count == 0;
        _movedOnlyFor = Edges;
        _movedOnlyHandles = _handlesVersion;
        _drawnOfNode = null;
        return _edgeViews;
    }

    // Since the last complete pass (see DrawnEdgeViews), only the nodes of _movedNodes changed: nodes, edges, handles and settings
    // are otherwise as they were.
    private bool _movedOnly;
    private IReadOnlyList<Edge>? _movedOnlyFor;
    private int _movedOnlyHandles;
    private int _handlesVersion; // changes with _handles
    private Dictionary<string, List<int>>? _drawnOfNode; // node id -> positions in _edgeViews
    private bool _edgeViewsPatched; // the last DrawnEdgeViews only replaced the views at _changedEdges
    private readonly List<int> _changedEdges = [];

    /// <summary>
    ///     A drag step on a graph that is not virtualized: only the edges of the nodes that moved are looked at again, instead of
    ///     looking up both nodes and both handles of every edge of the graph. False: a complete pass is needed.
    /// </summary>
    private bool RedrawEdgesOfChangedNodes()
    {
        if (!_movedOnly || OnlyRenderVisibleElements || _retaining || _useAbs || !ReferenceEquals(_movedOnlyFor, Edges)
            || _movedOnlyHandles != _handlesVersion || _edgeSettings != EdgeSettings())
            return false;
        if (_drawnOfNode == null)
        {
            _drawnOfNode = new Dictionary<string, List<int>>();
            for (var p = 0; p < _edgeViews.Count; p++)
            {
                var edge = _edgeViews[p].View.Edge;
                AddDrawnOf(edge.Source, p);
                if (edge.Target != edge.Source) AddDrawnOf(edge.Target, p);
            }
        }

        foreach (var id in _movedNodes)
        {
            if (!_drawnOfNode.TryGetValue(id, out var positions)) continue;
            foreach (var p in positions)
            {
                var drawn = _edgeViews[p];
                // An edge that can no longer be drawn (its node is gone or hidden) changes the list: a complete pass makes it again.
                if (ViewOf(drawn.View.Edge) is not { } view)
                {
                    _movedOnly = false;
                    return false;
                }

                if (ReferenceEquals(view, drawn.View)) continue;
                _edgeViews[p] = drawn with { View = view };
                _changedEdges.Add(p);
            }
        }

        ClearMovedNodes();
        return true;

        void AddDrawnOf(string node, int position)
        {
            if (!_drawnOfNode.TryGetValue(node, out var list)) _drawnOfNode[node] = list = [];
            list.Add(position);
        }
    }

    // The edges sorted by stacking order, kept while the list and the setting are the same: a drag of nodes changes neither.
    private Edge[] _stacked = [];
    private IReadOnlyList<Edge>? _stackedFor; // null = to be sorted again (see NoteEdgesChanged)
    private bool _stackedElevated;

    private IReadOnlyList<Edge> EdgesInStackingOrder()
    {
        if (ReferenceEquals(_stackedFor, Edges) && _stackedElevated == ElevateEdgesOnSelect) return _stacked;
        (_stackedFor, _stackedElevated) = (Edges, ElevateEdgesOnSelect);
        return _stacked = Edges.OrderBy(e => EdgeZOrder.Compute(e, ElevateEdgesOnSelect)).ToArray();
    }

    /// <summary>Does an edge have a <c>ZIndex</c>, or is one elevated by its selection? Then they are not drawn in the order of the list.</summary>
    private bool EdgesNeedSort()
    {
        for (var i = 0; i < Edges.Count; i++)
            if (Edges[i].ZIndex != null || (ElevateEdgesOnSelect && Edges[i].Selected))
                return true;
        return false;
    }

    private Rect ViewRect(string id)
    {
        var node = _absNodes[id];
        return node.Rect ?? Virtualization.AssumedRect(node);
    }

    private void ReportError(string code, string message)
    {
        if (!_reportedErrors.Add(code + message)) return;
        if (OnError.HasDelegate) _ = InvokeAsync(() => OnError.InvokeAsync(new FlowError(code, message)));
    }

    // ---------- Marqueurs ----------

    /// <summary>The drawing of the arrow (viewBox of 20) is larger than the WPF one: 12.5 × 1.6 = 20.</summary>
    private const double MarkerViewScale = 1.6;

    private sealed record MarkerSpec(string Id, EdgeMarker Kind, string? Key, string Color, double Width, double Height,
        double StrokeWidth, double? Orient)
    {
        /// <summary>The value of <c>marker-start</c>/<c>marker-end</c>, built once: each redrawn edge would otherwise format it again.</summary>
        public string Ref { get; } = $"url(#{Id})";
    }

    private string EdgeColor(Edge e, EdgeMarkerOptions? options) =>
        options?.Color ?? DefaultMarkerColor ?? e.Style?.Stroke ?? (e.Selected ? "var(--wf-edge-selected)" : "var(--wf-edge)");

    private readonly Dictionary<(EdgeMarker, string?, string, double, double, double, double?), MarkerSpec> _markerSpecs = new();

    private MarkerSpec? SpecOf(EdgeMarker kind, string? key, EdgeMarkerOptions? options, Edge e)
    {
        if (kind == EdgeMarker.None && string.IsNullOrEmpty(key)) return null;
        var color = EdgeColor(e, options);
        var (scaleX, scaleY) = EdgeMarkerMath.Scale(options);
        var w = EdgeMarkerMath.DefaultSize * scaleX * MarkerViewScale;
        var h = EdgeMarkerMath.DefaultSize * scaleY * MarkerViewScale;
        var sw = EdgeMarkerMath.StrokeWidth(options, 1);
        var normalizedKey = string.IsNullOrEmpty(key) ? null : key;
        var cacheKey = (kind, normalizedKey, color, w, h, sw, options?.Orient);
        if (_markerSpecs.TryGetValue(cacheKey, out var cached)) return cached;
        if (_markerSpecs.Count >= 128) _markerSpecs.Clear();
        var id = $"wf{_uid}-{(normalizedKey == null ? kind.ToString() : "k" + normalizedKey)}-{(uint)HashCode.Combine(color, w, h, sw, options?.Orient)}";
        return _markerSpecs[cacheKey] = new MarkerSpec(id, kind, normalizedKey, color, w, h, sw, options?.Orient);
    }

    private string? MarkerRef(EdgeMarker kind, string? key, EdgeMarkerOptions? options, Edge e) =>
        SpecOf(kind, key, options, e)?.Ref;

    // The markers in use depend on the edges and the default color only: walking all the edges at every step of a drag, which
    // moves nodes, would find the same ones. An edge modified in place is reported by NoteEdgesChanged.
    private readonly List<MarkerSpec> _markerDefs = [];
    private IReadOnlyList<Edge>? _markerDefsFor;
    private string? _markerDefsColor;

    private List<MarkerSpec> MarkerDefs()
    {
        if (ReferenceEquals(_markerDefsFor, Edges) && _markerDefsColor == DefaultMarkerColor) return _markerDefs;
        _markerDefs.Clear();
        var seen = new HashSet<string>();
        foreach (var e in Edges)
        {
            if (SpecOf(e.MarkerStart, e.MarkerStartKey, e.MarkerStartOptions, e) is { } start && seen.Add(start.Id))
                _markerDefs.Add(start);
            if (SpecOf(e.MarkerEnd, e.MarkerEndKey, e.MarkerEndOptions, e) is { } end && seen.Add(end.Id))
                _markerDefs.Add(end);
        }

        (_markerDefsFor, _markerDefsColor) = (Edges, DefaultMarkerColor);
        return _markerDefs;
    }

    private static string EdgeStyle(Edge e)
    {
        if (e.Style == null) return "";
        var sb = new System.Text.StringBuilder();
        if (e.Style.Stroke is { } c) sb.Append("stroke:").Append(c).Append(';');
        if (e.Style.StrokeWidth is { } w) sb.Append("stroke-width:").Append(F(w)).Append(';');
        if (e.Style.DashArray is { Count: > 0 } d)
        {
            sb.Append("stroke-dasharray:");
            for (var i = 0; i < d.Count; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.Append(F(d[i]));
            }

            sb.Append(';');
        }

        return sb.ToString();
    }

    private static string EdgeLabelStyle(Edge edge, EdgePath path)
    {
        if (edge.LabelStyle is not { } l) return string.Concat("left:", F(path.LabelX), "px;top:", F(path.LabelY), "px;");
        var sb = new System.Text.StringBuilder();
        sb.Append("left:").Append(F(path.LabelX)).Append("px;top:").Append(F(path.LabelY)).Append("px;");
        if (l.Foreground != null) sb.Append("color:").Append(l.Foreground).Append(';');
        if (!l.ShowBackground) sb.Append("background:transparent;");
        else if (l.Background != null) sb.Append("background:").Append(l.Background).Append(';');
        if (l.FontSize is { } fs) sb.Append("font-size:").Append(F(fs)).Append("px;");
        if (l.Padding is { } p) sb.Append("padding:").Append(F(p)).Append("px;");
        if (l.CornerRadius is { } r) sb.Append("border-radius:").Append(F(r)).Append("px;");
        return sb.ToString();
    }

    // ---------- Fond ----------

    private IEnumerable<(string Id, BackgroundLayer Layer)> BackgroundLayers()
    {
        if (ShowBackground && BackgroundVariant != BackgroundVariant.None)
            yield return ("main", new BackgroundLayer(BackgroundVariant, BackgroundGap, BackgroundColor, BackgroundSize,
                BackgroundLineWidth, BackgroundOffset));
        if (AdditionalBackgrounds != null)
        {
            var i = 0;
            foreach (var l in AdditionalBackgrounds)
                if (l.Variant != BackgroundVariant.None)
                    yield return ("extra" + i++, l);
        }
    }

    // ---------- Minimap ----------

    private int _nodesBoundsVersion = -1;
    private Rect? _nodesBounds;

    private Rect? CachedNodesBounds()
    {
        if (_nodesBoundsVersion != NodesVersion)
        {
            _nodesBoundsVersion = NodesVersion;
            _nodesBounds = GraphUtils.GetNodesBounds(_absNodes.Values);
        }

        return _nodesBounds;
    }

    /// <summary>Area shown by the minimap and visible area (flow coordinates).</summary>
    internal (Rect View, Rect Visible) MiniMapView(double width, double height)
    {
        var visible = VisibleRect();
        var l = MiniMapMath.Compute(CachedNodesBounds(), visible, width, height);
        return (new Rect(l.X, l.Y, l.Width, l.Height), visible);
    }

    /// <summary>Rectangles of the nodes for the minimap (flow coordinates).</summary>
    internal IEnumerable<(Node Node, Rect Rect)> MiniMapNodes()
    {
        foreach (var n in Nodes)
            if (!n.Hidden && n.Width is { } w && n.Height is { } h)
            {
                var p = _useAbs ? _abs[n.Id] : n.Position;
                yield return (n, new Rect(p.X, p.Y, w, h));
            }
    }

    /// <summary>Bounding rectangle of the selected nodes, in screen pixels (for <see cref="SelectionToolbar" />).</summary>
    internal Rect? SelectionScreenBounds(IReadOnlyList<string>? ids = null)
    {
        Rect? bounds = null;
        foreach (var n in Nodes)
        {
            if (!n.Selected || n.Hidden || n.Width is not { } w || n.Height is not { } h) continue;
            if (ids != null && !ids.Contains(n.Id)) continue;
            var p = _useAbs ? _abs[n.Id] : n.Position;
            var r = new Rect(p.X * Viewport.Zoom + Viewport.X, p.Y * Viewport.Zoom + Viewport.Y, w * Viewport.Zoom, h * Viewport.Zoom);
            bounds = bounds is { } b ? Rect.Union(b, r) : r;
        }

        return bounds;
    }

    /// <summary>True when a wire is drawn (drag, reconnection or click-to-connect).</summary>
    internal bool ShowsConnection => _from != null && (_mode is Mode.Connect or Mode.Reconnect && _moved || _clickMode);

    /// <summary>CSS classes of a handle: <c>wf-connected</c> when an edge ends at it, and its state in the wire in progress.</summary>
    internal string? HandleState(string nodeId, string? handleId, HandleType type)
    {
        UpdateHandleLinks();
        var connected = _handleLinks.IsConnected(nodeId, handleId, type, HandlesOf(nodeId));
        // Without a wire in progress, no need to look for the measured handle (done by each handle after each render, pan included).
        var wire = ShowsConnection ? WireState(nodeId, FindHandle(nodeId, handleId, type)) : null;
        return connected ? wire == null ? "wf-connected" : "wf-connected " + wire : wire;
    }

    private readonly HandleLinks _handleLinks = new();
    private bool _handleLinksChanged; // edges came or went: every handle looks at its state again after the render

    private void UpdateHandleLinks()
    {
        if (_handleLinks.Update(Edges)) _handleLinksChanged = true;
    }

    private IReadOnlyList<HandleInfo>? HandlesOf(string nodeId) =>
        _handles.TryGetValue(nodeId, out var h) ? h : _nodeIndex.TryGetValue(nodeId, out var node) ? node.Handles : null;

    private string? WireState(string nodeId, HandleInfo? handle)
    {
        if (!ShowsConnection || _from is not { } f || handle == null) return null;
        if (f.NodeId == nodeId && f.Handle.Id == handle.Id && f.Handle.Type == handle.Type) return "wf-connecting";
        return _candidate is { } c && c.NodeId == nodeId && c.Handle.Id == handle.Id && c.Handle.Type == handle.Type ? _candidatePending ? "wf-pending" : _candidateValid ? "wf-valid" : "wf-invalid" : null;
    }

    /// <summary>Measured handle matching (<paramref name="nodeId" />, <paramref name="handleId" />, <paramref name="type" />).</summary>
    internal HandleInfo? FindHandle(string nodeId, string? handleId, HandleType type)
    {
        IReadOnlyList<HandleInfo>? list = _handles.TryGetValue(nodeId, out var h) ? h : null;
        if (list == null && _nodeIndex.TryGetValue(nodeId, out var node)) list = node.Handles;
        if (list == null) return null;
        HandleInfo? anyOfType = null; // without an id, the first handle of the type when none is anonymous
        foreach (var x in list)
        {
            if (x.Type != type) continue;
            if (string.IsNullOrEmpty(handleId) ? string.IsNullOrEmpty(x.Id) : x.Id == handleId) return x;
            anyOfType ??= x;
        }

        return string.IsNullOrEmpty(handleId) ? anyOfType : null;
    }

    /// <summary>Top-left corner of an element (page pixels), measured by the browser.</summary>
    internal async Task<XYPosition> ElementOrigin(ElementReference element)
    {
        if (_module == null) return XYPosition.Zero;
        var r = await _module.InvokeAsync<double[]>("rectOf", element);
        return r is { Length: >= 2 } ? new XYPosition(r[0], r[1]) : XYPosition.Zero;
    }

    /// <summary>Toggles the lock (padlock of the controls).</summary>
    public async Task SetLocked(bool locked)
    {
        IsLocked = locked;
        await IsLockedChanged.InvokeAsync(locked);
        Refresh();
    }

    private readonly Dictionary<(string, string, HandleType), HandleExtras> _handleExtras = new();

    internal void RegisterHandle((string NodeId, string? HandleId, HandleType Type) key, HandleExtras extras)
    {
        var slot = (key.NodeId, key.HandleId ?? "", key.Type);
        if (_handleExtras.TryGetValue(slot, out var known) && SameExtras(known, extras)) return; // already applied to the measured handles
        _handleExtras[slot] = extras;
        // The settings of the component complete the measurement already made (the handle can change without changing size).
        if (!_handles.TryGetValue(key.NodeId, out var list)) return;
        _handlesVersion++;
        _handles[key.NodeId] = list.Select(h => h.Type == key.Type && (h.Id ?? "") == (key.HandleId ?? "") ? WithExtras(h, extras) : h).ToList();
    }

    /// <summary>
    ///     <see cref="HandleExtras" /> equality without its cost: a record compares its <see cref="EventCallback{TValue}" /> through
    ///     <see cref="ValueType.Equals(object)" />, which boxes both and reads their fields by reflection, for each handle of the
    ///     dragged node at each step. Its two fields (receiver and delegate) are compared here as that would, with <see cref="object.Equals(object, object)" />.
    /// </summary>
    private static bool SameExtras(HandleExtras a, HandleExtras b)
    {
        if (a.ConnectableStart != b.ConnectableStart || a.ConnectableEnd != b.ConnectableEnd || a.Connectable != b.Connectable
            || !Equals(a.IsValidConnection, b.IsValidConnection))
            return false;
        if (System.Runtime.CompilerServices.Unsafe.SizeOf<EventCallback<Connection>>()
            != System.Runtime.CompilerServices.Unsafe.SizeOf<(object?, object?)>()) return a.Equals(b); // another layout
        var (ca, cb) = (a.Connected, b.Connected);
        // Read in the same way on both sides: the order of the two fields does not matter.
        var (x1, x2) = System.Runtime.CompilerServices.Unsafe.As<EventCallback<Connection>, (object?, object?)>(ref ca);
        var (y1, y2) = System.Runtime.CompilerServices.Unsafe.As<EventCallback<Connection>, (object?, object?)>(ref cb);
        return Equals(x1, y1) && Equals(x2, y2);
    }

    private static HandleInfo WithExtras(HandleInfo h, HandleExtras? e) => e == null
        ? h
        : h with
        {
            Connectable = h.Connectable && e.Connectable, ConnectableStart = h.ConnectableStart && e.ConnectableStart,
            ConnectableEnd = h.ConnectableEnd && e.ConnectableEnd, IsValidConnection = e.IsValidConnection ?? h.IsValidConnection
        };

    internal void UnregisterHandle((string NodeId, string? HandleId, HandleType Type) key) =>
        _handleExtras.Remove((key.NodeId, key.HandleId ?? "", key.Type));

    private HandleExtras? Extras(string nodeId, string? handleId, HandleType type) =>
        _handleExtras.TryGetValue((nodeId, handleId ?? "", type), out var e) ? e : null;

    internal Node? GetNodeInternal(string id) => _nodeIndex.TryGetValue(id, out var n) ? n : null;

    internal XYPosition AbsolutePosition(string id) =>
        _useAbs ? _abs.TryGetValue(id, out var p) ? p : XYPosition.Zero
        : _nodeIndex.TryGetValue(id, out var n) ? n.Position : XYPosition.Zero;
}
