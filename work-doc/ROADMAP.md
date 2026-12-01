# Roadmap — porting xyflow to WPF

Goal: provide in WPF the equivalent of [xyflow](https://github.com/xyflow/xyflow) (React Flow): an interactive node/edge graph editor. The architecture decisions are in [ARCHITECTURE-DECISIONS.md](ARCHITECTURE-DECISIONS.md); the detailed gap with the original library is in [ECART-XYFLOW.md](ECART-XYFLOW.md). This page only keeps what remains.

## Target demo

**The demo (`demo/`) has its own identity** (it no longer copies the reactflow.dev home page): a dark "workbench" — navy, mint, sky blue (the colors of the logo) —, a home banner, and the same kind of interactive example: three setting nodes with real, wired WPF controls (animated `smoothstep`) feeding a render node, minimap, control buttons, pan/zoom, drag, mouse connections, selection. Reference screenshot: `screenshots/demo.png`. A feature is only "done" when it is visible in the demo or covered by a self-test (`WPFLOW_SELFTEST=1`, `WPFLOW_EXAMPLES=selftest`).

## Still to do — impossible from this machine

| Item | Why |
|---|---|
| Screen readers (Narrator, NVDA) | the `AutomationPeer`s are checked by code, not with a reader |

## Tests and real use

Plan of the complementary tests: [ROADMAP-TESTS.md](ROADMAP-TESTS.md).

## Risks to keep in mind

- **WPF performance** with many elements: measured (3,000 nodes in 3.4 s, 86 ms/frame; 5,000 virtualized in 0.4 s); check again with `WPFLOW_PERF=N` after any change to the rendering.
- **Node measurement**: the edges wait for the measurement of the handles (asynchronous measure/arrange cycle).
- **Layout of complex graphs**: plug in an external engine; `GraphLayout.Layered` reduces crossings but is not dagre/ELK.
- **Model divergence**: aim for functional parity, not syntactic; the API stays optional and has no effect when it is not used.
- **Target**: WPF is Windows-only; the UI-less core leaves the door open to an Avalonia port.
