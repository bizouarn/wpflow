using System.Collections;
using Microsoft.AspNetCore.Components;

namespace Wpflow.Blazor;

// MVVM part of FlowView: observable sources (NodesSource/EdgesSource), bindable selection, controller, history of
// the application. The projection and write-back logic is shared with WPF (Wpflow.Core, SourceAdapter). The actions
// that WPF exposes as commands go through the EventCallbacks here.
public partial class FlowView
{
    // ---------- Sources ----------

    /// <summary>
    ///     Collection of node ViewModels (ideally <see cref="System.Collections.Specialized.INotifyCollectionChanged" />,
    ///     elements <see cref="System.ComponentModel.INotifyPropertyChanged" />) projected according to <see cref="NodeMapping" />.
    ///     Do not use <see cref="Nodes" /> at the same time. Modify it on the render context of the component
    ///     (<c>InvokeAsync</c> from a background task).
    /// </summary>
    [Parameter] public IEnumerable? NodesSource { get; set; }

    [Parameter] public IEnumerable? EdgesSource { get; set; }

    /// <summary>ViewModel → <see cref="Node" /> mapping; by default <c>Id</c>, <c>X</c>, <c>Y</c>.</summary>
    [Parameter] public NodeMapping? NodeMapping { get; set; }

    [Parameter] public EdgeMapping? EdgeMapping { get; set; }

    /// <summary>Creates the ViewModel of a node added by the view (paste, <see cref="LoadJson" />).</summary>
    [Parameter] public Func<Node, object?>? NodeFactory { get; set; }

    /// <summary>Creates the ViewModel of an edge created by the view (mouse connection).</summary>
    [Parameter] public Func<Edge, object?>? EdgeFactory { get; set; }

    private NodeSourceAdapter? _nodeSource;
    private EdgeSourceAdapter? _edgeSource;
    private (IEnumerable?, NodeMapping?) _nodeSourceKey;
    private (IEnumerable?, EdgeMapping?) _edgeSourceKey;
    private bool _configuringSources;

    private void ConfigureSources()
    {
        _configuringSources = true;
        try
        {
            ConfigureNodeSource();
            ConfigureEdgeSource();
        }
        finally
        {
            _configuringSources = false;
        }
    }

    private void ConfigureNodeSource()
    {
        // A mapping written in the markup would be recreated at each render: keep it in a field.
        var key = (NodesSource, NodeMapping);
        if (_nodeSourceKey == key) return;
        _nodeSourceKey = key;
        _nodeSource?.Dispose();
        _nodeSource = null;
        if (NodesSource is { } source)
        {
            Nodes = Array.Empty<Node>();
            var adapter = new NodeSourceAdapter(source, NodeMapping ?? Wpflow.Blazor.NodeMapping.Default, () => Nodes, PushNodes,
                () => NodeFactory);
            adapter.ChangedBySource += (before, after) => ViewLogic.Rebase(_editor.History, adapter, before, after);
            // Node templates are memoized: a copied record (equal, but new) makes this node alone redraw.
            adapter.Notified += node => PushNodes(Nodes.Select(n => ReferenceEquals(n, node) ? n with { } : n).ToList());
            ReportMappingWarnings(adapter);
            _nodeSource = adapter;
            ClearHistory();
        }

        _edgeSource?.Refresh(); // edge ends that hold node ViewModels resolve against the new nodes
    }

    /// <summary>Mapped properties a ViewModel type lacks: <see cref="OnError" /> (code <c>mapping</c>), once each.</summary>
    private void ReportMappingWarnings<T>(SourceAdapter<T> adapter) where T : class, IFlowElement
    {
        foreach (var warning in adapter.Warnings) ReportError("mapping", warning.Message);
        adapter.Warned += warning => ReportError("mapping", warning.Message);
    }

    private void ConfigureEdgeSource()
    {
        var key = (EdgesSource, EdgeMapping);
        if (_edgeSourceKey == key) return;
        _edgeSourceKey = key;
        _edgeSource?.Dispose();
        _edgeSource = null;
        if (EdgesSource is not { } source) return;
        Edges = Array.Empty<Edge>();
        var adapter = new EdgeSourceAdapter(source, EdgeMapping ?? Wpflow.Blazor.EdgeMapping.Default, () => Edges, PushEdges,
            () => EdgeFactory, () => _nodeSource);
        adapter.ChangedBySource += (before, after) => ViewLogic.Rebase(_editor.History, adapter, before, after);
        adapter.Notified += edge =>
        {
            _edgeCache.Clear();
            PushEdges(Edges.Select(e => ReferenceEquals(e, edge) ? e with { } : e).ToList());
        };
        ReportMappingWarnings(adapter);
        _edgeSource = adapter;
        ClearHistory();
    }

