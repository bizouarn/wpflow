using System.Collections;
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Input;
using Wpflow.Core;

namespace Wpflow.Wpf;

// MVVM part of FlowView: observable sources (NodesSource/EdgesSource) and bindable selection.
public partial class FlowView
{
    #region Observable sources

    /// <summary>
    ///     Collection of node ViewModels (ideally <see cref="INotifyCollectionChanged" />, elements
    ///     <see cref="System.ComponentModel.INotifyPropertyChanged" />) projected into <see cref="Nodes" /> according to <see cref="NodeMapping" />.
    ///     Do not use <see cref="Nodes" /> at the same time. 
    /// </summary>
    public static readonly DependencyProperty NodesSourceProperty = DependencyProperty.Register(
        nameof(NodesSource), typeof(IEnumerable), typeof(FlowView),
        new PropertyMetadata(null, (d, _) => ((FlowView)d).ResetNodeSource()));

    public static readonly DependencyProperty EdgesSourceProperty = DependencyProperty.Register(
        nameof(EdgesSource), typeof(IEnumerable), typeof(FlowView),
        new PropertyMetadata(null, (d, _) => ((FlowView)d).ResetEdgeSource()));

    /// <summary>ViewModel → <see cref="Node" /> mapping; by default <c>Id</c>, <c>X</c>, <c>Y</c>. To set before <see cref="NodesSource" />.</summary>
    public static readonly DependencyProperty NodeMappingProperty = DependencyProperty.Register(
        nameof(NodeMapping), typeof(NodeMapping), typeof(FlowView),
        new PropertyMetadata(null, (d, _) => ((FlowView)d).ResetNodeSource()));

    public static readonly DependencyProperty EdgeMappingProperty = DependencyProperty.Register(
        nameof(EdgeMapping), typeof(EdgeMapping), typeof(FlowView),
        new PropertyMetadata(null, (d, _) => ((FlowView)d).ResetEdgeSource()));

    public IEnumerable? NodesSource
    {
        get => (IEnumerable?)GetValue(NodesSourceProperty);
        set => SetValue(NodesSourceProperty, value);
    }

    public IEnumerable? EdgesSource
    {
        get => (IEnumerable?)GetValue(EdgesSourceProperty);
        set => SetValue(EdgesSourceProperty, value);
    }

    public NodeMapping? NodeMapping
    {
        get => (NodeMapping?)GetValue(NodeMappingProperty);
        set => SetValue(NodeMappingProperty, value);
    }

    public EdgeMapping? EdgeMapping
    {
        get => (EdgeMapping?)GetValue(EdgeMappingProperty);
        set => SetValue(EdgeMappingProperty, value);
    }

    /// <summary>Creates the ViewModel of a node added by the view (drop from a palette…); it is added to <see cref="NodesSource" />. Can be bound to a property of the ViewModel.</summary>
    public static readonly DependencyProperty NodeFactoryProperty = DependencyProperty.Register(
        nameof(NodeFactory), typeof(Func<Node, object?>), typeof(FlowView), new PropertyMetadata(null));

    /// <summary>Creates the ViewModel of an edge created by the view (mouse connection); it is added to <see cref="EdgesSource" />. Can be bound to a property of the ViewModel.</summary>
    public static readonly DependencyProperty EdgeFactoryProperty = DependencyProperty.Register(
        nameof(EdgeFactory), typeof(Func<Edge, object?>), typeof(FlowView), new PropertyMetadata(null));

    public Func<Node, object?>? NodeFactory
    {
        get => (Func<Node, object?>?)GetValue(NodeFactoryProperty);
        set => SetValue(NodeFactoryProperty, value);
    }

    public Func<Edge, object?>? EdgeFactory
    {
        get => (Func<Edge, object?>?)GetValue(EdgeFactoryProperty);
        set => SetValue(EdgeFactoryProperty, value);
    }

    private NodeSourceAdapter? _nodeSource;
    private EdgeSourceAdapter? _edgeSource;

    /// <summary>
    ///     With <see cref="NodesSource" />, the node templates get <see cref="Node.Data" /> (the ViewModel) as their
    ///     <c>DataContext</c> instead of the <see cref="Node" />. Set before the adapter writes the first nodes.
    /// </summary>
    internal bool NodeTemplatesGetData { get; private set; }

    /// <summary>The view shows ViewModels (<see cref="NodesSource" /> or <see cref="EdgesSource" />).</summary>
    private bool BoundToSources => NodesSource != null || EdgesSource != null;

