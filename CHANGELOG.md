# Changelog

## Unreleased

### Added

- WPF: the controls `FlowControls`, `MiniMap`, `FlowBackground`, `NodeToolbar`, `FlowPanel`, `EdgeToolbar`, `SelectionToolbar`, `NodeResizer`, `NodeResizeControl` and `NodeRotator` are no longer `sealed`: derive from them to change their behavior (override `OnApplyTemplate`, `OnRender`, etc.).
- Core: `GraphHistory` is no longer `sealed` and its members are `virtual`: derive from it to change how undo and redo keep their states.

- WPF: edges have a UI Automation peer, `EdgeAutomationPeer` (drawn path and template alike): a `ListItem` named after `Edge.AriaLabel`, then `EdgeAriaLabelProvider`, else "Edge from A to B", with the `AutomationId` `edge-{id}` and the SelectionItem pattern (`Select`, `AddToSelection`, `RemoveFromSelection`), like the nodes. They are children of the `FlowView` peer.
- Core: `SelectionOps.EdgeName`, the accessible name of an edge shared by both views; `ConnectionSearch.FindCandidate` takes `anywhereOnNode`.
- WPF and Blazor: `ConnectAnywhereOnNode` (default `false`). When no handle lies within `ConnectionRadius`, a wire released over the box of a node connects to the compatible handle of that node that makes the shortest link, the one closest to the start of the wire (the innermost node, for nested ones). New gestures `handle.drag-to-node` and `connect-anywhere.handle.drag-to-node` in the gesture matrix.
- WPF and Blazor: `FlowControls` can be translated. The texts of the buttons are properties (`ZoomInLabel`, `ZoomOutLabel`, `FitViewLabel`, `LockLabel`, `UnlockLabel`), used for the tooltip and the UI Automation name (WPF) or the `title` and `aria-label` (Blazor). Each button has an id: `AutomationProperties.AutomationId` in WPF, `data-testid` in Blazor (`ZoomIn`, `ZoomOut`, `FitView`, `Lock`).
- WPF: `DeleteKeyEnabled`, as in Blazor; WPF and Blazor: `ClipboardShortcutsEnabled` (Ctrl+C, Ctrl+X, Ctrl+V).

### Changed

- **Behaviour change**, WPF and Blazor: with `NodesSource` or `EdgesSource`, `HistoryEnabled`, `DeleteKeyEnabled` and `ClipboardShortcutsEnabled` are `false` unless the application sets them. These settings let a key press rewrite, remove or add ViewModels without the application asking. To keep the previous behaviour, set them: `HistoryEnabled="True" DeleteKeyEnabled="True" ClipboardShortcutsEnabled="True"` (a value set locally, by a style or by a binding wins, before or after the source). `Undo()`, `DeleteElements`, `Copy()`, `Cut()`, `Paste()`, the routed commands, the controller and an application `History` are not affected.
- WPF: the tooltip of the lock button of `FlowControls` is `Lock` or `Unlock`, after the state, as in Blazor (it was `Toggle interactivity`). Blazor: the `title` of the fit button is `Fit view`, like its `aria-label` (it was `Fit`).

- WPF: the text of `FlowCommands.Undo`, `Copy`, `Cut` and `Paste` (`RoutedUICommand.Text`, shown by a `MenuItem` bound to the command) was in French; it is now `Undo`, `Copy`, `Cut` and `Paste`.

## 1.3.0

### Performance (WPF, loading and dragging large graphs)

Measured on a graph of 2,000 default nodes and 1,999 edges, without virtualization (one machine, UI thread):

- WPF: the brushes of the built-in themes (`Themes/Light.xaml`, `Themes/Dark.xaml`) and their fallbacks are frozen. A brush that is not frozen keeps the list of every element that uses it, copied to grow at each new user: loading 2,000 nodes allocated about 190 MB, now about 68 MB, and took about half as long. **Behaviour change**: changing such a brush in place (`((SolidColorBrush)flow.FindResource("Flow.Edge")).Color = …`) now throws; redefine the key in `FlowView.Resources` instead, as documented.
- WPF: when `Nodes` is replaced by a list with the same ids in the same order (a drag step, a selection, measured sizes), only the nodes that are new objects are looked at, and only the edges of those nodes are redrawn, found by node instead of by walking every edge. Without a tree (`ParentId`), an origin or `OnlyRenderVisibleElements`; otherwise the whole graph is walked, as before.
- WPF: the node canvas (`PART_Nodes`, now an internal `Canvas`) places again only the nodes that moved, instead of all of them at each step. A custom template that keeps a plain `Canvas` works as before.
- WPF: a node or an edge only writes the properties that change (position, size, z-order, selection, brushes).
- Together, the time spent by the library in a step that drags one node went from about 2 ms to about 0.8 ms, and a selection from about 2 ms to about 0.5 ms; dragging 50 nodes allocates 160 KB per step instead of 230 KB, a selection 39 KB instead of 63 KB.
- WPF: the rectangles of `MiniMap` are kept in child visuals, one per block of 50 nodes, instead of being drawn again in `OnRender` at each frame, which sent every rectangle to the render thread again: a pan with the minimap shown took about 4.7 ms per frame at 2,000 nodes, now about 0.2 ms whatever the size. Its rectangles are compared without boxing (about 94 KB per frame at 2,000 nodes), and the bounds of the graph are computed without copying the nodes.
- WPF: the bounds drawn by `MiniMap` no longer add the position of the parent twice for nested nodes (`ParentId`).
- Core: `Changes.Apply` with 8 changes or more that only update nodes or edges (moves, sizes, selections) indexes only the ids it changes, instead of every element of the list.

### Performance (Blazor, dragging and selecting in large graphs)

Measured on the same graph, without virtualization, outside the browser (the .NET work of the view and of the Blazor renderer, no DOM):

