# 11. Performance and accessibility

*React Flow equivalent: Performance, Accessibility.*

## Performance

### Measurements

Taken in the demo (`WPFLOW_PERF=N`), default nodes, one edge per node, on the development machine. These are orders of magnitude, not guarantees:

| | 3,000 nodes | 5,000 nodes, `OnlyRenderVisibleElements` | 20,000 nodes, `OnlyRenderVisibleElements` |
|---|---|---|---|
| First display + measurement | 3.5 to 3.8 s | 0.4 s | 0.4 s |
| Moving a node (per frame) | 65 to 95 ms | 9 to 12 ms | 24 ms |
| Panning the view (per frame) | 65 to 90 ms | 9 to 13 ms | 26 ms |
| Managed memory added | +32 MB (≈ 11 KB/node) | +6.8 MB | +8.4 MB |
| Working set added | +84 MB | +13 to 18 MB | +21 MB |

### Enabling virtualisation

```xml
<flow:FlowView OnlyRenderVisibleElements="True" />
```

Only the nodes and edges near the visible area have a visual element: those in the view plus 300 px are displayed, those already displayed are kept hidden up to 900 px (so they are not recreated on every back-and-forth pan), the others **do not exist** — neither in visual memory, nor in layout, nor in rendering. One exception, so that coming back does not recreate them: elements that went further are still held hidden. `RetentionLimit` bounds them: by default 1,000 nodes and 1,000 edges in WPF, and 500 nodes in Blazor (see [Blazor](../blazor.md)); with `RetentionLimit="0"`, none is held and they are removed at once, which saves memory but recreates them on return. Selected nodes always stay displayed. So it is not only a speed gain: memory no longer grows with the total number of nodes (see the measurements below). Enable it from about 1,000 nodes.

When many elements come into the view at once (zooming out), they are created by batches (100 nodes and 200 edges at a time in WPF, 50 and 100 in Blazor), those closest to the center of the view first, so that the interface keeps drawing and answering: the graph fills up over a short moment instead of freezing.

**Known limitation**: a node is only measured once it has been displayed. Nodes never seen remain without dimensions, so `FitViewOnInit`, `FitView()` and the minimap only know the measured nodes. For a large virtualised graph, give an explicit size:

```csharp
new Node(id, position, "default", data, FixedWidth: 150, FixedHeight: 40)
```

### What Wpflow already does for you

- Node measurements are **batched**: N measured nodes = a single update (without this, loading was quadratic).
- An update only recalculates the nodes whose reference or absolute position has changed, and the edges connected to them.
- An edge whose path, ends and style have not changed is neither re-parsed nor redrawn; each edge is a single element that draws itself.

### Tips

- Keep node templates light: the cost per node mainly comes from the number of visual elements (a handle, an edge and a selection outline are each drawn by a single element).
- Avoid `Effect`s (drop shadows) on hundreds of nodes; one effect per card remains reasonable.
- Do not rebuild the whole list when a single node changes: `Flow.Nodes.Select(n => n.Id == x ? n with { … } : n)` keeps the reference of the others.

## Accessibility

### Keyboard

Everything can be done without a mouse: Tab / Shift+Tab to go through the nodes, arrow keys to move them, Delete, Ctrl+A, Esc, Ctrl+Z / Ctrl+Y. See [Interactions](09-interactions.md#keyboard).

### UI Automation

| Control | Peer | Exposes |
|---|---|---|
| `FlowView` | `FlowViewAutomationPeer` | A `Pane` named "Flow diagram" (or `AutomationProperties.Name`) |
| `NodeHost` | `NodeHostAutomationPeer` | A `ListItem` named after `Data` (text) or the `Id`, with the **SelectionItem** pattern (`Select`, `AddToSelection`, `RemoveFromSelection`) |
| Edge (drawn path or template) | `EdgeAutomationPeer` | A `ListItem` named after `Edge.AriaLabel`, then `EdgeAriaLabelProvider`, else "Edge from A to B"; `AutomationId` `edge-{id}`; the **SelectionItem** pattern, like the nodes |
| `FlowControls` buttons | (WPF buttons) | `AutomationId` `ZoomIn`, `ZoomLevel`, `ZoomOut`, `FitView`, `Lock`; their names are the label properties (`ZoomInLabel`…), to translate ([components](../reference/components.md#flowcontrols)) |

Name your flow:

```xml
<flow:FlowView AutomationProperties.Name="Validation process" … />
```

For a node with a custom template to be announced clearly, set `AutomationProperties.Name` on the root of its template.

> The peers are checked by code tests; they have not been tested with a real screen reader (Narrator, NVDA).

### Contrast and themes

The dark theme (`ColorMode="Dark"`) is provided; override the `Flow.*` keys for a high-contrast theme. Colours never carry information on their own (animated and selected edges also change style).

### Touch

Two-finger pinch zooms (`ManipulationDelta`); single-finger dragging moves nodes or the view through the mouse events promoted by WPF.

Next: [Saving and JSON](12-serialization.md).
