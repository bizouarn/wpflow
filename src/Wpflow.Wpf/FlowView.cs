using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Wpflow.Core;
using Path = System.Windows.Shapes.Path;

namespace Wpflow.Wpf;

public sealed class NodeChangesEventArgs(IReadOnlyList<NodeChange> changes) : EventArgs
{
    /// <summary>The changes to apply. A handler can replace them (filter, add) before they are applied: equivalent of the <c>useOnNodesChangeMiddleware</c> middleware.</summary>
    public IReadOnlyList<NodeChange> Changes { get; set; } = changes;
}

public sealed class EdgeChangesEventArgs(IReadOnlyList<EdgeChange> changes) : EventArgs
{
    /// <summary>The changes to apply; a handler can replace them before they are applied (middleware).</summary>
    public IReadOnlyList<EdgeChange> Changes { get; set; } = changes;
}

public sealed class ConnectEventArgs(Connection connection) : EventArgs
{
    public Connection Connection { get; } = connection;
}

/// <summary>
///     Graph surface (equivalent of <c>&lt;ReactFlow&gt;</c>). The <see cref="ContentControl.Content" /> is an overlay
///     (MiniMap, Controls, titles…) displayed above the graph.
///     By default (<see cref="AutoApplyChanges" />) the changes requested by the UI are applied to
///     <see cref="Nodes" /> / <see cref="Edges" />; set it to <c>false</c> for a "controlled" mode.
/// </summary>
public partial class FlowView : ContentControl, IEditHost
{
    private enum Mode
    {
        None,
        Pan,
        DragNodes,
        Connect,
        Select,

        /// <summary>Alt + drag on the background: a cutting line, the edges it crosses are deleted on release.</summary>
        Cut,

        /// <summary>Press near an end of an edge: it is a reconnection if the mouse moves away from it, otherwise a click.</summary>
        ReconnectPending
    }


    #region Dependency properties

    public static readonly DependencyProperty NodesProperty = DependencyProperty.Register(
        nameof(Nodes), typeof(IReadOnlyList<Node>), typeof(FlowView),
        new FrameworkPropertyMetadata(Array.Empty<Node>(), FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (d, _) => ((FlowView)d).OnNodesPropertyChanged()));

    public static readonly DependencyProperty EdgesProperty = DependencyProperty.Register(
        nameof(Edges), typeof(IReadOnlyList<Edge>), typeof(FlowView),
        new FrameworkPropertyMetadata(Array.Empty<Edge>(), FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (d, _) => ((FlowView)d).OnEdgesPropertyChanged()));

    public static readonly DependencyProperty ViewportProperty = DependencyProperty.Register(
        nameof(Viewport), typeof(Viewport), typeof(FlowView),
        new FrameworkPropertyMetadata(Viewport.Identity, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (d, _) => ((FlowView)d).OnViewportChanged(), (d, v) => ((FlowView)d).CoerceViewport((Viewport)v)));

    public static readonly DependencyProperty MinZoomProperty = DependencyProperty.Register(
        nameof(MinZoom), typeof(double), typeof(FlowView), new PropertyMetadata(ViewportMath.DefaultMinZoom));

    public static readonly DependencyProperty MaxZoomProperty = DependencyProperty.Register(
        nameof(MaxZoom), typeof(double), typeof(FlowView), new PropertyMetadata(ViewportMath.DefaultMaxZoom));

    public static readonly DependencyProperty SnapToGridProperty = DependencyProperty.Register(
        nameof(SnapToGrid), typeof(bool), typeof(FlowView), new PropertyMetadata(false));

    public static readonly DependencyProperty SnapGridProperty = DependencyProperty.Register(
        nameof(SnapGrid), typeof(double), typeof(FlowView), new PropertyMetadata(15.0));

    public static readonly DependencyProperty IsLockedProperty = DependencyProperty.Register(
        nameof(IsLocked), typeof(bool), typeof(FlowView), new PropertyMetadata(false, (d, _) =>
            ((FlowView)d).RaiseStateChanged()));

    public static readonly DependencyProperty FitViewOnInitProperty = DependencyProperty.Register(
        nameof(FitViewOnInit), typeof(bool), typeof(FlowView), new PropertyMetadata(false));

    public static readonly DependencyProperty FitViewPaddingProperty = DependencyProperty.Register(
        nameof(FitViewPadding), typeof(double), typeof(FlowView), new PropertyMetadata(0.1));

    public static readonly DependencyProperty ConnectionRadiusProperty = DependencyProperty.Register(
        nameof(ConnectionRadius), typeof(double), typeof(FlowView), new PropertyMetadata(20.0));

    public static readonly DependencyProperty AutoApplyChangesProperty = DependencyProperty.Register(
        nameof(AutoApplyChanges), typeof(bool), typeof(FlowView), new PropertyMetadata(true));

    public static readonly DependencyProperty BackgroundVariantProperty = DependencyProperty.Register(
        nameof(BackgroundVariant), typeof(BackgroundVariant), typeof(FlowView),
        new PropertyMetadata(BackgroundVariant.Dots, (d, _) => ((FlowView)d).ConfigureBackground()));

    public static readonly DependencyProperty BackgroundGapProperty = DependencyProperty.Register(
        nameof(BackgroundGap), typeof(double), typeof(FlowView),
        new PropertyMetadata(20.0, (d, _) => ((FlowView)d).ConfigureBackground()));

    /// <summary>Color of the background dots/lines; <c>null</c> = theme color.</summary>
    public static readonly DependencyProperty BackgroundColorProperty = DependencyProperty.Register(
        nameof(BackgroundColor), typeof(Brush), typeof(FlowView),
        new PropertyMetadata(null, (d, _) => ((FlowView)d).ConfigureBackground()));

    public static readonly DependencyProperty ColorModeProperty = DependencyProperty.Register(
        nameof(ColorMode), typeof(ColorMode), typeof(FlowView),
        new PropertyMetadata(ColorMode.Light, (d, _) => ((FlowView)d).ApplyColorMode()));

    /// <summary>Connection mode: <c>Strict</c> (source to target) or <c>Loose</c> (any handle).</summary>
    public static readonly DependencyProperty ConnectionModeProperty = DependencyProperty.Register(
        nameof(ConnectionMode), typeof(ConnectionMode), typeof(FlowView), new PropertyMetadata(ConnectionMode.Strict));

