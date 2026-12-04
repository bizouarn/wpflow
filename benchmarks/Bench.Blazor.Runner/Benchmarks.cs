using System.Globalization;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Columns;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Engines;
using BenchmarkDotNet.Reports;
using BenchmarkDotNet.Running;

namespace BenchRunner;

/// <summary>
///     One operation is an input: from an event dispatched in the page to the DOM changed by the library and laid out again.
///     Chrome aligns real input and <c>requestAnimationFrame</c> on its frames (17 ms, also headless), which would hide the
///     work of the libraries: the events are dispatched by a script and the frame callbacks run as microtasks, for both
///     libraries. Inputs then follow each other without any painting in between, which would weigh more on the faster one.
///     The <c>CPU/input</c> column is measured before, with real mouse input and real frames, painting included: the time
///     Chrome's main thread was busy per input. The <c>Allocated/input</c> column is the memory diagnostic: BenchmarkDotNet's
///     own would measure this runner, not the page, so the page reports what its .NET runtime allocates per scripted input.
/// </summary>
[Config(typeof(Columns))]
[MedianColumn]
public class InputBenchmarks
{
    private const int Moves = 30, Ticks = 10, CpuPasses = 5;
    private Browser _browser = null!;
    private float _x, _y;
    private string _case = "";

    [Params("wpflow", "wpflow-virt", "zbd")]
    public string Library { get; set; } = "";

    [Params(100, 500, 2000)]
    public int Nodes { get; set; }

    private async Task Prepare(string name)
    {
        _case = $"{name}-{Library}-{Nodes}";
        _browser = await Browser.Start();
        await _browser.Learn(Library, Nodes);
        // Counts the batches of changes of the page; changed(n) waits for one after the n-th.
        await _browser.Page.EvaluateAsync(
            """
            () => {
                window.bench = { count: 0, waiting: null, target: null };
                new MutationObserver(() => { bench.count++; bench.waiting?.(); })
                    .observe(document.body, { subtree: true, childList: true, attributes: true });
                bench.changed = seen => new Promise((resolve, reject) => {
                    if (bench.count > seen) return resolve(bench.count);
                    const limit = setTimeout(() => reject(new Error('the input changed nothing')), 20000);
                    bench.waiting = () => { bench.waiting = null; clearTimeout(limit); resolve(bench.count); };
                });
                bench.pointer = (type, x, y, buttons) => bench.target.dispatchEvent(new PointerEvent(type, {
                    bubbles: true, cancelable: true, composed: true, pointerId: 1, pointerType: 'mouse', isPrimary: true,
                    button: type === 'pointermove' ? -1 : 0, buttons, clientX: x, clientY: y }));
                bench.run = async (inputs, send) => {
                    for (let i = 0; i < inputs; i++) {
                        const seen = bench.count;
                        send(i);
                        await bench.changed(seen);
                        document.body.offsetHeight; // style and layout are part of the input
                    }
                };
                bench.moves = ([x, y, dx, dy, count]) => bench.run(count, i => bench.pointer('pointermove', x + 10 + i * dx, y + 10 + i * dy, 1));
                bench.wheel = ([x, y, count]) => bench.run(count, i => bench.target.dispatchEvent(new WheelEvent('wheel', {
                    bubbles: true, cancelable: true, composed: true, clientX: x, clientY: y, deltaY: i < count / 2 ? 100 : -100 })));
            }
            """);
    }

    /// <summary>The busy time of real inputs, one at a time.</summary>
    private async Task MeasureCpu(int inputs, Func<int, Task> send)
    {
        await _browser.Page.WaitForTimeoutAsync(500);
        var busy = await _browser.BusyMilliseconds();
        for (var pass = 0; pass < CpuPasses; pass++)
            for (var i = 0; i < inputs; i++)
            {
                var seen = await _browser.Page.EvaluateAsync<int>("bench.count");
                await send(i);
                await _browser.Page.EvaluateAsync<int>("n => bench.changed(n)", seen);
            }
        busy = (await _browser.BusyMilliseconds() - busy) / (CpuPasses * inputs);
        File.WriteAllText(Columns.CpuFile(_case), busy.ToString("0.00", CultureInfo.InvariantCulture));
    }

    /// <summary>What the page allocates on its managed heap per scripted input, over a few invocations.</summary>
    private async Task MeasureAllocations(int inputs, Func<Task> invocation)
    {
        await invocation();
        // What reading the counter allocates by itself.
        var first = await _browser.AllocatedBytes();
        var start = await _browser.AllocatedBytes();
        var overhead = start - first;
        for (var pass = 0; pass < CpuPasses; pass++) await invocation();
        var allocated = (await _browser.AllocatedBytes() - start - overhead) / (CpuPasses * inputs);
        if (allocated <= 0) throw new InvalidOperationException("the page reports no allocation");
        File.WriteAllText(Columns.AllocatedFile(_case), (allocated / 1024).ToString("0.0", CultureInfo.InvariantCulture));
    }

