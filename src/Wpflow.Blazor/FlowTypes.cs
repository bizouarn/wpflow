using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

namespace Wpflow.Blazor;

/// <summary>A background pattern; to layer with <see cref="FlowView.AdditionalBackgrounds" />.</summary>
public sealed record BackgroundLayer(BackgroundVariant Variant = BackgroundVariant.Dots, double Gap = 20, string? Color = null,
    double? Size = null, double LineWidth = 1, XYPosition? Offset = null);

/// <summary>Pointer position at the time of an event: screen (relative to the container), flow and modifiers.</summary>
public sealed record FlowPointer(XYPosition Screen, XYPosition Flow, bool Shift, bool Ctrl, bool Alt, bool Meta);

public sealed record NodeEventArgs(Node Node, FlowPointer Pointer)
{
    /// <summary>
    ///     The <c>data-*</c> attributes of the element pressed in the node and its parents (the closest one wins), without the
    ///     prefix: <c>data-column="id"</c> gives <c>TargetData["column"]</c>. Filled in for the click, the double-click and the
    ///     context menu; empty on hover.
    /// </summary>
    public IReadOnlyDictionary<string, string> TargetData { get; init; } = NoData;

    private static readonly IReadOnlyDictionary<string, string> NoData =
        System.Collections.ObjectModel.ReadOnlyDictionary<string, string>.Empty;
}

public sealed record EdgeEventArgs(Edge Edge, FlowPointer Pointer);

public sealed record PaneEventArgs(FlowPointer Pointer);

public sealed record NodeDragEventArgs(Node Node, IReadOnlyList<Node> Nodes, FlowPointer Pointer);

public sealed record SelectionChangeArgs(IReadOnlyList<Node> Nodes, IReadOnlyList<Edge> Edges);

public sealed record ConnectStartEventArgs(string NodeId, string? HandleId, HandleType HandleType)
{
    /// <summary>True when the end of an existing edge is caught (reconnection) rather than a new wire.</summary>
    public bool IsReconnection { get; init; }

    /// <summary>The ViewModel of the node the wire leaves (with <c>NodesSource</c>), else <c>null</c>.</summary>
    public object? Model { get; init; }

    /// <summary>The port the wire leaves (<see cref="FlowPorts" />), else <c>null</c>: the pending connection of Nodify.</summary>
    public object? Port { get; init; }
}

public sealed record ConnectEndEventArgs(ConnectStartEventArgs From, Connection? Connection, bool IsValid, FlowPointer Pointer);

public sealed record ReconnectEventArgs(Edge OldEdge, Connection NewConnection);

public sealed record ReconnectEndEventArgs(Edge Edge, HandleType HandleType, Connection? Connection);

/// <summary>Elements about to be deleted (<c>onBeforeDelete</c>).</summary>
public sealed record DeleteRequest(IReadOnlyList<Node> Nodes, IReadOnlyList<Edge> Edges);

public sealed record FlowDropEventArgs(XYPosition Position, DragEventArgs Drag);

public sealed record FlowError(string Code, string Message);

/// <summary>Context passed to the edge and label templates: the edge, its path and its ends (flow coordinates).</summary>
public sealed record EdgeRenderContext(Edge Edge, EdgePath Path, EdgeGeometry Geometry, bool Selected)
{
    /// <summary>The ViewModel of the edge with <c>EdgesSource</c>, else <see cref="Wpflow.Core.Edge.Data" />.</summary>
    public object? Model { get; init; }
}

/// <summary>State of the connection in progress (<c>useConnection</c>); <c>Path</c> is the SVG path of the wire (flow coordinates), for a <c>ConnectionLineTemplate</c>.</summary>
public sealed record ConnectionState(bool InProgress, string? FromNodeId, string? FromHandleId, HandleType? FromType,
    string? ToNodeId, string? ToHandleId, bool IsValid, XYPosition Position, string? Path = null)
{
    /// <summary>The asynchronous validator (<c>IsValidConnectionAsync</c>) has not answered yet for the handle being hovered; <see cref="IsValid" /> is <c>false</c> meanwhile.</summary>
    public bool IsValidating { get; init; }
}

/// <summary>Settings of a resize; filled in by <c>NodeResizer</c> / <c>NodeResizeControl</c>.</summary>
public sealed class ResizeOptions
{
    public double MinWidth { get; init; } = 60;
    public double MinHeight { get; init; } = 40;
    public double MaxWidth { get; init; } = double.PositiveInfinity;
    public double MaxHeight { get; init; } = double.PositiveInfinity;
    public bool KeepAspectRatio { get; init; }
    public Func<ResizeDirection, Rect, bool>? ShouldResize { get; init; }
    public Action<ResizeInfo>? Started { get; init; }
    public Action<ResizeInfo>? Resizing { get; init; }
    public Action<ResizeInfo>? Ended { get; init; }

    /// <summary>The settings of both resize components, whose events are relayed to their parameters.</summary>
    internal static ResizeOptions Of(double minWidth, double minHeight, double maxWidth, double maxHeight, bool keepAspectRatio,
        Func<ResizeDirection, Rect, bool>? shouldResize, EventCallback<ResizeInfo> started, EventCallback<ResizeInfo> resizing,
        EventCallback<ResizeInfo> ended) => new()
    {
        MinWidth = minWidth, MinHeight = minHeight, MaxWidth = maxWidth, MaxHeight = maxHeight,
        KeepAspectRatio = keepAspectRatio, ShouldResize = shouldResize,
        Started = a => _ = started.InvokeAsync(a),
        Resizing = a => _ = resizing.InvokeAsync(a),
        Ended = a => _ = ended.InvokeAsync(a)
    };
}


/// <summary>Handle measured by the JS bridge (relative to the corner of the node, in flow units).</summary>
public sealed class MeasuredHandle
{
    public string? Id { get; set; }
    public string Type { get; set; } = "source";
    public string Position { get; set; } = "bottom";
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public bool Connectable { get; set; } = true;
    public bool ConnectableStart { get; set; } = true;
    public bool ConnectableEnd { get; set; } = true;
}

public sealed class MeasuredNode
{
    public string Id { get; set; } = "";
    public double Width { get; set; }
    public double Height { get; set; }
    public List<MeasuredHandle> Handles { get; set; } = [];

    /// <summary>The handles are only a part: the rest arrives in the following messages.</summary>
    public bool Partial { get; set; }

    /// <summary>Other messages of the same series of measures follow: the view applies them all with the last one.</summary>
    public bool More { get; set; }
}

/// <summary>Settings specific to a <c>FlowHandle</c> (validator and event), registered with the view.</summary>
public sealed record HandleExtras(Func<Connection, bool>? IsValidConnection, Microsoft.AspNetCore.Components.EventCallback<Connection> Connected,
    bool ConnectableStart = true, bool ConnectableEnd = true, bool Connectable = true);