    /// <summary>Pan limits (<c>translateExtent</c>), in flow coordinates; <c>null</c> = unlimited.</summary>
    public static readonly DependencyProperty TranslateExtentProperty = DependencyProperty.Register(
        nameof(TranslateExtent), typeof(Core.Rect?), typeof(FlowView),
        new PropertyMetadata(null, (d, _) => ((FlowView)d).ReclampViewport()));

    /// <summary>Only renders the visible nodes and edges (<c>onlyRenderVisibleElements</c>): essential beyond ~2,000 nodes.</summary>
    public static readonly DependencyProperty OnlyRenderVisibleElementsProperty = DependencyProperty.Register(
        nameof(OnlyRenderVisibleElements), typeof(bool), typeof(FlowView),
        new PropertyMetadata(false, (d, _) => ((FlowView)d).UpdateVirtualization()));

    /// <summary>Content template of the edge labels (DataContext = the <see cref="Edge" />); equivalent of <c>EdgeLabelRenderer</c>.</summary>
    public static readonly DependencyProperty EdgeLabelTemplateProperty = DependencyProperty.Register(
        nameof(EdgeLabelTemplate), typeof(DataTemplate), typeof(FlowView),
        new PropertyMetadata(null, (d, _) => ((FlowView)d).RefreshEdges(null)));

    public ColorMode ColorMode
    {
        get => (ColorMode)GetValue(ColorModeProperty);
        set => SetValue(ColorModeProperty, value);
    }

    public ConnectionMode ConnectionMode
    {
        get => (ConnectionMode)GetValue(ConnectionModeProperty);
        set => SetValue(ConnectionModeProperty, value);
    }

    public Core.Rect? TranslateExtent
    {
        get => (Core.Rect?)GetValue(TranslateExtentProperty);
        set => SetValue(TranslateExtentProperty, value);
    }

    public bool OnlyRenderVisibleElements
    {
        get => (bool)GetValue(OnlyRenderVisibleElementsProperty);
        set => SetValue(OnlyRenderVisibleElementsProperty, value);
    }

    public DataTemplate? EdgeLabelTemplate
    {
        get => (DataTemplate?)GetValue(EdgeLabelTemplateProperty);
        set => SetValue(EdgeLabelTemplateProperty, value);
    }


    public static readonly DependencyProperty EdgeStrokeProperty = DependencyProperty.Register(
        nameof(EdgeStroke), typeof(Brush), typeof(FlowView),
        new PropertyMetadata(null, (d, _) => ((FlowView)d).RefreshEdges(null)));

    public static readonly DependencyProperty EdgeStrokeThicknessProperty = DependencyProperty.Register(
        nameof(EdgeStrokeThickness), typeof(double), typeof(FlowView),
        new PropertyMetadata(1.0, (d, _) => ((FlowView)d).RefreshEdges(null)));

    /// <summary>Width (in screen pixels) of the clickable area of an edge, around its path.</summary>
    public static readonly DependencyProperty EdgeHitWidthProperty = DependencyProperty.Register(
        nameof(EdgeHitWidth), typeof(double), typeof(FlowView),
        new PropertyMetadata(10.0, (d, _) => ((FlowView)d).RefreshEdges(null)));

    /// <summary>Gap between a selected node (with a custom template) and its outline.</summary>
    public static readonly DependencyProperty SelectionOutlineGapProperty = DependencyProperty.Register(
        nameof(SelectionOutlineGap), typeof(double), typeof(FlowView),
        new PropertyMetadata(3.0, (d, _) => ((FlowView)d).InvalidateNodes()));

    public static readonly DependencyProperty SelectionOutlineThicknessProperty = DependencyProperty.Register(
        nameof(SelectionOutlineThickness), typeof(double), typeof(FlowView),
        new PropertyMetadata(1.5, (d, _) => ((FlowView)d).InvalidateNodes()));

    private static readonly Style DefaultConnectionLineStyle = CreateConnectionLineStyle();

    private static Style CreateConnectionLineStyle()
    {
        var style = new Style(typeof(Path));
        style.Setters.Add(new Setter(Shape.StrokeProperty, new SolidColorBrush(Color.FromRgb(0xb1, 0xb1, 0xb7))));
        style.Setters.Add(new Setter(Shape.StrokeThicknessProperty, 1.5));
        style.Seal();
        return style;
    }

    /// <summary>Style (<c>TargetType="Path"</c>) of the preview of the connection in progress: color, thickness, dashes.</summary>
    public static readonly DependencyProperty ConnectionLineStyleProperty = DependencyProperty.Register(
        nameof(ConnectionLineStyle), typeof(Style), typeof(FlowView), new PropertyMetadata(DefaultConnectionLineStyle));

    public double EdgeHitWidth
    {
        get => (double)GetValue(EdgeHitWidthProperty);
        set => SetValue(EdgeHitWidthProperty, value);
    }

    public double SelectionOutlineGap
    {
        get => (double)GetValue(SelectionOutlineGapProperty);
        set => SetValue(SelectionOutlineGapProperty, value);
    }

    public double SelectionOutlineThickness
    {
        get => (double)GetValue(SelectionOutlineThicknessProperty);
        set => SetValue(SelectionOutlineThicknessProperty, value);
    }

    public Style ConnectionLineStyle
    {
        get => (Style)GetValue(ConnectionLineStyleProperty);
        set => SetValue(ConnectionLineStyleProperty, value);
    }

    private void InvalidateNodes()
    {
        foreach (var host in _hosts.Values) host.InvalidateVisual();
        foreach (var host in _retainedHosts.Elements) host.InvalidateVisual();
    }

    public IReadOnlyList<Node> Nodes
    {
        get
        {
            _nodeSource?.Flush();
            return (IReadOnlyList<Node>)GetValue(NodesProperty);
        }
        set => SetValue(NodesProperty, value);
    }

    public IReadOnlyList<Edge> Edges
    {
        get
        {
            _edgeSource?.Flush();
            return (IReadOnlyList<Edge>)GetValue(EdgesProperty);
        }
        set => SetValue(EdgesProperty, value);
    }

    public Viewport Viewport
    {
        get => (Viewport)GetValue(ViewportProperty);
        set => SetValue(ViewportProperty, value);
    }

