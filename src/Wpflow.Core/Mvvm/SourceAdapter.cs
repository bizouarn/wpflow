using System.Collections;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace Wpflow.Core;

/// <summary>
///     Projects a collection of ViewModels (<c>FlowView.NodesSource</c> / <c>EdgesSource</c>) onto a view's lists of
///     immutable <c>record</c>s, and writes back to the ViewModel the changes applied by the view (position, size,
///     selection, removal…). Records that did not change keep their reference: the view only reprocesses what moved.
///     Shared by the WPF and Blazor views; use it on the thread (or render context) of the view.
///     The source does not hold the adapter: keep a reference to it as long as it must follow the source.
/// </summary>
public abstract class SourceAdapter<T> : IDisposable where T : class
{
    private readonly Dictionary<object, string> _idByModel = new(ReferenceEqualityComparer.Instance);
    private readonly IEnumerable _source;
    private readonly HashSet<string> _paths;
    private readonly Func<IReadOnlyList<T>> _current;
    private readonly Action<IReadOnlyList<T>> _push;
    private readonly WeakListener _listener;
    private readonly Dictionary<string, object> _modelById = new();
    private readonly Dictionary<string, object> _removed = new(); // ViewModels removed by the view: an Undo puts them back as they were
    private int _writing; // > 0 while writing to the ViewModel: its PropertyChanged notifications are not changes to read back
    private HashSet<object>? _notified; // ViewModels that notified while a change was being written back: to be re-read afterwards
    private List<ModelBinding<T>> _bindings = [];
    private string _idPath = "Id";
    private string? _dataPath;
    private HashSet<string?>? _gesturePaths;
    private readonly HashSet<object> _waiting = new(ReferenceEqualityComparer.Instance); // notified during a burst, not yet applied
    private int _burstThread; // the thread of the burst in progress; 0 = none
    private readonly HashSet<Type> _checked = []; // ViewModel types whose mapped properties were checked
    private readonly List<MappingWarning> _warnings = [];

    /// <summary>The mapped properties that ViewModel types lack or cannot hold, found so far (see <see cref="MappingWarning" />).</summary>
    public IReadOnlyList<MappingWarning> Warnings => _warnings;

    /// <summary>A new entry of <see cref="Warnings" />: the first ViewModel of a type was added to the source.</summary>
    public event Action<MappingWarning>? Warned;

    /// <summary><c>NodeMapping</c> or <c>EdgeMapping</c>, for the warnings.</summary>
    private protected abstract string MappingName { get; }

    /// <summary>
    ///     A ViewModel notified without its record changing (an unmapped property: a title the model displays). WPF
    ///     follows its bindings on its own; a view that memoizes the rendering of its elements uses this to redraw that one.
    /// </summary>
    public event Action<T>? Notified;

    /// <summary>
    ///     Runs an action later on the thread of the view (a dispatcher). When set, a burst of ViewModel notifications (a
    ///     group moved by the application) no longer replaces the view's list once per property: the first one is applied
    ///     at once, those that follow before the action runs are applied together, by it or by <see cref="Flush" />.
    ///     <c>null</c> (default): each notification is applied at once.
    /// </summary>
    public Action<Action>? Defer { get; set; }

    private protected SourceAdapter(IEnumerable source, Func<IReadOnlyList<T>> current, Action<IReadOnlyList<T>> push)
    {
        _source = source;
        _current = current;
        _push = push;
        _paths = [];
        _listener = new WeakListener(this);
    }

    /// <summary>
    ///     A ViewModel changed by itself (not because of the view): the record before and the one after. The view uses it
    ///     so that undoing a gesture does not revert that change.
    /// </summary>
    public event Action<T, T>? ChangedBySource;

    /// <summary>The properties that gestures modify: undo restores them, even if the source has adjusted them since.</summary>
    private protected abstract IEnumerable<string?> GesturePaths { get; }

    private protected abstract string IdOfRecord(T item);
    private protected abstract T NewRecord(string id);
    private protected abstract object? DataOf(T item);
    private protected abstract T WithData(T item, object? data);

    /// <summary>The data of a record when no property is designated by <c>DataPath</c>.</summary>
    private protected abstract object? DefaultData(object model, T previous);

