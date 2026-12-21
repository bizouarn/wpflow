using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Wpflow.Core;

namespace Wpflow.Wpf;

/// <summary>Visual state of a <see cref="Handle" /> while a wire is being dragged.</summary>
public enum HandleConnectionStatus
{
    None,

    /// <summary>The wire starts from this handle.</summary>
    Origin,

    /// <summary>The wire, released here, would create a valid connection.</summary>
    Valid,

    /// <summary>The wire is near this handle but the connection would be refused.</summary>
    Invalid,

    /// <summary>The wire is near this handle and the asynchronous validation (<see cref="FlowView.IsValidConnectionAsync" />) has not answered yet.</summary>
    Pending
}

/// <summary>Stacking of the nodes (<c>zIndexMode</c>).</summary>
/// <summary>Mouse buttons (combinable) that move the view (<c>panOnDrag</c> accepts a list of buttons).</summary>
[Flags]
public enum FlowMouseButtons
{
    None = 0,
    Left = 1,
    Middle = 2,
    Right = 4
}

public sealed class ViewportMoveEventArgs(Viewport viewport) : EventArgs
{
    public Viewport Viewport { get; } = viewport;
}

/// <summary>Node movement: <see cref="FlowView.NodeDragStarted" />, <see cref="FlowView.NodeDragging" />, <see cref="FlowView.NodeDragStopped" />.</summary>
public sealed class NodeDragEventArgs(IReadOnlyList<string> nodeIds, IReadOnlyList<object> elements, XYPosition position) : EventArgs
{
    public IReadOnlyList<string> NodeIds { get; } = nodeIds;

    /// <summary>The ViewModels (with a source) or the <see cref="Node" />s.</summary>
    public IReadOnlyList<object> Elements { get; } = elements;

    /// <summary>Mouse position in flow coordinates.</summary>
    public XYPosition Position { get; } = position;
}

/// <summary>Imminent deletion (<c>onBeforeDelete</c>): setting <see cref="Cancel" /> to true cancels it.</summary>
public sealed class BeforeDeleteEventArgs(IReadOnlyList<Node> nodes, IReadOnlyList<Edge> edges) : EventArgs
{
    public IReadOnlyList<Node> Nodes { get; } = nodes;
    public IReadOnlyList<Edge> Edges { get; } = edges;
    public bool Cancel { get; set; }
}

public sealed class FlowErrorEventArgs(string code, string message) : EventArgs
{
    /// <summary>Stable codes: <c>edge-node-missing</c>, <c>edge-handle-missing</c>.</summary>
    public string Code { get; } = code;

    public string Message { get; } = message;
}

public sealed class ReconnectEventArgs(Edge oldEdge, Connection connection) : EventArgs
{
    public Edge OldEdge { get; } = oldEdge;
    public Connection Connection { get; } = connection;
}

/// <summary>Edge reconnection finished (<c>onReconnectEnd</c>): <see cref="Connection" /> is <c>null</c> if the end was released without a new connection.</summary>
public sealed class ReconnectEndEventArgs(Edge edge, Connection? connection, XYPosition position) : EventArgs
{
    public Edge Edge { get; } = edge;
    public Connection? Connection { get; } = connection;
    public XYPosition Position { get; } = position;
    public bool Succeeded => Connection != null;
}

/// <summary>Rectangle selection: start and end.</summary>
public sealed class SelectionBoxEventArgs(Core.Rect area) : EventArgs
{
    /// <summary>Area in flow coordinates.</summary>
    public Core.Rect Area { get; } = area;
}

/// <summary>State of the connection in progress (<c>useConnection</c>), readable through <see cref="FlowView.ConnectionState" />.</summary>
public sealed record FlowConnectionState(string FromNodeId, string? FromHandleId, HandleType FromHandleType,
    Position FromPosition, XYPosition From, XYPosition To, string? ToNodeId, string? ToHandleId, bool? IsValid,
    bool IsReconnection);