- Blazor: the handles no longer follow every render of the view. Each `FlowHandle` subscribed to it, so a graph of 2,000 nodes called 4,000 handles after each render (and their subscription copied the list of the previous ones each time). They now look at their state only while a wire is drawn, and once after.
- Blazor: without `OnlyRenderVisibleElements`, a drag step only looks again at the edges of the nodes that moved, instead of looking up both nodes and both handles of every edge. Without a tree (`ParentId`) or an origin; otherwise every edge is looked at, as before.
- Blazor: the blocks of nodes, edges and labels keep their content and their keys from one render to the next, instead of new delegates, closures, boxed keys and strings for each block at each render; the settings of the edges are compared without being boxed; changes that select nothing (a drag step) no longer have the selection looked for again in every node.
- Blazor: without `OnlyRenderVisibleElements`, a render whose nodes have the same ids in the same order as at the previous one, none hidden (a drag step, a selection, a measurement), only composes again the nodes that are new objects, and writes the edges it redrew into their blocks, instead of walking every node and every edge to gather, compare and place them. Without a tree (`ParentId`), an origin or `NodeAriaLabelProvider`; otherwise every node is looked at, as before.
- Blazor: the settings of a handle are compared without reflection: the equality of the record boxed its `EventCallback` and read its fields by reflection, for each handle of the dragged node at each step.
- Core: `DragSelection.CollectStart`, called at each press on a node, only indexes the nodes by id when a selected node has a parent; it no longer throws on duplicate ids (which are not supported).
- Together, a step that drags one node went from about 2.9 ms to about 0.95 ms and 60 KB to 45 KB allocated, and a click that selects a node from about 4.2 ms to about 1.85 ms and 157 KB to 61 KB.

### Performance (ViewModels bound with `NodesSource` and `EdgesSource`, WPF and Blazor)

- Core: re-reading a ViewModel that notified only makes a new record for a property whose value changed; it used to make one for each mapped property, and one for the data. A burst of notifications, and the re-reading of the ViewModels after a gesture writes to them, find their elements in one pass that stops once they are all found, instead of indexing every element of the list.
- On 2,000 nodes bound to ViewModels (WPF), moving 50 of them from the ViewModels allocates about 200 KB per frame instead of 305 KB.

### Performance and fix (Blazor pinch on touch screens)

- Blazor: a two-finger pinch no longer asks anything of .NET while the fingers move. It used to move the view at each `pointermove`, one per finger: two renders per frame (and two round trips in Blazor Server), and every other position computed from a finger that had moved and one that had not. The script now moves the layer and the background once per frame. On a graph of 1,000 nodes (WebAssembly, processor slowed four times, one machine), a pinch frame went from about 120 ms to about 60 ms.
- Blazor: a pinch is measured from where it started (as in React Flow): the point between the fingers stays between them, and past `MinZoom` or `MaxZoom` the fingers must come back to the limit before the zoom follows them again, so that still fingers no longer make it oscillate.
- **Behaviour change**: during a pinch, `ViewportChanged` and `OnMove` are raised when the fingers pause (0.2 s) or lift, no longer at each movement; the minimap, the controls and, with `OnlyRenderVisibleElements`, the new elements follow at that moment, as does the selection toolbar.
- Blazor: new `JSInvokable` method `FlowView.OnPinchView`, called by the script. `OnPinch` remains but the script no longer calls it.

### Fixed

- JSON (`GraphSerializer`): node handles are written and read in React Flow's `handles` field (`Node.Handles`); a custom marker without options is written as a plain string (`"markerEnd": "dot"`), as React Flow expects, instead of `{ "type": "dot" }`; a marker's `orient` is written as text (`"45"`), as in React Flow, and read from text or a number; `style.strokeWidth` is also read from a CSS length (`"2px"`). The documents written before are still read.
- Blazor, aligned on WPF: `AddEdges` skips an edge whose id or connection already exists (`GraphQueries.AddEdge`) instead of adding a duplicate; `Paste` deselects in a change of its own before the pasted elements are added; `Copy` with nothing selected keeps the clipboard instead of emptying it; `Cut` does nothing on a locked view; a change of `HistoryLimit` applies after the first undoable change too; with an application `History`, `Undo` and `Redo` are always delegated to it, whatever its `CanUndo` and `CanRedo` say.
- Blazor: a `FlowHandle` that shows a `Port` and was pressed before its node was measured started its wire without a handle id; it now uses the port's id.
- Blazor: a `FlowView` removed while its script was still loading (a page left at once, an example replaced right after it opened) no longer calls the script on an element that no longer exists, which raised a `JSException` ("Invalid value used as weak map key"); it now releases the script instead.
- Blazor: dragging, resizing or rotating a node drew nothing until the release when no parent redrew the view at each step: a `NodesSource` whose ViewModels do not notify `X` and `Y` (the ports example), or `Nodes` without `@bind-Nodes`. The view now draws the step itself when nothing else did.

### Documentation site

- The code of each example can be edited and run again in the browser: it is compiled there, Razor then C#, against the same assemblies as the site. The compiler (about 13 MB, `demo/docs-site-compiler`) is only downloaded at the first run.
- The examples are now under `/examples` (was `/exemples`), with English ids (`first-graph`, `controlled-state`, `custom-nodes`, `sub-flows`, `layout`, `connections`, `computing`). Links to the old addresses lead to the "Page not found" page.

### Changed (breaking)

- WPF and Blazor: `IFlowHistory` moves to `Wpflow.Core`. It was declared twice, identically, as `Wpflow.Wpf.IFlowHistory` and `Wpflow.Blazor.IFlowHistory`; a ViewModel shared by a WPF and a Blazor front end now implements one interface, and both views run the same history and clipboard code. **To migrate**, add `using Wpflow.Core;` where you implement or name `IFlowHistory` (or write `Wpflow.Core.IFlowHistory`), then rebuild; an assembly compiled against an earlier version and not rebuilt throws a `TypeLoadException` when it loads the type.
- Core: `SourceAdapter<T>` is constrained to `where T : class, IFlowElement` (it was `where T : class`). Its only types are `NodeSourceAdapter` and `EdgeSourceAdapter`, so code that uses them is unchanged. **To migrate**, generic code of yours that names `SourceAdapter<T>` adds `IFlowElement` to the constraints of its `T`; compiled against an earlier version and not rebuilt, such code throws a `TypeLoadException` on its first call.
- WPF: with `NodesSource`, a node template `wpflow-node-{type}` gets `Node.Data` as its `DataContext` instead of the `Node`: the ViewModel itself, or the property mapped by `DataPath`. Bindings lose their `Data.` prefix (`{Binding Title}` instead of `{Binding Data.Title}`). **To migrate**, remove `Data.` from the bindings of these templates (`{Binding Data}` becomes `{Binding}`, `DataContext.Data.X` becomes `DataContext.X`); a binding to another member of the `Node` (`Id`, `Selected`…) maps that member onto the ViewModel or binds to the host (`{Binding IsSelected, RelativeSource={RelativeSource AncestorType=flow:NodeHost}}`). A binding left unchanged fails without an exception: it shows nothing and WPF writes a binding error to the debug output. Without `NodesSource`, templates still get the `Node`. Setting or removing `NodesSource` switches the nodes already shown.