    private protected void Start(string idPath, string? dataPath, List<ModelBinding<T>> bindings)
    {
        _idPath = idPath;
        _dataPath = dataPath;
        _bindings = bindings;
        _paths.Add(idPath);
        if (dataPath != null) _paths.Add(dataPath);
        foreach (var binding in bindings) _paths.Add(binding.Path);
        if (_source is INotifyCollectionChanged changed) changed.CollectionChanged += _listener.CollectionChanged;
        Rebuild();
    }

    public void Dispose()
    {
        if (_source is INotifyCollectionChanged changed) changed.CollectionChanged -= _listener.CollectionChanged;
        foreach (var model in _idByModel.Keys)
            if (model is INotifyPropertyChanged inpc)
                inpc.PropertyChanged -= _listener.ItemChanged;
        _idByModel.Clear();
        _modelById.Clear();
        _waiting.Clear();
        GC.SuppressFinalize(this);
    }

    /// <summary>The ViewModel matching the id of a node/edge, or <c>null</c>.</summary>
    public object? ModelOf(string id) => _modelById.GetValueOrDefault(id);

    /// <summary>The ViewModels of the source by id.</summary>
    private protected IReadOnlyDictionary<string, object> ModelsById => _modelById;

    /// <summary>The id of a ViewModel (or <c>null</c> if it does not belong to the source).</summary>
    public string? IdOfKnown(object model) => _idByModel.GetValueOrDefault(model);

    // Ids given to ViewModels without one (no IdPath property, or an empty value): kept per object, so an undo that puts
    // a removed ViewModel back finds the same id. Weak: a ViewModel gone from the source is not held.
    private readonly ConditionalWeakTable<object, string> _autoIds = new();
    private int _nextAutoId;

    /// <summary>The id of a ViewModel read without reflection (an optional interface); false: read it by name.</summary>
    private protected virtual bool TryDirectId(object model, out string? id)
    {
        id = null;
        return false;
    }

    private string IdOf(object model)
    {
        var id = TryDirectId(model, out var direct) ? direct : Reflect.Text(model, _idPath);
        if (!string.IsNullOrEmpty(id)) return id!;
        if (_autoIds.TryGetValue(model, out var auto)) return auto;
        auto = "wpflow-auto-" + ++_nextAutoId;
        _autoIds.Add(model, auto);
        return auto;
    }

    /// <summary>A ViewModel without an id that the view created for <paramref name="id" /> (a connection, a loaded graph) keeps that id.</summary>
    private void AdoptId(object model, string id)
    {
        if (!string.IsNullOrEmpty(Reflect.Text(model, _idPath))) return;
        _autoIds.Remove(model);
        _autoIds.Add(model, id);
    }

