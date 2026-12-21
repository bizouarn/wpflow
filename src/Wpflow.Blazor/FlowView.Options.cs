using Microsoft.AspNetCore.Components;

namespace Wpflow.Blazor;

/// <summary>Options and events of <see cref="FlowView" /> (the names follow React Flow and the WPF version).</summary>
public partial class FlowView
{
    // ---------- Viewport and view ----------

    [Parameter] public double MinZoom { get; set; } = 0.5;
    [Parameter] public double MaxZoom { get; set; } = 2;
    [Parameter] public bool FitViewOnInit { get; set; } = true;
    [Parameter] public double FitViewPadding { get; set; } = 0.1;
    [Parameter] public FitViewOptions? FitViewOptions { get; set; }

    /// <summary>Limits the area reachable by the viewport (<c>translateExtent</c>), in flow coordinates.</summary>
    [Parameter] public Rect? TranslateExtent { get; set; }

    /// <summary>Limits the position of the nodes (<c>nodeExtent</c>), in flow coordinates.</summary>
    [Parameter] public Rect? NodeExtent { get; set; }

    /// <summary>Origin of the nodes (<c>nodeOrigin</c>): (0,0) = top-left corner, (0.5,0.5) = center.</summary>
    [Parameter] public XYPosition NodeOrigin { get; set; } = XYPosition.Zero;

    /// <summary>Lock (the padlock of the controls): no more dragging, connecting or selecting.</summary>
    [Parameter] public bool IsLocked { get; set; }

    [Parameter] public EventCallback<bool> IsLockedChanged { get; set; }

    // ---------- Interactions ----------

    [Parameter] public bool PanOnDrag { get; set; } = true;

    /// <summary>Mouse buttons that scroll the view: 0 left, 1 middle, 2 right.</summary>
    [Parameter] public IReadOnlyList<int> PanOnDragButtons { get; set; } = [0, 1];

    [Parameter] public bool PanOnScroll { get; set; }
    [Parameter] public double PanOnScrollSpeed { get; set; } = 0.5;
    [Parameter] public PanOnScrollMode PanOnScrollMode { get; set; } = PanOnScrollMode.Free;
    [Parameter] public bool ZoomOnScroll { get; set; } = true;
    [Parameter] public bool ZoomOnPinch { get; set; } = true;
    [Parameter] public bool ZoomOnDoubleClick { get; set; } = true;

    /// <summary>
    ///     The table of the gestures that are not settings of their own (<see cref="FlowGestureMap" />, like <c>EditorGestures.Mappings</c>
    ///     of Nodify): cutting edges, disconnecting a handle, splitting an edge. Default <see cref="FlowGestureMap.Default" />; <c>null</c>
    ///     turns them all off.
    /// </summary>
    [Parameter] public FlowGestureMap? Gestures { get; set; } = FlowGestureMap.Default;

    /// <summary>False: the wheel is left to the page when it neither zooms nor scrolls the view.</summary>
    [Parameter] public bool PreventScrolling { get; set; } = true;

    [Parameter] public bool NodesDraggable { get; set; } = true;
    [Parameter] public bool NodesConnectable { get; set; } = true;
    [Parameter] public bool ElementsSelectable { get; set; } = true;
    [Parameter] public bool EdgesReconnectable { get; set; } = true;
    [Parameter] public bool SelectNodesOnDrag { get; set; } = true;
    [Parameter] public bool SelectionOnDrag { get; set; }
    [Parameter] public FlowSelectionMode SelectionMode { get; set; } = FlowSelectionMode.Partial;

    /// <summary>Key that, when held, draws a selection rectangle: <c>Shift</c>, <c>Control</c>, <c>Meta</c>, <c>Alt</c>, <c>Space</c>.</summary>
    [Parameter] public string SelectionKey { get; set; } = "Shift";

