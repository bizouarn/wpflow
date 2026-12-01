# Audit: simplification, consolidation, performance (November 2026)

Scope: `src/`, `tests/` and the self-tests of `demo/`. Findings are sorted by gain, then by risk. Nothing that was applied changes the public API.

## Applied

| Finding | Gain | Risk |
|---|---|---|
| Blazor: each handle looked up its state after each render, pan included | high (pan: 284 → 2 KB) | low |
| Blazor: absolute copy of each node, styles, classes and delegates redone at each render | high (drag: 4.2 → 2.2 MB) | low |
| WPF: absolute copy of each node of a graph with groups or origin, at each frame; a `HashSet` per node in `NodeTree` | high (2.1 → 0.7 MB) | low |
| Core: the search of the targeted handle built and sorted the list of candidates at each movement | high on this path (331 → 0.1 KB) | low (tie-break at equal distance tested) |
| WPF and Blazor: the selection signature was rebuilt as a string at each change | medium with a large selection | low |
| Duplicates between views: click tolerance, opposite side, wire path, scrolling to an element, history report, selection tracking → `Interaction/Shared/` | maintenance | low |
| WPF: resizing logic written twice (`NodeResizer`, `NodeResizeControl`) → `ResizeGesture` | maintenance | low |
| `wpflow.js`: listeners removed one by one, rasterization and download written twice | maintenance | medium (covered by the end-to-end tests) |
| Dead code: field never read, unused parameters, relay methods, overload without caller; edge trace message that said "nodes" | low | none |
| Tests: bUnit harness in three or four copies → `FlowViewTestContext`; page error collection (E2E), mouse gestures (`Sim.cs`) and environment variables (`run-wpf-selftests.ps1`) consolidated | maintenance | low |

### Measurements

Release, best of three runs, Blazor rendering engine that ignores the batches (bUnit masked the real cost: most of its time is its own). WPF: the times vary by about 0.2 ms from one pass to the next, the allocations are stable.

| Measure | Before | After |
|---|---|---|
| Blazor, moving 1 node (1,500, flat) | 11.0 ms, 4,176 KB | 7.1 ms, 2,248 KB |
| Blazor, moving 1 node (1,500, groups) | 13.3 ms, 4,935 KB | 7.7 ms, 2,492 KB |
| Blazor, one pan step | 0.32 ms, 284 KB | 0.07 ms, 2.4 KB |
| WPF, moving 1 node (2,000, groups) | 2.7 ms, 2,100 KB | 2.0 ms, 704 KB |
| WPF, moving 1 node (2,000, flat) | 1.1 ms, 48 KB | 1.1 ms, 47 KB |
| WPF, moving 1 node (2,000, all selected) | 1.1 ms, 89 KB | 1.1 ms, 47 KB |
| Core, targeted handle (4,000 handles) | 0.36 ms, 331 KB | 0.10 ms, 0.1 KB |

## Verification

After the changes: build without warnings, API validation at `dotnet pack` successful for the three packages, core 157 tests, WPF 128, bUnit 145, Blazor end to end 312 out of 312, and the five WPF self-tests (demo, examples, perf, scenarios, matrix) in the Sandbox (`tests/run-wpf-selftests-sandbox.ps1`).

To watch: at the first end-to-end pass, `ServerScenarioTests.Loading_another_schema_reframes_and_forgets_selection_and_history` failed once, without its message being logged. It did not happen again (alone on the four hosts, six passes of its class, then the full suite). Unknown cause: if the failure comes back, run again with `--logger "console;verbosity=detailed"`.

## Behavior differences between the views (fixed afterwards, WPF serving as the reference)

The audit had left them, because fixing them changes the behavior (see `CHANGELOG.md`). `ViewParityTests` only compares the events and the settings, and the gesture matrix did not play these cases: they had escaped it.

| Difference | Fix | What detects it |
|---|---|---|
| `Node.ExpandParent` only acted in WPF | `ParentExpansion` (`Interaction/Shared/`), called by both views during a drag | `SharedInteractionTests` (core), two bUnit drag tests (right and bottom, left and top), `P2Tests` in WPF |
| Short edge: WPF reconnected the closest end, Blazor the source | `ViewLogic.ReconnectedEnd` | gesture `reconnect.nearest-end` of the matrix (`ReconnectRadius=1000` puts both ends within reach), core, bUnit |
| Wheel on the minimap less sensitive in Blazor | `ViewLogic.MiniMapZoomFactor` | gesture `minimap.wheel` (one notch zooms like on the surface), core, bUnit |
| `SelectOnly` in Blazor ignored `ElementsSelectable` | goes through the same selection as the gestures | bUnit, `ApiParityTests` in WPF |

The 6 bUnit tests added fail with the former Blazor behavior.

**Wheel measurement.** A Windows `WM_MOUSEWHEEL` of ±120 sent to Chrome (3 lines per notch, 100% scale, a single machine) gives `deltaY = ∓100` in pixels; ±240 gives ∓200. Per notch: WPF zoomed by 2^0.24 (×1.18) on the surface as on the minimap; Blazor by 2^0.2 (×1.15) on the surface and by 2^0.1 (×1.07) on the minimap, that is half as much. The Blazor minimap now follows its surface. The small gap between the surfaces (wheel units of each platform) remains.

The `minimap.wheel` gesture found another Blazor defect, fixed: `@onwheel:preventDefault` remained without effect (passive listener), the page could scroll during the zoom. `wpflow.js` takes care of it.

Verification of these fixes: build without warnings, core 169 tests, WPF 128, bUnit 151, the five WPF self-tests in the Sandbox. Blazor end to end: full pass at 313 out of 316; the two failures of `minimap.wheel` (the defect above) pass after the fix, rerun with the other wheel and minimap gestures (the full pass was not redone afterwards). Remaining: `WasmMvvmScenarioTests.Controls_inside_a_node_keep_their_behaviour`, failing at each of its three passes: the browser receives a 404 on `/_framework/dotnet-browser-tools/hot-reload-settings.json`, a file of the .NET SDK tools requested in development, and the test refuses any console error. Fixed since: the errors of this single folder are ignored.

## Handled since

The three small duplicates first left aside, without widening the public API: `Changesets.Diff` and `NodeSourceAdapter.Diff` share their walk (`Changesets.Walk`, internal; their changes remain different); the Blazor components follow the render through `FlowView.Follow`; the two resize components build their settings through `ResizeOptions.Of` (their public parameters remain declared twice). The rule "should this element be displayed?" of the virtualization is in `Interaction/Shared/VirtualizationRule.cs`, for both views.

## Left aside

| Finding | Why |
|---|---|
| MVVM: each addition to the source collection rereads all the ViewModels (N additions one by one: N² reads) | the full reread also catches the ViewModels without `INotifyPropertyChanged`: an incremental addition would change this behavior |
| MVVM: a `PropertyChanged` copies the list of records | linear cost, acceptable; to revisit with the previous point |
| WPF, groups: positions, depths and descendants recomputed for the whole graph at each frame (about 0.7 MB) | would need an index of the hierarchy kept from one pass to the next |
| `FlowViewFeatureTests` (1,400 lines) and `P2Tests` (several classes in one file) | splitting them gives no code gain and would blur the history |
| `N(...)` helpers of the WPF and core tests | one line each, with default values specific to each class |
| `Runner.cs` and `MatrixRunner.cs`: a few similar helpers | one line each; merging them would couple the two suites |
| Unused `using` directives (about forty, mostly in the tests) | no effect; the cleanup would touch almost every file |
| `tests/consumers/` | nothing worth consolidating given the risk of breaking the publication gate |