/// <summary>
///     Context of a connection preview rendered by <see cref="FlowView.ConnectionLineTemplate" />: it is the <c>DataContext</c>
///     of the template (equivalent of the props of <c>connectionLineComponent</c>).
/// </summary>
public sealed record ConnectionLineContext(Geometry Geometry, string PathData, Point From, Point To, Position FromSide,
    Position ToSide, bool? IsValid, FlowConnectionState State);

public partial class FlowView
{
    #region Interaction options (P2)

    public static readonly DependencyProperty NodesFocusableProperty = DependencyProperty.Register(
        nameof(NodesFocusable), typeof(bool), typeof(FlowView), new PropertyMetadata(true));

    public static readonly DependencyProperty EdgesFocusableProperty = DependencyProperty.Register(
        nameof(EdgesFocusable), typeof(bool), typeof(FlowView), new PropertyMetadata(true));

    /// <summary>Disables keyboard navigation (Tab, arrows).</summary>
    public static readonly DependencyProperty DisableKeyboardA11yProperty = DependencyProperty.Register(
        nameof(DisableKeyboardA11y), typeof(bool), typeof(FlowView), new PropertyMetadata(false));

    /// <summary>Scrolls the view to show a node reached with the keyboard (<c>autoPanOnNodeFocus</c>).</summary>
    public static readonly DependencyProperty AutoPanOnNodeFocusProperty = DependencyProperty.Register(
        nameof(AutoPanOnNodeFocus), typeof(bool), typeof(FlowView), new PropertyMetadata(true));

    /// <summary>Keys that delete the selection; empty = keyboard deletion disabled (see also <see cref="DeleteKeyEnabled" />).</summary>
    public static readonly DependencyProperty DeleteKeysProperty = DependencyProperty.Register(
        nameof(DeleteKeys), typeof(IReadOnlyList<Key>), typeof(FlowView),
        new PropertyMetadata(new[] { Key.Delete, Key.Back }));

    /// <summary>Modifier that starts a rectangle selection (<c>selectionKeyCode</c>).</summary>
    public static readonly DependencyProperty SelectionKeyProperty = DependencyProperty.Register(
        nameof(SelectionKey), typeof(ModifierKeys), typeof(FlowView), new PropertyMetadata(ModifierKeys.Shift));

    /// <summary>Modifier that adds to the selection (<c>multiSelectionKeyCode</c>).</summary>
    public static readonly DependencyProperty MultiSelectionKeyProperty = DependencyProperty.Register(
        nameof(MultiSelectionKey), typeof(ModifierKeys), typeof(FlowView), new PropertyMetadata(ModifierKeys.Control));

    /// <summary>Key held to move the view even above a node (<c>panActivationKeyCode</c>).</summary>
    public static readonly DependencyProperty PanActivationKeyProperty = DependencyProperty.Register(
        nameof(PanActivationKey), typeof(Key), typeof(FlowView), new PropertyMetadata(Key.Space));

    /// <summary>Modifier that forces zooming with the wheel when <see cref="PanOnScroll" /> is active (<c>zoomActivationKeyCode</c>).</summary>
    public static readonly DependencyProperty ZoomActivationKeyProperty = DependencyProperty.Register(
        nameof(ZoomActivationKey), typeof(ModifierKeys), typeof(FlowView), new PropertyMetadata(ModifierKeys.Control));

    /// <summary>Dragging on the background draws the selection rectangle instead of moving the view (<c>selectionOnDrag</c>).</summary>
    public static readonly DependencyProperty SelectionOnDragProperty = DependencyProperty.Register(
        nameof(SelectionOnDrag), typeof(bool), typeof(FlowView), new PropertyMetadata(false));

    public static readonly DependencyProperty SelectionModeProperty = DependencyProperty.Register(
        nameof(SelectionMode), typeof(FlowSelectionMode), typeof(FlowView), new PropertyMetadata(FlowSelectionMode.Partial));