### Added

- Core: `IFlowElement`, what `Node` and `Edge` have in common (`Id`, `Type`, `Data`, `Selected`, `Selectable`, `Deletable`, `Hidden`, `ZIndex`, `AriaLabel`), to write code that handles either one once. The view's own helpers for nodes and edges now share it.
- WPF and Blazor: ports as ViewModels, as the connectors of Nodify. A node ViewModel lists its ports in `Inputs` and `Outputs` (`NodeMapping.InputsPath`, `OutputsPath`), and the `Source` and `Target` of an edge ViewModel may hold them: the view finds the node and the handle. `Handle.Port` (`FlowHandle.Port`) shows a port, whose id becomes the handle id: its text, its `Id` property or a generated id (`FlowPorts.IdOf`). A reconnection or an undo writes the port back, and `Connection.SourcePort` / `TargetPort` give the ports to the validators and to `ConnectCommand`. Core: `NodeSourceAdapter.PortOf` and `PortAt`; the overload of `ConnectionSearch.Validate` added in this version takes the node adapter instead of a lookup function.
- WPF: `PortNode`, and Blazor: `FlowPortNode`, a ready-made node with a header and one row per port, the inputs on the left and the outputs on the right, each with its handle. A port is drawn hollow while no edge ends at it, and filled once connected.
- WPF: `Handle.IsConnected`, and Blazor: the class `wf-connected` on a handle, say whether a visible edge ends at it (an edge without a handle id counts for the handle it is drawn to), as the `IsConnected` of a Nodify connector. The view keeps it up to date; a binding `Mode=OneWayToSource` copies it into the port ViewModel.
- WPF and Blazor: Alt+click on a handle deletes its edges, as Nodify disconnects a connector; `DisconnectHandle(nodeId, handleId, type)` does it from code. It deletes as `DeleteElementsAsync` / `DeleteElements` do: non-deletable edges stay, `BeforeDelete` / `OnBeforeDelete` can refuse, and in WPF an `EdgesDeleteCommand` removes the link ViewModels. Nothing happens when the view is locked. New gestures `handle.alt-click` and `locked.handle.alt-click` in the gesture matrix.
- WPF and Blazor: the gesture table, `FlowView.Gestures` (a `FlowGestureMap`, like `EditorGestures.Mappings` of Nodify): `CutEdges` (default `Alt+Click`, dragged on the background), `DisconnectHandle` (default `Alt+Click` on a handle) and `SplitEdge` (off by default; `DoubleClick` as in Nodify, or a single click). A `FlowGesture` is a left-button press with exact modifier keys and a click count, written as text (`"Ctrl+Alt+Click"`, `"DoubleClick"`); `FlowGestureMap.Parse` and type converters read `Gestures="CutEdges=Ctrl+Alt+Click; SplitEdge=DoubleClick"` in XAML and settings, `None` turning a gesture off. Core: `FlowGesture`, `FlowModifiers`, `FlowGestureMap`. New gestures `no-cut.pane.alt-drag` and `no-disconnect.handle.alt-click` in the gesture matrix.
- WPF and Blazor: reroute points, the `KnotNode` of Nodify. A node of type `knot` is drawn as a small dot (`KnotNode` in WPF, `FlowKnotNode` in Blazor) whose two handles sit at its centre: dragging it bends the edges that pass through it. `SplitEdge(edgeId, at)` puts one on an edge, replacing it with an edge that ends at the knot (same id, label and selection) and one that starts from it, as one step of the history; the `SplitEdge` gesture of the gesture table does it with the mouse (off by default). Core: `EdgeSplitting.Split` and `EdgeSplitting.KnotType`. New gesture `edge.double-click-split` in the gesture matrix.
- WPF and Blazor: a ready-made grouping node, the `GroupingNode` of Nodify: `GroupNode` (WPF, a `ContentControl`) and `FlowGroupNode` (Blazor), to place in a node template. A header above a translucent area; the nodes that lie entirely inside it follow it when it is dragged or moved with the arrow keys, without being its children (`MovesContent = false` moves it alone). It stays behind the nodes of its level, even selected, and shows resize handles when selected (`CanResize`). Core: `DragSelection.AddGroupContents` and a `NodeZOrder.Compute` overload with `isGroup`.
- WPF and Blazor: the cutting line of Nodify. Alt + drag on the background draws a red dashed line, and the edges it crosses are deleted on release, as they are drawn by their path provider (curves included); without a move it stays a click on the background, and when the view is locked it pans. `CutEdges(from, to)` does it from code. It deletes as `DeleteElementsAsync` / `DeleteElements` do (non-deletable edges stay, `BeforeDelete` / `OnBeforeDelete` can refuse, `EdgesDeleteCommand` in WPF). WPF: the line is the new template part `PART_CutLine` (a `Line`; a template without it cuts without drawing). Blazor: an `svg.wf-cut-line`. New gestures `pane.alt-drag-cut` and `locked.pane.alt-drag` in the gesture matrix.
- WPF and Blazor: `ConnectStartEventArgs.Port` and `Model` give the port and the node ViewModel a wire leaves (with `NodesSource`), as the pending connection of Nodify; in WPF, `ConnectEndEventArgs.FromPort` and `FromModel` give them again when the wire is released (in Blazor, `ConnectEndEventArgs.From` holds them).
- WPF: an edge can be drawn by the implicit `DataTemplate` of the type of its model, as the nodes: when there is no `wpflow-edge-template-{type}` template, the view looks for a `DataTemplate` whose `DataType` is that type or one of its base classes. The model is the ViewModel of the edge with `EdgesSource`, else `Edge.Data`; strings and primitives are not looked up. The `DataContext` is still the `EdgeRenderContext`, whose new `Model` property holds the model. **Behaviour change**: an implicit template of that type declared for another list now also draws the edges that carry it.
- Blazor: `EdgeTemplate` draws the edges whose type is not in `EdgeTemplates` (a `switch` on `context.Model` picks the drawing by ViewModel type), and `FlowDefaultEdge` draws the default path for the other cases. `EdgeRenderContext.Model` holds the ViewModel of the edge with `EdgesSource`, else `Edge.Data`.
- WPF and Blazor: a property named by `NodeMapping` or `EdgeMapping` that a ViewModel type lacks, or whose type the view cannot use, is reported once per type and property instead of being ignored silently: error event with code `mapping` (`ErrorOccurred`, `OnError`) and trace output. Core: `MappingWarning`, `SourceAdapter<T>.Warnings` and `Warned`.
- WPF and Blazor: optional interfaces `IFlowNodeModel` (`Id`, `X`, `Y`) and `IFlowSelectable` (`IsSelected`): a ViewModel that implements them is read and written without reflection while the mapping keeps these names (about 2.3 times faster to write a drag back and read it, with 2,000 nodes).
- WPF and Blazor: the `Source` and `Target` of an edge ViewModel may hold the node ViewModels instead of their ids (`new LinkVm(taskA, taskB)`). The view reads their id from `NodesSource`, whatever the order in which the sources are set, and writes the node ViewModel back on a reconnection or an undo when the property is typed for it. Core: `EdgeSourceAdapter` takes the node adapter (new constructor) and `SourceAdapter<T>.Refresh` reads the source again.
- WPF and Blazor: with `NodesSource`, `Connection.SourceModel` and `Connection.TargetModel` give the ViewModels of the two nodes to the validators, the connect event (`ConnectRequested`, `OnConnect`) and `ConnectCommand`. Core: `ConnectionSearch.Validate` has an overload that takes them.
- WPF and Blazor: `NodeMapping.PositionPath` maps the position of a node as one point property instead of `X` and `Y`: a `System.Windows.Point`, an `XYPosition`, a `System.Drawing.PointF`, a `Vector2`, or any type with numeric `X` and `Y` and a constructor `(x, y)` or writable `X` and `Y`. A drag or a resize writes a new value of that type. When it is set, `XPath` and `YPath` are ignored.
- WPF and Blazor: `IdPath` is optional. A ViewModel without that property, or whose value is empty, gets an id generated by the view, kept as long as the object stays in the source; an edge created by a connection keeps the id the view gave it. A link can thus be only its two ends. Before, such ViewModels all had the empty id and only the first one was shown.
- WPF: a node can be rendered by the implicit `DataTemplate` of its data, as in an `ItemsControl`: when there is no `wpflow-node-{type}` template, the view looks for a `DataTemplate` whose `DataType` is the type of `Node.Data` or one of its base classes. Its `DataContext` is `Node.Data` (with `NodesSource`, the ViewModel itself), so its bindings need no `Data.` prefix, and the node type does not have to be mapped. The keyed template still wins; strings and primitives are not looked up, so a label in `Data` keeps the default node. **Behaviour change**: an implicit template of a ViewModel type declared for another list (in `App.xaml`, for example) now also renders the nodes that carry it.
- WPF and Blazor: `RetentionLimit` sets how many elements are held, hidden, once they are far from the view with `OnlyRenderVisibleElements` (by default 1,000 nodes and 1,000 edges in WPF, 500 nodes in Blazor). `0` holds none.

