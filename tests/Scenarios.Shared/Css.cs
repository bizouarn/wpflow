namespace Wpflow.Tests;

/// <summary>
///     The CSS classes and selectors of the Blazor markup that the tests look for. One place, shared by the bUnit tests and the
///     browser tests, so that renaming a class is a single change.
/// </summary>
public static class Css
{
    public const string Background = ".wf-background";
    public const string ConnectionLine = ".wf-connection-line";
    public const string Controls = ".wf-controls";
    public const string Dark = ".wf-dark";
    public const string Dragging = ".wf-dragging";
    public const string Edge = ".wf-edge";
    public const string EdgeAnchor = ".wf-edge-anchor";
    public const string EdgeAnimated = ".wf-edge-animated";
    public const string EdgeHit = ".wf-edge-hit";
    public const string EdgeLabel = ".wf-edge-label";
    public const string EdgePath = ".wf-edge-path";
    public const string Flow = ".wf-flow";
    public const string Handle = ".wf-handle";
    public const string HandleBottom = ".wf-handle-bottom";
    public const string HandleTop = ".wf-handle-top";
    public const string Minimap = ".wf-minimap";
    public const string MinimapNode = ".wf-minimap-node";
    public const string Node = ".wf-node";
    public const string NodeDefault = ".wf-node-default";
    public const string Panel = ".wf-panel";
    public const string Resize = ".wf-resize";
    public const string ResizeBottomright = ".wf-resize-bottomright";
    public const string ResizeTopleft = ".wf-resize-topleft";
    public const string Rotator = ".wf-rotator";
    public const string Selected = ".wf-selected";
    public const string SelectionBox = ".wf-selection-box";
    public const string SelectionToolbar = ".wf-selection-toolbar";
    public const string SrOnly = ".wf-sr-only";
    public const string Toolbar = ".wf-toolbar";
    public const string Viewport = ".wf-viewport";
    public const string Locked = ".wf-locked";
    public const string ToolbarBottom = ".wf-toolbar-bottom";
    public const string PanelTopright = ".wf-panel-topright";
    public const string ControlsHorizontal = ".wf-controls-horizontal";
    public const string Valid = ".wf-valid";
    public const string Held = ".wf-held";

    /// <summary>The nodes that are displayed: with virtualization, others may be held, hidden (<see cref="Held" />).</summary>
    public const string ShownNode = Node + ":not(" + Held + ")";

    /// <summary>The node with this id: <c>[data-node-id='a']</c>.</summary>
    public static string OfNode(string id) => $"[data-node-id='{id}']";

    /// <summary>The node with this id, if it is displayed (see <see cref="ShownNode" />).</summary>
    public static string OfShownNode(string id) => OfNode(id) + ":not(" + Held + ")";

    /// <summary>The class name of a selector (<c>.wf-node</c> gives <c>wf-node</c>), to look in an attribute.</summary>
    public static string ClassName(string selector) => selector.TrimStart('.');
}