    /// <summary>Pressing a node selects it (<c>selectNodesOnDrag</c>); false: it moves without being selected.</summary>
    public static readonly DependencyProperty SelectNodesOnDragProperty = DependencyProperty.Register(
        nameof(SelectNodesOnDrag), typeof(bool), typeof(FlowView), new PropertyMetadata(true));

    /// <summary>Dragging on the background moves the view (<c>panOnDrag</c>).</summary>
    public static readonly DependencyProperty PanOnDragProperty = DependencyProperty.Register(
        nameof(PanOnDrag), typeof(bool), typeof(FlowView), new PropertyMetadata(true));

    /// <summary>The wheel moves the view instead of zooming (<c>panOnScroll</c>).</summary>
    public static readonly DependencyProperty PanOnScrollProperty = DependencyProperty.Register(
        nameof(PanOnScroll), typeof(bool), typeof(FlowView), new PropertyMetadata(false));

    public static readonly DependencyProperty PanOnScrollSpeedProperty = DependencyProperty.Register(
        nameof(PanOnScrollSpeed), typeof(double), typeof(FlowView), new PropertyMetadata(0.5));

    public static readonly DependencyProperty PanOnScrollModeProperty = DependencyProperty.Register(
        nameof(PanOnScrollMode), typeof(PanOnScrollMode), typeof(FlowView), new PropertyMetadata(PanOnScrollMode.Free));

    public static readonly DependencyProperty ZoomOnScrollProperty = DependencyProperty.Register(
        nameof(ZoomOnScroll), typeof(bool), typeof(FlowView), new PropertyMetadata(true));

    public static readonly DependencyProperty ZoomOnPinchProperty = DependencyProperty.Register(
        nameof(ZoomOnPinch), typeof(bool), typeof(FlowView), new PropertyMetadata(true));

    public static readonly DependencyProperty ZoomOnDoubleClickProperty = DependencyProperty.Register(
        nameof(ZoomOnDoubleClick), typeof(bool), typeof(FlowView), new PropertyMetadata(true));

    /// <summary>
    ///     The table of the gestures that are not settings of their own (<see cref="FlowGestureMap" />, like <c>EditorGestures.Mappings</c>
    ///     of Nodify): cutting edges, disconnecting a handle, splitting an edge. As text in XAML:
    ///     <c>Gestures="CutEdges=Ctrl+Alt+Click; SplitEdge=DoubleClick"</c>. Default <see cref="FlowGestureMap.Default" />; <c>null</c> turns them all off.
    /// </summary>
    public static readonly DependencyProperty GesturesProperty = DependencyProperty.Register(
        nameof(Gestures), typeof(FlowGestureMap), typeof(FlowView), new PropertyMetadata(FlowGestureMap.Default));

    /// <summary>Distance (pixels) to cross before a node follows the mouse (<c>nodeDragThreshold</c>).</summary>
    public static readonly DependencyProperty NodeDragThresholdProperty = DependencyProperty.Register(
        nameof(NodeDragThreshold), typeof(double), typeof(FlowView), new PropertyMetadata(1.0));

    /// <summary>Distance before the preview of a connection follows the mouse (<c>connectionDragThreshold</c>).</summary>
    public static readonly DependencyProperty ConnectionDragThresholdProperty = DependencyProperty.Register(
        nameof(ConnectionDragThreshold), typeof(double), typeof(FlowView), new PropertyMetadata(1.0));

    /// <summary>Distance before the view follows the mouse (<c>paneDragThreshold</c>).</summary>
    public static readonly DependencyProperty PaneDragThresholdProperty = DependencyProperty.Register(
        nameof(PaneDragThreshold), typeof(double), typeof(FlowView), new PropertyMetadata(1.0));

    /// <summary>Origin of the nodes (<c>nodeOrigin</c>): (0,0) = top-left corner, (0.5,0.5) = center. Overridden by <see cref="Node.Origin" />.</summary>
    public static readonly DependencyProperty NodeOriginProperty = DependencyProperty.Register(
        nameof(NodeOrigin), typeof(XYPosition), typeof(FlowView), new PropertyMetadata(XYPosition.Zero, (d, _) =>
        {
            var f = (FlowView)d;
            f.OnNodesChanged();
        }));

