# Wpflow

**Add a node editor to your WPF or Blazor application.**

Wpflow displays boxes (the *nodes*) connected by links (the *edges*), which the user moves and connects with the mouse. It is used to build workflow editors, data pipelines, visual programming and interactive diagrams. It is a .NET port inspired by [React Flow (xyflow)](https://reactflow.dev/).

![The wpflow WPF demo: settings wired to a 3D render by animated cables; unplugging a cable changes the render at once](work-doc/screenshots/wpf-demo.gif)

**[See the documentation and interactive examples](https://bizouarn.github.io/wpflow/)** (the Blazor examples run in the browser)

## What the library does

- **Navigate**: zoom, pan the view, minimap and control buttons.
- **Edit**: move, select, connect, reconnect, delete, undo and redo.
- **Customize**: a node can contain your own WPF controls or Blazor components. Edges, markers and colours are replaceable, with a light and a dark theme.
- **Organize**: groups and nested nodes, resizing, snap to grid, automatic layout.
- **Save**: JSON import and export in React Flow's format.
- **Integrate**: MVVM binding and commands in WPF, `@bind` and `EventCallback` in Blazor.
- **Handle large graphs**: virtualisation limits rendering to what is near the visible area.

## Performance

Wpflow measured against the most downloaded free library of the same kind we found for each platform, [Nodify](https://github.com/miroiu/nodify) (WPF) and [Z.Blazor.Diagrams](https://github.com/Blazor-Diagrams/Blazor.Diagrams) (Blazor). It displays, pans and zooms large graphs faster. In WPF it also moves nodes faster (with ViewModels, on par in small graphs). In Blazor, a node drag takes longer to update the page, for less processor time from 500 nodes once painting is counted. Moving nodes allocates more memory than in the other library on both platforms.

| At 2000 nodes, lower is better | wpflow | other library | wpflow compared |
|---|---:|---:|---|
| **WPF, against Nodify** | | | |
| First display | **1.2 s** | 7.5 s | 6× faster |
| Managed memory | **22 MB** | 186 MB | 8.4× less |
| Allocated at first display | **69 MB** | 457 MB | 6.6× less |
| Pan, per frame | **0.09 ms** | 0.81 ms | 9× faster |
| Zoom, per frame | **0.09 ms** | 0.79 ms | 8.8× faster |
| Move 1 node, per frame | **0.68 ms** | 1.8 ms | 2.6× faster (1.2 ms with ViewModels) |
| Move 50 nodes, per frame | **1.5 ms** | 3.2 ms | 2.1× faster (2.2 ms with ViewModels) |
| Allocated to move 1 node | 21.3 KB | **4.5 KB** | 4.7× more |
| Allocated to move 50 nodes | 155 KB | **106 KB** | 1.5× more |
| **Blazor WebAssembly, against Z.Blazor.Diagrams** | | | |
| First display | **2.5 s** | 5.9 s | 2.4× faster |
| Pan, per input | **1.6 ms** | 22 ms | 14× faster |
| Zoom, per input | **3.1 ms** | 23 ms | 7.3× faster |
| Node drag, per move | 5.5 ms | **3.6 ms** | 1.5× slower |
| Node drag, CPU with painting | **13 ms** | 24 ms | 1.8× less CPU |
| Managed memory | 64 MB | **61 MB** | 5% more |
| Allocated per drag move | 30.0 KB | **12.6 KB** | 2.4× more |
| Library download (Brotli) | 185 KB | **80 KB** | 2.3× larger |

![Bar charts at 2000 nodes. WPF, wpflow against Nodify: first display 1.3 s (0.42 s virtualized) against 7.5 s, pan 0.09 ms against 0.78 ms, zoom 0.09 ms against 0.79 ms, moving 1 node 0.64 ms (0.78 ms with MVVM) against 1.9 ms, moving 50 nodes 1.4 ms (1.9 ms with MVVM) against 2.9 ms, managed memory 22 MB against 186 MB, allocations 69 MB against 457 MB at first display, 21 KB against 4.5 KB to move 1 node. Blazor WebAssembly, wpflow against Z.Blazor.Diagrams: first display 2.7 s against 5.9 s, pan 1.5 ms against 25 ms, zoom 3.1 ms against 24 ms, node drag 4.9 ms against 4.3 ms per move, drag processor time with painting 12 ms against 28 ms, managed memory 64 MB against 61 MB, allocations per input 30 KB against 13 KB for a drag and 5.1 KB against 3.9 KB for a pan, download 185 KB against 80 KB.](assets/benchmark.png)

The method, its limits, the memory diagnostics and the commands to run it again are in [`benchmarks/`](benchmarks/README.md).

## Installation

| NuGet package | Install it for | Targets |
|---|---|---|
| `Wpflow.Wpf` | a WPF application (Windows) | .NET 8 and later, .NET Framework 4.7.2 |
| `Wpflow.Blazor` | a Blazor application (Server or WebAssembly) | .NET 8 and later |
| `Wpflow.Core` | working with a graph without a UI (installed with the other two) | .NET 8, .NET Framework 4.7.2, .NET Standard 2.0 |

The specifics of the older targets are described in the [quick start guide](doc/learn/01-quickstart.md).

## Quick start

For WPF, install the package:

```bash
dotnet add package Wpflow.Wpf
```

Place a `FlowView` in your window:

```xml
<Window xmlns:flow="clr-namespace:Wpflow.Wpf;assembly=Wpflow.Wpf" …>
    <flow:FlowView x:Name="Flow" FitViewOnInit="True">
        <Grid>                       <!-- the content of FlowView is an overlay above the graph -->
            <flow:MiniMap />
            <flow:FlowControls />
        </Grid>
    </flow:FlowView>
</Window>
```

Then give it nodes and edges, in the window constructor after `InitializeComponent()`:

```csharp
using Wpflow.Core;

Flow.Nodes =
[
    new Node("1", new XYPosition(0, 0),   "input",   "Start"),
    new Node("2", new XYPosition(250, 80), "default", "Step"),
    new Node("3", new XYPosition(500, 0),  "output",  "End"),
];
Flow.Edges =
[
    new Edge("e1-2", "1", "2", Animated: true),
    new Edge("e2-3", "2", "3", Type: "smoothstep", Label: "ok", MarkerEnd: EdgeMarker.ArrowClosed),
];
```

That's it: you can move the nodes, connect their connection points (*handles*), zoom with the mouse wheel and pan the view by dragging the background.

## Quick start (Blazor)

Install the package:

```bash
dotnet add package Wpflow.Blazor
```

Add the stylesheet to the host page:

```html
<link rel="stylesheet" href="_content/Wpflow.Blazor/wpflow.css" />
```

Then use `FlowView` in an interactive component:

```razor
@using Wpflow.Blazor
@using Wpflow.Core

<div style="height: 500px">
    <FlowView @bind-Nodes="_nodes" @bind-Edges="_edges">
        <FlowMiniMap />
        <FlowControls />
    </FlowView>
</div>

@code {
    private IReadOnlyList<Node> _nodes =
    [
        new Node("1", new XYPosition(0, 0), "input", "Start"),
        new Node("2", new XYPosition(250, 80), "default", "Step"),
    ];
    private IReadOnlyList<Edge> _edges = [new Edge("e1-2", "1", "2", Animated: true)];
}
```

## Going further

| I want to… | Guide |
|---|---|
| understand the model and manage state | [Concepts](doc/learn/02-concepts.md), [Building a flow](doc/learn/03-building-a-flow.md) |
| create my own nodes and edges | [Custom nodes](doc/learn/04-custom-nodes.md), [Edges](doc/learn/05-edges.md), [Customization](doc/learn/14-customization.md) |
| tune gestures and connections | [Interactions](doc/learn/09-interactions.md) |
| use ViewModels (WPF) | [MVVM](doc/learn/13-mvvm.md) |
| save and reload a graph | [Saving and JSON](doc/learn/12-serialization.md) |
| display thousands of nodes | [Performance and accessibility](doc/learn/11-performance-accessibility.md) |
| use the Blazor version | [Wpflow.Blazor](doc/blazor.md) |

The [full documentation](doc/README.md) also contains the API reference and the examples. If you come from React Flow, the [`FlowView` reference](doc/reference/flowview.md) gives the equivalents.

## Known limitations

- The two versions do not share everything: the MVVM adapter (`NodesSource`) exists only in WPF.

## Development

Run the following commands from the repository root:

```bash
dotnet run --project demo/wpf         # WPF demo; « Browse the examples » opens the other cases
ASPNETCORE_ENVIRONMENT=Development dotnet run --project demo/blazor --urls http://localhost:5189   # Blazor Server demo
dotnet run --project demo/blazor-wasm --urls http://localhost:5190                                 # Blazor WebAssembly demo
dotnet run --project demo/docs-site   # documentation site, on http://localhost:5191
dotnet test tests/Wpflow.Core.Tests
```

The sources are in `src/`: `Wpflow.Core` contains the logic without any UI, `Wpflow.Wpf` and `Wpflow.Blazor` are the two views. To contribute, read [`CLAUDE.md`](CLAUDE.md) (architecture, commands and tests) and [`work-doc/`](work-doc/) (roadmap and architecture decisions).

## License

[MIT](LICENSE). The port of xyflow, also under the MIT license, is listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