    private void PushNodes(IReadOnlyList<Node> nodes)
    {
        Nodes = nodes;
        RebuildIndex();
        OnSourcePushed();
    }

    private void PushEdges(IReadOnlyList<Edge> edges)
    {
        Edges = edges;
        OnSourcePushed();
    }

    private bool _renderQueued;

    // A burst of changes (200 ViewModels added one by one) gives only one render: it waits for the end of the current work.
    private void OnSourcePushed()
    {
        _forceLayer = true;
        if (_configuringSources || _renderQueued) return; // while the parameters are read, the render follows anyway
        _renderQueued = true;
        _ = InvokeAsync(async () =>
        {
            await Task.Yield();
            _renderQueued = false;
            _forceLayer = true;
            StateHasChanged();
            await AfterSelectionMaybeChanged();
        });
    }

    /// <summary>The ViewModel of a node of <see cref="NodesSource" /> (without a source: the <see cref="Node" />), or <c>null</c>.</summary>
    public object? NodeModel(string id) => _nodeSource != null ? _nodeSource.ModelOf(id) : _nodeIndex.GetValueOrDefault(id);

    public object? EdgeModel(string id) => _edgeSource != null ? _edgeSource.ModelOf(id) : Edges.FindById(id);

    /// <summary>What an edge template shows (<see cref="EdgeRenderContext.Model" />): the ViewModel of the edge, else <see cref="Edge.Data" />.</summary>
    private object? EdgeModelOf(Edge edge) => _edgeSource?.ModelOf(edge.Id) ?? edge.Data;

    /// <summary>The markup of an edge drawn by default (<see cref="FlowDefaultEdge" />): its style and its markers.</summary>
    internal (string Style, string? MarkerStart, string? MarkerEnd) DefaultEdgeMarkup(Edge e) =>
        (EdgeStyle(e), MarkerRef(e.MarkerStart, e.MarkerStartKey, e.MarkerStartOptions, e),
            MarkerRef(e.MarkerEnd, e.MarkerEndKey, e.MarkerEndOptions, e));

    private string? NodeIdOf(object model) => model is Node n ? n.Id : _nodeSource?.IdOfKnown(model);

    private string? EdgeIdOf(object model) => model is Edge e ? e.Id : _edgeSource?.IdOfKnown(model);

    // ---------- Bindable selection ----------

    /// <summary>
    ///     The selected elements (ViewModels, or <see cref="Node" /> without a source). Bound (<c>@bind-SelectedNodeItems</c>), it
    ///     follows the selection; a new value given by the application selects these elements.
    /// </summary>
    [Parameter] public IReadOnlyList<object>? SelectedNodeItems { get; set; }

    [Parameter] public EventCallback<IReadOnlyList<object>> SelectedNodeItemsChanged { get; set; }

    [Parameter] public IReadOnlyList<object>? SelectedEdgeItems { get; set; }
    [Parameter] public EventCallback<IReadOnlyList<object>> SelectedEdgeItemsChanged { get; set; }

    /// <summary>The first selected node (<c>null</c> if none); a new value selects it alone.</summary>
    [Parameter] public object? SelectedNode { get; set; }

    [Parameter] public EventCallback<object?> SelectedNodeChanged { get; set; }

    // The last value RECEIVED from the application: only a different value is an order. Without a binding, the application
    // gives the same one at each render; it must not undo the selection made with the mouse.
    private List<object> _receivedNodeItems = [], _receivedEdgeItems = [];
    private object? _receivedNode;
    private List<object> _reportedNodeItems = [], _reportedEdgeItems = [];
    private object? _reportedNode;

    private static bool Same(IReadOnlyList<object> a, IReadOnlyList<object> b) =>
        a.Count == b.Count && a.Zip(b).All(p => ReferenceEquals(p.First, p.Second));