### Performance (Blazor, panning back and forth with virtualization)

- Blazor: with `OnlyRenderVisibleElements`, up to 500 nodes that are no longer displayed keep their element, out of the layout, and come back without a new component, element or measurement. On round trips of 600 to 3,000 pixels (500 and 2,000 nodes, WebAssembly, one machine), the CPU time went down by 15 to 22 % and the longest frame from 57-76 ms to 40-64 ms; a drag costs the same. Not the edges.
- **Behaviour change**: such a node stays in the page, with the classes `wf-node wf-held` and `display:none`. A style or a script that counts `.wf-node` should skip `.wf-held`. Its node template stays alive, and receives the changes of the node.

### Performance (WPF, zoom and pan with virtualization)

- WPF: with `OnlyRenderVisibleElements`, zooming and panning cost much less. On a graph of 2,000 nodes, a zoom frame went from 9.7 to 0.6 ms and a pan frame from 0.96 to 0.09 ms (`benchmarks/Bench.Wpf`, one machine). Three changes:
  - the graph is only walked again once the view has travelled 100 pixels, as in Blazor, instead of at each change of `Viewport`;
  - an element is only created once it is to be displayed (view plus 300 px), no longer in the whole 900 px keep zone;
  - the elements that leave the keep zone are held, hidden, and used again on return (at most 1,000 nodes and 1,000 edges; not animated edges). Code that walks the visual tree may therefore find collapsed `NodeHost`s far from the view, and fewer elements near it.
- WPF: with virtualization, changing an edge appearance property (`EdgeStroke`, `EdgeStrokeThickness`…), the color mode, or measuring a node again without a change of size no longer creates and displays every edge of the graph.
- WPF: the text of a default or group node follows a change of `Node.Data`.

### Performance (WPF, a group moved through its ViewModels)

- WPF: with `NodesSource` / `EdgesSource`, a burst of ViewModel changes no longer replaces `Nodes` / `Edges` once per `PropertyChanged`. The first change is applied at once, those that follow in the same dispatcher operation are applied together, in the next operation or as soon as the view is read (`Nodes`, `Edges`, the selection, the instance API). Moving 50 nodes of 2000 by their `X` and `Y` took 27 ms per frame. The events that follow the later changes (`SelectionChanged`…) are now raised at that moment, and a binding to `Nodes` or `Edges` sees them then.
- Core: `SourceAdapter<T>.Defer` and `Flush()`, which the WPF view uses for this; without `Defer`, nothing changes.

### Performance (Blazor edges coming into the view)

- Blazor: edges that come into the view or leave it (virtualization, batches) no longer make Blazor create again the elements of the other edges: they are grouped by their position in `Edges` instead of their rank among the drawn ones. Zooming out on a graph of about 1000 edges created some 4200 edge elements for 970 shown.

## 1.2.2

### Fix (Blazor JS bridge after an upgrade)

- Blazor: the component imports its script as `_content/Wpflow.Blazor/wpflow.js?v={build}`. A browser that had cached the script of an earlier version could give it to the new code, which then failed with "Could not find '…'". A bUnit test that sets up the module by its exact path must now match the start of it.

### Change (virtualization creates elements by batches)

- With `OnlyRenderVisibleElements`, WPF and Blazor no longer create every element that comes into the view in one go, which froze the interface when zooming out on a large graph. A pass creates at most 100 new nodes and 200 new edges in WPF, 50 and 100 in Blazor, starting with those closest to the center of the view; the others follow right after, between frames and input. Code that reads the created elements immediately after changing the viewport or the graph may therefore not find all of them yet.