    [Parameter] public string MultiSelectionKey { get; set; } = "Control";
    [Parameter] public string PanActivationKey { get; set; } = "Space";
    [Parameter] public string ZoomActivationKey { get; set; } = "Control";
    [Parameter] public IReadOnlyList<string> DeleteKeys { get; set; } = ["Delete", "Backspace"];

    // Not an auto property: its default depends on the sources (BL0007 warns about parameters written by the component itself).
#pragma warning disable BL0007
    /// <summary>
    ///     The keys of <see cref="DeleteKeys" /> delete the selection. True by default; false by default with
    ///     <see cref="NodesSource" /> or <see cref="EdgesSource" /> (see <see cref="HistoryEnabled" />).
    /// </summary>
    [Parameter]
    public bool DeleteKeyEnabled
    {
        get => _deleteKeyEnabled ?? !BoundToSources;
        set => _deleteKeyEnabled = value;
    }
#pragma warning restore BL0007

    [Parameter] public double NodeDragThreshold { get; set; } = 1;
    [Parameter] public double ConnectionDragThreshold { get; set; } = 1;
    [Parameter] public double PaneDragThreshold { get; set; } = 1;
    [Parameter] public bool AutoPanOnNodeDrag { get; set; } = true;
    [Parameter] public bool AutoPanOnConnect { get; set; } = true;
    [Parameter] public bool AutoPanOnSelection { get; set; } = true;
    [Parameter] public double AutoPanSpeed { get; set; } = 15;

    /// <summary>Step of the snap grid (<c>snapGrid</c>); <c>null</c> = no snapping.</summary>
    [Parameter] public double? SnapGrid { get; set; }

    // ---------- Connections ----------

    [Parameter] public ConnectionMode ConnectionMode { get; set; } = ConnectionMode.Strict;
    [Parameter] public Func<Connection, bool>? IsValidConnection { get; set; }

    /// <summary>
    ///     Asynchronous validation of a connection (server call, database...), consulted after the synchronous checks
    ///     (duplicate, <see cref="IsValidConnection" />, validators of the handles) and only for a connection that passed them.
    ///     While the wire hovers a handle the validation runs in the background (the handle shows <c>wf-pending</c>); the token
    ///     is canceled when the wire leaves the handle or the gesture ends. On release, the view waits for the result. A validator
    ///     that throws refuses the connection.
    /// </summary>
    [Parameter] public Func<Connection, CancellationToken, Task<bool>>? IsValidConnectionAsync { get; set; }

    /// <summary>Radius (screen pixels) within which a handle snaps the wire (<c>connectionRadius</c>).</summary>
    [Parameter] public double ConnectionRadius { get; set; } = 20;

    /// <summary>
    ///     True: when no handle lies within <see cref="ConnectionRadius" />, a wire dragged and released over the box of a node
    ///     targets its compatible handle that makes the shortest link, the one closest to the start of the wire (the innermost node,
    ///     for nested ones). False (default): only a handle within the radius is a target.
    /// </summary>
    [Parameter] public bool ConnectAnywhereOnNode { get; set; }

    /// <summary>Range (screen pixels) to catch the end of an edge.</summary>
    [Parameter] public double ReconnectRadius { get; set; } = 24;

    /// <summary>A click on a handle then a click on another handle connects (<c>connectOnClick</c>).</summary>
    [Parameter] public bool ConnectOnClick { get; set; } = true;

    [Parameter] public ConnectionLineType ConnectionLineType { get; set; } = ConnectionLineType.Bezier;
    [Parameter] public RenderFragment<ConnectionState>? ConnectionLineTemplate { get; set; }

    /// <summary>True: a successful connection adds an edge.</summary>
    [Parameter] public bool AutoConnect { get; set; } = true;

    [Parameter] public string DefaultEdgeType { get; set; } = "default";

    /// <summary>Template of the edges created by the interface (<c>defaultEdgeOptions</c>): type, animation, markers, style…</summary>
    [Parameter] public Func<Edge, Edge>? DefaultEdgeOptions { get; set; }