    private T Project(object model, T? previous)
    {
        var id = IdOf(model);
        var record = previous != null && IdOfRecord(previous) == id ? previous : NewRecord(id);
        var before = record;
        foreach (var binding in _bindings)
            record = binding.ReadDirect?.Invoke(model, record) ?? binding.Read(record, Reflect.Get(model, binding.Path));
        record = WithData(record, _dataPath == null ? DefaultData(model, before) : Reflect.Get(model, _dataPath));
        return record;
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_writing == 0) Rebuild();
    }

    private void OnItemChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender == null) return;
        if (!string.IsNullOrEmpty(e.PropertyName) && !_paths.Contains(e.PropertyName))
        {
            if (_writing == 0 && Notified != null && RecordOf(sender) is { } shown) Notified(shown);
            return;
        }

        if (_writing > 0)
        {
            _notified?.Add(sender);
            return;
        }

        if (!_idByModel.TryGetValue(sender, out var oldId) || IdOf(sender) != oldId)
        {
            Rebuild(); // the identity changed: everything must be recomputed
            return;
        }

        var thread = Environment.CurrentManagedThreadId;
        if (_burstThread == thread)
        {
            _waiting.Add(sender);
            return;
        }

        if (Defer is { } defer && _burstThread == 0)
        {
            _burstThread = thread;
            defer(EndBurst);
        }

        Read([sender]);
    }

    private void EndBurst()
    {
        _burstThread = 0;
        Flush();
    }

    /// <summary>Applies the notifications that wait for the end of a burst (see <see cref="Defer" />). A view calls it before reading its list.</summary>
    public void Flush()
    {
        if (_waiting.Count == 0) return;
        var models = _waiting.ToArray();
        _waiting.Clear(); // first: applying them reads the view's list, which flushes
        Read(models);
    }

    /// <summary>Re-reads ViewModels that notified and replaces the view's list once.</summary>
    private void Read(object[] models)
    {
        var current = _current();
        Dictionary<string, int>? index = null;
        if (models.Length > 1)
        {
            index = new Dictionary<string, int>(models.Length);
            foreach (var model in models)
                if (_idByModel.TryGetValue(model, out var id))
                    index[id] = -1;
            Locate(current, index);
        }

        List<T>? list = null;
        List<T>? unchanged = null;
        foreach (var model in models)
        {
            // A ViewModel gone or renamed since its notification is the business of Rebuild.
            if (!_idByModel.TryGetValue(model, out var id) || IdOf(model) != id) continue;
            var at = index == null ? IndexOf(current, id) : index.TryGetValue(id, out var found) ? found : -1;
            if (at < 0) continue;
            var before = current[at];
            var updated = Project(model, before);
            if (updated.Equals(before))
            {
                (unchanged ??= []).Add(before);
                continue;
            }

            list ??= current.ToList();
            list[at] = updated;
            ChangedBySource?.Invoke(before, updated);
        }

        if (list != null) _push(list);
        if (unchanged != null)
            foreach (var item in unchanged)
                Notified?.Invoke(item);
    }

    /// <summary>
    ///     Sets the position in <paramref name="items" /> of each id of <paramref name="ids" /> (values -1 on entry; the first
    ///     element wins on a duplicate), in one pass that stops once they are all found. A burst re-reads a few ViewModels: an
    ///     index of every element of a large graph at each step of a drag was most of what it allocated.
    /// </summary>
    private void Locate(IReadOnlyList<T> items, Dictionary<string, int> ids)
    {
        var missing = ids.Count;
        for (var i = 0; i < items.Count && missing > 0; i++)
        {
            var id = IdOfRecord(items[i]);
            if (!ids.TryGetValue(id, out var at) || at >= 0) continue;
            ids[id] = i;
            missing--;
        }
    }

    private int IndexOf(IReadOnlyList<T> items, string id)
    {
        for (var i = 0; i < items.Count; i++)
            if (IdOfRecord(items[i]) == id)
                return i;
        return -1;
    }

    /// <summary>
    ///     The subscription to the source and to the ViewModels, which often live longer than the view (a reopened document):
    ///     it does not hold the adapter, so neither the view that owns it. A subscription that has become useless removes
    ///     itself at the next notification.
    /// </summary>
    private sealed class WeakListener(SourceAdapter<T> adapter)
    {
        private readonly WeakReference<SourceAdapter<T>> _adapter = new(adapter);

        public void CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            if (_adapter.TryGetTarget(out var target)) target.OnCollectionChanged(sender, e);
            else if (sender is INotifyCollectionChanged source) source.CollectionChanged -= CollectionChanged;
        }

        public void ItemChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (_adapter.TryGetTarget(out var target)) target.OnItemChanged(sender, e);
            else if (sender is INotifyPropertyChanged item) item.PropertyChanged -= ItemChanged;
        }
    }

    /// <summary>The items by id; on a duplicate, the first one wins, as in the projection of the source.</summary>
    private protected static Dictionary<string, T> ById(IReadOnlyList<T> items, Func<T, string> id)
    {
        var byId = new Dictionary<string, T>(items.Count);
        foreach (var item in items)
            if (!byId.ContainsKey(id(item)))
                byId.Add(id(item), item);
        return byId;
    }

    private T? RecordOf(object model)
    {
        if (!_idByModel.TryGetValue(model, out var id)) return null;
        var current = _current();
        for (var i = 0; i < current.Count; i++)
            if (IdOfRecord(current[i]) == id) return current[i];
        return null;
    }

    /// <summary>
    ///     Reports on <paramref name="target" /> the mapped properties that differ between <paramref name="before" /> and
    ///     <paramref name="after" />: a state kept by the history thus stays up to date with what the source changed. The
    ///     properties that gestures modify (position, size, selection, rotation, edge endpoints) are left alone: an
    ///     application that adjusts them after a gesture (alignment at the end of a drag) must be undoable along with it.
    /// </summary>
    public T Rebase(T target, T before, T after)
    {
        var gestures = _gesturePaths ??= GesturePaths.ToHashSet();
        foreach (var binding in _bindings)
            if (!gestures.Contains(binding.Path) && !Equals(binding.Value(before), binding.Value(after)))
                target = binding.Copy(target, after);
        if (!Equals(DataOf(before), DataOf(after))) target = WithData(target, DataOf(after));
        return target;
    }

    /// <summary>
    ///     Reads the whole source again. A view calls it on its edges when its node source changes: ends that hold node
    ///     ViewModels then resolve to the new ids.
    /// </summary>
    public void Refresh() => Rebuild();

    /// <summary>Recomputes the whole list reusing the unchanged records; subscribes the new ViewModels.</summary>
    private protected void Rebuild()
    {
        Flush();
        var current = _current();
        var previous = new Dictionary<string, T>(current.Count);
        foreach (var item in current) previous.TryAdd(IdOfRecord(item), item);

        var models = new List<object>();
        foreach (var model in _source)
            if (model != null)
                models.Add(model);

        var known = new HashSet<object>(models, ReferenceEqualityComparer.Instance);
        foreach (var gone in _idByModel.Keys.Where(m => !known.Contains(m)).ToList())
        {
            if (gone is INotifyPropertyChanged inpc) inpc.PropertyChanged -= _listener.ItemChanged;
            _idByModel.Remove(gone);
        }

        _modelById.Clear();
        var list = new List<T>(models.Count);
        var seen = new HashSet<string>();
        foreach (var model in models)
        {
            var id = IdOf(model);
            if (!seen.Add(id)) continue; // duplicate id: the first one wins, as in Changes.Apply
            if (_checked.Add(model.GetType())) Check(model);

            if (!_idByModel.ContainsKey(model) && model is INotifyPropertyChanged inpc) inpc.PropertyChanged += _listener.ItemChanged;
            _idByModel[model] = id;
            _modelById[id] = model;

            previous.TryGetValue(id, out var before);
            var projected = Project(model, before);
            list.Add(before != null && projected.Equals(before) ? before : projected);
        }

        Rebuilt();
        if (!SameRecords(list, current)) _push(list);
    }

    /// <summary>The ViewModels of the source were read again (before the new records are pushed).</summary>
    private protected virtual void Rebuilt()
    {
    }

    /// <summary>
    ///     Checks the mapped properties against the first ViewModel of a type: a name the type lacks (a typo) or a type the view
    ///     cannot read would otherwise be ignored without a word. The conventional names (<c>Id</c>, <c>X</c>, <c>Y</c>) may be absent.
    /// </summary>
    private void Check(object model)
    {
        if (_idPath != "Id") Expect(model, _idPath, null);
        if (_dataPath != null) Expect(model, _dataPath, null);
        foreach (var binding in _bindings)
        {
            if (binding.ReadDirect?.Invoke(model, NewRecord("")) != null) continue; // served by an optional interface (an explicit implementation)
            if (!binding.Optional || Reflect.TypeOf(model, binding.Path) != null)
                Expect(model, binding.Path, binding.Expected);
        }
    }

    private void Expect(object model, string path, Expectation? expected)
    {
        var type = model.GetType();
        string message;
        if (Reflect.TypeOf(model, path) is not { } declared)
            message = $"{MappingName}: {type.Name} has no public property '{path}'; it is ignored.";
        else if (expected != null && !expected.Allows(declared))
            message = $"{MappingName}: {type.Name}.{path} is a {declared.Name}, not {expected.Description}; it is ignored.";
        else
            return;

        var warning = new MappingWarning(type, path, message);
        _warnings.Add(warning);
        Trace.TraceWarning("wpflow: " + message);
        Warned?.Invoke(warning);
    }

    /// <summary>True when both lists hold the same records, by reference and in the same order.</summary>
    private static bool SameRecords(List<T> list, IReadOnlyList<T> current)
    {
        if (list.Count != current.Count) return false;
        for (var i = 0; i < list.Count; i++)
            if (!ReferenceEquals(list[i], current[i])) return false;
        return true;
    }

    /// <summary>Runs <paramref name="write" /> (writes to the ViewModels) without their notifications coming back here.</summary>
    private void Write(Action write)
    {
        _writing++;
        try
        {
            write();
        }
        finally
        {
            _writing--;
        }
    }

    /// <summary>
    ///     Like <see cref="Write" />, for writing back the changes applied by the view: a ViewModel that notifies during
    ///     that time is re-read afterwards, because it may have adjusted or refused the value (a setter that clamps, a locked
    ///     node…). The view then follows the ViewModel. A ViewModel that accepts gives the same record: nothing is sent back to the view.
    /// </summary>
    private protected void WriteBackAndRead(Action write)
    {
        var outer = _notified;
        var notified = _notified = new HashSet<object>(ReferenceEqualityComparer.Instance);
        try
        {
            Write(write);
        }
        finally
        {
            _notified = outer;
        }

        if (notified.Count == 0) return;
        var current = _current();
        var index = new Dictionary<string, int>(notified.Count);
        foreach (var model in notified)
            if (_idByModel.TryGetValue(model, out var id))
                index[id] = -1;
        Locate(current, index);
        List<T>? list = null;
        foreach (var model in notified)
        {
            if (!_idByModel.TryGetValue(model, out var id) || !index.TryGetValue(id, out var at) || at < 0) continue;
            var read = Project(model, current[at]);
            if (read.Equals(current[at])) continue;
            list ??= current.ToList();
            list[at] = read;
        }

        if (list != null) _push(list);
    }

    /// <summary>
    ///     Writes the mapped properties of a record to a ViewModel. With <paramref name="everything" /> false (element added by
    ///     the view): the settings left at their default value are not written, so as not to overwrite those of the ViewModel.
    /// </summary>
    private protected void Align(object model, T item, bool everything)
    {
        var blank = everything ? null : NewRecord(IdOfRecord(item));
        foreach (var binding in _bindings)
            if ((blank == null || binding.Always || !Equals(binding.Value(item), binding.Value(blank))) && binding.WriteDirect?.Invoke(model, item) != true)
                Reflect.Set(model, binding.Path, binding.ToModel is { } toModel
                    ? toModel(model, item) // an edge end typed for a node or port ViewModel gets that ViewModel
                    : binding.Value(item));
    }

    /// <summary>Replacement of a record (<c>UpdateNode</c>, reconnection, undo): all properties, data included.</summary>
    private protected void Replace(object model, T item)
    {
        Align(model, item, everything: true);
        if (_dataPath != null) Reflect.Set(model, _dataPath, DataOf(item));
    }

    /// <summary>Removes these ViewModels from the source collection (if it is modifiable), then resynchronizes once.</summary>
    private protected void RemoveModels(IEnumerable<string> ids)
    {
        if (_source is not IList { IsReadOnly: false, IsFixedSize: false } list) return;
        var any = false;
        Write(() =>
        {
            foreach (var id in ids)
                if (_modelById.TryGetValue(id, out var model))
                {
                    list.Remove(model);
                    _removed[id] = model;
                    if (_removed.Count > 500) _removed.Remove(_removed.Keys.First());
                    any = true;
                }
        });
        if (any) Rebuild();
    }

    /// <summary>
    ///     Replaces the whole content of the source (loading a graph) with the ViewModels the factory of the view creates;
    ///     <paramref name="missing" /> is the message of the error thrown when the view has none.
    /// </summary>
    private protected void Load(IReadOnlyList<T> items, Func<T, object?>? factory, string missing) =>
        ReplaceAll(items, factory ?? throw new InvalidOperationException(missing));

    /// <summary>
    ///     After a write-back: removes the ViewModels of the elements the view removed, then adds one for each element it added
    ///     (see <see cref="AddModel" />).
    /// </summary>
    private protected void RemoveAndAdd(List<string>? removed, List<T>? added, Func<Func<T, object?>?> factory)
    {
        if (removed != null) RemoveModels(removed);
        if (added == null) return;
        foreach (var item in added) AddModel(item, () => factory()?.Invoke(item));
    }

    /// <summary>Replaces the whole content of the source (loading a graph) with the ViewModels created by <paramref name="create" />.</summary>
    private protected void ReplaceAll(IEnumerable<T> items, Func<T, object?> create)
    {
        if (_source is not IList { IsReadOnly: false, IsFixedSize: false } list) return;
        Write(() =>
        {
            list.Clear();
            foreach (var item in items)
                if (create(item) is { } model)
                {
                    Align(model, item, everything: false);
                    AdoptId(model, IdOfRecord(item));
                    list.Add(model);
                }
        });
        _removed.Clear();
        Rebuild();
    }

    /// <summary>
    ///     Adds to the source the ViewModel of an element that appeared on the view side: the one it had removed (Undo), otherwise
    ///     the result of <paramref name="create" /> (the factory).
    /// </summary>
    private protected void AddModel(T item, Func<object?> create)
    {
        if (_source is not IList { IsReadOnly: false, IsFixedSize: false } list) return;
        var restored = _removed.Remove(IdOfRecord(item), out var kept);
        var model = restored ? kept : create();
        if (model == null) return;
        Write(() =>
        {
            Align(model, item, everything: restored);
            AdoptId(model, IdOfRecord(item));
            list.Add(model);
        });
        Rebuild();
    }
}