    /// <summary>
    ///     Defaults of the settings that write into the ViewModels by themselves (undo, keyboard deletion, cut and paste): off with
    ///     a source, while the application has not set a value (locally, by a style or a binding). Written with
    ///     <c>SetCurrentValue</c>, which any value of the application replaces. Not a coercion: during a <c>SetValue</c>, a coercion
    ///     still sees the previous value source, and would refuse a value set after the source.
    /// </summary>
    private void ApplySourceDefaults()
    {
        ApplySourceDefault(HistoryEnabledProperty, false);
        ApplySourceDefault(DeleteKeyEnabledProperty, false);
        ApplySourceDefault(ClipboardShortcutsEnabledProperty, false);
    }

    private void ApplySourceDefault(DependencyProperty property, object whenBound)
    {
        var source = DependencyPropertyHelper.GetValueSource(this, property);
        if (source.BaseValueSource != BaseValueSource.Default) return; // the application chose
        if (BoundToSources)
        {
            if (!Equals(GetValue(property), whenBound)) SetCurrentValue(property, whenBound);
        }
        else if (source.IsCurrent)
        {
            InvalidateProperty(property); // back to the default of an unbound view
        }
    }

    private void ResetNodeSource()
    {
        ApplySourceDefaults();
        _nodeSource?.Dispose();
        _nodeSource = null;
        if (NodeTemplatesGetData != (NodesSource != null))
        {
            NodeTemplatesGetData = NodesSource != null;
            // Nodes already shown switch context now: removing the source does not replace them.
            foreach (var host in _hosts.Values) host.RefreshContent();
            foreach (var host in _retainedHosts.Elements) host.RefreshContent();
        }

        if (NodesSource is { } source)
        {
            var adapter = _nodeSource = new NodeSourceAdapter(source, NodeMapping ?? Wpflow.Wpf.NodeMapping.Default, () => Nodes,
                items => SetCurrentValue(NodesProperty, items), () => NodeFactory);
            adapter.Defer = RunLater;
            // A change made by the application must not be undone by the cancellation of a gesture.
            adapter.ChangedBySource += (before, after) => ViewLogic.Rebase(_editor.History, adapter, before, after);
            ReportMappingWarnings(adapter);
            ClearHistory();
        }

        _edgeSource?.Refresh(); // edge ends that hold node ViewModels resolve against the new nodes
    }

    private void ResetEdgeSource()
    {
        ApplySourceDefaults();
        _edgeSource?.Dispose();
        _edgeSource = null;
        if (EdgesSource is { } source) AttachEdgeSource(source);
        // The adapter wrote the first edges before it was known here: the models of the edge templates change now.
        RefreshEdges(null);
    }

    private void AttachEdgeSource(IEnumerable source)
    {
        var adapter = _edgeSource = new EdgeSourceAdapter(source, EdgeMapping ?? Wpflow.Wpf.EdgeMapping.Default, () => Edges,
            items => SetCurrentValue(EdgesProperty, items), () => EdgeFactory, () => _nodeSource);
        adapter.Defer = RunLater;
        adapter.ChangedBySource += (before, after) => ViewLogic.Rebase(_editor.History, adapter, before, after);
        ReportMappingWarnings(adapter);
        ClearHistory();
    }

    /// <summary>Mapped properties a ViewModel type lacks: <see cref="ErrorOccurred" /> (code <c>mapping</c>), once each.</summary>
    private void ReportMappingWarnings<T>(SourceAdapter<T> adapter) where T : class, IFlowElement
    {
        foreach (var warning in adapter.Warnings) Report(warning);
        adapter.Warned += Report;

        void Report(MappingWarning warning) => ReportError("mapping:" + warning.Message, "mapping", warning.Message);
    }

    private void RunLater(Action action) => Dispatcher.BeginInvoke(action);

    /// <summary>Applies the ViewModel changes still waiting (a burst), before the view is read.</summary>
    private void FlushSources()
    {
        _nodeSource?.Flush();
        _edgeSource?.Flush();
    }

    /// <summary>Clears the view's history (after loading another document, for example).</summary>
    public void ClearHistory()
    {
        _editor.History.Clear();
        UpdateHistoryState();
    }

    /// <summary>The ViewModel (or, without a source, the <see cref="Node" />) of a node id.</summary>
    private object? NodeElement(string id) =>
        _nodeSource?.ModelOf(id) ?? RawNode(id) ?? Nodes.FindById(id); // the index only exists after the template

    private object? EdgeElement(string id) => _edgeSource?.ModelOf(id) ?? Edges.FindById(id);

    /// <summary>What an edge template shows: the ViewModel of the edge with <c>EdgesSource</c>, else <see cref="Edge.Data" />.</summary>
    internal object? EdgeModelOf(Edge edge) => _edgeSource?.ModelOf(edge.Id) ?? edge.Data;

