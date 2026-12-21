# Components

All in `Wpflow.Wpf` (`xmlns:flow="clr-namespace:Wpflow.Wpf;assembly=Wpflow.Wpf"`).

## Handle

Connection point, to place in a node template (child of the root `Grid`). Equivalent of `<Handle>`.

| Property | Type | Default | Description |
|---|---|---|---|
| `Type` | `HandleType` | `Source` | `Source` (start) or `Target` (end). |
| `Position` | `Position` | `Top` | Side of the node: `Left`, `Top`, `Right`, `Bottom`. |
| `HandleId` | `string?` | `null` | Identifier (`Edge.SourceHandle` / `TargetHandle`); by default the id of `Port`. |
| `Port` | `object?` | `null` | The port this handle shows (an item of the node's `Inputs` or `Outputs`, see [MVVM](../learn/13-mvvm.md#mappings)): an edge ViewModel that holds it ends here. |
| `Offset` | `double` | `NaN` | Offset along the side from the top (left/right) or from the left (top/bottom); `NaN` = centred. |
| `ConnectionStatus` | `HandleConnectionStatus` | `None` | Driven by the view during a wire: `Origin`, `Valid`, `Invalid`, `Pending` (asynchronous validation not answered yet); the default drawing changes colour, a `Template` can use it. |
| `IsConnected` | `bool` | `false` | Driven by the view: a visible edge ends at this handle (as the `IsConnected` of a Nodify connector). A `Style` or a `Template` can use it; a binding `Mode=OneWayToSource` copies it into the port ViewModel. |
| `IsConnectable` | `bool` | `true` | The handle accepts connections. |
| `IsConnectableStart` / `IsConnectableEnd` | `bool` | `true` | A connection can start from / end at this handle. |
| `IsValidConnection` | `Func<Connection,bool>?` | `null` | Validator specific to the handle, in addition to the view's. |
| `Connected` event (`Connection`) | | | A connection has just ended at this handle or started from it (`onConnect` of a handle). |

The handle is 8 × 8 by default (`Width` / `Height` can be changed) and overflows by half its size over the edge of its container; its click area is widened by 6 px. It is styled like a `Control` (`Background`, `BorderBrush`, `BorderThickness`, `Width`, `Height`) and a `Template` replaces its drawing: target `flow:Handle` in a `Style` (see [Customization](../learn/14-customization.md#handles)).

## PortNode

A ready-made node with ports, to place in a node template: a header, then one row per port, the inputs on the left (target handles) and the outputs on the right (source handles), each with a `Handle` whose `Port` is the port. A port is drawn hollow while no edge ends at it and filled once connected (`Handle.IsConnected`). Colours from the theme (`Flow.NodeBackground`, `Flow.NodeBorder`, `Flow.NodeText`).

| Property | Type | Default | Description |
|---|---|---|---|
| `Header` / `HeaderTemplate` | `object?` / `DataTemplate?` | `null` | Content of the header; no header when `null`. |
| `Inputs` / `Outputs` | `IEnumerable?` | `null` | The ports, one row each. |
| `PortTemplate` | `DataTemplate?` | `null` | Label of a port (`DataContext` = the port); else the implicit `DataTemplate` of its type, else its text. |

```xml
<flow:PortNode Header="{Binding Title}" Inputs="{Binding Inputs}" Outputs="{Binding Outputs}" />
```

## KnotNode

A reroute point, like the `KnotNode` of Nodify: the drawing of nodes of type `knot` (`EdgeSplitting.KnotType`), a 12 × 12 dot in the colour of the edges (`Flow.Edge`, `Flow.NodeBorderSelected` when selected) with a target and a source handle at its centre. The handles do not take the mouse: dragging the dot moves it, and a wire dropped on it ends there. `FlowView.SplitEdge` and the `SplitEdge` gesture of `FlowView.Gestures` put one on an edge; restyle it with a `Style` targeting `flow:KnotNode`.

## GroupNode

A ready-made grouping node, to place in a node template, like the `GroupingNode` of Nodify: a header above a translucent area. The nodes that lie entirely inside it follow it when it is dragged or moved with the arrow keys, without being its children (`ParentId`): drop a node in it to put it in, drag it out to take it out. It stays behind the nodes of its level, even selected, and shows resize handles when selected (a `NodeResizer`). Give the node a size (`FixedWidth` / `FixedHeight`, or `WidthPath` / `HeightPath`). Colours from the theme (`Flow.GroupBackground`, `Flow.NodeBorder`, `Flow.NodeText`). Its `Content` is drawn in the area, under the nodes it holds.

| Property | Type | Default | Description |
|---|---|---|---|
| `Header` / `HeaderTemplate` | `object?` / `DataTemplate?` | `null` | Content of the header; no header when `null`. |
| `MovesContent` | `bool` | `true` | The nodes inside follow the group; `false` moves it alone. |
| `CanResize` | `bool` | `true` | Resize handles when selected; `MinWidth` / `MinHeight` (120 / 80) bound them. |

```xml
<DataTemplate x:Key="wpflow-node-frame">
    <flow:GroupNode Header="{Binding Data}" />
</DataTemplate>
```

## MiniMap

Overview of the graph; clicking or dragging recentres the viewport. Place it in the `Content` of `FlowView`, or elsewhere with `Flow="{Binding ElementName=Flow}"`.

Default values: 200 × 150, bottom right, margin of 15. Resize with `Width`/`Height`, reposition with `HorizontalAlignment`/`VerticalAlignment`/`Margin`. Colours: `Flow.MiniMapBackground`, `Flow.MiniMapNode`, `Flow.MiniMapNodeSelected`, `Flow.MiniMapMask`.

| Property | Type | Default | Description |
|---|---|---|---|
| `NodeColor` / `NodeStrokeColor` | `Func<Node, Brush?>?` | `null` | Colour and outline per node (`nodeColor`, `nodeStrokeColor`); a `null` result = theme. |
| `NodeStrokeWidth` / `NodeBorderRadius` | `double` | 2 / 3 | Outline and corner radius. |
| `NodeRenderer` | `Action<DrawingContext, Node, Rect>?` | `null` | Free drawing of a node (`nodeComponent`). |
| `MaskColor` | `Brush?` | `null` | Veil outside the view; `null` = `Flow.MiniMapMask`. |
| `Pannable` / `Zoomable` / `InversePan` / `ZoomStep` | `bool` / `bool` / `bool` / `double` | `true` / `false` / `false` / 10 | Dragging recentres the view, the mouse wheel zooms (`zoomable`), inverted direction, sensitivity. |
| `NodeClick` event (`MiniMapNodeClickEventArgs`) | | | Click on a node of the minimap. |

## FlowControls

Buttons for zoom in, zoom out, fit (`FitView`) and lock (`IsLocked`), and optionally the zoom level. Placed at the bottom left by default; the view it drives is the one that contains it, or `Flow="{Binding ElementName=Flow}"`. Colours: `Flow.Controls*`. The padlock reflects `FlowView.IsLocked` (including when it is changed elsewhere).

Every button has a UI Automation id (`ZoomIn`, `ZoomLevel`, `ZoomOut`, `FitView`, `Lock`) and takes its tooltip and UI Automation name from a label property, so an application translates the control by setting its labels (or a `Style`):

```xml
<flow:FlowControls ShowZoomLevel="True" ZoomInLabel="Hineinzoomen" ZoomOutLabel="Herauszoomen" ZoomLevelLabel="Auf 100 % zoomen"
                   FitViewLabel="Einpassen" LockLabel="Sperren" UnlockLabel="Freigeben" ZoomLevelFormat="{}{0:0} %" />
```

| Property | Type | Default | Description |
|---|---|---|---|
| `ShowZoom` / `ShowFitView` / `ShowInteractive` | `bool` | `true` | Shows the zoom, fit and lock buttons. |
| `Orientation` | `Orientation` | `Vertical` | Layout of the buttons. |
| `ExtraContent` | `object?` | `null` | Additional buttons (`ControlButton`), before the lock. |
| `AnimationDuration` | `TimeSpan` | 0 | Transition of zooms and fit. |
| `FitViewOptions` | `FitViewOptions?` | `null` | Options of the fit button (otherwise those of the view). |
| `ShowZoomLevel` | `bool` | `false` | Shows the zoom level between the zoom buttons; a click on it zooms to 100%. |
| `ZoomLevelFormat` | `string` | `{0:0}%` | Composite format of the zoom level, given the zoom in percent; applied with the culture of `Language`. |
| `ZoomLevelText` | `string` (read-only) | — | The zoom level as shown. |
| `ZoomInLabel` / `ZoomOutLabel` / `ZoomLevelLabel` / `FitViewLabel` | `string` | `Zoom in` / `Zoom out` / `Zoom to 100%` / `Fit view` | Tooltip and UI Automation name of each button. |
| `LockLabel` / `UnlockLabel` | `string` | `Lock` / `Unlock` | Text of the lock button while the view is unlocked / locked; the current one is `LockButtonLabel` (read-only). |
| events | | | `ZoomedIn`, `ZoomedOut`, `ZoomLevelClicked`, `FitViewClicked`, `InteractiveChanged` (`bool`: true = unlocked). |

## FlowPanel

`ContentControl` that anchors its content to a position of the overlay. Equivalent of `<Panel position="…">`.

| Property | Values |
|---|---|
| `PanelPosition` | `TopLeft` (default), `TopCenter`, `TopRight`, `CenterLeft`, `CenterRight`, `BottomLeft`, `BottomCenter`, `BottomRight` |

Default margin: 15.

```xml
<flow:FlowPanel PanelPosition="TopRight"><Button Content="Save" /></flow:FlowPanel>
```

## NodeResizer

Resize handles of a node (4 corners, 4 sides), visible when the node is selected. Place it in the root `Grid` of the template, **after** the card and **before** the handles; the node's content must stretch.

| Property | Type | Default | Description |
|---|---|---|---|
| `NodeMinWidth` / `NodeMinHeight` | `double` | 60 / 40 | Minimum size. |
| `NodeMaxWidth` / `NodeMaxHeight` | `double` | ∞ | Maximum size. |
| `KeepAspectRatio` | `bool` | `false` | Keeps the width/height ratio while resizing. |
| `ShowResizer` | `bool` | `true` | False: handles hidden (`isVisible`). |
| `AutoScale` | `bool` | `false` | Handles of constant size on screen whatever the zoom (`autoScale`). |
| `Variant` | `ResizerVariant` | `Handle` | `Handle` (squares at the corners) or `Line` (lines on the sides). |
| `ShouldResize` | `Func<ResizeDirection, Rect, bool>?` | `null` | Refuses a proposed size. |
| events `ResizeStarted`, `Resizing`, `ResizeEnded` | `NodeResizeEventArgs` | | Handle, starting and current rectangle. |
| `Accent` | `Brush` | blue #3367D9 | Colour of the corner handles. |

`Thumb? GetThumb(ResizeDirection)` gives access to each handle (interface tests). Each gesture emits a `NodeResizeChange`; the history records the state at the start of the gesture.

## NodeToolbar

`ContentControl` displayed next to the node when it is selected. Equivalent of `<NodeToolbar>`.

| Property | Type | Default | Description |
|---|---|---|---|
| `ToolbarPosition` | `Position` | `Top` | Side of the node. |
| `Offset` | `double` | 10 | Distance from the node. |
| `Align` | `ToolbarAlign` | `Center` | `Start`, `Center`, `End` along the side. |
| `IsToolbarVisible` | `bool?` | `null` | Forces visibility; `null` = visible when the node is selected. |

Style: background `Flow.ControlsBackground`, rounded corners, shadow.

## EdgeToolbar

Toolbar of an edge (`<EdgeToolbar>`): visible when the edge is selected. Place it in a label template (`EdgeLabelTemplate`, `wpflow-edge-label-{type}`) or an edge template; the `DataContext` is the `Edge` (or an `EdgeRenderContext`). Properties: `ToolbarPosition` (`Top`), `Offset` (10), `IsToolbarVisible` (`bool?`).

## BackgroundLayer

A background pattern: `new BackgroundLayer(Variant, Gap, Color, Size, LineWidth, Offset)`. To overlay with `FlowView.AdditionalBackgrounds` (several `<Background id="…">`).


## NodeHost

Internal container of a node (public for automation and tests). Useful properties: `Node`, `IsSelected` (usable in a `Trigger` of the style), `ShowOutline`, `OutlineCornerRadius` (0 by default: outline with square corners; a positive value rounds the outline).

## BackgroundVariant, ColorMode, PanelPosition

```csharp
enum BackgroundVariant { None, Dots, Lines, Cross }
enum ColorMode { Light, Dark }
enum PanelPosition { TopLeft, TopCenter, TopRight, CenterLeft, CenterRight, BottomLeft, BottomCenter, BottomRight }
```

## SelectionToolbar

Toolbar of a multiple selection: appears above the bounding rectangle of the selected nodes when at least `MinSelected` (2) of them are selected. With `NodeIds` (list of identifiers), it follows these nodes and is displayed as soon as one of them is selected; `IsToolbarVisible` forces visibility. Place it in the overlay of `FlowView` (or `Flow="{Binding ElementName=Flow}"`); properties `MinSelected`, `Offset` (10).

## NodeRotator

Rotation handle ("Rotatable Node" example): a round grip above the node, visible when it is selected; dragging it rotates the node around its centre by writing `Node.Rotation` (degrees), with history. Shift rounds to `SnapAngle` (15°). Place it in the root `Grid` of the template. The handles and edges stay attached to the unrotated positions, as in React Flow.

## NodeResizeControl

Free resize handle (`<NodeResizeControl>`): a `Thumb` that you style (`Template`, `Content`) and place wherever you want in the template, with the `Direction` it drives (`TopLeft`…`Bottom`). Same settings as `NodeResizer`: `NodeMinWidth`/`Height`, `NodeMaxWidth`/`Height`, `KeepAspectRatio`, `ShouldResize`, events `ResizeStarted`, `Resizing`, `ResizeEnded`.
