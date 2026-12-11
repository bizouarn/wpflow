# Benchmarks against other libraries

wpflow against the most downloaded free library of the same kind we found on each platform: [Nodify](https://github.com/miroiu/nodify) 7.3.0 (WPF) and [Z.Blazor.Diagrams](https://github.com/Blazor-Diagrams/Blazor.Diagrams) 3.0.5 (Blazor), both MIT. Measured with [BenchmarkDotNet](https://benchmarkdotnet.org/) 0.15.8. These projects are not part of `wpflow.sln`.

Same graph everywhere: N titled nodes in a grid, one input and one output each, N-1 edges with an arrow, 1600×900, zoom 0.5. Each library keeps its default node look and settings. `wpflow-virt` only renders the visible elements; `wpflow-mvvm` binds ViewModels.

## Run

Leave the machine idle. Each script takes about half an hour (40 minutes on the laptop below); reports go to `artifacts/bench`.

```powershell
./benchmarks/run-wpf.ps1
```

```powershell
./benchmarks/run-blazor.ps1
```

`-Filter` runs a part, for example `-Filter *Drag*`. BenchmarkDotNet refuses to run while the repository holds copies of the benchmark projects (a git worktree under `.claude/`, a copy under `artifacts/`).

## What is measured

**WPF** (.NET 10). The window is off screen and no real input is used. Times are those of the UI thread, from a change until the dispatcher reaches `Background` priority: the render thread, the GPU and the presented frame rate are not measured. First display is measured cold, one process per launch (15 launches). Memory is described under [memory diagnostics](#memory-diagnostics).

**Blazor WebAssembly** (.NET 8, no AOT) in a headless installed Chrome (`WPFLOW_BROWSER_CHANNEL=msedge` for Edge, used for the results below). First display is the time from the click to the whole graph in the page, in a new page each time.

- *Per input*: from an event dispatched by a script to the DOM updated and laid out again. Chrome aligns real input and frame callbacks on its 60 Hz frames, even headless, which hides the work of the libraries. Frame callbacks therefore run as microtasks, for both libraries, and nothing is painted between two inputs.
- *CPU with painting*: the time Chrome's main thread is busy per real mouse input, one input per frame.

wpflow sends one pointer move per animation frame, so with a real mouse the page changes up to one frame after the input. The dragged node is away from the edges of the view, where wpflow would also pan automatically.

Z.Blazor.Diagrams with `Virtualization.Enabled` still drew every node in this setup, so it is not measured.

## Results

Means on a laptop, HP ProBook 470 G5: Intel Core i7-8550U (4 cores, 1.8 GHz base), 8 GB of RAM, NVIDIA GeForce 930MX with Intel UHD Graphics 620, Windows 11 with the High performance power plan, on mains power with the battery at 100 %, December 2026. Blazor in headless Microsoft Edge 158. Lower is better.

![wpflow compared with Nodify and Z.Blazor.Diagrams at 2000 nodes](../assets/benchmark.png)

### WPF

![WPF times at 100, 500 and 2000 nodes](images/wpf.png)

| Measure | Nodes | wpflow | wpflow-mvvm | wpflow-virt | nodify |
|---|---:|---:|---:|---:|---:|
| First display (ms) | 100 | 190 | 211 | 192 | 716 |
| First display (ms) | 500 | 384 | 410 | 350 | 2190 |
| First display (ms) | 2000 | 1261 | 1248 | 417 | 7527 |
| Move 1 node (ms) | 100 | 0.19 | 0.26 | 0.21 | 0.29 |
| Move 1 node (ms) | 500 | 0.27 | 0.33 | 0.39 | 0.48 |
| Move 1 node (ms) | 2000 | 0.64 | 0.78 | 0.77 | 1.9 |
| Move 50 nodes (ms) | 100 | 1.2 | 1.3 | 1.2 | 1.6 |
| Move 50 nodes (ms) | 500 | 1.1 | 1.2 | 1.0 | 1.7 |
| Move 50 nodes (ms) | 2000 | 1.4 | 1.9 | 1.1 | 2.9 |
| Pan (ms) | 100 | 0.10 | 0.10 | 0.10 | 0.10 |
| Pan (ms) | 500 | 0.10 | 0.10 | 0.12 | 0.23 |
| Pan (ms) | 2000 | 0.09 | 0.11 | 0.15 | 0.78 |
| Zoom (ms) | 100 | 0.10 | 0.10 | 0.11 | 0.12 |
| Zoom (ms) | 500 | 0.13 | 0.10 | 0.34 | 0.24 |
| Zoom (ms) | 2000 | 0.09 | 0.10 | 0.83 | 0.79 |

### WPF with the minimap

![WPF times and memory with the minimap at 100, 500 and 2000 nodes](images/wpf-minimap.png)

The same graphs with each library's minimap shown in a 200×150 corner: wpflow's `MiniMap` (a drawing kept by blocks of 50 nodes), Nodify's `Minimap` (one item per node, as in its documentation). Measured separately (`run-wpf.ps1 -Filter *Minimap*`, reports in `artifacts/bench/wpf`). Times are those of the UI thread, as above.

| Measure | Nodes | wpflow-minimap | nodify-minimap |
|---|---:|---:|---:|
| First display (ms) | 100 | 203 | 697 |
| First display (ms) | 500 | 415 | 2297 |
| First display (ms) | 2000 | 1303 | 7434 |
| Move 1 node (ms) | 100 | 0.47 | 0.32 |
| Move 1 node (ms) | 500 | 0.55 | 0.69 |
| Move 1 node (ms) | 2000 | 0.97 | 3.4 |
| Move 50 nodes (ms) | 100 | 1.5 | 2 |
| Move 50 nodes (ms) | 500 | 1.5 | 2.6 |
| Move 50 nodes (ms) | 2000 | 1.9 | 7.4 |
| Pan (ms) | 100 | 0.15 | 0.23 |
| Pan (ms) | 500 | 0.13 | 0.5 |
| Pan (ms) | 2000 | 0.12 | 2.3 |
| Zoom (ms) | 100 | 0.18 | 0.27 |
| Zoom (ms) | 500 | 0.13 | 0.59 |
| Zoom (ms) | 2000 | 0.12 | 2.4 |
| Managed memory (MB) | 100 | 1.6 | 11.1 |
| Managed memory (MB) | 500 | 6.1 | 49.8 |
| Managed memory (MB) | 2000 | 23 | 195.2 |
| First display, allocated (MB) | 100 | 3.6 | 25.3 |
| First display, allocated (MB) | 500 | 17.7 | 122 |
| First display, allocated (MB) | 2000 | 70.4 | 488 |
| Move 1 node, allocated (KB) | 100 | 38.6 | 4.9 |
| Move 1 node, allocated (KB) | 500 | 41.8 | 4.9 |
| Move 1 node, allocated (KB) | 2000 | 53.5 | 5 |
| Pan, allocated (KB) | 100 | 8 | 8.3 |
| Pan, allocated (KB) | 500 | 4.8 | 8.3 |
| Pan, allocated (KB) | 2000 | 4.8 | 8.5 |

### Blazor WebAssembly

![Blazor WebAssembly times at 100, 500 and 2000 nodes](images/blazor.png)

`zbd` is Z.Blazor.Diagrams. First display varies from one launch to the other: standard deviation up to 238 ms for `wpflow`, 235 ms for `zbd` and 108 ms for `wpflow-virt` at 2000 nodes.

| Measure | Nodes | wpflow | wpflow-virt | zbd |
|---|---:|---:|---:|---:|
| First display (ms) | 100 | 546 | 472 | 660 |
| First display (ms) | 500 | 1221 | 968 | 1879 |
| First display (ms) | 2000 | 2708 | 1789 | 5942 |
| Drag, per input (ms) | 100 | 2.2 | 2.6 | 1.3 |
| Drag, per input (ms) | 500 | 2.6 | 3.6 | 1.8 |
| Drag, per input (ms) | 2000 | 4.9 | 5.1 | 4.3 |
| Drag, CPU with painting (ms) | 100 | 6.4 | 7.1 | 5.9 |
| Drag, CPU with painting (ms) | 500 | 7.3 | 9.6 | 9.1 |
| Drag, CPU with painting (ms) | 2000 | 12.2 | 10.9 | 28.1 |
| Pan, per input (ms) | 100 | 0.80 | 0.80 | 2.0 |
| Pan, per input (ms) | 500 | 0.99 | 0.95 | 8.0 |
| Pan, per input (ms) | 2000 | 1.5 | 1.7 | 24.9 |
| Pan, CPU with painting (ms) | 100 | 4.1 | 4.0 | 8.1 |
| Pan, CPU with painting (ms) | 500 | 7.5 | 7.8 | 19.8 |
| Pan, CPU with painting (ms) | 2000 | 14.7 | 7.4 | 60.5 |
| Zoom, per input (ms) | 100 | 1.1 | 1.1 | 2.1 |
| Zoom, per input (ms) | 500 | 1.7 | 1.7 | 7.4 |
| Zoom, per input (ms) | 2000 | 3.1 | 2.6 | 23.6 |
| Zoom, CPU with painting (ms) | 100 | 4.7 | 4.7 | 6.6 |
| Zoom, CPU with painting (ms) | 500 | 11.3 | 8.6 | 16.7 |
| Zoom, CPU with painting (ms) | 2000 | 26.5 | 9.4 | 48.9 |

Compressed download of the library (Brotli, assemblies, scripts and styles): about 185 KB for wpflow, 80 KB for Z.Blazor.Diagrams.

## Memory diagnostics

Two questions: what a displayed graph keeps in memory (*managed memory*, the .NET heap after a full collection), and what each operation allocates, which the garbage collector has to reclaim later. \* `wpflow-virt` only creates the visible part of the graph (270 nodes out of 2000 in Blazor), so what it keeps and allocates at first display is not comparable.

### WPF memory

![WPF memory at 100, 500 and 2000 nodes](images/wpf-memory.png)

Managed memory is measured outside BenchmarkDotNet, with and without the graph. The allocations come from its `MemoryDiagnoser`: per first display, then per frame. Its reports in `artifacts/bench/wpf/results` also give the collections of each generation.

| Measure | Nodes | wpflow | wpflow-mvvm | wpflow-virt | nodify |
|---|---:|---:|---:|---:|---:|
| Managed memory (MB) | 100 | 1.5 | 1.6 | 1.5 | 10.5 |
| Managed memory (MB) | 500 | 5.8 | 6.0 | 4.8 \* | 47.4 |
| Managed memory (MB) | 2000 | 22.1 | 22.9 | 6.0 \* | 185.7 |
| First display, allocated (MB) | 100 | 3.5 | 3.8 | 3.5 | 23.7 |
| First display, allocated (MB) | 500 | 17.3 | 18.8 | 13.9 \* | 114 |
| First display, allocated (MB) | 2000 | 69.1 | 75.1 | 15.5 \* | 457 |
| Move 1 node, allocated (KB) | 100 | 6.2 | 9.5 | 6.3 | 4.5 |
| Move 1 node, allocated (KB) | 500 | 9.3 | 15.8 | 9.4 | 4.5 |
| Move 1 node, allocated (KB) | 2000 | 21.0 | 39.2 | 21.1 | 4.5 |
| Move 50 nodes, allocated (KB) | 100 | 127 | 153 | 127 | 106 |
| Move 50 nodes, allocated (KB) | 500 | 130 | 159 | 105 | 106 |
| Move 50 nodes, allocated (KB) | 2000 | 141 | 183 | 84.1 | 106 |
| Pan, allocated (KB) | 100 | 3.4 | 3.4 | 3.4 | 3.9 |
| Pan, allocated (KB) | 500 | 3.4 | 3.4 | 3.4 | 3.9 |
| Pan, allocated (KB) | 2000 | 3.4 | 3.4 | 4.0 | 3.9 |
| Zoom, allocated (KB) | 100 | 3.5 | 3.5 | 3.5 | 5.9 |
| Zoom, allocated (KB) | 500 | 3.5 | 3.5 | 13.7 | 5.9 |
| Zoom, allocated (KB) | 2000 | 3.5 | 3.5 | 32.4 | 6.0 |

### Blazor WebAssembly memory

![Blazor WebAssembly memory at 100, 500 and 2000 nodes](images/blazor-memory.png)

BenchmarkDotNet's `MemoryDiagnoser` would measure the process that drives the browser, so both values are read from the .NET runtime of the page: the heap with and without the graph (the application itself is in both), and the bytes allocated per scripted input (`Allocated/input` column of the reports). What the browser keeps for the DOM is not counted.

| Measure | Nodes | wpflow | wpflow-virt | zbd |
|---|---:|---:|---:|---:|
| Managed memory (MB) | 100 | 3.6 | 3.7 | 3.3 |
| Managed memory (MB) | 500 | 16.2 | 10.7 \* | 15.3 |
| Managed memory (MB) | 2000 | 64.1 | 23.1 \* | 61.2 |
| Drag, allocated per input (KB) | 100 | 20.8 | 20.9 | 12.7 |
| Drag, allocated per input (KB) | 500 | 22.3 | 18.6 | 12.6 |
| Drag, allocated per input (KB) | 2000 | 29.6 | 21.7 | 12.6 |
| Pan, allocated per input (KB) | 100 | 5.1 | 5.1 | 4.1 |
| Pan, allocated per input (KB) | 500 | 5.1 | 5.1 | 4.0 |
| Pan, allocated per input (KB) | 2000 | 5.1 | 5.1 | 3.9 |
| Zoom, allocated per input (KB) | 100 | 4.7 | 4.7 | 3.0 |
| Zoom, allocated per input (KB) | 500 | 4.7 | 4.7 | 2.9 |
| Zoom, allocated per input (KB) | 2000 | 4.8 | 4.8 | 2.9 |

`run-blazor.ps1` writes the retained memory to `memory.txt` after the benchmarks.

## Charts

`node benchmarks/chart.mjs` draws the five charts from the tables above with an installed Chrome (`CHROME` sets another path, such as Edge): the overview shown here and by the project README (`assets/benchmark.png`), then the times and the memory of each platform in `images/`. Update the tables, then run it again. Without `CHROME` it uses Chrome, else Edge. Each image is then compressed without loss by `png.mjs` (`node benchmarks/png.mjs <file.png>...` for another image), so that no optimizing bot needs to touch it.