    private async Task ApplyBoundSelection()
    {
        List<string>? nodes = null, edges = null;
        if (SelectedNodeItems != null && !Same(SelectedNodeItems, _receivedNodeItems))
        {
            _receivedNodeItems = SelectedNodeItems.ToList();
            nodes = _receivedNodeItems.Select(NodeIdOf).OfType<string>().ToList();
        }

        if (!ReferenceEquals(SelectedNode, _receivedNode))
        {
            _receivedNode = SelectedNode;
            if (!ReferenceEquals(SelectedNode, _reportedNode))
                nodes = SelectedNode is { } one && NodeIdOf(one) is { } id ? [id] : [];
        }

        if (SelectedEdgeItems != null && !Same(SelectedEdgeItems, _receivedEdgeItems))
        {
            _receivedEdgeItems = SelectedEdgeItems.ToList();
            edges = _receivedEdgeItems.Select(EdgeIdOf).OfType<string>().ToList();
        }

        if (nodes == null && edges == null) return;
        var (nodeChanges, edgeChanges) = SelectionOps.Select(Nodes, Edges,
            nodes ?? Nodes.SelectedIds(), edges ?? Edges.SelectedIds(),
            false, ElementsSelectable);
        await ApplyNodeChanges(nodeChanges);
        await ApplyEdgeChanges(edgeChanges);
    }

    private async Task ReportBoundSelection()
    {
        var nodes = Nodes.Where(n => n.Selected).Select(n => NodeModel(n.Id)).OfType<object>().ToList();
        var edges = Edges.Where(e => e.Selected).Select(e => EdgeModel(e.Id)).OfType<object>().ToList();
        var first = nodes.FirstOrDefault();
        if (!Same(nodes, _reportedNodeItems))
        {
            _reportedNodeItems = nodes;
            await SelectedNodeItemsChanged.InvokeAsync(nodes);
        }

        if (!Same(edges, _reportedEdgeItems))
        {
            _reportedEdgeItems = edges;
            await SelectedEdgeItemsChanged.InvokeAsync(edges);
        }

        if (!ReferenceEquals(first, _reportedNode))
        {
            _reportedNode = first;
            await SelectedNodeChanged.InvokeAsync(first);
        }
    }

    // ---------- Application history and controller ----------

    /// <summary>Replaces the view's history (see <see cref="IFlowHistory" />).</summary>
    [Parameter] public IFlowHistory? History { get; set; }

    /// <summary>Hands the application what it needs to drive the view, once: <c>ControllerChanged="c => vm.Flow = c"</c>.</summary>
    [Parameter] public EventCallback<IFlowController> ControllerChanged { get; set; }

    private IFlowController? _controller;

    /// <summary>The controller of this view: it only exposes <see cref="IFlowController" />.</summary>
    [Parameter] public IFlowController? Controller { get; set; }

    private async Task PublishController()
    {
        if (!ControllerChanged.HasDelegate || _controller != null) return;
        _controller = new FlowController(this);
        await ControllerChanged.InvokeAsync(_controller);
    }

    private sealed class FlowController(FlowView flow) : IFlowController
    {
        private Task<T> On<T>(Func<Task<T>> action)
        {
            var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            _ = flow.InvokeAsync(async () =>
            {
                try
                {
                    done.SetResult(await action());
                    flow.Refresh();
                }
                catch (Exception e)
                {
                    done.SetException(e);
                }
            });
            return done.Task;
        }

        private Task On(Func<Task> action) => On(async () =>
        {
            await action();
            return true;
        });

        public Task<bool> FitView(FitViewOptions? options = null) => On(() => flow.FitView(options));
        public Task ZoomIn() => On(() => flow.ZoomIn());
        public Task ZoomOut() => On(() => flow.ZoomOut());
        public Task ZoomTo(double zoom) => On(() => flow.ZoomTo(zoom));

        public Task<bool> CenterOn(string nodeId) => On(async () =>
        {
            if (!flow._absNodes.TryGetValue(nodeId, out var n) || n.Width is not { } w || n.Height is not { } h) return false;
            await flow.SetCenter(n.Position.X + w / 2, n.Position.Y + h / 2);
            return true;
        });

        public Task SetCenter(double x, double y, double? zoom = null, TimeSpan duration = default) =>
            On(() => flow.SetCenter(x, y, zoom, duration));

        public Task SelectAll() => On(flow.SelectAll);
        public Task ClearSelection() => On(flow.ClearSelection);
        public Task<bool> DeleteSelection() => On(flow.DeleteSelected);
        public bool Copy() => flow.Copy();
        public Task<bool> Cut() => On(flow.Cut);
        public Task<bool> Paste() => On(flow.Paste);
        public Task<bool> Undo() => On(flow.Undo);
        public Task<bool> Redo() => On(flow.Redo);
        public XYPosition ScreenToFlow(XYPosition container) => flow.ScreenToFlow(container);
        public XYPosition FlowToScreen(XYPosition position) => flow.FlowToScreen(position);
    }

    private void DisposeSources()
    {
        _nodeSource?.Dispose();
        _edgeSource?.Dispose();
    }
}