    /// <summary>Buttons that move the view when <see cref="PanOnDrag" /> is true; the right button pans without opening the context menu.</summary>
    public static readonly DependencyProperty PanOnDragButtonsProperty = DependencyProperty.Register(
        nameof(PanOnDragButtons), typeof(FlowMouseButtons), typeof(FlowView),
        new PropertyMetadata(FlowMouseButtons.Left | FlowMouseButtons.Middle));

    /// <summary>The wheel is consumed by the view (<c>preventScrolling</c>); false: it bubbles up to the parent (a <c>ScrollViewer</c>…).</summary>
    public static readonly DependencyProperty PreventScrollingProperty = DependencyProperty.Register(
        nameof(PreventScrolling), typeof(bool), typeof(FlowView), new PropertyMetadata(true));

    /// <summary>UI Automation name of the edges without <see cref="Edge.AriaLabel" />.</summary>
    public static readonly DependencyProperty EdgeAriaLabelProviderProperty = DependencyProperty.Register(
        nameof(EdgeAriaLabelProvider), typeof(Func<Edge, string?>), typeof(FlowView),
        new PropertyMetadata(null, (d, _) => ((FlowView)d).RefreshEdges(null)));

    /// <summary>Announces to screen readers the selection of a node or an edge (UI Automation notification).</summary>
    public static readonly DependencyProperty AnnounceSelectionProperty = DependencyProperty.Register(
        nameof(AnnounceSelection), typeof(bool), typeof(FlowView), new PropertyMetadata(true));

    public FlowMouseButtons PanOnDragButtons
    {
        get => (FlowMouseButtons)GetValue(PanOnDragButtonsProperty);
        set => SetValue(PanOnDragButtonsProperty, value);
    }

    public bool PreventScrolling
    {
        get => (bool)GetValue(PreventScrollingProperty);
        set => SetValue(PreventScrollingProperty, value);
    }

    public Func<Edge, string?>? EdgeAriaLabelProvider
    {
        get => (Func<Edge, string?>?)GetValue(EdgeAriaLabelProviderProperty);
        set => SetValue(EdgeAriaLabelProviderProperty, value);
    }

    public bool AnnounceSelection
    {
        get => (bool)GetValue(AnnounceSelectionProperty);
        set => SetValue(AnnounceSelectionProperty, value);
    }

    private bool CanPanWith(FlowMouseButtons button) => PanOnDrag && PanOnDragButtons.HasFlag(button);

    /// <summary>Writes the applied changes to the trace (<c>System.Diagnostics.Trace</c>): equivalent of <c>debug</c>.</summary>
    public static readonly DependencyProperty DebugProperty = DependencyProperty.Register(
        nameof(Debug), typeof(bool), typeof(FlowView), new PropertyMetadata(false));

    public bool Debug
    {
        get => (bool)GetValue(DebugProperty);
        set => SetValue(DebugProperty, value);
    }

    public static readonly DependencyProperty ZIndexModeProperty = DependencyProperty.Register(
        nameof(ZIndexMode), typeof(FlowZIndexMode), typeof(FlowView), new PropertyMetadata(FlowZIndexMode.Basic, (d, _) =>
            ((FlowView)d).OnNodesChanged()));

    public FlowZIndexMode ZIndexMode
    {
        get => (FlowZIndexMode)GetValue(ZIndexModeProperty);
        set => SetValue(ZIndexModeProperty, value);
    }

    /// <summary>A selected node comes to the foreground (<c>elevateNodesOnSelect</c>).</summary>
    public static readonly DependencyProperty ElevateNodesOnSelectProperty = DependencyProperty.Register(
        nameof(ElevateNodesOnSelect), typeof(bool), typeof(FlowView), new PropertyMetadata(true, (d, _) =>
            ((FlowView)d).OnNodesChanged()));