    public double MinZoom
    {
        get => (double)GetValue(MinZoomProperty);
        set => SetValue(MinZoomProperty, value);
    }

    public double MaxZoom
    {
        get => (double)GetValue(MaxZoomProperty);
        set => SetValue(MaxZoomProperty, value);
    }

    public bool SnapToGrid
    {
        get => (bool)GetValue(SnapToGridProperty);
        set => SetValue(SnapToGridProperty, value);
    }

    public double SnapGrid
    {
        get => (double)GetValue(SnapGridProperty);
        set => SetValue(SnapGridProperty, value);
    }

    /// <summary>Locks moving, connecting and selecting the elements (pan/zoom stay active).</summary>
    public bool IsLocked
    {
        get => (bool)GetValue(IsLockedProperty);
        set => SetValue(IsLockedProperty, value);
    }

    public bool FitViewOnInit
    {
        get => (bool)GetValue(FitViewOnInitProperty);
        set => SetValue(FitViewOnInitProperty, value);
    }

    public double FitViewPadding
    {
        get => (double)GetValue(FitViewPaddingProperty);
        set => SetValue(FitViewPaddingProperty, value);
    }

    public double ConnectionRadius
    {
        get => (double)GetValue(ConnectionRadiusProperty);
        set => SetValue(ConnectionRadiusProperty, value);
    }

    /// <summary>Releasing a wire anywhere over the box of a node connects it to the compatible handle of that node that makes the shortest link.</summary>
    public static readonly DependencyProperty ConnectAnywhereOnNodeProperty = DependencyProperty.Register(
        nameof(ConnectAnywhereOnNode), typeof(bool), typeof(FlowView), new PropertyMetadata(false));

    /// <summary>
    ///     True: when no handle lies within <see cref="ConnectionRadius" />, a wire dragged and released over the box of a
    ///     node targets its compatible handle that makes the shortest link, the one closest to the start of the wire (the innermost
    ///     node, for nested ones). False (default): only a handle within the radius is a target.
    /// </summary>
    public bool ConnectAnywhereOnNode
    {
        get => (bool)GetValue(ConnectAnywhereOnNodeProperty);
        set => SetValue(ConnectAnywhereOnNodeProperty, value);
    }

    public bool AutoApplyChanges
    {
        get => (bool)GetValue(AutoApplyChangesProperty);
        set => SetValue(AutoApplyChangesProperty, value);
    }

    public BackgroundVariant BackgroundVariant
    {
        get => (BackgroundVariant)GetValue(BackgroundVariantProperty);
        set => SetValue(BackgroundVariantProperty, value);
    }

    public double BackgroundGap
    {
        get => (double)GetValue(BackgroundGapProperty);
        set => SetValue(BackgroundGapProperty, value);
    }

    public Brush? BackgroundColor
    {
        get => (Brush?)GetValue(BackgroundColorProperty);
        set => SetValue(BackgroundColorProperty, value);
    }

    public Brush? EdgeStroke
    {
        get => (Brush?)GetValue(EdgeStrokeProperty);
        set => SetValue(EdgeStrokeProperty, value);
    }

    public double EdgeStrokeThickness
    {
        get => (double)GetValue(EdgeStrokeThicknessProperty);
        set => SetValue(EdgeStrokeThicknessProperty, value);
    }

    #endregion

    #region Events

    public event EventHandler<NodeChangesEventArgs>? NodeChangesRequested;
    public event EventHandler<EdgeChangesEventArgs>? EdgeChangesRequested;
    public event EventHandler<ConnectEventArgs>? ConnectRequested;

    /// <summary>Raised when nodes, edges, viewport or locking change (used by MiniMap and Controls).</summary>
    public event EventHandler? StateChanged;

    #endregion

    private readonly Dictionary<string, NodeHost> _hosts = new();
    private Dictionary<string, Node> _nodeIndex = new(); // absolute coordinates
    // As supplied (position relative to the parent); filled only if there are groups or an origin.
    private Dictionary<string, Node> _rawIndex = new(), _previousRaw = new();
    private bool _virtualized;
    private readonly Dictionary<string, IReadOnlyList<HandleInfo>> _handleMap = new();
    private Canvas? _nodeCanvas;
    private EdgeLayer? _edgeLayer;
    private FlowBackground? _background;
    private Grid? _viewportGrid;
    private Path? _connectionPath;
    private Border? _selectionBox;
    private System.Windows.Shapes.Line? _cutLine;

    private Mode _mode;
    private Point _mouseStart;
    private Viewport _viewportStart;
    private Dictionary<string, XYPosition> _dragStart = new();
    private HandleRef? _connectFrom;
    private bool _fitPending;
    private Edge? _reconnecting;
    private bool _dragMoved;
    private string? _pressedNode, _pressedEdge; // under the pressed button: used by the click commands
    private bool _pressedPane;
    private bool _flushQueued;
    private readonly Dictionary<string, (double W, double H)> _measured = new();
    private readonly GraphEditor _editor;
    private static readonly ClipboardSlot SharedClipboard = new(); // one can paste into another FlowView
    private readonly MatrixTransform _viewportTransform = new();
    private Func<string, Node?>? _nodeLookup;
    private Func<string, IReadOnlyList<HandleInfo>?>? _handleLookup;
    private Pen? _outlinePen;
    private Brush? _outlinePenBrush;
    private double _outlinePenThickness;

    private Func<string, Node?> NodeLookup => _nodeLookup ??= id => _nodeIndex.GetValueOrDefault(id);
    private Func<string, IReadOnlyList<HandleInfo>?> HandleLookup => _handleLookup ??= id => _handleMap.GetValueOrDefault(id);

    internal Pen OutlinePen(double thickness)
    {
        var brush = ThemeBrush("Flow.Outline");
        if (_outlinePen == null || !ReferenceEquals(_outlinePenBrush, brush) || _outlinePenThickness != thickness)
        {
            _outlinePenBrush = brush;
            _outlinePenThickness = thickness;
            _outlinePen = new Pen(brush, thickness);
            if (_outlinePen.CanFreeze) _outlinePen.Freeze();
        }

        return _outlinePen;
    }

    /// <summary>Movement bounds of the nodes (<c>nodeExtent</c>); <c>null</c> = unlimited.</summary>
    public static readonly DependencyProperty NodeExtentProperty = DependencyProperty.Register(
        nameof(NodeExtent), typeof(Core.Rect?), typeof(FlowView), new PropertyMetadata(null));