### Added (asynchronous connection validation)

- `IsValidConnectionAsync` (`Func<Connection, CancellationToken, Task<bool>>`) on `FlowView`, in WPF and Blazor: a validation that can call a server or a database. It runs after the synchronous checks and only for a connection that passed them. While the wire hovers a handle it runs in the background, the handle is `HandleConnectionStatus.Pending` (new value; class `wf-pending` in Blazor, `ConnectionState.IsValidating`) and the token is canceled when the wire leaves the handle or the gesture ends. If the button is released before the answer, the view waits for it. A validator that throws refuses the connection. Core: `Connections.IsValidAsync` and `ConnectionSearch.ValidateAsync`.

### Change (texts in English)

- Every text the libraries produce is now in English instead of French. An application, a test or a screen reader script that matches these texts must be updated:
  - Blazor: the controls ("Zoom in", "Zoom out", "Fit view", "Lock" / "Unlock" for the title and accessible name), the accessible name of the editor ("Graph editor"), the default accessible name of an edge ("Edge from {source} to {target}"), the announcements of the selection ("Selection cleared", "{n} elements selected", "{name} selected") and the title of the rotation handle.
  - WPF: the texts of the routed commands of `FlowCommands` ("Zoom in", "Zoom out", "Fit the graph", "Redo", "Select all", "Clear selection", "Delete selection").
  - Core: the messages of the `JsonException` raised by `GraphSerializer` ("Node without id.", "Edge without source."…) and of the `InvalidOperationException` raised by `NodesSource` / `EdgesSource` when a graph is loaded without a factory.
- The documentation, the XML comments, the demos, the tests and the scripts are in English too.

### Fix (WPF `TranslateExtent`)

- WPF: a position refused by `TranslateExtent` no longer comes back. The view used to keep the requested position under the limited one, so removing or widening the limit, or resizing the view, could make it jump away from the graph. It now stays where it is shown, as in Blazor.

### Performance

- Blazor: with `OnlyRenderVisibleElements`, zooming out on a large graph no longer freezes while the new nodes are measured. The next batch now waits for the browser to paint a frame, so the measurements of hundreds of nodes no longer pile up into a single render, and the nodes of a batch are observed with one JavaScript call.

- Large graphs, Blazor: the minimap only redraws the blocks of 50 nodes that changed, so dragging a node no longer redraws every rectangle. At 1,000 nodes, a drag that auto-scrolls went from about 5 to about 14 frames per second; at 3,000 nodes, from about 2 to about 9.
- Blazor: auto-scrolling (node drag, wire, selection box) waits for each step to finish before starting the next, so the steps of a large graph no longer pile up and starve the browser, and it draws the view and the gesture once per step instead of twice.
- Blazor: edges outside the view are skipped before their ends are resolved, and with `OnlyRenderVisibleElements` the graph is only walked once the view has travelled 100 pixels. Panning, zooming out and pulling a wire at 3,000 nodes went from about 14 to about 25 frames per second.
- Blazor: with `OnlyRenderVisibleElements`, zooming out with the wheel no longer creates the nodes that come into the view at each step: the view keeps following the wheel and they are created once it stops. Zooming out from the fit to the whole 3,000-node graph went from 25 steps of about 1.2 seconds each to steps of about 0.1 second, then a single pass of about 4 seconds.
- Blazor: after a zoom with the wheel, what was drawn stays until something else changes the view or the graph, so zooming in and back out no longer removes and creates thousands of elements again (at 3,000 nodes, about 2.8 seconds to remove and 2.5 seconds to create).
- Blazor: with `OnlyRenderVisibleElements` and `FitViewOnInit`, nodes that announce their size (`InitialWidth`/`InitialHeight`) are fitted without being rendered first, and nothing is drawn until the size of the view is known, so opening a large graph only creates the nodes that are in view. In the docs-site large graph, opening 1,000 nodes went from 3.5 to 2.0 seconds and 3,000 nodes from 12.2 to 6.5 seconds. Nodes without an announced size are still all rendered once to be measured, and the first fitting uses the announced sizes. WPF: `FitViewOnInit` with `OnlyRenderVisibleElements` also fits from the announced sizes; before, it never fitted when some nodes were far from the first view, since they are never created and so never measured.
- Blazor: with `OnlyRenderVisibleElements`, the edges that are off the view are remembered from one step of a drag to the next, and only those of the nodes that moved are looked at again; they are looked at again once the view has travelled 100 pixels, and always if a node has a parent. The view also no longer indexes its nodes a second time at each render of a parent that listens to `NodesChanged`. A node drag step at 3,000 nodes takes about 52 ms of .NET instead of 76; in the browser, a drag went from about 9 to about 11 frames per second and a drag that auto-scrolls from about 9 to about 13.
- Large graphs, WPF: the minimap keeps its rectangles from one frame to the next, so a pan only moves them and a moved node redraws its own block. At 3,000 nodes, a pan step went from about 40 ms to 7 ms and a node drag step from about 40 ms to 8 ms; the image is unchanged. A `NodeRenderer` is still called at each frame, as are `NodeColor` and `NodeStrokeColor`.
- Blazor: a drag step costs less CPU on large graphs. The nodes and edges are given to Blazor by blocks of 50, so only the blocks that changed are compared, and work repeated for unchanged elements (node index, set of rendered nodes, edge stacking order, edge ends) is skipped. With a parent that re-renders, dragging one node among 1,000 nodes and 999 edges went from about 4.6-7 ms of .NET per step to 2 ms, and among 5,000 nodes from about 40 ms to 6 ms; moving every node costs the same as before.
- WPF, Blazor and Core: dragging nodes and drawing the selection rectangle allocate less memory at each step. Edge paths are built on the stack (a smooth step path goes from 856 to 304 bytes per call, a bezier from 464 to 184); the paths are unchanged.
- Documentation: [Blazor](doc/blazor.md) explains how to enable WebAssembly ahead-of-time compilation, with the measured trade-off (about 3 times faster drag steps with 1,000 nodes and 999 edges, 2.7 MB to 4.9 MB of compressed framework files).

### Tests and tooling