/// <summary>Adapter for nodes: <see cref="NodeMappingBase" /> in both directions.</summary>
public sealed class NodeSourceAdapter : SourceAdapter<Node>
{
    private readonly Func<Func<Node, object?>?> _factory;
    private readonly NodeMappingBase _mapping;
    private readonly bool _directId, _directPosition, _directSelected; // the mapping keeps the names of the optional interfaces

    /// <param name="source">The collection of ViewModels.</param>
    /// <param name="mapping">The names of their properties.</param>
    /// <param name="current">The nodes displayed by the view.</param>
    /// <param name="push">Replaces the nodes of the view.</param>
    /// <param name="factory">The ViewModel factory of the view, or <c>null</c>.</param>
    public NodeSourceAdapter(IEnumerable source, NodeMappingBase mapping, Func<IReadOnlyList<Node>> current,
        Action<IReadOnlyList<Node>> push, Func<Func<Node, object?>?> factory) : base(source, current, push)
    {
        _factory = factory;
        _mapping = mapping;
        _directId = mapping.IdPath == nameof(IFlowNodeModel.Id);
        _directPosition = mapping is { PositionPath: null, XPath: nameof(IFlowNodeModel.X), YPath: nameof(IFlowNodeModel.Y) };
        _directSelected = mapping.SelectedPath == nameof(IFlowSelectable.IsSelected);
        Start(mapping.IdPath, mapping.DataPath, ModelBindings.For(mapping));
    }