    #endregion

    #region Bindable selection

    public static readonly DependencyProperty SelectedNodesProperty = DependencyProperty.Register(
        nameof(SelectedNodes), typeof(IList), typeof(FlowView),
        new FrameworkPropertyMetadata(Array.Empty<object>(), FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (d, e) => ((FlowView)d).NodeSelection.OnAssigned((IList?)e.NewValue)));

    public static readonly DependencyProperty SelectedEdgesProperty = DependencyProperty.Register(
        nameof(SelectedEdges), typeof(IList), typeof(FlowView),
        new FrameworkPropertyMetadata(Array.Empty<object>(), FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (d, e) => ((FlowView)d).EdgeSelection.OnAssigned((IList?)e.NewValue)));

    public static readonly DependencyProperty SelectedNodeProperty = DependencyProperty.Register(
        nameof(SelectedNode), typeof(object), typeof(FlowView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (d, e) => ((FlowView)d).OnSelectedNodeAssigned(e.NewValue)));

    /// <summary>
    ///     Selected nodes: the ViewModels of <see cref="NodesSource" /> (or <see cref="Node" />s without a source).
    ///     Read: a <c>OneWay</c> binding is enough. Written (<c>TwoWay</c>): selects these elements. If the bound value is an
    ///     modifiable observable collection (<c>ObservableCollection</c>), it is updated in place and its changes are tracked.
    /// </summary>
    public IList SelectedNodes
    {
        get
        {
            FlushSources();
            return (IList)GetValue(SelectedNodesProperty);
        }
        set => SetValue(SelectedNodesProperty, value);
    }

    public IList SelectedEdges
    {
        get
        {
            FlushSources();
            return (IList)GetValue(SelectedEdgesProperty);
        }
        set => SetValue(SelectedEdgesProperty, value);
    }

    /// <summary>First selected node (<c>null</c> if none); writing it selects it alone.</summary>
    public object? SelectedNode
    {
        get
        {
            FlushSources();
            return GetValue(SelectedNodeProperty);
        }
        set => SetValue(SelectedNodeProperty, value);
    }

    private SelectionMirror? _nodeSelection, _edgeSelection;
    private readonly List<string> _selectedIds = new(); // reused: no allocation on each update
    private bool _syncingSelectedNode;

    private SelectionMirror NodeSelection => _nodeSelection ??= new SelectionMirror(this, SelectedNodesProperty,
        NodeElement, item => item is Node n ? n.Id : _nodeSource?.IdOfKnown(item), ids => Select(ids, Edges.SelectedIds(), false));

    private SelectionMirror EdgeSelection => _edgeSelection ??= new SelectionMirror(this, SelectedEdgesProperty,
        EdgeElement, item => item is Edge e ? e.Id : _edgeSource?.IdOfKnown(item), ids => Select(Nodes.SelectedIds(), ids, false));

    /// <summary>To call when <see cref="Nodes" /> changes: updates the exposed selection, allocating nothing if it did not change.</summary>
    private void UpdateSelectedNodes()
    {
        _selectedIds.Clear();
        foreach (var node in Nodes)
            if (node.Selected)
                _selectedIds.Add(node.Id);

        NodeSelection.Update(_selectedIds);

        var first = _selectedIds.Count > 0 ? NodeElement(_selectedIds[0]) : null;
        if (Equals(first, SelectedNode)) return;
        _syncingSelectedNode = true;
        try
        {
            SetCurrentValue(SelectedNodeProperty, first);
        }
        finally
        {
            _syncingSelectedNode = false;
        }
    }

    private void UpdateSelectedEdges()
    {
        _selectedIds.Clear();
        foreach (var edge in Edges)
            if (edge.Selected)
                _selectedIds.Add(edge.Id);

        EdgeSelection.Update(_selectedIds);
    }

    private void OnSelectedNodeAssigned(object? item)
    {
        if (_syncingSelectedNode) return;
        var id = item switch { null => null, Node n => n.Id, _ => _nodeSource?.IdOfKnown(item) };
        Select(id == null ? [] : [id], Edges.SelectedIds(), false);
    }

    #endregion

    #region JSON

    /// <summary>
    ///     Exports the graph in React Flow format. With a source of ViewModels, <c>Node.Data</c> is <b>not</b> written by
    ///     default (a ViewModel is not meant to be serialized as is): pass <paramref name="data" /> to choose what
    ///     is written (a transfer object, or <c>n =&gt; n.Data</c> for the ViewModel itself).
    /// </summary>
    public string ToJson(Func<Node, object?>? data = null, bool indented = true) =>
        GraphSerializer.ToJson(Nodes, Edges, Viewport, indented, data ?? (_nodeSource != null ? _ => null : null));