    // ---------- Rendering ----------

    [Parameter] public bool ShowBackground { get; set; } = true;
    [Parameter] public BackgroundVariant BackgroundVariant { get; set; } = BackgroundVariant.Dots;
    [Parameter] public double BackgroundGap { get; set; } = 20;
    [Parameter] public double? BackgroundSize { get; set; }
    [Parameter] public double BackgroundLineWidth { get; set; } = 1;
    [Parameter] public string? BackgroundColor { get; set; }
    [Parameter] public XYPosition BackgroundOffset { get; set; } = XYPosition.Zero;

    /// <summary>Patterns layered over the main background (several <c>&lt;Background id="…"&gt;</c>).</summary>
    [Parameter] public IReadOnlyList<BackgroundLayer>? AdditionalBackgrounds { get; set; }

    [Parameter] public bool Dark { get; set; }
    [Parameter] public bool OnlyRenderVisibleElements { get; set; }

    /// <summary>
    ///     With <see cref="OnlyRenderVisibleElements" />, how many nodes that are no longer displayed keep their element,
    ///     hidden, for their return. 0 holds none: they are removed at once. 500 by default. Edges are never held.
    /// </summary>
    [Parameter] public int RetentionLimit { get; set; } = DefaultRetentionLimit;

    [Parameter] public bool ElevateNodesOnSelect { get; set; } = true;
    [Parameter] public bool ElevateEdgesOnSelect { get; set; }
    [Parameter] public FlowZIndexMode ZIndexMode { get; set; } = FlowZIndexMode.Basic;

    /// <summary>Color of the markers without their own color (<c>defaultMarkerColor</c>).</summary>
    [Parameter] public string? DefaultMarkerColor { get; set; }

    /// <summary>Content of a node; without a template (or for the built-in types) use <see cref="FlowDefaultNode" />.</summary>
    [Parameter] public RenderFragment<Node>? NodeTemplate { get; set; }

    /// <summary>A template per <see cref="Node.Type" /> (<c>nodeTypes</c>), taking precedence over <see cref="NodeTemplate" />.</summary>
    [Parameter] public IReadOnlyDictionary<string, RenderFragment<Node>>? NodeTemplates { get; set; }

    /// <summary>Custom paths per <see cref="Edge.Type" /> (<c>edgeTypes</c>); taking precedence over the built-in types.</summary>
    [Parameter] public IReadOnlyDictionary<string, IEdgePathProvider>? EdgeTypes { get; set; }

    /// <summary>Complete drawing of an edge type: replaces the default path (the selection hit wire is still provided).</summary>
    [Parameter] public IReadOnlyDictionary<string, RenderFragment<EdgeRenderContext>>? EdgeTemplates { get; set; }

    /// <summary>
    ///     Drawing of the edges whose type is not in <see cref="EdgeTemplates" />; a <c>switch</c> on
    ///     <see cref="EdgeRenderContext.Model" /> picks it by ViewModel type, and <see cref="FlowDefaultEdge" /> draws the rest.
    /// </summary>
    [Parameter] public RenderFragment<EdgeRenderContext>? EdgeTemplate { get; set; }

    /// <summary>Label of the edges (<c>EdgeLabelRenderer</c>); without a template, <see cref="Edge.Label" /> is shown as text.</summary>
    [Parameter] public RenderFragment<EdgeRenderContext>? EdgeLabelTemplate { get; set; }

    /// <summary>Custom markers: key (<see cref="Edge.MarkerEndKey" />) to an SVG drawing pointing +x at the origin.</summary>
    [Parameter] public IReadOnlyDictionary<string, RenderFragment<string>>? MarkerTemplates { get; set; }

    /// <summary>Layer over the graph: <see cref="FlowControls" />, <see cref="FlowMiniMap" />…</summary>
    [Parameter] public RenderFragment? ChildContent { get; set; }

