# CLAUDE.md

Guidance for Claude Code in this repo.

## Overview

`wpflow` ports [xyflow](https://github.com/xyflow/xyflow) (React Flow) to WPF and Blazor: an interactive node/edge graph editor. Planning docs live in `work-doc/` (`ROADMAP.md`, `ECART-XYFLOW.md`, `ARCHITECTURE-DECISIONS.md`); check them before architectural changes.

- **Demo identity:** dark "workbench" (navy `#0B1A2B`, mint `#57DFA9`, sky `#5FBDF8`, Bahnschrift headings). Do not imitate reactflow.dev. Reference screenshot: `work-doc/screenshots/demo.png`.
- **Package icon:** `assets/logo.svg` → `assets/icon.png` (256×256, `PackageIcon` in `Directory.Build.props`). Regenerate the PNG when the SVG changes.
- **Docs:** `doc/` (English, Learn / API Reference / Examples). Keep in sync with the public API; every relative link in `doc/**/*.md` must resolve.
- **Docs site:** `demo/docs-site/` (Blazor WASM), published to GitHub Pages by `.github/workflows/pages.yml`. It embeds `doc/**/*.md`; menu from folders and `doc/README.md` order. Examples are one file each in `Examples/`, registered in `Components/ExampleCatalog.cs`. Readers edit and run them: `Playground/ExampleRunner.cs` lazy-loads `demo/docs-site-compiler` (Razor 6 + Roslyn, net8.0, with the reference assemblies of its own `ReferencePath` embedded); an example may only use what that project references, and the lazy-load list lives in both `docs-site.csproj` and `ExampleRunner.cs`. Keep `<base href="/" />` in `wwwroot/index.html`. No automated test covers it: after changes, publish and check under `/wpflow/` in a browser.

## Solution (`wpflow.sln`, Windows only)

- `src/Wpflow.Core` (net8.0, no WPF) — immutable model (`Node`, `Edge`, `HandleInfo`), viewport math, edge paths, `Changes.Apply`. New logic goes here first, with tests.
- `src/Wpflow.Wpf` (net8.0-windows) — WPF controls: `FlowView`, `NodeHost`, `Handle`, `EdgeLayer`, `FlowBackground`, `MiniMap`, `FlowControls`; styles in `Themes/Generic.xaml`.
- `src/Wpflow.Blazor` (net8.0, branch `blazor`) — Blazor Server/WASM on the core. `FlowView` is a partial class (`.razor`, `.razor.cs`, `.Options`, `.Gestures`, `.Editing`, `.Api`); `FlowLayer`/`FlowNodeHost` memoize rendering; JS bridge `wwwroot/wpflow.js`. Demos: `demo/blazor-shared` (component) hosted by `demo/blazor` (Server, run in `Development`) and `demo/blazor-wasm`. Tests: bUnit `tests/Wpflow.Blazor.Tests`; Playwright E2E in real Chrome `tests/Wpflow.Blazor.E2E`. Doc `doc/blazor.md`, status `work-doc/BLAZOR.md`.
- `demo/wpf/` (net10.0-windows; only the .NET 10 runtime is installed locally).
- `tests/Wpflow.Core.Tests` (net10.0 + net472) — core only.
- `tests/Wpflow.Wpf.Tests` (net10.0-windows + net472, STA helper `Sta.Run`) — MVVM adapter and selection; needs `InternalsVisibleTo`. `ViewParityTests` and `EventMatrixGuardTests` run on net10.0 only.

**Older targets:** Core also builds `net472` and `netstandard2.0`; Wpf also `net472`. Missing BCL APIs are `internal` polyfills in `src/Wpflow.Core/Polyfills/` (linked into Wpf) under their original names; or use `#if` (e.g. `Math.SinCos`). Never trade net8.0 performance for an old target. Keep `TypeForwarders.cs` (netstandard2.0 record `init` setters). Nullable warnings are checked on net8.0 only. On .NET Core 2.x apps set `SuppressTfmSupportBuildWarnings`; check via a scratch `netcoreapp2.0` app.

## Commands

```bash
dotnet build wpflow.sln
dotnet run --project demo/wpf
dotnet run --project demo/docs-site            # http://localhost:5191 (no .NET 8 runtime: DOTNET_ROLL_FORWARD=Major)
dotnet publish demo/docs-site -c Release -p:SiteBaseHref=/wpflow/ -o artifacts/site   # PowerShell (Git Bash rewrites /wpflow/)
dotnet test tests/Wpflow.Core.Tests
dotnet test tests/Wpflow.Wpf.Tests
dotnet test tests/Wpflow.Core.Tests --filter "FullyQualifiedName~EdgePathsTests"   # one class
```

**WPF visual and self-tests:**
- `WPFLOW_SCREENSHOT=<png> dotnet run --project demo/wpf` captures the window and exits.
- `WPFLOW_SELFTEST=1` drives the real mouse (drag, connect, reconnect, wheel, pan, select, undo/redo); log beside the PNG.
- `WPFLOW_PERF=N` (add `WPFLOW_PERF_VIRT=1` for virtualization) runs the perf spike, writes `.perf.log`.
- `WPFLOW_EXAMPLES=selftest` runs 60 checks in the examples window, logging `OK`/`FAIL`.
- These use real Win32 input: the window must reach the foreground and nothing else may touch the mouse. Never overwrite `work-doc/screenshots/demo.png` with a self-test run.
- All at once, failing on any `FAIL` line, exception or timeout: `powershell -File tests/run-wpf-selftests.ps1` (`-Only scenarios` takes one name). On a dev machine use `pwsh -File tests/run-wpf-selftests-sandbox.ps1 [-Only matrix]` (Windows Sandbox, own mouse/keyboard, off-screen, logs in `artifacts/selftest`; refuses to start while another sandbox runs). Do not run the direct script on someone's desktop without asking.
- Before tagging, run locally: the self-tests, the Blazor E2E and `tests/consumers/run.ps1` (`-Only wpf|blazor`; fresh `dotnet new` apps outside the solution, README quick-start code). CI and release only run the three unit projects (under 3 minutes).
- Without Chrome: `WPFLOW_BROWSER_CHANNEL=msedge`. Without .NET 8: `DOTNET_ROLL_FORWARD=Major WPFLOW_SERVER_DEMO_TFM=net10.0`.

**Schema editor and gesture matrix:**
- Test app: `tests/Scenarios.Shared` + `tests/Scenarios.Blazor{,.Server,.Wasm}`, driven by `ScenarioTests` in E2E (classes run six at a time, about 10 min on 8 cores / 32 GB; `-- xUnit.MaxParallelThreads=N` on a smaller machine). Timing-sensitive or heavy classes go in the `isolated` collection; every E2E class derives from `PagesTest`; the gesture matrix is split in two halves per host.
- `tests/Scenarios.Wpf` (`Runner.cs`, real mouse; each scenario in controlled then MVVM mode, `WPFLOW_MVVM=1`; `-Only scenarios`).
- Events and gestures: `tests/Scenarios.Shared/GestureMatrix.cs` (gesture → exact event sequence, the parity table) and `EventCatalog.cs` (enforced by `EventMatrixGuardTests`). WPF `MatrixRunner.cs` (`-Only matrix`, `WPFLOW_GESTURE=prefixes`); Blazor `MatrixTests.cs`. A new event or interaction needs its gesture there.
- Hostile conditions: `HostileRunner.cs` (`-Only hostile`, `WPFLOW_CONDITION=prefix`), `HostileTests.cs`, `ServerNetworkTests.cs`; `DelayProxy.cs` adds latency and cuts the circuit.

**Rules:**
- Long-lived objects (sources, selection collections, history) subscribe to others weakly.
- Public API changes go in `CHANGELOG.md`; `dotnet pack` validates against `PackageValidationBaselineVersion` (intended breaks in `CompatibilitySuppressions.xml`).
- Breaking changes in `Wpflow.Core` (API or behavior, e.g. `SourceAdapter<T>`) are acceptable whenever they bring a gain (simpler code, performance, safety): do not keep a weaker design for compatibility. Record each under "Changed (breaking)" in `CHANGELOG.md` with how to migrate, and add the suppression (`dotnet pack src/Wpflow.Core -p:ApiCompatGenerateSuppressionFile=true`).

## Architecture (WPF)

- **State flows through changes.** `FlowView.Nodes`/`Edges` are immutable lists. UI never mutates them: it builds `NodeChange`/`EdgeChange`, raises `NodeChangesRequested`/`EdgeChangesRequested`, and applies them via `Changes.Apply` if `AutoApplyChanges` (default true; `false` = controlled mode).
- **Layers in `PART_Viewport`** (a `Grid` with the `Viewport` matrix as `RenderTransform`): `EdgeLayer` (one self-drawing `EdgeVisual` per edge, lazy `EdgeLabel`s) → `Canvas` of `NodeHost`s → connection preview. `FlowBackground` is outside the transform (tiled `DrawingBrush`). `Content` is an overlay (`MiniMap`, `FlowControls`).
- **Mouse is centralized in `FlowView`** (`OnMouseLeftButtonDown/Move/Up`; modes Pan/DragNodes/Connect/Select), found by walking up from `e.OriginalSource`. Child controls that mark events handled keep working.
- **Node content:** `DataTemplate` keyed `wpflow-node-{Node.Type}` (DataContext = `Node`; view-model state in `Node.Data`); otherwise a default node with `input`/`output`/`default` handles.
- **Resizing:** `Node.FixedWidth/FixedHeight` set the size; `NodeResizer` (in the node template after the card, before the `Handle`s) emits `NodeResizeChange`.
- **Measurement:** `NodeHost` measures itself and its handles after layout (`RequestMeasure`, at `DispatcherPriority.Loaded`), reports to `FlowView.OnNodeMeasured` → `NodeDimensionsChange`. Edges wait for their endpoints.
- **Nested nodes:** `Node.Position` is relative to `ParentId`. `_nodeIndex` holds absolute coordinates (used by edges, handles, connections, minimap, selection box). `_rawIndex` (`_useRaw`) holds supplied positions for drag constraints (`ConstrainPosition`: `ExtentParent`, then `NodeExtent`). Z-index = depth. `Node.Origin`/`NodeOrigin` shift the top-left corner.
- **Virtualization** (`OnlyRenderVisibleElements`): hosts and visuals are created lazily: shown within 300 px, kept hidden to 900 px; beyond, held hidden in a bounded `RetentionPool` (`RetentionLimit`, 0 = off; WPF 1000 nodes and 1000 edges, Blazor 500 nodes), else absent. `_handleMap` keeps measured handles for absent nodes. Never-measured offscreen nodes are not created, so bounds/fit/minimap see only measured nodes.
- **Resources:** looked up with `TryFindResource` once per `EdgeLayer.Refresh` (`Resolver`): `wpflow-node-{type}` (DataTemplate, also for built-ins), `wpflow-edge-{type}` (`IEdgePathProvider`, overrides built-ins), `wpflow-edge-template-{type}` (DataTemplate + `EdgeRenderContext`, uses `EdgeTemplateVisual`), `wpflow-edge-label-{type}`, `wpflow-marker-{key}` (Geometry pointing +x; `Edge.MarkerEndKey/MarkerStartKey`). `Handle` draws itself unless it has a `Template`; `Width/Height` from a Style. Unit tests must assign the default style explicitly.
- **Themes:** `ColorMode` merges `Themes/Light.xaml` or `Dark.xaml` into `FlowView.Resources`. Code that draws reads colors via `FlowView.ThemeBrush("Flow.…")`; XAML uses `{DynamicResource Flow.…}`.
- **Input extras:** keyboard navigation, Space/middle-button pan, touch pinch (`ManipulationDelta`), `DropRequested` (palette drag and drop).
- **MVVM (`Wpflow.Core/Mvvm/`, both views):** `NodesSource`/`EdgesSource` + `NodeMapping`/`EdgeMapping` (reflection on property names; one table per property in `ModelBinding.cs`) feed `SourceAdapter<T>`, which projects ViewModels to records (unchanged records keep their reference) and writes applied changes back to ViewModels in `ApplyNodeChanges`/`ApplyEdgeChanges`. `Writing` suppresses echoes. In WPF, `SourceAdapter.Defer` applies the first notification of a burst at once and the rest together: view code that reads node state outside `Nodes`/`Edges` from a public entry point calls `FlushSources()` first. `SelectedNodes`/`SelectedEdges`/`SelectedNode` sync via `SelectionMirror`. Commands (`Mvvm/FlowView.Commands.cs`): `ConnectCommand`/`NodesDeleteCommand`/`EdgesDeleteCommand` replace the automatic action (their `CanExecute` is the validator); others notify. `Controller` (`IFlowController`, republished after a `OneWayToSource` binding nulls it), `History` (`IFlowHistory`), `Zoom` synced with `Viewport`. Undo/redo works with a source via record snapshots (`NodeSourceAdapter.Diff`); view-removed ViewModels are kept so undo re-adds the same object.
- **Parity is enforced:** `ViewParityTests` fails when an event or setting exists on one side only (add to both, or list with the platform reason). `EventCommandTests` requires a command per WPF event (`Mvvm/FlowView.EventCommands.cs`). Same gestures raise the same events in the same order on both sides (scenario journals).
- **`FlowView` partial files:** `FlowView.cs` (properties, model sync, measurement, selection, constraints), `.Input.cs` (mouse/keyboard/hover/wheel), `.Connect.cs` (connection line, candidates, validation, reconnect, selection box), `.Interaction.cs` (toggles, auto-pan, events), `.Options.cs` (dependency properties and events), `.Api.cs` (animated viewport, instance API, delete, copy/paste, image export), `.Extras.cs` (backgrounds, portal), `Mvvm/*`. Gestures are computed in flow coordinates (`_mouseStartFlow`) so auto-pan stays correct. Hidden nodes/edges are skipped by edge ends, box selection, candidates and fit.
- **Shared interaction logic (`Wpflow.Core/Interaction/`):** both views call the same pure helpers (`ConnectionSearch`, `EdgeEndpoints`, `NodeConstraints`, `DragSelection`, `SelectionOps`, `GraphHistory`, `GraphDeletion`, `WheelInput`, `AutoPan`, `ViewFitting`, `Virtualization`, `MiniMapMath`, `NodeZOrder`/`EdgeZOrder`, `NodeRotation`, `KeyboardMove`, `EdgeMarkerMath`, enums and `FitViewOptions` in `FlowEnums.cs`). **New interaction logic goes there first, with tests in `Wpflow.Core.Tests/InteractionTests.cs`.** WPF behavior, covered by real-mouse self-tests, is the reference. One exception: the Blazor pinch is computed in `wpflow.js` while the fingers move (no .NET per frame, tested in Playwright).
- **Shared but not public (`Wpflow.Core/Interaction/Shared/`):** `ViewLogic`, `SelectionTracker`, `ParentExpansion`, `VirtualizationRule`, `BlockCache`, `NearestBatch`. Compiled into Core (tested there) and linked into Wpf and Blazor. Do not replace with `InternalsVisibleTo` between packages.
- **Per-frame code** (drag, pan, pulled wire) must not allocate per element: reuse a node's absolute copy while the node and its position are unchanged (`_previousRaw`; Blazor `RebuildIndex`). Blazor caches node styles/classes and edge paths.
- **Core extras:** `GraphSerializer` (React Flow JSON), `GraphLayout`, `NodeTree`, `Connections`, `ViewportMath.ClampToExtent`. `EdgePaths` was checked against `@xyflow/system` (re-fetch `packages/system/src/utils/edges/*.ts` before changing path logic).
- Name clashes: `Wpflow.Core.Rect` vs `System.Windows.Rect`, `System.IO.Path` vs `Shapes.Path` (alias explicitly).

## Language

- All text is English: comments (also in method bodies), XML docs, UI strings, test names and messages, scripts, `doc/`, `work-doc/`, `README`, `CHANGELOG`, commit messages. Do not add French anywhere.