    private protected override IEnumerable<string?> GesturePaths =>
        [_mapping.XPath, _mapping.YPath, _mapping.PositionPath, _mapping.WidthPath, _mapping.HeightPath, _mapping.SelectedPath, _mapping.RotationPath];

    private protected override string MappingName => "NodeMapping";

    private protected override bool TryDirectId(object model, out string? id)
    {
        id = _directId && model is IFlowNodeModel f ? f.Id : null;
        return _directId && model is IFlowNodeModel;
    }

    private protected override string IdOfRecord(Node item) => item.Id;
    private protected override Node NewRecord(string id) => new(id, XYPosition.Zero);
    private protected override object? DataOf(Node item) => item.Data;
    // The same record when the data did not change: the projection of a moved node makes no record for it.
    private protected override Node WithData(Node item, object? data) => Equals(item.Data, data) ? item : item with { Data = data };
    private protected override object? DefaultData(object model, Node previous) => model;

    // The ports of the node ViewModels (Inputs, Outputs), read when an end asks for one the index does not know.
    private readonly Dictionary<object, (string Node, string Port)> _ports = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<(string Node, string Port), object> _portAt = new();

    private protected override void Rebuilt()
    {
        _ports.Clear();
        _portAt.Clear();
    }

    /// <summary>The node and the handle id a port designates (see <see cref="FlowPorts" />), or <c>null</c> if no node lists it.</summary>
    public (string Node, string Port)? PortOf(object port)
    {
        if (_ports.TryGetValue(port, out var found) || (IndexPorts() && _ports.TryGetValue(port, out found))) return found;
        return null;
    }

