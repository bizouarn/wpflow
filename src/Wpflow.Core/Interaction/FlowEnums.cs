namespace Wpflow.Core;

// Option types shared by the views (WPF, Blazor): a single place, no copies.

public enum BackgroundVariant
{
    None,
    Dots,
    Lines,
    Cross
}

public enum FlowSelectionMode
{
    /// <summary>A node is selected as soon as the rectangle touches it (<c>SelectionMode.Partial</c>).</summary>
    Partial,

    /// <summary>The rectangle must contain the whole node (<c>SelectionMode.Full</c>).</summary>
    Full
}

public enum PanOnScrollMode
{
    Free,
    Vertical,
    Horizontal
}

/// <summary>Shape of the preview of a connection in progress (<c>connectionLineType</c>).</summary>
public enum ConnectionLineType
{
    Bezier,
    Straight,
    Step,
    SmoothStep,
    SimpleBezier
}

/// <summary>Stacking of nodes (<c>zIndexMode</c>).</summary>
public enum FlowZIndexMode
{
    /// <summary>Depth, plus the foreground for selected nodes (according to <c>ElevateNodesOnSelect</c>).</summary>
    Basic,

    /// <summary>Like <c>Basic</c>, and a parent with a selected descendant also comes in front of its neighbors.</summary>
    Auto,

    /// <summary>Only <c>Node.ZIndex</c> counts: neither depth nor elevation on selection.</summary>
    Manual
}

/// <summary>Appearance of the node resizer.</summary>
public enum ResizerVariant
{
    Handle,
    Line
}

/// <summary>Alignment of a toolbar along the side of the node (<c>align</c>).</summary>
public enum ToolbarAlign
{
    Start,
    Center,
    End
}

/// <summary>Position of a panel in the view's layer (<c>&lt;Panel position="…"&gt;</c>).</summary>
public enum PanelPosition
{
    TopLeft,
    TopCenter,
    TopRight,
    CenterLeft,
    CenterRight,
    BottomLeft,
    BottomCenter,
    BottomRight
}

/// <summary>
///     Fitting options (<c>fitViewOptions</c>): padding, zoom bounds, subset of nodes and transition duration
///     (zero = immediate).
/// </summary>
public sealed record FitViewOptions(double? Padding = null, double? MinZoom = null, double? MaxZoom = null,
    TimeSpan Duration = default, IReadOnlyList<string>? NodeIds = null, bool IncludeHiddenNodes = false);

/// <summary>A resize: start, in progress or end (<c>onResizeStart</c>, <c>onResize</c>, <c>onResizeEnd</c>).</summary>
public sealed record ResizeInfo(string NodeId, ResizeDirection Direction, Rect StartRect, Rect Rect);