    /// <summary>From now on the frame callbacks run as microtasks and the events come from the page, aimed at the element under the point.</summary>
    private Task Synthetic() => _browser.Page.EvaluateAsync(
        """
        ([x, y]) => {
            const waiting = new Map();
            let last = 0;
            window.requestAnimationFrame = f => {
                const id = ++last;
                waiting.set(id, f);
                queueMicrotask(() => { if (waiting.delete(id)) f(performance.now()); });
                return id;
            };
            window.cancelAnimationFrame = id => waiting.delete(id);
            bench.target = document.elementFromPoint(x, y);
        }
        """, new object[] { (double)_x, (double)_y });

    private async Task Press()
    {
        await Synthetic();
        await _browser.Page.EvaluateAsync("([x, y]) => bench.pointer('pointerdown', x, y, 1)", new object[] { (double)_x, (double)_y });
    }

    private Task Drive(int dx, int dy) => _browser.Page.EvaluateAsync("a => bench.moves(a)",
        new object[] { (double)_x, (double)_y, dx, dy, Moves });

    private Task<float[]> Box(int node) => _browser.Page.EvaluateAsync<float[]>(
        "([s, i]) => { const r = document.querySelectorAll(s)[i].getBoundingClientRect(); return [r.x, r.y, r.width, r.height] }",
        new object[] { Browser.NodeSelector(Library), node });

    [GlobalSetup(Target = nameof(Drag))]
    public async Task SetupDrag()
    {
        await Prepare(nameof(Drag));
        // A node well inside the view: near an edge, a library that pans automatically would also pan at each move.
        var node = await _browser.Page.EvaluateAsync<int>(
            """
            s => {
                const distance = e => { const r = e.getBoundingClientRect(); return Math.hypot(r.x + r.width / 2 - 450, r.y + r.height / 2 - 300) };
                const all = [...document.querySelectorAll(s)];
                return all.indexOf(all.reduce((a, b) => distance(b) < distance(a) ? b : a));
            }
            """, Browser.NodeSelector(Library));
        var box = await Box(node);
        var neighbor = await Box(node + 1);
        (_x, _y) = (box[0] + box[2] / 2, box[1] + box[3] / 2);
        await _browser.Page.Mouse.MoveAsync(_x, _y);
        await _browser.Page.Mouse.DownAsync();
        await MeasureCpu(Moves, i => _browser.Page.Mouse.MoveAsync(_x + 10 + i * 3, _y + 10 + i * 2));
        await _browser.Page.Mouse.UpAsync();
        await _browser.Page.WaitForTimeoutAsync(500);
        var moved = await Box(node);
        if (Math.Abs(moved[0] - box[0]) < 5) throw new InvalidOperationException("the node did not move");
        (_x, _y) = (moved[0] + moved[2] / 2, moved[1] + moved[3] / 2);
        await Press();
        await MeasureAllocations(Moves, Drag);
        await _browser.Page.WaitForTimeoutAsync(300);
        if (Math.Abs((await Box(node))[0] - moved[0]) < 5) throw new InvalidOperationException("the node did not follow the script");
        if (Math.Abs((await Box(node + 1))[0] - neighbor[0]) > 1) throw new InvalidOperationException("the view moved during the drag");
    }

    [Benchmark(OperationsPerInvoke = Moves)]
    public Task Drag() => Drive(3, 2);

    /// <summary>A point of the background, away from the nodes and the edges.</summary>
    private async Task FindBackground()
    {
        var spot = await _browser.Page.EvaluateAsync<float[]>(
            """
            nodes => {
                for (let y = 460; y < 800; y += 7)
                    for (let x = 700; x < 1100; x += 7)
                        if (!document.elementFromPoint(x, y)?.closest(nodes + ', .diagram-link, .wf-edge')) return [x, y];
            }
            """, Browser.NodeSelector(Library));
        (_x, _y) = (spot[0], spot[1]);
    }