    /// <summary>The port of a node with this handle id, or <c>null</c>.</summary>
    public object? PortAt(string node, string port) =>
        _portAt.TryGetValue((node, port), out var found) || (IndexPorts() && _portAt.TryGetValue((node, port), out found)) ? found : null;

    /// <summary>Reads the port collections of every node again: a port may have been added since the last reading.</summary>
    private bool IndexPorts()
    {
        if (_mapping.InputsPath == null && _mapping.OutputsPath == null) return false;
        _ports.Clear();
        _portAt.Clear();
        foreach (var known in ModelsById)
        {
            var (node, model) = (known.Key, known.Value);
            Add(Reflect.Get(model, _mapping.InputsPath));
            Add(Reflect.Get(model, _mapping.OutputsPath));

            void Add(object? ports)
            {
                if (ports is not IEnumerable list || ports is string) return;
                foreach (var port in list)
                    if (port != null && !_ports.ContainsKey(port))
                    {
                        var id = FlowPorts.IdOf(port);
                        _ports[port] = (node, id);
                        _portAt.TryAdd((node, id), port);
                    }
            }
        }

        return true;
    }

    /// <summary>Writes back to the ViewModels what the view has just applied.</summary>
    public void WriteBack(IReadOnlyList<NodeChange> changes)
    {
        List<string>? removed = null;
        List<Node>? added = null;
        WriteBackAndRead(() =>
        {
            foreach (var change in changes)
                switch (change)
                {
                    case NodePositionChange p when ModelOf(p.Id) is { } m:
                        SetPosition(m, p.Position);
                        break;
                    case NodeResizeChange r when ModelOf(r.Id) is { } m:
                        Reflect.Set(m, _mapping.WidthPath, r.Width);
                        Reflect.Set(m, _mapping.HeightPath, r.Height);
                        if (r.Position is { } pos) SetPosition(m, pos);

                        break;
                    case NodeSelectChange s when ModelOf(s.Id) is { } m:
                        if (_directSelected && m is IFlowSelectable selectable)
                        {
                            if (selectable.IsSelected != s.Selected) selectable.IsSelected = s.Selected;
                        }
                        else
                            Reflect.Set(m, _mapping.SelectedPath, s.Selected);

                        break;
                    case NodeReplaceChange r when ModelOf(r.Id) is { } m:
                        Replace(m, r.Item);
                        break;
                    case NodeRemoveChange r:
                        (removed ??= []).Add(r.Id);
                        break;
                    case NodeAddChange a:
                        (added ??= []).Add(a.Item);
                        break;
                }
        });

        RemoveAndAdd(removed, added, _factory);
    }

