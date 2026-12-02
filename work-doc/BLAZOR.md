# Blazor version (`blazor` branch)

Goal: the same graph editor as the WPF version, rendered by Blazor (HTML/SVG), on top of the `Wpflow.Core` core (immutable model, changes, edge paths, viewport, connections, JSON, clipboard, layout). No graph logic is duplicated: only the rendering and the gestures are specific to Blazor. User documentation: [doc/blazor.md](../doc/blazor.md).

**Status: functional parity with WPF is reached** (see "Remaining gaps" for what differs on purpose or cannot be verified here).

## Structure

- `src/Wpflow.Blazor` — Razor component library (net8.0, `Microsoft.NET.Sdk.Razor`, depends on `Microsoft.AspNetCore.Components.Web`, so usable in Blazor Server **and** WebAssembly); static resources `_content/Wpflow.Blazor/wpflow.css` and `wpflow.js`.
- `demo/blazor-shared/` — the `Demo` component and its style sheet, shared by the two hosts (`_content/demo-blazor-shared/demo.css`).
- `demo/blazor/` — Blazor Server host: `ASPNETCORE_ENVIRONMENT=Development dotnet run --project demo/blazor --urls http://localhost:5189` (in `Production`, the library resources are not served).
- `demo/blazor-wasm/` — Blazor WebAssembly host (development server): `dotnet run --project demo/blazor-wasm --urls http://localhost:5190`.
- `tests/Wpflow.Blazor.Tests` — xUnit + bUnit (net8.0): `dotnet test tests/Wpflow.Blazor.Tests`.
- `tests/Wpflow.Blazor.E2E` — xUnit + Playwright driving the **installed Chrome** (no browser download) against the demo run for real: `dotnet test tests/Wpflow.Blazor.E2E` (both hosts, 14 scenarios each).

## Architecture

