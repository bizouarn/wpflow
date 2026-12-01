# Roadmap: additional tests and real use

Goal: find the defects **before** an application that uses the library finds them. This page only keeps what remains.

**WPF and Blazor are concerned equally.** Each batch has an expected result for both; a batch is only finished when both are.

`ci.yml` and `release.yml` only run the basic tests (core, WPF, bUnit), in one minute at most. The Blazor end-to-end tests, the WPF self-tests and the consumption of the packages are run by hand before tagging: nothing automatically blocks the publication on their result.

## Rules

1. A defect found in real use gives **first a failing test**, at the level where it occurs (browser or real mouse), then the fix.
2. A defect found on one side is **looked for on the other** before being closed.
3. An interaction is only covered by a **real input** (Playwright, Win32 mouse and keyboard). bUnit and the in-memory WPF tests check the logic, not the wiring.
4. Each test also says what must **not** happen (no zoom on double-click, no click after a drag).
5. What cannot be checked automatically goes into the manual list (batch 7), with the date of the last attempt.

## Batches

Sizes are relative (S, M, L).

### Batch 0: pre-publication gate (M)

- [ ] Run the WPF self-tests with the real mouse automatically: this requires an interactive desktop. They were taken out of the CI; in the meantime, they are run locally before the tag.

### Batch 1: consume the packages like a user (M)

- [ ] Test that compiles the code snippets, C#, XAML and Razor, of the README and of `doc/`. *(only the two "Quick start" sections of the README are, through `tests/consumers/run.ps1`)*
- [ ] Run the script again with the packages from nuget.org (`-FromNuget -Version …`).
- [ ] Execution on **.NET 8**, for lack of a runtime on the machine (WPF net8.0 run by roll-forward on the runtime 10; Blazor net8.0 only compiled).
- [ ] Visual Studio XAML designer (manual): the window opens without error.
- [ ] Blazor `SaveImage` (capture in the browser), not checked by the script.

### Batch 4: hostile integration conditions (L)

In place, with the real mouse: `HostileRunner.cs` (WPF, `hostile` self-test), `HostileTests.cs` and `ServerNetworkTests.cs` (Blazor Server and WebAssembly), `DelayProxy.cs` (latency and cut). Remaining:

WPF:

- [ ] DPI 100, 150 and 200%, two screens with different DPIs, window moved from one screen to the other (the Sandbox has only one screen at a single scale).
- [ ] Remote desktop (software rendering is tried).
- [ ] Timers: stopped when a view closes, only checked by the release of that view.

Blazor (what the tests only imitate):

- [ ] Browser zoom: imitated by the page size and `deviceScaleFactor`, not by the zoom command.
- [ ] Global CSS: rules written in the manner of Bootstrap and Tailwind, not their real style sheets.
- [ ] `FlowView` in a `<dialog>` (tried: hidden tab, invisible container or of zero width).
- [ ] Navigation between pages: the test mounts and unmounts the component 25 times; the JS memory is not measured (the listeners, the elements and the .NET references are).
- [ ] Rotated or skewed parent (`rotate`, `skew`): only the scaling is taken into account.

### Batch 5: browsers, devices and touch (M)

WPF:

- [ ] Injected touch (`InjectTouchInput`): tap, double tap, long press, drag, pinch (`ManipulationDelta`).
- [ ] Stylus, and conflict between the touch events and the simulated mouse events.
- [ ] AZERTY keyboard and swapped mouse buttons.

Blazor:

- [ ] Edge, Firefox and WebKit with Playwright (Firefox and WebKit require downloading the engines).
- [ ] Touch context: tap, double tap, long press, drag, pinch; the page does not scroll.
- [ ] macOS keyboard (Meta key).

Common:

- [ ] Touchpad: wheel with small deltas, Ctrl + wheel, horizontal scrolling.

### Batch 6: load and duration (S)

- [ ] WPF: resume `WPFLOW_PERF=N` with the rich-content nodes of the reference application, and record reference figures to detect a regression.
- [ ] Blazor, in a real browser (500, 1,500 and 5,000 nodes, with and without virtualization): first display, time per frame when panning and dragging. The current figures come from bUnit.
- [ ] Blazor Server: number and size of the SignalR messages per second of dragging.
- [ ] Common: long session of random actions (fixed seed) for 10 minutes with invariants: no orphan edge, undo then redo gives back the same graph, no error, stable memory.

### Batch 7: manual list before each major version

| Check | Last attempt |
|---|---|
| Real stylus (WPF and Blazor) | never |
| Narrator and NVDA (WPF and Blazor) | never |
| WPF on Windows 10 and in remote desktop | never |
| Blazor on iPhone or iPad (Safari) and Android phone | never |
| WPF self-tests with the real mouse, until they are automated (batch 0) | to note |
| 30-minute free test of each reference application | never |

## Remaining gaps of batches 2 and 3

The reference applications (`tests/Scenarios.*`, batch 2) and the matrix of events and gestures (`GestureMatrix.cs`, batch 3) are in place. They still lack:

Scenarios:

- [ ] Blazor: the path and the marker of an edge type are checked at loading, not their change along the way.
- [ ] WPF: the wheel over a `ListBox`, a `ScrollViewer` or a `DataGrid` without `FlowView.NoWheel` is not tried.
- [ ] WPF: in controlled mode, the modification is applied synchronously; the deferred case (old selection moved in place of the grabbed node) is only covered by a core test.
- [ ] Blazor: the middle click (selection kept, no `OnPaneClick`) has a WPF equivalent that is not tried.

Matrix:

- [ ] It only runs in **controlled mode**; in MVVM, the events are not replayed one by one, and the commands are not triggered with the mouse one by one.
- [ ] Loss of focus: in WPF, a modal dialog box (not a real Alt+Tab); in the browser, a release that never arrives, sent through the DevTools protocol. `pointercancel` is not tried.
- [ ] No full product of the combinations and targets: Esc is only tried during a node drag and a click-to-connect; the edge label on click and on double-click; the minimap on a click on a node (not on a drag); the toolbar on click.
- [ ] Options not covered: scrolling (`PanOnScroll`), pinch, `SelectionOnDrag`, `PreventScrolling`.
- [ ] WPF: `edge.right-click` failed once (background menu received), without reproducing in the two following passes.

To decide: when dragging on the background, WPF clears the selection as soon as it is pressed, Blazor keeps it (as React Flow does). The gap is declared in the matrix.

## Follow-up

What is finished is removed from this page; the defects found go into `CHANGELOG.md`. A batch that finds nothing stays useful if its tests are run again before each version.