    private void SetPosition(object model, XYPosition position)
    {
        if (_directPosition && model is IFlowNodeModel f)
        {
            if (f.X != position.X) f.X = position.X;
            if (f.Y != position.Y) f.Y = position.Y;
            return;
        }

        if (_mapping.PositionPath != null)
        {
            Reflect.Set(model, _mapping.PositionPath, position); // converted to the type of the property (Point…)
            return;
        }

        Reflect.Set(model, _mapping.XPath, position.X);
        Reflect.Set(model, _mapping.YPath, position.Y);
    }

    /// <summary>Replaces all ViewModels with those the factory creates for these nodes.</summary>
    public void Load(IReadOnlyList<Node> nodes) =>
        Load(nodes, _factory(), "Loading a graph into NodesSource requires a NodeFactory.");

    /// <summary>The changes that turn <paramref name="from" /> into <paramref name="to" /> (restoring an Undo/Redo state).</summary>
    public static List<NodeChange> Diff(IReadOnlyList<Node> from, IReadOnlyList<Node> to) =>
        Changesets.Walk<Node, NodeChange>(from, to, ById(from, n => n.Id), n => n.Id, id => new NodeRemoveChange(id),
            n => new NodeAddChange(n), Changed);

    // A modification is detailed as far as possible: a ViewModel only receives the properties concerned.
    private static void Changed(Node o, Node n, List<NodeChange> changes)
    {
        var resized = o.FixedWidth != n.FixedWidth || o.FixedHeight != n.FixedHeight;
        // What differs outside of position, selection, size and the view's states.
        var others = o with
        {
            Position = n.Position, Selected = n.Selected, FixedWidth = n.FixedWidth, FixedHeight = n.FixedHeight,
            Width = n.Width, Height = n.Height, Dragging = n.Dragging, Resizing = n.Resizing
        } != n;
        // A size that became automatic again is not expressed by a resize.
        if (others || (resized && (n.FixedWidth == null || n.FixedHeight == null)))
        {
            changes.Add(new NodeReplaceChange(n.Id, n));
            return;
        }

        if (o.Position != n.Position) changes.Add(new NodePositionChange(n.Id, n.Position));
        if (o.Selected != n.Selected) changes.Add(new NodeSelectChange(n.Id, n.Selected));
        if (resized) changes.Add(new NodeResizeChange(n.Id, n.FixedWidth!.Value, n.FixedHeight!.Value));
    }
}

/// <summary>Adapter for edges: <see cref="EdgeMappingBase" /> in both directions.</summary>
public sealed class EdgeSourceAdapter : SourceAdapter<Edge>
{
    private readonly Func<Func<Edge, object?>?> _factory;
    private readonly EdgeMappingBase _mapping;
    private readonly bool _directSelected;