    /// <summary>
    ///     Loads a graph in React Flow format. Without a source: replaces <see cref="Nodes" /> and <see cref="Edges" />.
    ///     With a source: empties the collection and adds to it the ViewModels created by <see cref="NodeFactory" /> /
    ///     <see cref="EdgeFactory" /> (required), whose mapped properties are filled in.
    /// </summary>
    public void LoadJson(string json)
    {
        var graph = GraphSerializer.FromJson(json);
        _nodeSource?.Load(graph.Nodes);
        _edgeSource?.Load(graph.Edges);
        if (_nodeSource == null) Nodes = graph.Nodes;
        if (_edgeSource == null) Edges = graph.Edges;
        ClearHistory();
        Viewport = graph.Viewport;
    }

    #endregion
}

/// <summary>
///     Keeps a selection property (<see cref="FlowView.SelectedNodes" />…) synchronized with the actual selection,
///     in both directions: the view updates it when the selection changes, and selects when it is written.
/// </summary>
internal sealed class SelectionMirror
{
    private readonly FlowView _flow;
    private readonly DependencyProperty _property;
    private readonly Func<string, object?> _elementOf;
    private readonly Func<object, string?> _idOf;
    private readonly Action<List<string>> _apply;
    private List<string> _ids = new();
    private IList? _owned; // the list we created (never modified in place: a OneWay binding would not be notified of it)
    private INotifyCollectionChanged? _watched;
    private bool _syncing, _inCollectionEvent;

    public SelectionMirror(FlowView flow, DependencyProperty property, Func<string, object?> elementOf,
        Func<object, string?> idOf, Action<List<string>> apply)
    {
        _flow = flow;
        _property = property;
        _elementOf = elementOf;
        _idOf = idOf;
        _apply = apply;
    }

    /// <summary>The actual selection is <paramref name="ids" />: updates the property if it differs.</summary>
    public void Update(List<string> ids)
    {
        if (_ids.SequenceEqual(ids)) return;
        _ids = ids.ToList();
        CommandManager.InvalidateRequerySuggested(); // Delete / Clear selection depend on the selection
        var elements = GraphLists.ElementsOf(_ids, _elementOf);
        _syncing = true;
        try
        {
            if (_flow.GetValue(_property) is IList { IsReadOnly: false, IsFixedSize: false } external &&
                !ReferenceEquals(external, _owned) && external is INotifyCollectionChanged)
            {
                if (SameContent(external, elements)) return; // already up to date (case of the change that caused this selection)
                if (_inCollectionEvent)
                {
                    // An ObservableCollection refuses to be modified during its own event: we defer.
                    var wanted = elements;
                    _flow.Dispatcher.BeginInvoke(() =>
                    {
                        if (!_ids.SequenceEqual(wanted.Select(_idOf))) return; // the selection has changed again in the meantime
                        _syncing = true;
                        try
                        {
                            external.Clear();
                            foreach (var element in wanted) external.Add(element);
                        }
                        finally
                        {
                            _syncing = false;
                        }
                    });
                    return;
                }

                external.Clear(); // ViewModel collection: updated in place
                foreach (var element in elements) external.Add(element);
            }
            else
            {
                _owned = elements;
                _flow.SetCurrentValue(_property, elements);
                Watch(null);
            }
        }
        finally
        {
            _syncing = false;
        }
    }

    /// <summary>The property received a value from outside: selects these elements.</summary>
    public void OnAssigned(IList? value)
    {
        if (_syncing) return;
        Watch(ReferenceEquals(value, _owned) ? null : value as INotifyCollectionChanged);
        Apply(value);
    }

    private void Watch(INotifyCollectionChanged? collection)
    {
        if (ReferenceEquals(collection, _watched)) return;
        // Weak subscription: the bound collection often lives longer than the view.
        if (_watched != null) CollectionChangedEventManager.RemoveHandler(_watched, OnCollectionChanged);
        _watched = collection;
        if (_watched != null) CollectionChangedEventManager.AddHandler(_watched, OnCollectionChanged);
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_syncing) return;
        _inCollectionEvent = true;
        try
        {
            Apply(_flow.GetValue(_property) as IList);
        }
        finally
        {
            _inCollectionEvent = false;
        }
    }

    private static bool SameContent(IList list, IReadOnlyList<object> elements)
    {
        if (list.Count != elements.Count) return false;
        for (var i = 0; i < elements.Count; i++)
            if (!ReferenceEquals(list[i], elements[i]))
                return false;
        return true;
    }

    private void Apply(IList? value) =>
        _apply(value?.Cast<object>().Select(_idOf).OfType<string>().ToList() ?? []);
}