    [Parameter] public string? Class { get; set; }
    [Parameter] public string? Style { get; set; }

    // ---------- Accessibility ----------

    [Parameter] public bool NodesFocusable { get; set; } = true;
    [Parameter] public bool EdgesFocusable { get; set; } = true;
    [Parameter] public bool DisableKeyboardA11y { get; set; }
    [Parameter] public bool AnnounceSelection { get; set; } = true;
    [Parameter] public Func<Node, string?>? NodeAriaLabelProvider { get; set; }
    [Parameter] public Func<Edge, string?>? EdgeAriaLabelProvider { get; set; }

    // ---------- History ----------

    // Not an auto property: its default depends on the sources (BL0007 warns about parameters written by the component itself).
#pragma warning disable BL0007
    /// <summary>
    ///     Keeps an undo/redo history (Ctrl+Z, Ctrl+Y). True by default; false by default with <see cref="NodesSource" /> or
    ///     <see cref="EdgesSource" />: an undo writes into the ViewModels, so a view bound to them only does it when the application
    ///     asks for it (the parameter given). The same goes for <see cref="DeleteKeyEnabled" /> and
    ///     <see cref="ClipboardShortcutsEnabled" />.
    /// </summary>
    [Parameter]
    public bool HistoryEnabled
    {
        get => _historyEnabled ?? !BoundToSources;
        set => _historyEnabled = value;
    }
#pragma warning restore BL0007

    // Not an auto property: its default depends on the sources (BL0007 warns about parameters written by the component itself).
#pragma warning disable BL0007
    /// <summary>
    ///     Ctrl+C, Ctrl+X and Ctrl+V copy, cut and paste the selection. True by default; false by default with
    ///     <see cref="NodesSource" /> or <see cref="EdgesSource" /> (cutting and pasting remove and add ViewModels). The methods
    ///     <see cref="Copy" />, <see cref="Cut" /> and <see cref="Paste" /> still work.
    /// </summary>
    [Parameter]
    public bool ClipboardShortcutsEnabled
    {
        get => _clipboardShortcutsEnabled ?? !BoundToSources;
        set => _clipboardShortcutsEnabled = value;
    }
#pragma warning restore BL0007

    // The settings that write into the ViewModels by themselves: null = not given, the default depends on the sources.
    private bool? _historyEnabled, _deleteKeyEnabled, _clipboardShortcutsEnabled;

    /// <summary>The view shows ViewModels (<see cref="NodesSource" /> or <see cref="EdgesSource" />).</summary>
    private bool BoundToSources => NodesSource != null || EdgesSource != null;

    [Parameter] public int HistoryLimit { get; set; } = 100;

    /// <summary>Logs the applied changes to the console (<c>debug</c>).</summary>
    [Parameter] public bool Debug { get; set; }

    // ---------- Events ----------

    /// <summary>Raised before the changes are applied (<c>onNodesChange</c>).</summary>
    [Parameter] public EventCallback<IReadOnlyList<NodeChange>> OnNodesChange { get; set; }

    [Parameter] public EventCallback<IReadOnlyList<EdgeChange>> OnEdgesChange { get; set; }
    [Parameter] public EventCallback<Connection> OnConnect { get; set; }
    [Parameter] public EventCallback<ConnectStartEventArgs> OnConnectStart { get; set; }
    [Parameter] public EventCallback<ConnectEndEventArgs> OnConnectEnd { get; set; }
    [Parameter] public EventCallback<ConnectStartEventArgs> OnClickConnectStart { get; set; }
    [Parameter] public EventCallback<ConnectEndEventArgs> OnClickConnectEnd { get; set; }
    [Parameter] public EventCallback<Edge> OnReconnectStart { get; set; }
    [Parameter] public EventCallback<ReconnectEventArgs> OnReconnect { get; set; }
    [Parameter] public EventCallback<ReconnectEndEventArgs> OnReconnectEnd { get; set; }