    /// <summary>A selected edge comes in front of the others (<c>elevateEdgesOnSelect</c>).</summary>
    public static readonly DependencyProperty ElevateEdgesOnSelectProperty = DependencyProperty.Register(
        nameof(ElevateEdgesOnSelect), typeof(bool), typeof(FlowView), new PropertyMetadata(false, (d, _) =>
            ((FlowView)d).RefreshEdges(null)));

    /// <summary>Connect with two clicks: a click on a handle, then a click on another one (<c>connectOnClick</c>).</summary>
    public static readonly DependencyProperty ConnectOnClickProperty = DependencyProperty.Register(
        nameof(ConnectOnClick), typeof(bool), typeof(FlowView), new PropertyMetadata(true));

    public static readonly DependencyProperty ConnectionLineTypeProperty = DependencyProperty.Register(
        nameof(ConnectionLineType), typeof(ConnectionLineType), typeof(FlowView), new PropertyMetadata(ConnectionLineType.Bezier));

    /// <summary>Free rendering of the connection preview; <c>DataContext</c> = <see cref="ConnectionLineContext" /> (<c>connectionLineComponent</c>).</summary>
    public static readonly DependencyProperty ConnectionLineTemplateProperty = DependencyProperty.Register(
        nameof(ConnectionLineTemplate), typeof(DataTemplate), typeof(FlowView), new PropertyMetadata(null));

    /// <summary>Range (in screen pixels) within which the end of an edge is caught to reconnect it (<c>reconnectRadius</c>).</summary>
    public static readonly DependencyProperty ReconnectRadiusProperty = DependencyProperty.Register(
        nameof(ReconnectRadius), typeof(double), typeof(FlowView), new PropertyMetadata(24.0));

    /// <summary>
    ///     Default values of the edges created by a connection (<c>defaultEdgeOptions</c>): <c>Type</c>, <c>Animated</c>,
    ///     markers, style… (<c>Id</c>, <c>Source</c>, <c>Target</c> and handles are ignored).
    /// </summary>
    public static readonly DependencyProperty DefaultEdgeOptionsProperty = DependencyProperty.Register(
        nameof(DefaultEdgeOptions), typeof(Edge), typeof(FlowView), new PropertyMetadata(null));

    /// <summary>Default color of the edge markers; <c>null</c> = color of the stroke (<c>defaultMarkerColor</c>).</summary>
    public static readonly DependencyProperty DefaultMarkerColorProperty = DependencyProperty.Register(
        nameof(DefaultMarkerColor), typeof(Brush), typeof(FlowView), new PropertyMetadata(null, (d, _) =>
            ((FlowView)d).RefreshEdges(null)));

    /// <summary>Options used by <see cref="FitViewOnInit" /> and the fit button of <see cref="FlowControls" />.</summary>
    public static readonly DependencyProperty FitViewOptionsProperty = DependencyProperty.Register(
        nameof(FitViewOptions), typeof(FitViewOptions), typeof(FlowView), new PropertyMetadata(null));