- The WPF self-tests pass again (581 checks in Windows Sandbox): the translateExtent example no longer starts its drag on the minimap, and three texts left in French made two scenarios and two hostile-condition checks fail. The button of the table node in the Blazor scenarios reads "clicks", as its test expects.
- Dependencies: ReactiveUI 28.0.0 in `Wpflow.Wpf.Tests` (Dependabot). `CLAUDE.md` is shorter.

## 1.2.1

### .NET 10 target

- `Wpflow.Core` also targets `net10.0`, `Wpflow.Wpf` also targets `net10.0-windows`, and `Wpflow.Blazor` also targets `net10.0` (its `Microsoft.AspNetCore.Components.Web` reference is 10.0 on that target). The `net8.0` and `net472` / `netstandard2.0` targets are unchanged.

The three packages (`Wpflow.Core`, `Wpflow.Wpf`, `Wpflow.Blazor`) share the same version number. At `dotnet pack`, package validation compares the API with the published version (`PackageValidationBaselineVersion` in `Directory.Build.props`): a removed API makes the build fail, unless the break is declared in `CompatibilitySuppressions.xml`.

## 1.2.0

### Fix (Blazor navigation)

- Blazor: when leaving a page that contains a graph (per-page interactivity, improved navigation), the JS bridge could call the view that had already been destroyed, which logged an error in the console ("There is no tracked object with id…"). A view removed from the page no longer sends anything.

### .NET Framework and .NET Standard targets

- `Wpflow.Core` also targets `net472` and `netstandard2.0` (so .NET Core 2.0 and later), with a dependency on `System.Text.Json` 8 on these two targets. The `net8.0` version is unchanged: no dependency, with the native APIs.
- `Wpflow.Wpf` also targets `net472`. Selection announcements to screen readers are not emitted there. WPF does not exist on .NET Core 2.x.
- An application on .NET Core 2.x must set `SuppressTfmSupportBuildWarnings` (see the [quick start](doc/learn/01-quickstart.md)).
- `Wpflow.Blazor` stays on `net8.0`.

### Additions

- The three packages have an icon (`PackageIcon`, source `assets/logo.svg`).
- `GraphUtils.GetHandleSide(node, position)`: the side a handle faces once its node is rotated.

### Fixes (rotated nodes)

- WPF and Blazor: edges did not follow a rotated node (`Node.Rotation`). Their end point, the direction they leave from, the wire of a connection in progress and the search for the targeted handle now take the rotation into account. `GraphUtils.GetHandlePosition` and `GetHandleCenter` return the point as it is displayed; the `HandleInfo`s remain expressed in the unrotated node.
- Blazor: the handles of a rotated node were measured from its bounding rectangle, so they were in the wrong place.

### Fixes (Blazor controlled mode)

- Blazor: with `AutoApplyChanges="false"`, a connection still requested the addition of the edge through `OnEdgesChange` after `OnConnect`; an application handling both created two overlapping edges. Only `OnConnect` is now raised, as in WPF. If your application relied on that addition request, create the edge in `OnConnect`.

### Fixes (Blazor groups)

- Blazor: the frame of a `group` node did not take the height given by `FixedHeight` (it stayed at 80 px), and the children seemed to leave the group. It now fills the node.

### Fixes (Blazor background and virtualisation)

- Blazor: the `BackgroundVariant.Cross` background only showed corners (┌), the pattern tile cutting off the crosses. The default half-length of the crosses goes from 6 to 3, as in WPF.
- Blazor: with `FitViewOnInit="false"`, `OnlyRenderVisibleElements` never turned on. Virtualisation now takes effect as soon as the size of the view is known; an edge between nodes never measured is discarded based on their assumed size, as in WPF.

### Performance (Blazor, large graphs)

Measured in WebAssembly in Chrome, 855 nodes and 908 edges all visible: a panning step goes from 280 to 520 ms per frame to about 17 ms.

- A parent that listens to `ViewportChanged` (`@bind-Viewport`), `OnMove`, `OnMoveStart`, `OnMoveEnd` or `OnStateChange` no longer rebuilds all nodes and edges at each step.
- `OnlyRenderVisibleElements`: the layer is only rebuilt when an element must appear or disappear, with the same keep margin as in WPF.
- Pressing and releasing the background, or holding Space, no longer rebuilds the layer.
- The minimap no longer redraws its rectangles at each panning step.

Same graph, with an edge template and a parent listening to dragging and hovering (development configuration):

| Gesture or step | Before | After |
|---|---|---|
| Loading (controlled mode) | 78 s | 9 s |
| Dragging a node, per step | 1,820 ms | 300 ms |
| Wire being drawn, per step | 990 ms | 140 ms |
| Selection rectangle, per step | 1,270 ms | 150 ms |
| Hovering the background, per step | 620 ms | 55 ms |

- Each edge and each label is memoised, like nodes: moving a node only redraws its edges.
- The measurements of a large graph, which the JS bridge splits into dozens of messages (`MeasuredNode.More`), are applied only once: a single change (`OnNodesChange`) instead of one per message.
- The minimap only redraws its rectangles when nodes change (not when virtualisation makes some appear), and only attaches a click handler to them if `OnNodeClick` is listened to. "Performance" page of the documentation site, 1,000 nodes with virtualisation (development configuration, no listening parent and no template): panning the view 119 → 83 ms per step, zoom 480 → 306 ms. Dragging a node there stays around 200 to 240 ms: the minimap accounts for about half of it.
- The wire of a connection is drawn outside the layer; hovering, the selection rectangle and parent renders that change nothing no longer rebuild it.

### Behaviour changes (Blazor)

- An edge template (`EdgeTemplates`) or label template (`EdgeLabelTemplate`) is only called again if its edge, its ends, one of its two nodes or a view setting changes, or if it is re-declared (a new delegate). A template that reads the state of the parent or of another node must receive that state through the data.
- The wire of a connection now passes above the nodes, as in WPF (it used to pass below). It is in its own `svg` (`wf-connection-layer`).
- During a view change, the parent's render no longer redraws edge and label templates that would read its state (node templates already behaved this way): pass that state through the data, or re-declare the template. The same rule applies to the minimap's `NodeColor`.
- With `OnlyRenderVisibleElements`, edges close to the view (300 px) are drawn in advance, as nodes are.
- `OnStateChange`, when only the view moves, is raised just before rendering instead of after.

### Fixes (hostile integration conditions)