- **Logic shared with WPF**: the search of the targeted handle, the edge ends, the movement constraints, the selection (click, rectangle, announcements), the history, the deletion, the wheel, the auto-scrolling, the fitting, the virtualization, the minimap, the z-indexes, the rotation, the keyboard arrows and the markers come from `Wpflow.Core/Interaction/` (see `ARCHITECTURE-DECISIONS.md`). The Blazor `FlowView` only keeps the gestures (pointer via JS), the HTML/SVG rendering and the `EventCallback`s.
- **Same state model as React Flow and the WPF version**: `FlowView` translates the interactions into `NodeChange` / `EdgeChange`, publishes them (`OnNodesChange` / `OnEdgesChange`) then, if `AutoApplyChanges`, applies them with `Changes.Apply` and raises `NodesChanged` / `EdgesChanged` (`@bind-Nodes`, `@bind-Edges`, `@bind-Viewport`).
- **Files of `FlowView`** (partial class): `FlowView.razor` (markup: backgrounds, memoized layer of the SVG edges, of the nodes and of the labels, selection box), `FlowView.razor.cs` (data, lifecycle, JS callbacks, rendering: virtualization, markers, edges and their cache, minimap), `FlowView.Options.cs` (parameters and events), `FlowView.Gestures.cs` (pan, drag, connection, reconnection, resizing, rotation, selection rectangle, auto-scrolling), `FlowView.Editing.cs` (changes, selection, deletion, clipboard, history, keyboard, double-click / menu / hover), `FlowView.Api.cs` (animated viewport, queries, JSON, export), `FlowTypes.cs` (event arguments, measurement DTOs); components `FlowLayer` (memoization), `FlowNodeHost` (one node), `FlowHandle`, `FlowDefaultNode`, `NodeResizer`, `NodeResizeControl`, `NodeRotator`, toolbars, `FlowControls`, `FlowMiniMap`, `FlowPanel`.
- **Rendering**: a root `div`, a `wf-viewport` layer transformed by the `Viewport` (CSS `translate` + `scale`), an `svg` for the edges (paths drawn by `EdgePathProviders`, SVG markers, wide click areas), the nodes as `div`s positioned by `transform` (absolute positions, `NodeOrigin`, rotation), edge labels in HTML. The background is an SVG `pattern` shifted by the viewport (several layers possible).
- **Rendering performance**: a pan step only changes the transform of the layer, and `FlowLayer` then redoes neither the nodes nor the edges, including when the parent listens to the viewport and redraws (`FlowView.Layer.cs`; the minimap rectangles follow the same rule). With `OnlyRenderVisibleElements`, the layer is only redone if an element must appear (display zone) or disappear (keep zone). Measured in WebAssembly in Chrome (855 nodes all visible, development configuration): a pan step 280 to 520 ms → about 17 ms. Each edge and each label is likewise memoized (`FlowLayer` per edge, `EdgeView.Stamp`; key: edge, ends, the two nodes, types; settings in `EdgeSettings()`), the wire is outside the layer, a render of the parent that changes nothing keeps it (the elements are compared one by one), and the measurements split into messages are applied once. On this graph: loading 78 → 9 s, drag 1,820 → 300 ms per step; what remains is mostly the walk through the layer (parameters of each `FlowNodeHost` and `FlowLayer`). Witnesses: `LayerReuseTests`, `EdgeReuseTests`; each node is a component (`FlowNodeHost`) that only renders if its `Node`, its style, its class or its template has changed; the path of an edge is cached as long as the edge, its ends and the settings of the view are unchanged (moving a node only redoes its edges); the handles update by themselves during a wire. An ordinary render redoes the layer; a change made while the application is notified of a view movement, or in a render that only moves the view, must go through `Refresh()` (or `_forceLayer`). Measurement (bUnit, Release, 1,500 nodes and 1,499 edges, `PerfTests`): a pan step 101 → 33 ms, moving a node 184 → 70 ms. These times mostly include the work of bUnit. With a rendering engine that ignores the batches (only the cost of the library and of Blazor's comparison), same graph: a pan step 0.07 ms and 2 KB allocated, moving a node 7 ms and 2.2 MB. To keep it that way: the copies in absolute coordinates, the styles and the classes of the nodes are only redone when their node changes, and a handle only looks for its state while a wire is being drawn.
- **Minimal JS bridge (`wpflow.js`)**: `ResizeObserver` to measure the nodes and their handles (in batches, divided by the zoom) → `NodeDimensionsChange`; container rectangle; wheel (non-passive listener); pointer capture and tracking of the movements during a gesture; two-pointer pinch; press indicators (`nodrag`, `nopan`, `DragHandle`, HTML control) sent before the Blazor event (`OnPressInfo`); keys to neutralize (Space, arrows, Ctrl+A/Z/Y); export: capture of the actual render (`saveImageFromDom`: the layer is cloned with its computed styles in a `foreignObject`, then rasterized) or simplified vector drawing (`saveImage`).
- **Gestures in C#**: computed in flow coordinates (the auto-scrolling near the edges, a 16 ms timer, therefore stays correct); thresholds per gesture; history recorded at the start of a change (drag, resize, rotate, delete, connect, paste, reconnect).
- **The costly listeners (hover, context menu, pointer movement outside a gesture) are only attached if a handler exists**: otherwise Blazor Server would send every event to the server.
- **Theme**: CSS variables `--wf-*` (`Dark="true"` for the dark theme).

## Parity with the WPF version

Done: everything `ECART-XYFLOW.md` covers on the interface side, except the points of the following section: interaction options, keyboard, pan / zoom / pinch, drag (thresholds, snapping, extents, multiple selection, `DragHandle`), connection (strict / `Loose`, view and handle validators, radius, click-to-connect, reconnection, customizable line with its path), selection (click, Shift/Ctrl, partial / full rectangle, `SelectionOnDrag`), resizing (`NodeResizer`, `NodeResizeControl`), rotation, clipboard, undo/redo, deletion (`OnBeforeDelete`, descendants), child nodes / groups, edges (5 types, custom types and templates, labels, custom markers, marker options, animation, interaction), toolbars (node, edge, selection), panels, controls (lock), minimap (colors, pannable, zoomable, click), stackable backgrounds, virtualization, ARIA and selection announcements, events (clicks, double-clicks, menus, hover, drag, connection, viewport movement, init, errors, drop), instance API (animated viewport, queries, updates, JSON, faithful image export).

## Remaining gaps

| Item | Reason |
|---|---|
| MVVM adapter (`NodesSource`, mappings, `IFlowController`, `IFlowHistory`) | ✅ shared logic in the core; the `EventCallback`s take the place of commands, see [doc/blazor.md](../doc/blazor.md#mvvm) |
| Image export | 🟡 the render is captured by the browser (Chrome verified); content that cannot be serialized to SVG (canvas, video, images from another origin) does not appear; `vector: true` gives the simplified drawing |
| Screen readers (Narrator, NVDA, VoiceOver) | not verifiable here: ARIA roles and the `aria-live` region are verified by the tests, not with a reader |
| Browsers other than Chrome | tested manually on Firefox and Edge |
| NuGet publication | `release.yml` packs and publishes `Wpflow.Blazor` with `Wpflow.Core` and `Wpflow.Wpf` (same version, taken from the tag); the first tag published after merging the `blazor` branch will create the package |

## Tests

- `tests/Wpflow.Blazor.Tests`: 151 bUnit tests without a browser (common base: `FlowViewTestContext`); the JS bridge is simulated (soft mode) and the callbacks that JS would call (`OnMeasured`, `OnPointerMove`, `OnPointerUp`, `OnWheel`, `OnPinch`, `OnRootRect`) are invoked directly. Rendering, measurement, drag, pan, zoom, connection, selection, deletion, markers, theme, invariant culture, history, clipboard, resizing, rotation, reconnection, click-to-connect, validators, keyboard, pan buttons, selection rectangle, lock, extents, events, edge / label / wire templates, toolbars, panels, controls, minimap, backgrounds, markers, virtualization, z-index, origin, JSON, export, auto-scrolling. `PerfTests` displays the render times without ever failing.
- `tests/Wpflow.Blazor.E2E`: 28 scenarios (14 × Blazor Server and WebAssembly) in a real Chrome: measurement and drawing of the edges, drag and undo, connection, wheel and pan, cursor in a node (`input`: the node does not move), `DragHandle`, selection / resizing / rotation, keyboard (select all, arrows, delete), selection rectangle, automatic scrolling near the edge, touch pinch, theme / controls / lock, PNG export (real PNG file of at least 8 KB), re-centering by the minimap. `WPFLOW_E2E_OUT=path.png` copies the exported image to look at it.

## To do

Nothing planned. To watch: performance beyond a few thousand nodes (enable `OnlyRenderVisibleElements`), and screen readers.

## Pitfalls encountered

- A Razor library hosted both in Server and in WebAssembly must reference the `Microsoft.AspNetCore.Components.Web` package, not `FrameworkReference Microsoft.AspNetCore.App` ("no runtime pack for browser-wasm").
- The static resources of a library are served under `_content/{project name}/`: `demo-blazor-shared` for the project of the same name (not its namespace).
- Blazor does not call `SetParametersAsync` on a component without parameters when its parent re-renders: minimap, controls, selection bar and handles subscribe to `FlowView.Rendered`.
- Numbers in the markup go through `FlowView.F` (invariant culture), otherwise the French culture writes commas in the styles and SVG attributes.
- `dotnet sln add` (SDK 11) refuses to add a project in the `src` solution folder: the Blazor projects are at the root of the solution (`--in-root`).
- An `EventCallback` without a delegate does not attach the listener: it is used for the optional hover handlers (a null `Func` triggers a nullability warning).
- Capturing the pointer on the root retargets the `click`: the HTML controls of the nodes are therefore excluded from tracking (no capture) and only select the node.
- A Razor `ProjectReference` needs `GlobalUsings.cs` for `Wpflow.Core` in the C# files (the `_Imports.razor` files only apply to `.razor` files).
- Memoizing a parent component (`FlowLayer`) without redoing its children requires that any change other than a pan step forces the layer (`Refresh()`); a child component whose state changes alone (handle) must subscribe to `Rendered`.
- A pinch test must start from a low enough zoom: the view starts fitted (≈ 1.5) and the maximum zoom is 2.