    private static readonly DependencyPropertyKey NodesInitializedPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(NodesInitialized), typeof(bool), typeof(FlowView), new PropertyMetadata(false));

    /// <summary>True when all the visible nodes have been measured (<c>useNodesInitialized</c>).</summary>
    public static readonly DependencyProperty NodesInitializedProperty = NodesInitializedPropertyKey.DependencyProperty;

    private static readonly DependencyPropertyKey ConnectionStatePropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(ConnectionState), typeof(FlowConnectionState), typeof(FlowView), new PropertyMetadata(null));

    /// <summary>Connection in progress (<c>useConnection</c>); <c>null</c> outside a connection gesture.</summary>
    public static readonly DependencyProperty ConnectionStateProperty = ConnectionStatePropertyKey.DependencyProperty;

    public bool NodesFocusable
    {
        get => (bool)GetValue(NodesFocusableProperty);
        set => SetValue(NodesFocusableProperty, value);
    }

    public bool EdgesFocusable
    {
        get => (bool)GetValue(EdgesFocusableProperty);
        set => SetValue(EdgesFocusableProperty, value);
    }

    public bool DisableKeyboardA11y
    {
        get => (bool)GetValue(DisableKeyboardA11yProperty);
        set => SetValue(DisableKeyboardA11yProperty, value);
    }

    public bool AutoPanOnNodeFocus
    {
        get => (bool)GetValue(AutoPanOnNodeFocusProperty);
        set => SetValue(AutoPanOnNodeFocusProperty, value);
    }

    public IReadOnlyList<Key> DeleteKeys
    {
        get => (IReadOnlyList<Key>)GetValue(DeleteKeysProperty);
        set => SetValue(DeleteKeysProperty, value);
    }

    public ModifierKeys SelectionKey
    {
        get => (ModifierKeys)GetValue(SelectionKeyProperty);
        set => SetValue(SelectionKeyProperty, value);
    }

    public ModifierKeys MultiSelectionKey
    {
        get => (ModifierKeys)GetValue(MultiSelectionKeyProperty);
        set => SetValue(MultiSelectionKeyProperty, value);
    }

    public Key PanActivationKey
    {
        get => (Key)GetValue(PanActivationKeyProperty);
        set => SetValue(PanActivationKeyProperty, value);
    }

    public ModifierKeys ZoomActivationKey
    {
        get => (ModifierKeys)GetValue(ZoomActivationKeyProperty);
        set => SetValue(ZoomActivationKeyProperty, value);
    }

    public bool SelectionOnDrag
    {
        get => (bool)GetValue(SelectionOnDragProperty);
        set => SetValue(SelectionOnDragProperty, value);
    }

    public FlowSelectionMode SelectionMode
    {
        get => (FlowSelectionMode)GetValue(SelectionModeProperty);
        set => SetValue(SelectionModeProperty, value);
    }

    public bool SelectNodesOnDrag
    {
        get => (bool)GetValue(SelectNodesOnDragProperty);
        set => SetValue(SelectNodesOnDragProperty, value);
    }

    public bool PanOnDrag
    {
        get => (bool)GetValue(PanOnDragProperty);
        set => SetValue(PanOnDragProperty, value);
    }

    public bool PanOnScroll
    {
        get => (bool)GetValue(PanOnScrollProperty);
        set => SetValue(PanOnScrollProperty, value);
    }

    public double PanOnScrollSpeed
    {
        get => (double)GetValue(PanOnScrollSpeedProperty);
        set => SetValue(PanOnScrollSpeedProperty, value);
    }

    public PanOnScrollMode PanOnScrollMode
    {
        get => (PanOnScrollMode)GetValue(PanOnScrollModeProperty);
        set => SetValue(PanOnScrollModeProperty, value);
    }

    public bool ZoomOnScroll
    {
        get => (bool)GetValue(ZoomOnScrollProperty);
        set => SetValue(ZoomOnScrollProperty, value);
    }

    public bool ZoomOnPinch
    {
        get => (bool)GetValue(ZoomOnPinchProperty);
        set => SetValue(ZoomOnPinchProperty, value);
    }

    public bool ZoomOnDoubleClick
    {
        get => (bool)GetValue(ZoomOnDoubleClickProperty);
        set => SetValue(ZoomOnDoubleClickProperty, value);
    }

    public FlowGestureMap? Gestures
    {
        get => (FlowGestureMap?)GetValue(GesturesProperty);
        set => SetValue(GesturesProperty, value);
    }

    public double NodeDragThreshold
    {
        get => (double)GetValue(NodeDragThresholdProperty);
        set => SetValue(NodeDragThresholdProperty, value);
    }

    public double ConnectionDragThreshold
    {
        get => (double)GetValue(ConnectionDragThresholdProperty);
        set => SetValue(ConnectionDragThresholdProperty, value);
    }

    public double PaneDragThreshold
    {
        get => (double)GetValue(PaneDragThresholdProperty);
        set => SetValue(PaneDragThresholdProperty, value);
    }

    public XYPosition NodeOrigin
    {
        get => (XYPosition)GetValue(NodeOriginProperty);
        set => SetValue(NodeOriginProperty, value);
    }

    public bool ElevateNodesOnSelect
    {
        get => (bool)GetValue(ElevateNodesOnSelectProperty);
        set => SetValue(ElevateNodesOnSelectProperty, value);
    }

    public bool ElevateEdgesOnSelect
    {
        get => (bool)GetValue(ElevateEdgesOnSelectProperty);
        set => SetValue(ElevateEdgesOnSelectProperty, value);
    }

    public bool ConnectOnClick
    {
        get => (bool)GetValue(ConnectOnClickProperty);
        set => SetValue(ConnectOnClickProperty, value);
    }

    public ConnectionLineType ConnectionLineType
    {
        get => (ConnectionLineType)GetValue(ConnectionLineTypeProperty);
        set => SetValue(ConnectionLineTypeProperty, value);
    }

    public DataTemplate? ConnectionLineTemplate
    {
        get => (DataTemplate?)GetValue(ConnectionLineTemplateProperty);
        set => SetValue(ConnectionLineTemplateProperty, value);
    }

    public double ReconnectRadius
    {
        get => (double)GetValue(ReconnectRadiusProperty);
        set => SetValue(ReconnectRadiusProperty, value);
    }

    public Edge? DefaultEdgeOptions
    {
        get => (Edge?)GetValue(DefaultEdgeOptionsProperty);
        set => SetValue(DefaultEdgeOptionsProperty, value);
    }

    public Brush? DefaultMarkerColor
    {
        get => (Brush?)GetValue(DefaultMarkerColorProperty);
        set => SetValue(DefaultMarkerColorProperty, value);
    }

    public FitViewOptions? FitViewOptions
    {
        get => (FitViewOptions?)GetValue(FitViewOptionsProperty);
        set => SetValue(FitViewOptionsProperty, value);
    }

    public bool NodesInitialized => (bool)GetValue(NodesInitializedProperty);

    public FlowConnectionState? ConnectionState => (FlowConnectionState?)GetValue(ConnectionStateProperty);

    internal void SetNodesInitialized(bool value)
    {
        if (NodesInitialized == value) return;
        SetValue(NodesInitializedPropertyKey, value);
        if (value) RaiseNodesReadyOnce();
    }

    internal void SetConnectionState(FlowConnectionState? state) => SetValue(ConnectionStatePropertyKey, state);

    #endregion

    #region Interaction markers (noDrag / noPan / noWheel)

    /// <summary>A marked element (or its descendants) does not start moving the node (<c>noDragClassName</c>).</summary>
    public static readonly DependencyProperty NoDragProperty = DependencyProperty.RegisterAttached(
        "NoDrag", typeof(bool), typeof(FlowView), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits));

    /// <summary>A marked element does not start moving the view (<c>noPanClassName</c>).</summary>
    public static readonly DependencyProperty NoPanProperty = DependencyProperty.RegisterAttached(
        "NoPan", typeof(bool), typeof(FlowView), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits));

    /// <summary>A marked element receives the wheel without the view zooming (<c>noWheelClassName</c>).</summary>
    public static readonly DependencyProperty NoWheelProperty = DependencyProperty.RegisterAttached(
        "NoWheel", typeof(bool), typeof(FlowView), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits));

    public static bool GetNoDrag(DependencyObject d) => (bool)d.GetValue(NoDragProperty);
    public static void SetNoDrag(DependencyObject d, bool value) => d.SetValue(NoDragProperty, value);
    public static bool GetNoPan(DependencyObject d) => (bool)d.GetValue(NoPanProperty);
    public static void SetNoPan(DependencyObject d, bool value) => d.SetValue(NoPanProperty, value);
    public static bool GetNoWheel(DependencyObject d) => (bool)d.GetValue(NoWheelProperty);
    public static void SetNoWheel(DependencyObject d, bool value) => d.SetValue(NoWheelProperty, value);

    #endregion

    #region Events (P2)

    /// <summary>The view is ready: size known and first render done (<c>onInit</c>).</summary>
    public event EventHandler? FlowInitialized;

    /// <summary>Anomaly in the data (edge to a missing node…) (<c>onError</c>).</summary>
    public event EventHandler<FlowErrorEventArgs>? ErrorOccurred;

    /// <summary>Imminent deletion; can be cancelled (<c>onBeforeDelete</c>).</summary>
    public event EventHandler<BeforeDeleteEventArgs>? BeforeDelete;

    public event EventHandler<ElementEventArgs>? NodeClick;
    public event EventHandler<ElementEventArgs>? EdgeClick;
    public event EventHandler<ElementEventArgs>? PaneClick;

    public event EventHandler<ElementEventArgs>? NodeMouseEnter;
    public event EventHandler<ElementEventArgs>? NodeMouseMove;
    public event EventHandler<ElementEventArgs>? NodeMouseLeave;
    public event EventHandler<ElementEventArgs>? EdgeMouseEnter;
    public event EventHandler<ElementEventArgs>? EdgeMouseMove;
    public event EventHandler<ElementEventArgs>? EdgeMouseLeave;
    public event EventHandler<ElementEventArgs>? PaneMouseEnter;
    public event EventHandler<ElementEventArgs>? PaneMouseMove;
    public event EventHandler<ElementEventArgs>? PaneMouseLeave;

    /// <summary>Right click on the selection (several nodes selected).</summary>
    public event EventHandler<ElementEventArgs>? SelectionContextMenuRequested;

    public event EventHandler<NodeDragEventArgs>? NodeDragStarted;
    public event EventHandler<NodeDragEventArgs>? NodeDragging;
    public event EventHandler<NodeDragEventArgs>? NodeDragStopped;

    /// <summary>Movement of <b>several</b> nodes at once (<c>onSelectionDragStart</c>, <c>onSelectionDrag</c>, <c>onSelectionDragStop</c>).</summary>
    public event EventHandler<NodeDragEventArgs>? SelectionDragStarted;

    public event EventHandler<NodeDragEventArgs>? SelectionDragging;
    public event EventHandler<NodeDragEventArgs>? SelectionDragStopped;

    public event EventHandler<SelectionBoxEventArgs>? SelectionStarted;
    public event EventHandler<SelectionBoxEventArgs>? SelectionEnded;

    /// <summary>An end of an edge was moved to another handle.</summary>
    public event EventHandler<ReconnectEventArgs>? EdgeReconnected;

    /// <summary>The end of an edge is caught to reconnect it (<c>onReconnectStart</c>).</summary>
    public event EventHandler<ElementEventArgs>? ReconnectStarted;

    /// <summary>The end is released, with or without a new connection (<c>onReconnectEnd</c>).</summary>
    public event EventHandler<ReconnectEndEventArgs>? ReconnectEnded;

    public event EventHandler<ConnectStartEventArgs>? ClickConnectStarted;
    public event EventHandler<ConnectEndEventArgs>? ClickConnectEnded;

    /// <summary>A gesture (drag, wheel, transition) starts moving the view.</summary>
    public event EventHandler<ViewportMoveEventArgs>? ViewportMoveStarted;

    /// <summary>The view moved, whatever the cause.</summary>
    public event EventHandler<ViewportMoveEventArgs>? ViewportMoved;

    public event EventHandler<ViewportMoveEventArgs>? ViewportMoveEnded;

    /// <summary>Wheel turned over the background (<c>onPaneScroll</c>).</summary>
    public event EventHandler<MouseWheelEventArgs>? PaneScroll;

    #endregion
}
