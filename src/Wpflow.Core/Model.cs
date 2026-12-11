namespace Wpflow.Core;

/// <summary>Handle (connection point) of a node, positioned relative to the corner of the node.</summary>
public sealed record HandleInfo(
    string? Id,
    HandleType Type,
    Position Position,
    double X,
    double Y,
    double Width,
    double Height,
    bool Connectable = true,
    bool ConnectableStart = true,
    bool ConnectableEnd = true,
    Func<Connection, bool>? IsValidConnection = null);

public enum HandleType
{
    Source,
    Target
}

/// <summary>Immutable node. Every modification goes through a <see cref="NodeChange" />.</summary>
public sealed record Node(
    string Id,
    XYPosition Position,
    string Type = "default",
    object? Data = null,
    double? Width = null,
    double? Height = null,
    bool Selected = false,
    bool Draggable = true,
    bool Selectable = true,
    double? FixedWidth = null,
    double? FixedHeight = null,
    string? ParentId = null,
    bool ExtentParent = false,
    Position? SourcePosition = null,
    Position? TargetPosition = null,
    bool Connectable = true,
    bool Deletable = true,
    bool Hidden = false,
    string? DragHandle = null,
    Rect? Extent = null,
    bool ExpandParent = false,
    int? ZIndex = null,
    string? AriaLabel = null,
    XYPosition? Origin = null,
    double Rotation = 0,
    double? InitialWidth = null,
    double? InitialHeight = null,
    IReadOnlyList<HandleInfo>? Handles = null,
    bool Dragging = false,
    bool Resizing = false) : IFlowElement
{
    /// <summary>Rectangle of the node in flow coordinates; <c>null</c> until the node has been measured.</summary>
    public Rect? Rect => Width is { } w && Height is { } h ? new Rect(Position.X, Position.Y, w, h) : null;
}

/// <summary>
///     Immutable edge between two nodes. <c>MarkerEndKey</c> / <c>MarkerStartKey</c> designate a custom marker
///     (resource <c>wpflow-marker-{key}</c>) and take precedence over <c>MarkerEnd</c> / <c>MarkerStart</c>.
/// </summary>
public sealed record Edge(
    string Id,
    string Source,
    string Target,
    string? SourceHandle = null,
    string? TargetHandle = null,
    string Type = "default",
    string? Label = null,
    bool Animated = false,
    bool Selected = false,
    EdgeMarker MarkerEnd = EdgeMarker.None,
    EdgeMarker MarkerStart = EdgeMarker.None,
    string? MarkerEndKey = null,
    string? MarkerStartKey = null,
    object? Data = null,
    bool Hidden = false,
    bool Selectable = true,
    bool Deletable = true,
    bool Reconnectable = true,
    double? InteractionWidth = null,
    int? ZIndex = null,
    string? AriaLabel = null,
    EdgeStyleOptions? Style = null,
    EdgeLabelOptions? LabelStyle = null,
    EdgePathOptions? PathOptions = null,
    EdgeMarkerOptions? MarkerEndOptions = null,
    EdgeMarkerOptions? MarkerStartOptions = null) : IFlowElement;

/// <summary>End marker of an edge (equivalent of <c>MarkerType</c>).</summary>
public enum EdgeMarker
{
    None,
    Arrow,
    ArrowClosed
}

/// <summary>A connection being created or completed.</summary>
public sealed record Connection(string Source, string Target, string? SourceHandle, string? TargetHandle)
{
    /// <summary>With <c>NodesSource</c>: the ViewModel of the source node (validators, connect event and command); otherwise <c>null</c>.</summary>
    public object? SourceModel { get; init; }

    /// <summary>With <c>NodesSource</c>: the ViewModel of the target node; otherwise <c>null</c>.</summary>
    public object? TargetModel { get; init; }

    /// <summary>With <c>NodesSource</c>: the port of the source handle, when its node lists one (see <see cref="FlowPorts" />); otherwise <c>null</c>.</summary>
    public object? SourcePort { get; init; }

    /// <summary>With <c>NodesSource</c>: the port of the target handle; otherwise <c>null</c>.</summary>
    public object? TargetPort { get; init; }
}

/// <summary>Stroke of an edge (equivalent of <c>edge.style</c>); colors are CSS/WPF strings (<c>#rrggbb</c>, color name).</summary>
public sealed record EdgeStyleOptions(string? Stroke = null, double? StrokeWidth = null, IReadOnlyList<double>? DashArray = null);

/// <summary>Appearance of the label of an edge (<c>labelStyle</c>, <c>labelShowBg</c>, <c>labelBgStyle</c>…).</summary>
public sealed record EdgeLabelOptions(string? Foreground = null, string? Background = null, bool ShowBackground = true,
    double? FontSize = null, double? Padding = null, double? CornerRadius = null);

/// <summary>Path options per edge (<c>pathOptions</c>): <c>curvature</c> (bezier), <c>borderRadius</c>, <c>offset</c>, <c>stepPosition</c> (step / smoothstep).</summary>
public sealed record EdgePathOptions(double? Curvature = null, double? BorderRadius = null, double? Offset = null,
    double? StepPosition = null);

/// <summary>Options of an edge marker: color, size (12.5 = default arrow), stroke width and <c>Orient</c> (fixed angle in degrees; <c>null</c> = oriented along the side of the handle, like <c>orient="auto"</c>).</summary>
public sealed record EdgeMarkerOptions(string? Color = null, double? Width = null, double? Height = null,
    double? StrokeWidth = null, double? Orient = null);