    [GlobalSetup(Target = nameof(Pan))]
    public async Task SetupPan()
    {
        await Prepare(nameof(Pan));
        await FindBackground();
        var box = await Box(0);
        await _browser.Page.Mouse.MoveAsync(_x, _y);
        await _browser.Page.Mouse.DownAsync();
        await MeasureCpu(Moves, i => _browser.Page.Mouse.MoveAsync(_x + 10 + i * 4, _y + 10 + i * 2));
        await _browser.Page.Mouse.UpAsync();
        await _browser.Page.WaitForTimeoutAsync(500);
        var panned = await Box(0);
        if (!Library.EndsWith("virt") && Math.Abs(panned[0] - box[0]) < 5) throw new InvalidOperationException("the view did not pan");
        await FindBackground(); // the graph moved: an edge may be under the previous point
        await Press();
        await MeasureAllocations(Moves, Pan);
        await _browser.Page.WaitForTimeoutAsync(300);
        if (!Library.EndsWith("virt") && Math.Abs((await Box(0))[0] - panned[0]) < 5) throw new InvalidOperationException("the view did not follow the script");
    }

    [Benchmark(OperationsPerInvoke = Moves)]
    public Task Pan() => Drive(4, 2);

    [GlobalSetup(Target = nameof(Zoom))]
    public async Task SetupZoom()
    {
        await Prepare(nameof(Zoom));
        (_x, _y) = (800, 450);
        await _browser.Page.Mouse.MoveAsync(_x, _y);
        await MeasureCpu(Ticks, i => _browser.Page.Mouse.WheelAsync(0, i < Ticks / 2 ? 100 : -100));
        await Synthetic();
        await MeasureAllocations(Ticks, Zoom);
    }

    // As many steps out as in: every invocation starts from the same zoom.
    [Benchmark(OperationsPerInvoke = Ticks)]
    public Task Zoom() => _browser.Page.EvaluateAsync("a => bench.wheel(a)", new object[] { (double)_x, (double)_y, Ticks });

    [GlobalCleanup]
    public async Task Cleanup()
    {
        _browser.Check();
        await _browser.DisposeAsync();
    }

    private sealed class Columns : ManualConfig
    {
        public Columns() => AddColumn(
            new PageColumn("CpuPerInput", "CPU/input (ms)", "Time Chrome's main thread was busy per real mouse input, painting included", CpuFile),
            new PageColumn("AllocatedPerInput", "Allocated/input (KB)", "Allocated on the managed heap of the page per scripted input", AllocatedFile));

        public static string CpuFile(string name) => ResultFile("cpu", name);

        public static string AllocatedFile(string name) => ResultFile("allocated", name);

        private static string ResultFile(string kind, string name)
        {
            var folder = Path.Combine(Browser.Setting("WPFLOW_BENCH_OUT"), kind);
            Directory.CreateDirectory(folder);
            return Path.Combine(folder, name + ".txt");
        }

        /// <summary>A value measured in the setup of a case, which BenchmarkDotNet runs in another process: read from its file.</summary>
        private sealed class PageColumn(string id, string name, string legend, Func<string, string> fileOf) : IColumn
        {
            public string Id => id;
            public string ColumnName => name;
            public string Legend => legend;
            public bool AlwaysShow => true;
            public ColumnCategory Category => ColumnCategory.Custom;
            public int PriorityInCategory => 0;
            public bool IsNumeric => true;
            public UnitType UnitType => UnitType.Dimensionless;
            public bool IsAvailable(Summary summary) => true;
            public bool IsDefault(Summary summary, BenchmarkCase benchmarkCase) => false;

            public string GetValue(Summary summary, BenchmarkCase benchmarkCase)
            {
                var parameters = benchmarkCase.Parameters;
                var file = fileOf($"{benchmarkCase.Descriptor.WorkloadMethod.Name}-{parameters["Library"]}-{parameters["Nodes"]}");
                return File.Exists(file) ? File.ReadAllText(file) : "?";
            }

            public string GetValue(Summary summary, BenchmarkCase benchmarkCase, SummaryStyle style) => GetValue(summary, benchmarkCase);
        }
    }
}

/// <summary>First display in a new page each time: from the click to the whole graph in the page.</summary>
[SimpleJob(RunStrategy.ColdStart, launchCount: 10, warmupCount: 0, iterationCount: 1)]
[MedianColumn]
public class LoadBenchmarks
{
    private Browser _browser = null!;
    private (int Nodes, int Edges) _expected;

    [Params("wpflow", "wpflow-virt", "zbd")]
    public string Library { get; set; } = "";

    [Params(100, 500, 2000)]
    public int Nodes { get; set; }

    [GlobalSetup]
    public async Task Setup()
    {
        _browser = await Browser.Start();
        _expected = await _browser.Learn(Library, Nodes);
    }

    [IterationSetup]
    public void NewPage() => _browser.Open(Library, Nodes).GetAwaiter().GetResult();

    [Benchmark]
    public Task FirstDisplay() => _browser.Load(Library, _expected.Nodes, _expected.Edges);

    [GlobalCleanup]
    public async Task Cleanup()
    {
        _browser.Check();
        await _browser.DisposeAsync();
    }
}