    /// <inheritdoc cref="NodeSourceAdapter(IEnumerable,NodeMappingBase,Func{IReadOnlyList{Node}},Action{IReadOnlyList{Node}},Func{Func{Node,object?}?})" />
    public EdgeSourceAdapter(IEnumerable source, EdgeMappingBase mapping, Func<IReadOnlyList<Edge>> current,
        Action<IReadOnlyList<Edge>> push, Func<Func<Edge, object?>?> factory) : this(source, mapping, current, push, factory, null)
    {
    }

    /// <inheritdoc cref="EdgeSourceAdapter(IEnumerable,EdgeMappingBase,Func{IReadOnlyList{Edge}},Action{IReadOnlyList{Edge}},Func{Func{Edge,object?}?})" />
    /// <param name="nodes">
    ///     The node adapter of the view (read at each use: it may be replaced, or still be <c>null</c>). With it, the
    ///     <c>Source</c> and <c>Target</c> of an edge ViewModel may hold node ViewModels instead of ids; call
    ///     <see cref="SourceAdapter{T}.Refresh" /> when it changes.
    /// </param>
    public EdgeSourceAdapter(IEnumerable source, EdgeMappingBase mapping, Func<IReadOnlyList<Edge>> current,
        Action<IReadOnlyList<Edge>> push, Func<Func<Edge, object?>?> factory, Func<NodeSourceAdapter?>? nodes) : base(source, current, push)
    {
        _factory = factory;
        _mapping = mapping;
        _directSelected = mapping.SelectedPath == nameof(IFlowSelectable.IsSelected);
        var ends = nodes == null ? null : new EdgeEndModels(nodes);
        Start(mapping.IdPath, mapping.DataPath, ModelBindings.For(mapping, ends));
    }

    private protected override IEnumerable<string?> GesturePaths =>
        [_mapping.SourcePath, _mapping.TargetPath, _mapping.SourceHandlePath, _mapping.TargetHandlePath, _mapping.SelectedPath];

    private protected override string MappingName => "EdgeMapping";
    private protected override string IdOfRecord(Edge item) => item.Id;
    private protected override Edge NewRecord(string id) => new(id, "", "");
    private protected override object? DataOf(Edge item) => item.Data;
    private protected override Edge WithData(Edge item, object? data) => Equals(item.Data, data) ? item : item with { Data = data };
    private protected override object? DefaultData(object model, Edge previous) => previous.Data;

    /// <summary>Writes back to the ViewModels what the view has just applied.</summary>
    public void WriteBack(IReadOnlyList<EdgeChange> changes)
    {
        List<string>? removed = null;
        List<Edge>? added = null;
        WriteBackAndRead(() =>
        {
            foreach (var change in changes)
                switch (change)
                {
                    case EdgeSelectChange s when ModelOf(s.Id) is { } m:
                        if (_directSelected && m is IFlowSelectable selectable)
                        {
                            if (selectable.IsSelected != s.Selected) selectable.IsSelected = s.Selected;
                        }
                        else
                            Reflect.Set(m, _mapping.SelectedPath, s.Selected);

                        break;
                    case EdgeReplaceChange r when ModelOf(r.Id) is { } m:
                        Replace(m, r.Item);
                        break;
                    case EdgeRemoveChange r:
                        (removed ??= []).Add(r.Id);
                        break;
                    case EdgeAddChange a:
                        (added ??= []).Add(a.Item);
                        break;
                }
        });

        RemoveAndAdd(removed, added, _factory);
    }

    /// <summary>Replaces all ViewModels with those the factory creates for these edges.</summary>
    public void Load(IReadOnlyList<Edge> edges) =>
        Load(edges, _factory(), "Loading a graph into EdgesSource requires an EdgeFactory.");

    /// <inheritdoc cref="NodeSourceAdapter.Diff" />
    public static List<EdgeChange> Diff(IReadOnlyList<Edge> from, IReadOnlyList<Edge> to) =>
        Changesets.Walk<Edge, EdgeChange>(from, to, ById(from, e => e.Id), e => e.Id, id => new EdgeRemoveChange(id),
            e => new EdgeAddChange(e), (o, e, changes) => changes.Add(o with { Selected = e.Selected } != e
                ? new EdgeReplaceChange(e.Id, e)
                : new EdgeSelectChange(e.Id, e.Selected)));
}