    [Parameter] public EventCallback<NodeEventArgs> OnNodeClick { get; set; }
    [Parameter] public EventCallback<NodeEventArgs> OnNodeDoubleClick { get; set; }
    [Parameter] public EventCallback<NodeEventArgs> OnNodeContextMenu { get; set; }
    [Parameter] public EventCallback<NodeEventArgs> OnNodeMouseEnter { get; set; }
    [Parameter] public EventCallback<NodeEventArgs> OnNodeMouseLeave { get; set; }
    [Parameter] public EventCallback<EdgeEventArgs> OnEdgeClick { get; set; }
    [Parameter] public EventCallback<EdgeEventArgs> OnEdgeDoubleClick { get; set; }
    [Parameter] public EventCallback<EdgeEventArgs> OnEdgeContextMenu { get; set; }
    [Parameter] public EventCallback<EdgeEventArgs> OnEdgeMouseEnter { get; set; }
    [Parameter] public EventCallback<EdgeEventArgs> OnEdgeMouseLeave { get; set; }
    [Parameter] public EventCallback<PaneEventArgs> OnPaneClick { get; set; }
    [Parameter] public EventCallback<PaneEventArgs> OnPaneContextMenu { get; set; }
    [Parameter] public EventCallback<PaneEventArgs> OnPaneMouseEnter { get; set; }
    [Parameter] public EventCallback<PaneEventArgs> OnPaneMouseLeave { get; set; }
    [Parameter] public EventCallback<PaneEventArgs> OnPaneMouseMove { get; set; }
    [Parameter] public EventCallback<PaneEventArgs> OnSelectionContextMenu { get; set; }

    [Parameter] public EventCallback<NodeDragEventArgs> OnNodeDragStart { get; set; }
    [Parameter] public EventCallback<NodeDragEventArgs> OnNodeDrag { get; set; }
    [Parameter] public EventCallback<NodeDragEventArgs> OnNodeDragStop { get; set; }
    [Parameter] public EventCallback<NodeDragEventArgs> OnSelectionDragStart { get; set; }
    [Parameter] public EventCallback<NodeDragEventArgs> OnSelectionDrag { get; set; }
    [Parameter] public EventCallback<NodeDragEventArgs> OnSelectionDragStop { get; set; }
    [Parameter] public EventCallback OnSelectionStart { get; set; }
    [Parameter] public EventCallback OnSelectionEnd { get; set; }

    /// <summary>The selection (nodes and edges) changed (<c>onSelectionChange</c>).</summary>
    [Parameter] public EventCallback<SelectionChangeArgs> OnSelectionChange { get; set; }

    [Parameter] public EventCallback<Viewport> OnMoveStart { get; set; }
    [Parameter] public EventCallback<Viewport> OnMove { get; set; }
    [Parameter] public EventCallback<Viewport> OnMoveEnd { get; set; }

    /// <summary>Raised once, when the JS bridge is ready and the container is measured (<c>onInit</c>).</summary>
    [Parameter] public EventCallback OnInit { get; set; }

    /// <summary>Raised once, when all the nodes have been measured (<c>nodesInitialized</c>).</summary>
    [Parameter] public EventCallback OnNodesInitialized { get; set; }

    [Parameter] public EventCallback<FlowError> OnError { get; set; }

    /// <summary>An element was dropped on the view (drag and drop from a palette).</summary>
    [Parameter] public EventCallback<FlowDropEventArgs> OnDrop { get; set; }

    /// <summary>
    ///     Called before any deletion; returning false cancels it (<c>onBeforeDelete</c>).
    /// </summary>
    [Parameter] public Func<DeleteRequest, Task<bool>>? OnBeforeDelete { get; set; }

    [Parameter] public EventCallback<DeleteRequest> OnDelete { get; set; }
}