- Blazor: under a parent with `transform: scale()`, clicks, dragging, panning, pinching, the minimap and fitting landed off target. The JS bridge now gives the layout size of the view and the scale of its parents (`OnRootScale`).
- Blazor: after content inserted above the graph (with no size change or scrolling), a drop or a hover landed off target. The position is now re-read when the pointer enters and during a drag-and-drop.
- Blazor: a global CSS rule on `svg` (`max-width: 100%`, icon size) erased edges or shrank the minimap; a `min-width` on `button` widened the controls.
- Blazor: after deleting the node that had focus, the keyboard (Ctrl+Z) could no longer reach the view.
- Blazor: on a freshly loaded page, or for a very brief gesture, the last movement before release was lost: node or view stopped short of the mouse, connection not made.
- Blazor Server: a button released during a circuit outage never arrived; the node stayed in a dragging state after reconnection. The JS bridge now re-sends the end of the gesture until the server responds (`OnGestureLost`).
- WPF: an exception thrown by a handler during a connection left the mouse captured by the view, which no longer responded to the next click.
- WPF: a closed view stayed in memory as long as its ViewModels (`NodesSource`, `EdgesSource`), its `SelectedNodes` / `SelectedEdges` collection or its `History` lived. These subscriptions are now weak.

### Behaviour changes

- `NodeSourceAdapter` and `EdgeSourceAdapter`: the source no longer holds the adapter. The views keep it themselves; code that creates an adapter directly must keep a reference to it for as long as it must track the source.

## 1.1.0

### Breaking changes

> This minor version contains an API break, chosen instead of a 2.0.0.

- `EdgeGeometry.Options` is removed, together with the corresponding fifth parameter of the constructor and of `Deconstruct`. A custom path provider (WPF or Blazor) that read it now reads `geometry.Edge?.PathOptions`.

### Behaviour changes

Both views now behave the same way, with WPF as the reference.

- Blazor: a double click on a node or an edge gives click, double click, click (previously click, click, double click). The last two events arrive in the same handler: a click handler that undoes what the double click did does it before any render.
- Blazor: a right click on a selection raises `OnSelectionContextMenu`, then `OnNodeContextMenu` for the targeted node (previously only the first).
- Blazor: `SelectAll()` and Ctrl+A now also select edges, and hidden nodes, as in WPF.
- Blazor: in controlled mode (`AutoApplyChanges="false"`), the view no longer keeps a history.
- WPF: in controlled mode, `CanUndo` stays false (`Undo` already did nothing there).
- WPF, MVVM: undo and redo now rewrite all mapped properties into the ViewModels, not only position, selection, size and ends. A change your code made after the gesture is not undone.
- Blazor: `NodeDragThreshold`, `ConnectionDragThreshold` and `PaneDragThreshold` default to 1 px, as in WPF (3 before), and `ReconnectRadius` to 24 px (10).
- WPF and Blazor: a press stays a click as long as the pointer does not move more than 4 px away, or beyond the drag threshold if it is larger. The greatest distance travelled counts: a drag brought back to its start is not a click.
- WPF and Blazor: reconnection only starts on the first movement. A click near the end of an edge is a click on the edge.
- WPF: pulling a handle from which no connection can start (locked view, non-connectable node or handle) no longer moves the node or the view.
- WPF: with `SelectNodesOnDrag` false, a dragged node stays unselected, as the documentation says (it used to be selected at the start of the drag).
- Blazor: a click on a node of a multiple selection keeps the selection; Ctrl + click on a selected edge no longer deselects it.
- Blazor: pressing an HTML control inside a node (`button`, `input`…) no longer selects the node.
- Blazor: a locked, non-selectable node, or one grabbed outside its `DragHandle` area, lets the drag move the view.
- Blazor: `Node.ExpandParent` now works, as in WPF (it was ignored). Dragging such a child beyond its parent enlarges the parent; to the left and at the top, the parent moves back and its other children stay in place on screen.
- Blazor: when both ends of an edge are within reach (short edge), pressing reconnects the nearer one, the target when they are equally close (it always reconnected the source).
- Blazor: the wheel on the minimap (`Zoomable`) zoomed twice as much per notch. With `ZoomStep` at 10, a notch zooms as on the surface, as in WPF. To get back the old sensitivity: `ZoomStep="5"`. Wheel scrolls expressed in lines are also converted to pixels, as on the surface.
- Blazor: with `ElementsSelectable` false, `SelectOnly` now only deselects, as in WPF.

### Additions

- **MVVM in Blazor**: `NodesSource`, `EdgesSource`, `NodeMapping`, `EdgeMapping`, `NodeFactory`, `EdgeFactory`, bound selection (`SelectedNodeItems`, `SelectedEdgeItems`, `SelectedNode`), `Controller` / `ControllerChanged`, `History`, `NodeModel` / `EdgeModel`, `ToJson(selector)`. `EventCallback`s take the place of commands.
- The MVVM logic is in the core (`NodeSourceAdapter`, `EdgeSourceAdapter`, `NodeMappingBase`, `EdgeMappingBase`); `NodeMapping` and `EdgeMapping` derive from them, with no change for existing code.
- MVVM: all properties of `Node` and `Edge` can be mapped (rotation, z-index, style, path and marker options, handle positions, extent, origin…).
- WPF: a command for each event that had none (hover, dragging, selection rectangle, reconnection, view movement, wheel, initialisation, errors, changes).
- WPF: `Deleted`, `SelectionChanged` and `NodesReady` events (with their commands); `AutoConnect`, `HistoryEnabled`, `HistoryLimit` settings.
- Blazor: `OnNodeMouseMove`, `OnEdgeMouseMove`, `OnPaneScroll`, `OnStateChange`; `AutoPanOnNodeFocus`, `EdgeHitWidth` settings; `NodesInitialized`, `CanPaste`, `IsViewportAnimating`, `IsConnecting`, `Zoom`, `AbsoluteNodes`.
- WPF: `ExportSvg()`, with the same drawing as in Blazor (`SvgExport` in the core).
- `EdgeGeometry.Edge`: path providers receive the edge being drawn (WPF and Blazor).
- Blazor: `NodeEventArgs.TargetData`, the `data-*` attributes of the clicked element inside a node.
- WPF: knowing which part of a node was clicked, double-clicked or targeted by the context menu. The attached property `FlowView.TargetData` marks an element of a template; `ElementEventArgs.TargetData` gives the nearest mark and `ElementEventArgs.OriginalSource` the pressed element.
- WPF: public methods that exist in Blazor are now on `FlowView`: `ApplyNodeChanges`, `ApplyEdgeChanges`, `ClearHistory`, `ClearSelection`, `SelectAll`, `SelectOnly`, `DeleteSelected`, `CenterOn(XYPosition)`, `FlowToScreen`, `GetIncomers`, `GetOutgoers`, `SetLocked`. They are synchronous, except `DeleteSelected`.
- WPF, MVVM: `EdgeMapping.DataPath`, `MarkerStartPath` and `MarkerEndPath`. The path and markers of an edge can depend on its ViewModel.
- WPF, MVVM: `FlowView.SelectionContextMenuCommand`, the command that was missing next to the `SelectionContextMenuRequested` event.
- WPF: `FlowView.UpdateNodeInternals(id)` re-measures a node whose handles were moved without a size change (the view does not detect this on its own; in Blazor it is automatic).
- WPF: `FlowView.CommandsReceiveEventArgs` (false by default) makes the click, double-click and context-menu commands receive the `ElementEventArgs`.