    public Core.Rect? NodeExtent
    {
        get => (Core.Rect?)GetValue(NodeExtentProperty);
        set => SetValue(NodeExtentProperty, value);
    }

    static FlowView()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(FlowView), new FrameworkPropertyMetadata(typeof(FlowView)));
    }

    public FlowView()
    {
        _editor = new GraphEditor(this, SharedClipboard);
        Focusable = true;
        AllowDrop = true;
        InitCommands();
        IsManipulationEnabled = true; // touch pinch
        ApplyColorMode();
        SizeChanged += (_, _) =>
        {
            ReclampViewport();
            UpdateVirtualization();
            TryFitOnInit();
            RaiseInitializedIfReady();
            RaiseStateChanged();
        };
    }

    /// <summary>Raised when an object is dropped on the surface (drag and drop from a palette).</summary>
    public event EventHandler<FlowDropEventArgs>? DropRequested;

    protected override void OnDragOver(DragEventArgs e)
    {
        base.OnDragOver(e);
        e.Effects = DragDropEffects.Copy;
        e.Handled = true;
    }

    protected override void OnDrop(DragEventArgs e)
    {
        base.OnDrop(e);
        var args = new FlowDropEventArgs(ScreenToFlow(e.GetPosition(this)), e.Data);
        DropRequested?.Invoke(this, args);
        Run(DropCommand, args);
        e.Handled = true;
    }

    protected override void OnManipulationStarting(ManipulationStartingEventArgs e)
    {
        e.ManipulationContainer = this;
        e.Mode = ManipulationModes.Scale;
        base.OnManipulationStarting(e);
    }

    // Two-finger pinch: zoom centered on the pinch point (the movement comes from the promoted mouse events).
    protected override void OnManipulationDelta(ManipulationDeltaEventArgs e)
    {
        base.OnManipulationDelta(e);
        var scale = e.DeltaManipulation.Scale.X;
        if (!ZoomOnPinch || Math.Abs(scale - 1) < 0.0001) return;
        var o = e.ManipulationOrigin;
        Viewport = ViewportMath.ZoomAt(Viewport, new XYPosition(o.X, o.Y), Viewport.Zoom * scale, MinZoom, MaxZoom);
        e.Handled = true;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new FlowViewAutomationPeer(this);

    /// <summary>Selects a node (used by accessibility and keyboard navigation).</summary>
    public void SelectNode(string id, bool additive = false) => Select([id], [], additive);

    /// <summary>Selects an edge (with <paramref name="additive" />, keeps the current selection).</summary>
    internal void SelectEdge(string id, bool additive) => Select([], [id], additive);

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        EnsureTheme();
        _background = GetTemplateChild("PART_Background") as FlowBackground;
        _viewportGrid = GetTemplateChild("PART_Viewport") as Grid;
        _edgeLayer = GetTemplateChild("PART_Edges") as EdgeLayer;
        _nodeCanvas = GetTemplateChild("PART_Nodes") as Canvas;
        _connectionPath = GetTemplateChild("PART_Connection") as Path;
        _selectionBox = GetTemplateChild("PART_Selection") as Border;
        _cutLine = GetTemplateChild("PART_CutLine") as System.Windows.Shapes.Line;
        _portal = GetTemplateChild("PART_Portal") as Canvas;

        // A new template starts from an empty canvas: the hosts of the old one are no longer in the tree.
        _hosts.Clear();
        ForgetRetainedHosts();
        _checkedView = null;
        _nodeIndex.Clear();
        ForgetSnapshot();
        NodesVersion++;
        _previousIndex.Clear();
        _handleMap.Clear();
        _measured.Clear();

        _fitPending = FitViewOnInit;
        ConfigureBackground();
        OnViewportChanged();
        OnNodesChanged();
        OnEdgesChanged();
    }

    #region Public API


    /// <summary>Records the current state before a structural change (move, deletion, connection).</summary>
    internal void PushHistory()
    {
        if (_editor.Checkpoint()) UpdateHistoryState();
    }

    public void Undo() => StepHistory(undo: true);

    public void Redo() => StepHistory(undo: false);

    private void StepHistory(bool undo)
    {
        var step = _editor.Step(undo, out var snapshot);
        if (step == HistoryStep.Restore) Restore(snapshot);
        if (step != HistoryStep.None) UpdateHistoryState();
    }

    private void Restore(GraphHistory.Snapshot state)
    {
        var (before, beforeEdges) = (Nodes, Edges);
        Nodes = state.Nodes;
        Edges = state.Edges;
        // With a source of ViewModels, the records are authoritative for the history: the difference is reported into the ViewModels.
        _nodeSource?.WriteBack(NodeSourceAdapter.Diff(before, state.Nodes));
        _edgeSource?.WriteBack(EdgeSourceAdapter.Diff(beforeEdges, state.Edges));
    }

    public XYPosition ScreenToFlow(Point p) => ViewportMath.ScreenToFlow(Viewport, new XYPosition(p.X, p.Y));

    public void ZoomIn() => ZoomBy(ViewportMath.ZoomStep);
    public void ZoomOut() => ZoomBy(1 / ViewportMath.ZoomStep);

    public void ZoomBy(double factor)
    {
        var center = new XYPosition(ActualWidth / 2, ActualHeight / 2);
        Viewport = ViewportMath.ZoomAt(Viewport, center, Viewport.Zoom * factor, MinZoom, MaxZoom);
    }

    #endregion

    #region Sync with model

    // Two indexes swapped on each update (no reallocation): the current and the previous one (to detect additions,
    // removals and modified nodes without a temporary HashSet).
    private Dictionary<string, Node> _previousIndex = new();
    private readonly TreeIndex _tree = new(); // depths and absolute positions, refilled in place
    private bool _hasTree;
    private Core.Rect _showRect, _keepRect;
    private readonly HashSet<string> _changedNodes = new();

    // The nodes of the last pass, copied (a list given to Nodes could still be changed by its owner), when that pass ran
    // without tree, origin or virtualization (TrySyncInPlace); _syncedCount = -1 otherwise.
    private Node[] _synced = [];
    private int _syncedCount = -1;
    private readonly List<int> _changedAt = new();
    private bool _changedUnmeasured; // a node replaced by the last TrySyncInPlace has no size

    /// <param name="incremental">
    ///     The nodes were replaced (<see cref="Nodes" /> set): a pass may then look only at the nodes that are new objects.
    ///     False when a setting changed, which concerns every node.
    /// </param>
    private void OnNodesChanged(bool incremental = false)
    {
        if (_nodeCanvas == null) return;
        var nodes = Nodes;
        var origin = NodeOrigin;
        var hasTree = false;
        var shifted = origin != XYPosition.Zero;
        for (var i = 0; i < nodes.Count; i++)
        {
            var n = nodes[i];
            if (n.ParentId != null) hasTree = true;
            if (n.Origin != null) shifted = true;
            if (hasTree && shifted) break;
        }

        _hasTree = hasTree;
        _elevated = NodeZOrder.ElevatedSet(nodes, ZIndexMode);
        // With an origin, the top-left corner of a child starts from the top-left corner (already shifted) of its parent.
        if (_hasTree) _tree.Compute(nodes, origin, true, shifted);
        else _tree.Clear();
        var abs = _hasTree ? _tree.Absolute : null;
        _virtualized = OnlyRenderVisibleElements;
        ComputeViewRects();

        var flat = !_hasTree && !shifted && !_virtualized;
        if (incremental && flat && TrySyncInPlace(nodes))
        {
            RefreshEdges(_changedNodes);
            TryFitOnInit();
            // Already initialized and every replaced node measured: the others did not change, nothing to look at.
            if (!NodesInitialized || _changedUnmeasured) UpdateNodesInitialized();
            RaiseStateChanged();
            return;
        }

        if (flat) Snapshot(nodes);
        else ForgetSnapshot();
        (_nodeIndex, _previousIndex) = (_previousIndex, _nodeIndex);
        _nodeIndex.Clear();
        (_rawIndex, _previousRaw) = (_previousRaw, _rawIndex);
        _rawIndex.Clear();
        _useRaw = _hasTree || shifted; // without a tree or an origin, _nodeIndex already contains the nodes as supplied

        NodesVersion++; // before anything below raises an event: a listener must see the new nodes as new
        _changedNodes.Clear();
        _newNodes.Clear();
        var added = false;
        var kept = 0;
        foreach (var node in nodes)
        {
            // _nodeIndex contains nodes in absolute coordinates (edges, handles, minimap).
            var existed = _previousIndex.TryGetValue(node.Id, out var before);
            var absolute = node;
            if (_useRaw)
            {
                var position = abs != null ? abs[node.Id] : node.Position - NodeConstraints.OriginOffset(node, origin);
                // Same node as in the previous pass, at the same place: the absolute copy is kept (no allocation).
                absolute = existed && before!.Position == position && ReferenceEquals(_previousRaw.GetValueOrDefault(node.Id), node)
                    ? before
                    : node with { Position = position, ParentId = abs != null ? null : node.ParentId };
                _rawIndex[node.Id] = node;
            }

            _nodeIndex[node.Id] = absolute;

            // Immutable nodes: same reference (or, with a tree or an origin, same value) = nothing changed.
            if (existed)
            {
                kept++;
                if (!ReferenceEquals(before, absolute) && !((_hasTree || shifted) && before == absolute)) _changedNodes.Add(node.Id);
            }
            else
            {
                added = true;
                _changedNodes.Add(node.Id);
            }

            SyncHost(node, absolute);
        }

        CreateNewHosts();

        var removed = kept != _previousIndex.Count;
        if (removed)
        {
            foreach (var id in _previousIndex.Keys)
            {
                if (_nodeIndex.ContainsKey(id)) continue;
                if (_hosts.Remove(id, out var host) || (host = _retainedHosts.Take(id)) != null) _nodeCanvas.Children.Remove(host);
                _handleMap.Remove(id);
            }
        }

        // Node added/removed: full recomputation; otherwise only the edges of the modified nodes (and of their descendants).
        var structural = added || removed;
        if (_hasTree && !structural && _changedNodes.Count > 0) _changedNodes.UnionWith(NodeTree.DescendantsOf(_changedNodes, nodes));
        RefreshEdges(structural ? null : _changedNodes);
        TryFitOnInit(); // nodes that announce their size can be fitted before anything is measured
        UpdateNodesInitialized();
        RaiseStateChanged();
    }

    /// <summary>
    ///     When the new list holds the same ids in the same order as the last one (a drag step, a selection, measured sizes),
    ///     syncs only the nodes that are new objects: no index rebuilt, no lookup for the others, which have not changed.
    ///     Does nothing and returns false otherwise (a node added, removed or moved in the list, a duplicate id).
    /// </summary>
    private bool TrySyncInPlace(IReadOnlyList<Node> nodes)
    {
        var previous = _synced;
        if (_syncedCount != nodes.Count || _useRaw) return false;
        _changedAt.Clear();
        _changedUnmeasured = false;
        for (var i = 0; i < nodes.Count; i++)
        {
            var node = nodes[i];
            var before = previous[i];
            if (ReferenceEquals(node, before)) continue;
            // Another id at this place, or a node the index does not hold (the other one of a duplicate id): full pass.
            if (node.Id != before.Id || !_nodeIndex.TryGetValue(node.Id, out var held) || !ReferenceEquals(held, before))
                return false;
            _changedAt.Add(i);
        }

        NodesVersion++; // before anything below raises an event, as in the full pass
        _changedNodes.Clear();
        _newNodes.Clear();
        for (var k = 0; k < _changedAt.Count; k++)
        {
            var node = nodes[_changedAt[k]];
            _synced[_changedAt[k]] = node; // the others are the same objects
            _nodeIndex[node.Id] = node;
            _changedNodes.Add(node.Id);
            if (!node.Hidden && (node.Width == null || node.Height == null)) _changedUnmeasured = true;
            SyncHost(node, node);
        }

        CreateNewHosts();
        return true;
    }

    private void Snapshot(IReadOnlyList<Node> nodes)
    {
        if (_synced.Length < nodes.Count) _synced = new Node[Math.Max(nodes.Count, _synced.Length * 2)];
        else if (_syncedCount > nodes.Count) Array.Clear(_synced, nodes.Count, _syncedCount - nodes.Count); // no stale references held
        for (var i = 0; i < nodes.Count; i++) _synced[i] = nodes[i];
        _syncedCount = nodes.Count;
    }

    private void ForgetSnapshot()
    {
        if (_syncedCount > 0) Array.Clear(_synced, 0, _syncedCount);
        _syncedCount = -1;
    }

    private void OnNodesPropertyChanged()
    {
        OnNodesChanged(incremental: true);
        UpdateSelectedNodes();
        RaiseSelectionChangedIfNeeded();
    }

    private void OnEdgesPropertyChanged()
    {
        OnEdgesChanged();
        UpdateSelectedEdges();
        RaiseSelectionChangedIfNeeded();
    }

    private void OnEdgesChanged()
    {
        RefreshEdges(null);
        if (_handleLinks.Update(Edges)) ShowHandleLinks();
        RaiseStateChanged();
    }

    private void RefreshEdges(ISet<string>? touchedNodes)
    {
        if (_edgeLayer?.Refresh(this, touchedNodes, _virtualized ? _showRect : null, _keepRect) == true) QueueNextBatch();
    }

    private void OnViewportChanged()
    {
        var v = Viewport;
        if (_viewportGrid != null)
        {
            _viewportTransform.Matrix = new Matrix(v.Zoom, 0, 0, v.Zoom, v.X, v.Y);
            if (!ReferenceEquals(_viewportGrid.RenderTransform, _viewportTransform))
                _viewportGrid.RenderTransform = _viewportTransform;
        }
        _background?.SetViewport(v);
        if (!VirtualizationUpToDate()) UpdateVirtualization();
        SyncZoom();
        ViewportMoved?.Invoke(this, new ViewportMoveEventArgs(v));
        RaiseStateChanged();
    }

    // Brings the view shown inside the limit again. Not CoerceValue: WPF keeps the requested value under the coerced one and
    // starts again from it, so lifting the limit would send the view back to a position it had refused. SetCurrentValue
    // keeps the bindings.
    private void ReclampViewport() => SetCurrentValue(ViewportProperty, Viewport);

    private Viewport CoerceViewport(Viewport v)
    {
        if (TranslateExtent is { } extent && ActualWidth > 0 && ActualHeight > 0)
            return ViewportMath.ClampToExtent(v, ActualWidth, ActualHeight, extent);
        return v;
    }

    private void ComputeViewRects()
    {
        if (!_virtualized) return;
        var view = VisibleRect();
        (_showRect, _keepRect) = Virtualization.Zones(view, Viewport.Zoom);
        _checkedView = (view, Viewport.Zoom); // forgotten if the pass that follows leaves elements for a next batch
    }

    private Core.Rect VisibleRect() => ViewportMath.GetVisibleRect(Viewport, Math.Max(ActualWidth, 1), Math.Max(ActualHeight, 1));

    // The last view for which everything to display was drawn.
    private (Core.Rect View, double Zoom)? _checkedView;

    /// <summary>
    ///     With virtualization, has the view moved too little since the last pass for anything on screen to be missing
    ///     (<see cref="VirtualizationRule.NeedsRecheck" />)? A pass walks the whole graph: not at each step of a pan or zoom.
    /// </summary>
    private bool VirtualizationUpToDate() =>
        _virtualized && OnlyRenderVisibleElements && _checkedView is { } known
        && !VirtualizationRule.NeedsRecheck(known.View, known.Zoom, VisibleRect(), Viewport.Zoom);

    private VirtualizationRule.Presence PresenceOf(Node absolute)
    {
        if (!_virtualized || absolute.Selected) return VirtualizationRule.Presence.Shown; // without computing its rectangle
        var rect = Virtualization.AssumedRect(absolute);
        return VirtualizationRule.OfNode(false, rect, _showRect, _keepRect);
    }

    /// <summary>
    ///     Brings the visual element of a node in line with its state (created, hidden, removed, up to date).
    ///     Only the virtualized mode produces <see cref="VirtualizationRule.Presence.Kept" /> and <see cref="VirtualizationRule.Presence.Absent" />.
    /// </summary>
    private void SyncHost(Node raw, Node absolute)
    {
        var presence = PresenceOf(absolute);
        if (!_hosts.TryGetValue(raw.Id, out var host))
        {
            // Only what is to be displayed gets an element: the keep zone holds on to what exists (VirtualizationRule).
            if (presence != VirtualizationRule.Presence.Shown) return;
            host = ReviveHost(raw.Id);
            if (host == null)
            {
                if (_virtualized)
                {
                    _newNodes.Add(new NewNode(raw, absolute)); // created at the end of the pass, or later (see FlowView.Pacing)
                    return;
                }

                host = CreateHost(raw.Id);
            }
        }
        else if (presence == VirtualizationRule.Presence.Absent)
        {
            RetireHost(raw.Id, host);
            return;
        }

        UpdateHost(host, raw, absolute, presence);
    }

    private NodeHost CreateHost(string id)
    {
        var host = new NodeHost(this);
        _hosts[id] = host;
        _nodeCanvas!.Children.Add(host);
        return host;
    }

    private void UpdateHost(NodeHost host, Node raw, Node absolute, VirtualizationRule.Presence presence)
    {
        var want = presence == VirtualizationRule.Presence.Shown && !raw.Hidden ? Visibility.Visible : Visibility.Collapsed;
        if (host.Visibility != want) host.Visibility = want;
        var elevated = _elevated?.Contains(raw.Id) == true;
        if (ReferenceEquals(host.Node, raw) && host.AbsolutePosition == absolute.Position && host.Elevated == elevated) return;
        host.SetNode(raw, absolute.Position, _tree.Depths.GetValueOrDefault(raw.Id), elevated);
    }

    /// <summary>
    ///     Virtualization (<see cref="OnlyRenderVisibleElements" />): only the nodes and edges close to the view have a
    ///     visual element. Called when the view or the mode changes. A node never measured outside the area is not created, so
    ///     not measured, as long as it does not get close.
    /// </summary>
    private void UpdateVirtualization()
    {
        if (_nodeCanvas == null || (!OnlyRenderVisibleElements && !_virtualized)) return;
        _virtualized = OnlyRenderVisibleElements;
        ComputeViewRects();
        _newNodes.Clear();
        foreach (var absolute in _nodeIndex.Values) SyncHost(RawNode(absolute.Id) ?? absolute, absolute);
        CreateNewHosts();
        // No node changed: we only create the edges that become close, and remove those that move away.
        RefreshEdges(_virtualized ? EmptySet : null);
    }

    private static readonly ISet<string> EmptySet = new HashSet<string>();

    private bool _useRaw;
    private HashSet<string>? _elevated; // ancestors of a selected node (ZIndexMode.Auto)

    private Node? RawNode(string id) => (_useRaw ? _rawIndex : _nodeIndex).GetValueOrDefault(id);

    /// <summary>Nodes in absolute coordinates (for MiniMap and external components).</summary>
    public IEnumerable<Node> AbsoluteNodes => _nodeIndex.Values.Where(n => !n.Hidden);

    /// <summary>Rectangle of a node for the virtualization of the edges: measured, otherwise assumed.</summary>
    internal Core.Rect? ViewRectOf(string id) => _nodeIndex.TryGetValue(id, out var n) ? n.Rect ?? Virtualization.AssumedRect(n) : null;

    #region Theme

    // Frozen, like the brushes of Light.xaml and Dark.xaml: a brush that is not frozen keeps a list of every element that uses
    // it, grown by a copy at each new user (a cost quadratic in the number of nodes), and can only be used on its own thread.
    private static readonly Dictionary<string, Brush> LightFallbacks = new()
    {
        ["Flow.Background"] = Brushes.White,
        ["Flow.Dots"] = Frozen(0xff, 0x91, 0x91, 0x9a),
        ["Flow.Edge"] = Frozen(0xff, 0xb1, 0xb1, 0xb7),
        ["Flow.EdgeSelected"] = Frozen(0xff, 0x55, 0x55, 0x55),
        ["Flow.NodeBackground"] = Brushes.White,
        ["Flow.NodeBorder"] = Frozen(0xff, 0x1a, 0x19, 0x2b),
        ["Flow.NodeBorderSelected"] = Frozen(0xff, 0x55, 0x55, 0x55),
        ["Flow.NodeText"] = Frozen(0xff, 0x22, 0x22, 0x22),
        ["Flow.MiniMapBackground"] = Brushes.White,
        ["Flow.MiniMapNode"] = Frozen(0xff, 0xe2, 0xe2, 0xe2),
        ["Flow.MiniMapNodeSelected"] = Frozen(0xff, 0xb1, 0xb1, 0xb7),
        ["Flow.GroupBackground"] = Frozen(0x14, 0xf0, 0xf0, 0xf0),
        ["Flow.MiniMapMask"] = Frozen(0x99, 0xf0, 0xf0, 0xf0)
    };

    private static Brush Frozen(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    /// <summary>Brush of the current theme (key <c>Flow.*</c>), falling back to the light theme.</summary>
    public Brush ThemeBrush(string key) =>
        TryFindResource(key) as Brush ?? LightFallbacks.GetValueOrDefault(key) ?? Brushes.Gray;

    private ResourceDictionary? _themeDictionary;

    private void ApplyColorMode()
    {
        var uri = new Uri(
            $"pack://application:,,,/Wpflow.Wpf;component/Themes/{(ColorMode == ColorMode.Dark ? "Dark" : "Light")}.xaml");
        // We only remove our dictionary: the Flow.* keys defined by the user in Resources keep priority.
        if (_themeDictionary != null) Resources.MergedDictionaries.Remove(_themeDictionary);
        _themeDictionary = new ResourceDictionary { Source = uri };
        Resources.MergedDictionaries.Add(_themeDictionary);

        ConfigureBackground();
        foreach (var host in _hosts.Values) host.RefreshTheme();
        foreach (var host in _retainedHosts.Elements) host.RefreshTheme();
        RefreshEdges(null);
        RaiseStateChanged();
    }

    // The XAML can replace FlowView.Resources after the constructor: the theme is then put back into the new dictionary.
    private void EnsureTheme()
    {
        if (_themeDictionary == null || !Resources.MergedDictionaries.Contains(_themeDictionary))
        {
            _themeDictionary = null;
            ApplyColorMode();
        }
    }

    protected override void OnInitialized(EventArgs e)
    {
        base.OnInitialized(e);
        EnsureTheme();
    }

    #endregion


    /// <summary>Changes with the nodes (content, positions, sizes), not with the viewport: lets MiniMap keep its drawing.</summary>
    internal int NodesVersion { get; private set; }

    internal void RaiseStateChanged() => StateChanged?.Invoke(this, EventArgs.Empty);

    /// <summary>Called by <see cref="NodeHost" /> after measuring: updates dimensions and handles.</summary>
    internal void OnNodeMeasured(NodeHost host, double width, double height)
    {
        if (host.Node is not { } node) return;
        _handleMap[node.Id] = host.Handles;
        ShowHandleLinks(host);
        _measured[node.Id] = (width, height);

        // Measurements are grouped: a single update for N nodes (otherwise a quadratic cost on loading).
        if (_flushQueued) return;
        _flushQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, FlushMeasures);
    }

    private void FlushMeasures()
    {
        _flushQueued = false;
        var measured = _measured.ToList();
        _measured.Clear();

        var changes = measured
            .Where(m => _nodeIndex.TryGetValue(m.Key, out var n) && (n.Width != m.Value.W || n.Height != m.Value.H))
            .Select(NodeChange (m) => new NodeDimensionsChange(m.Key, m.Value.W, m.Value.H))
            .ToArray();

        if (changes.Length > 0) ApplyNodeChanges(changes);
        else RefreshEdges(measured.Select(m => m.Key).ToHashSet());

        TryFitOnInit();
        UpdateNodesInitialized();
        RaiseInitializedIfReady();
    }

    private void TryFitOnInit()
    {
        // A node that announces its size (InitialWidth/InitialHeight) is fitted without being measured: with virtualization, the
        // nodes far from the first view are never created, and so never measured.
        if (!_fitPending || ActualWidth <= 0 || Nodes.Count == 0
            || Nodes.Any(n => !n.Hidden && n.Rect is null && (n.InitialWidth is null || n.InitialHeight is null))) return;
        _fitPending = false;
        var options = FitViewOptions;
        if (ViewFitting.Compute(_nodeIndex.Values.Select(Virtualization.WithInitialSize), ActualWidth, ActualHeight, MinZoom, MaxZoom, FitViewPadding, options) is { } viewport)
            SetViewport(viewport, options?.Duration ?? TimeSpan.Zero);
    }

    /// <summary>Ends of an edge (attachment point and side of the handle); the resolution is shared with Blazor (<see cref="EdgeEndpoints" />).</summary>
    internal (XYPosition Source, Position SourcePos, XYPosition Target, Position TargetPos)? GetEdgeEnds(Edge edge)
    {
        if (edge.Hidden) return null;
        if (EdgeEndpoints.Resolve(edge, NodeLookup, HandleLookup, Position.Right, Position.Left) is { } e)
            return (e.Source, e.SourcePosition, e.Target, e.TargetPosition);
        if (Nodes.Count > 0 && EdgeEndpoints.MissingNode(edge, NodeLookup) is { } missing)
            ReportError("node:" + edge.Id, "edge-node-missing", $"Edge {edge.Id}: node {missing} not found.");
        return null;
    }

    #endregion

    #region Changes

    /// <summary>
    ///     Injects node changes, as a gesture would: <see cref="NodeChangesRequested" /> is raised, then they are
    ///     applied (and reported into the ViewModels) if <see cref="AutoApplyChanges" /> is true. Adds nothing to the history.
    /// </summary>
    public void ApplyNodeChanges(IReadOnlyList<NodeChange> changes)
    {
        if (changes.Count == 0) return;
        var args = new NodeChangesEventArgs(changes);
        NodeChangesRequested?.Invoke(this, args);
        changes = args.Changes; // a handler may have replaced the changes (middleware)
        if (Debug) System.Diagnostics.Trace.WriteLine(ViewLogic.DescribeChanges(changes, "node"));
        if (!AutoApplyChanges || changes.Count == 0) return;
        Nodes = Changes.Apply(changes, Nodes);
        _nodeSource?.WriteBack(changes); // a ViewModel that adjusts or refuses a value is read back
        if (AnnounceSelection)
            for (var i = 0; i < changes.Count; i++) // a loop and not LINQ: every step of a drag comes through here
                if (changes[i] is NodeSelectChange { Selected: true } c && Nodes.FindById(c.Id) is { } picked)
                    Announce(SelectionOps.AnnounceNode(picked, NodeAriaLabelProvider));
    }

    /// <summary>Like <see cref="ApplyNodeChanges" />, for the edges.</summary>
    public void ApplyEdgeChanges(IReadOnlyList<EdgeChange> changes)
    {
        if (changes.Count == 0) return;
        var args = new EdgeChangesEventArgs(changes);
        EdgeChangesRequested?.Invoke(this, args);
        changes = args.Changes; // a handler may have replaced the changes (middleware)
        if (Debug) System.Diagnostics.Trace.WriteLine(ViewLogic.DescribeChanges(changes, "edge"));
        if (!AutoApplyChanges || changes.Count == 0) return;
        Edges = Changes.Apply(changes, Edges);
        _edgeSource?.WriteBack(changes);
        if (AnnounceSelection)
            for (var i = 0; i < changes.Count; i++)
                if (changes[i] is EdgeSelectChange { Selected: true } c)
                    Announce(SelectionOps.AnnounceEdge(Edges.FindById(c.Id)!, EdgeAriaLabelProvider));
    }

    private void Select(IEnumerable<string> nodeIds, IEnumerable<string> edgeIds, bool additive)
    {
        // ElementsSelectable false: we can only deselect.
        var (nodeChanges, edgeChanges) = SelectionOps.Select(Nodes, Edges, nodeIds, edgeIds, additive, ElementsSelectable);
        ApplyNodeChanges(nodeChanges);
        ApplyEdgeChanges(edgeChanges);
    }

    /// <summary>
    ///     Applies the movement constraints to a position <b>relative to the parent</b>: <c>extent: parent</c>
    ///     then <see cref="NodeExtent" /> (evaluated in absolute coordinates).
    /// </summary>
    private XYPosition ConstrainPosition(string id, XYPosition relative)
    {
        if (RawNode(id) is not { } node) return relative;
        var parent = node.ParentId != null ? _nodeIndex.GetValueOrDefault(node.ParentId) : null;
        return NodeConstraints.Constrain(node, relative, parent, NodeExtent, NodeOrigin);
    }

    /// <summary>Selected draggable nodes; a child whose ancestor is also selected already follows its parent.</summary>
    private Dictionary<string, XYPosition> CollectDragStart(string? pressedId = null, bool additive = false)
    {
        var start = DragSelection.CollectStart(Nodes, NodesDraggable, ElementsSelectable, SelectNodesOnDrag, pressedId, additive);
        // A dragged grouping node (GroupNode) carries the nodes that lie inside it.
        DragSelection.AddGroupContents(start, Nodes, id => _nodeIndex.TryGetValue(id, out var n) ? n : null,
            id => _hosts.TryGetValue(id, out var host) && host.Grouping is { MovesContent: true });
        return start;
    }

    internal void DeleteSelection()
    {
        if (IsLocked) return;
        var nodeIds = Nodes.SelectedIds();
        var edgeIds = Edges.SelectedIds();
        if (BeforeDeleteAsync != null) _ = DeleteElementsAsync(nodeIds, edgeIds); // the deletion follows the response of the asynchronous control
        else DeleteElements(nodeIds, edgeIds);
    }

    #endregion

    #region Visual tree helpers

    private static DependencyObject? ParentOf(DependencyObject d) =>
        d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);

    internal static T? FindAncestor<T>(DependencyObject? d) where T : DependencyObject
    {
        for (; d != null; d = ParentOf(d))
            if (d is T t) return t;
        return null;
    }

    /// <summary>A single walk up to the root: the handle (the closest one) and the node or edge that contains it.</summary>
    private static (NodeHost? Host, Handle? Handle, string? EdgeId) HitTarget(DependencyObject? d)
    {
        Handle? handle = null;
        for (; d != null; d = ParentOf(d))
        {
            handle ??= d as Handle;
            if (d is NodeHost host) return (host, handle, null);
            if (d is IEdgePart edge) return (null, handle, edge.EdgeId);
        }

        return (null, handle, null);
    }

    internal static IEnumerable<T> FindDescendants<T>(DependencyObject root) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t) yield return t;
            foreach (var d in FindDescendants<T>(child)) yield return d;
        }
    }

    #endregion
}