### Fixes

- Blazor: a double click on a node never arrived and zoomed the background.
- Blazor: the wheel on a `Zoomable` minimap did not stop the page from scrolling, and the browser logged an error in the console (`preventDefault` in a passive listener).
- Blazor Server: the SignalR circuit dropped at the first display as soon as a few dozen rich nodes (or a single 150-column table) were shown, the measurements going out in a single message of more than 32 KB. They are now sent in several messages.
- Blazor: edges did not follow handles that were moved, added or removed without a change of node size (reordered columns). The content of nodes is now observed and re-measured.
- Blazor: no `@onkeydown` set on a field inside a node ever fired (Enter, Escape…), because the JS bridge stopped key propagation.
- Blazor: a right click or a middle click cleared the selection and raised `OnPaneClick`, even on a node; `OnSelectionContextMenu` therefore was never raised after a real right click.
- Controlled mode: typing on an unselected node moved the old selection to its place until the new one was applied (`DragSelection.CollectStart`, WPF and Blazor; new overload with `additive`).
- WPF: `RenderToBitmap` / `SaveImage` captured the image with the current viewport instead of the whole graph. The image was offset, truncated or entirely white.
- WPF: when the view lost mouse capture in the middle of a gesture (dialog box, other application), `NodeDragStopped`, `ViewportMoveEnded`, `SelectionEnded`, `ConnectEnded` and `ReconnectEnded` were never raised, and nodes stayed marked `Dragging`. The gesture now ends as on a release in empty space.
- WPF: a double-click handler that opened a dialog box left the view capturing the mouse, and the node followed the mouse with the button released.
- WPF: a slightly shaky click was lost when a drag threshold exceeded 4 px.
- WPF: the second click of a two-click connection also raised `NodeClick`.
- WPF and Blazor: a simple click within `ReconnectRadius` of an edge end started a reconnection; in WPF, `EdgeClick` and the double click were swallowed.
- Blazor: `OnDrop` did not work in a browser (`dragover` was not cancelled).
- Blazor, controlled mode: `OnSelectionChange` was never raised.
- Blazor: a lost release (dialog box, other application) left the gesture following the mouse; an abandoned connection or reconnection did not raise `OnConnectEnd` / `OnReconnectEnd`.
- Blazor: reconnection raised neither `OnConnectStart` nor `OnConnectEnd` (`ConnectStartEventArgs.IsReconnection` tells them apart).
- Blazor: a click on the minimap, a toolbar or the second click of a connection also raised `OnPaneClick` and cleared the selection; with `OnNodeClick`, a click on a minimap node no longer moved the view.
- Blazor: a double click on a panel zoomed the graph, and on a button of a node raised `OnNodeDoubleClick`.
- Blazor: a right-button drag that moved the view then opened the context menu.
- Blazor: `OnPaneMouseEnter`, `OnPaneMouseMove` and `OnPaneMouseLeave` did not take hovered nodes and edges into account; as in WPF, the background is whatever is neither of them.
- Blazor: after pressing a toolbar, the next press could be ignored.
- WPF, MVVM: when a ViewModel adjusted or refused a value written by the view (a clamping setter, a locked element), the view kept its own. A ViewModel that raises `PropertyChanged` while the write happens is now read back.
- WPF, MVVM: `UpdateNode` and `UpdateNodeData` wrote nothing into the ViewModel; the view and the ViewModel diverged until the ViewModel's next change, which cancelled the update.
- WPF, MVVM: `UpdateEdge` and `UpdateEdgeData` only wrote the ends; the label, type, animation, selection and other mapped properties are now written too.
- WPF, MVVM: undoing the first resize of a node left its size in the ViewModel.
- WPF: `UpdateNode` silently did nothing until the view's template was applied (before the first display).
- Blazor: `ExportSvg` wrote an edge's own colour as is; it is now escaped.

### Performance

No change of API or behaviour. Measurements on 1,500 nodes (Blazor) and 2,000 nodes (WPF, core), Release.

- Blazor: a panning step allocates 2 KB instead of 284 KB (0.32 → 0.07 ms); moving a node allocates 2.2 MB instead of 4.2 MB (11 → 7 ms; with groups 13 → 8 ms).
- WPF: moving a node in a graph with groups allocates 0.7 MB instead of 2.1 MB (2.7 → 2.0 ms); only the absolute-coordinate copies of the nodes that moved are rebuilt. With a large selection, no string is rebuilt at each frame any more.
- WPF and Blazor: dragging a wire no longer builds the list of candidate handles at each movement (331 KB → 0.1 KB, 0.36 → 0.10 ms with 4,000 handles).

### Tests and publication

- Publication runs the Blazor end-to-end tests and the WPF real-mouse self-tests before `pack`.
- WPF self-tests return a failing exit code (an `FAIL` line, an exception or a timeout); `tests/run-wpf-selftests.ps1` chains them.
- `tests/run-wpf-selftests-sandbox.ps1` chains the same self-tests in Windows Sandbox, off screen: the desktop stays usable.
- `tests/consumers/run.ps1` installs the packages into fresh applications, outside the solution.
- End-to-end tests: `WPFLOW_BROWSER_CHANNEL` chooses the browser (for example `msedge`); `WPFLOW_SERVER_DEMO_TFM=net10.0` allows running the Server demo on a machine without the .NET 8 runtime.

## 1.0.1

- First version of `Wpflow.Blazor` (Server and WebAssembly).

## 1.0.0

- First version of `Wpflow.Core` and `Wpflow.Wpf`.
