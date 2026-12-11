namespace Wpflow.Core;

/// <summary>
///     A mapped property: how to read it from the ViewModel (<paramref name="Read" />), find it in the record
///     (<paramref name="Value" />) and copy it from one record to another (<paramref name="Copy" />).
///     <paramref name="Always" />: written even at its default value when the view adds an element.
///     <paramref name="ToModel" />: what to write into a given ViewModel for a record (<c>null</c> = the value itself).
///     <paramref name="Expected" />: the types the property may have, checked once per ViewModel type (<c>null</c> = any).
///     <paramref name="Optional" />: a conventional name (<c>X</c>, <c>Y</c>) that a ViewModel may lack without a warning.
///     <paramref name="ReadDirect" /> / <paramref name="WriteDirect" />: the same read and write without reflection, for a
///     ViewModel that implements one of the optional interfaces (<see cref="IFlowNodeModel" />…); they return <c>null</c> /
///     <c>false</c> when the ViewModel does not.
/// </summary>
internal sealed record ModelBinding<T>(string Path, Func<T, object?> Value, Func<T, T, T> Copy, Func<T, object?, T> Read, bool Always,
    Func<object, T, object?>? ToModel = null, Expectation? Expected = null, bool Optional = false,
    Func<object, T, T?>? ReadDirect = null, Func<object, T, bool>? WriteDirect = null) where T : class;

/// <summary>What a mapped property must hold: a description for the warning, and the test of its declared type.</summary>
internal sealed record Expectation(string Description, Func<Type, bool> Accepts)
{
    private static Type Bare(Type t) => Nullable.GetUnderlyingType(t) ?? t;

    public static readonly Expectation Number = new("a number", t => Reflect.IsNumber(Bare(t)) || t == typeof(string));
    public static readonly Expectation Bool = new("a bool", t => Bare(t) == typeof(bool));
    public static readonly Expectation Point = new("a point (X and Y numbers)", t => Bare(t) == typeof(XYPosition) || Reflect.PointShape.Of(Bare(t)) != null);

    public static Expectation Of<TValue>() => new(typeof(TValue).Name, t => typeof(TValue).IsAssignableFrom(Bare(t)));

    /// <summary>A property declared as <c>object</c> may hold the right value at run time: it is accepted.</summary>
    public bool Allows(Type type) => type == typeof(object) || Accepts(type);
}

/// <summary>The mapping tables: a single description per property, for reading, writing and history.</summary>
internal static class ModelBindings
{
    private static bool Flag(object? raw, bool current) => raw is bool b ? b : current;
    private static T? Struct<T>(object? raw) where T : struct => raw is T v ? v : null;

    private static double? Number(object? raw) => raw is IConvertible c ? Reflect.ToDouble(c) : null;

    private static int? Integer(object? raw) => Number(raw) is { } d ? (int)d : null;

    /// <summary>
    ///     A binding from the getter of the property in the record, the conversion of the raw value of the ViewModel and the copy of
    ///     the record with a new value. Reading a value equal to the one in the record gives back the same record: re-reading a
    ///     ViewModel whose X changed no longer makes a record for each of its other properties (a burst of a drag re-reads every
    ///     mapped property of each node it moves).
    /// </summary>
    private static ModelBinding<T> Binding<T, TValue>(string path, Func<T, TValue> get, Func<T, object?, TValue> convert,
        Func<T, TValue, T> set, bool always, Expectation? expected) where T : class =>
        new(path, item => get(item), (to, from) => set(to, get(from)), (item, raw) => With(item, convert(item, raw), get, set), always,
            Expected: expected);

    /// <summary>The record with <paramref name="value" />, or the same record if it already has it.</summary>
    private static T With<T, TValue>(T item, TValue value, Func<T, TValue> get, Func<T, TValue, T> set) =>
        EqualityComparer<TValue>.Default.Equals(get(item), value) ? item : set(item, value);

    // The optional interfaces stand for the properties of these names: a mapping that names another property ignores them.
    private const string IdName = "Id", XName = "X", YName = "Y", SelectedName = "IsSelected";

    public static List<ModelBinding<Node>> For(NodeMappingBase m)
    {
        var list = new List<ModelBinding<Node>>();

        if (m.PositionPath != null)
            Add(m.PositionPath, n => n.Position, (n, raw) => Reflect.ToPosition(raw) ?? n.Position, static (n, v) => n with { Position = v }, true,
                Expectation.Point);
        else
        {
            Add(m.XPath, n => n.Position.X, (n, raw) => Number(raw) ?? n.Position.X, static (n, v) => n with { Position = n.Position with { X = v } }, true,
                Expectation.Number, optional: m.XPath == XName);
            Direct(m.XPath == XName, static (model, n) => model is IFlowNodeModel f
                    ? With(n, f.X, static n => n.Position.X, static (n, v) => n with { Position = n.Position with { X = v } })
                    : null,
                static (model, n) =>
                {
                    if (model is not IFlowNodeModel f) return false;
                    if (f.X != n.Position.X) f.X = n.Position.X;
                    return true;
                });
            Add(m.YPath, n => n.Position.Y, (n, raw) => Number(raw) ?? n.Position.Y, static (n, v) => n with { Position = n.Position with { Y = v } }, true,
                Expectation.Number, optional: m.YPath == YName);
            Direct(m.YPath == YName, static (model, n) => model is IFlowNodeModel f
                    ? With(n, f.Y, static n => n.Position.Y, static (n, v) => n with { Position = n.Position with { Y = v } })
                    : null,
                static (model, n) =>
                {
                    if (model is not IFlowNodeModel f) return false;
                    if (f.Y != n.Position.Y) f.Y = n.Position.Y;
                    return true;
                });
        }

        Add(m.TypePath, n => n.Type, (n, raw) => raw?.ToString() ?? "default", static (n, v) => n with { Type = v }, true);
        Add(m.ParentIdPath, n => n.ParentId, (n, raw) => raw?.ToString(), static (n, v) => n with { ParentId = v }, true);
        Add(m.WidthPath, n => n.FixedWidth, (n, raw) => Number(raw), static (n, v) => n with { FixedWidth = v }, true, Expectation.Number);
        Add(m.HeightPath, n => n.FixedHeight, (n, raw) => Number(raw), static (n, v) => n with { FixedHeight = v }, true, Expectation.Number);
        Add(m.SelectedPath, n => n.Selected, (n, raw) => Flag(raw, n.Selected), static (n, v) => n with { Selected = v }, true, Expectation.Bool);
        Direct(m.SelectedPath == SelectedName,
            static (model, n) => model is IFlowSelectable s ? With(n, s.IsSelected, static n => n.Selected, static (n, v) => n with { Selected = v }) : null,
            static (model, n) =>
            {
                if (model is not IFlowSelectable s) return false;
                if (s.IsSelected != n.Selected) s.IsSelected = n.Selected;
                return true;
            });
        Add(m.DraggablePath, n => n.Draggable, (n, raw) => Flag(raw, n.Draggable), static (n, v) => n with { Draggable = v }, expected: Expectation.Bool);
        Add(m.SelectablePath, n => n.Selectable, (n, raw) => Flag(raw, n.Selectable), static (n, v) => n with { Selectable = v }, expected: Expectation.Bool);
        Add(m.HiddenPath, n => n.Hidden, (n, raw) => Flag(raw, n.Hidden), static (n, v) => n with { Hidden = v }, expected: Expectation.Bool);
        Add(m.ConnectablePath, n => n.Connectable, (n, raw) => Flag(raw, n.Connectable), static (n, v) => n with { Connectable = v }, expected: Expectation.Bool);
        Add(m.DeletablePath, n => n.Deletable, (n, raw) => Flag(raw, n.Deletable), static (n, v) => n with { Deletable = v }, expected: Expectation.Bool);
        Add(m.ExtentParentPath, n => n.ExtentParent, (n, raw) => Flag(raw, n.ExtentParent), static (n, v) => n with { ExtentParent = v },
            expected: Expectation.Bool);
        Add(m.ExtentPath, n => n.Extent, (n, raw) => Struct<Rect>(raw), static (n, v) => n with { Extent = v }, expected: Expectation.Of<Rect>());
        Add(m.ExpandParentPath, n => n.ExpandParent, (n, raw) => Flag(raw, n.ExpandParent), static (n, v) => n with { ExpandParent = v },
            expected: Expectation.Bool);
        Add(m.SourcePositionPath, n => n.SourcePosition, (n, raw) => Struct<Position>(raw), static (n, v) => n with { SourcePosition = v },
            expected: Expectation.Of<Position>());
        Add(m.TargetPositionPath, n => n.TargetPosition, (n, raw) => Struct<Position>(raw), static (n, v) => n with { TargetPosition = v },
            expected: Expectation.Of<Position>());
        Add(m.DragHandlePath, n => n.DragHandle, (n, raw) => raw?.ToString(), static (n, v) => n with { DragHandle = v });
        Add(m.ZIndexPath, n => n.ZIndex, (n, raw) => Integer(raw), static (n, v) => n with { ZIndex = v }, expected: Expectation.Number);
        Add(m.AriaLabelPath, n => n.AriaLabel, (n, raw) => raw?.ToString(), static (n, v) => n with { AriaLabel = v });
        Add(m.OriginPath, n => n.Origin, (n, raw) => Struct<XYPosition>(raw), static (n, v) => n with { Origin = v }, expected: Expectation.Of<XYPosition>());
        Add(m.RotationPath, n => n.Rotation, (n, raw) => Number(raw) ?? 0, static (n, v) => n with { Rotation = v }, expected: Expectation.Number);
        Add(m.InitialWidthPath, n => n.InitialWidth, (n, raw) => Number(raw), static (n, v) => n with { InitialWidth = v }, expected: Expectation.Number);
        Add(m.InitialHeightPath, n => n.InitialHeight, (n, raw) => Number(raw), static (n, v) => n with { InitialHeight = v }, expected: Expectation.Number);
        Add(m.HandlesPath, n => n.Handles, (n, raw) => raw as IReadOnlyList<HandleInfo>, static (n, v) => n with { Handles = v },
            expected: Expectation.Of<IReadOnlyList<HandleInfo>>());
        return list;

        void Add<TValue>(string? path, Func<Node, TValue> get, Func<Node, object?, TValue> convert, Func<Node, TValue, Node> set,
            bool always = false, Expectation? expected = null, bool optional = false)
        {
            if (path != null) list.Add(Binding(path, get, convert, set, always, expected) with { Optional = optional });
        }

        // Gives the binding just added a read and a write without reflection, when its name is the one of the interface.
        void Direct(bool applies, Func<object, Node, Node?> read, Func<object, Node, bool> write)
        {
            if (applies) list[list.Count - 1] = list[list.Count - 1] with { ReadDirect = read, WriteDirect = write };
        }
    }

    /// <param name="m">The names of the properties.</param>
    /// <param name="ends">
    ///     The nodes of the view, for ends that hold a node ViewModel rather than its id (<c>Source = taskA</c>); <c>null</c> = ids only.
    /// </param>
    public static List<ModelBinding<Edge>> For(EdgeMappingBase m, EdgeEndModels? ends = null)
    {
        var list = new List<ModelBinding<Edge>>();

        AddEnd(m.SourcePath, static e => e.Source, static (e, v) => e with { Source = v }, static e => e.SourceHandle,
            static (e, v) => e with { SourceHandle = v });
        AddEnd(m.TargetPath, static e => e.Target, static (e, v) => e with { Target = v }, static e => e.TargetHandle,
            static (e, v) => e with { TargetHandle = v });
        Add(m.SourceHandlePath, e => e.SourceHandle, (e, raw) => raw?.ToString(), static (e, v) => e with { SourceHandle = v }, true);
        Add(m.TargetHandlePath, e => e.TargetHandle, (e, raw) => raw?.ToString(), static (e, v) => e with { TargetHandle = v }, true);
        Add(m.TypePath, e => e.Type, (e, raw) => raw?.ToString() ?? "default", static (e, v) => e with { Type = v }, true);
        Add(m.LabelPath, e => e.Label, (e, raw) => raw?.ToString(), static (e, v) => e with { Label = v }, true);
        Add(m.AnimatedPath, e => e.Animated, (e, raw) => Flag(raw, e.Animated), static (e, v) => e with { Animated = v }, true, Expectation.Bool);
        Add(m.SelectedPath, e => e.Selected, (e, raw) => Flag(raw, e.Selected), static (e, v) => e with { Selected = v }, true, Expectation.Bool);
        if (m.SelectedPath == SelectedName)
            list[list.Count - 1] = list[list.Count - 1] with
            {
                ReadDirect = static (model, e) =>
                    model is IFlowSelectable s ? With(e, s.IsSelected, static e => e.Selected, static (e, v) => e with { Selected = v }) : null,
                WriteDirect = static (model, e) =>
                {
                    if (model is not IFlowSelectable s) return false;
                    if (s.IsSelected != e.Selected) s.IsSelected = e.Selected;
                    return true;
                }
            };
        Add(m.MarkerStartPath, e => e.MarkerStart, (e, raw) => Struct<EdgeMarker>(raw) ?? e.MarkerStart, static (e, v) => e with { MarkerStart = v }, true, Expectation.Of<EdgeMarker>());
        Add(m.MarkerEndPath, e => e.MarkerEnd, (e, raw) => Struct<EdgeMarker>(raw) ?? e.MarkerEnd, static (e, v) => e with { MarkerEnd = v }, true, Expectation.Of<EdgeMarker>());
        Add(m.HiddenPath, e => e.Hidden, (e, raw) => Flag(raw, e.Hidden), static (e, v) => e with { Hidden = v }, expected: Expectation.Bool);
        Add(m.SelectablePath, e => e.Selectable, (e, raw) => Flag(raw, e.Selectable), static (e, v) => e with { Selectable = v }, expected: Expectation.Bool);
        Add(m.DeletablePath, e => e.Deletable, (e, raw) => Flag(raw, e.Deletable), static (e, v) => e with { Deletable = v }, expected: Expectation.Bool);
        Add(m.ReconnectablePath, e => e.Reconnectable, (e, raw) => Flag(raw, e.Reconnectable), static (e, v) => e with { Reconnectable = v }, expected: Expectation.Bool);
        Add(m.MarkerStartKeyPath, e => e.MarkerStartKey, (e, raw) => raw?.ToString(), static (e, v) => e with { MarkerStartKey = v });
        Add(m.MarkerEndKeyPath, e => e.MarkerEndKey, (e, raw) => raw?.ToString(), static (e, v) => e with { MarkerEndKey = v });
        Add(m.InteractionWidthPath, e => e.InteractionWidth, (e, raw) => Number(raw), static (e, v) => e with { InteractionWidth = v }, expected: Expectation.Number);
        Add(m.ZIndexPath, e => e.ZIndex, (e, raw) => Integer(raw), static (e, v) => e with { ZIndex = v }, expected: Expectation.Number);
        Add(m.AriaLabelPath, e => e.AriaLabel, (e, raw) => raw?.ToString(), static (e, v) => e with { AriaLabel = v });
        Add(m.StylePath, e => e.Style, (e, raw) => raw as EdgeStyleOptions, static (e, v) => e with { Style = v }, expected: Expectation.Of<EdgeStyleOptions>());
        Add(m.LabelStylePath, e => e.LabelStyle, (e, raw) => raw as EdgeLabelOptions, static (e, v) => e with { LabelStyle = v }, expected: Expectation.Of<EdgeLabelOptions>());
        Add(m.PathOptionsPath, e => e.PathOptions, (e, raw) => raw as EdgePathOptions, static (e, v) => e with { PathOptions = v }, expected: Expectation.Of<EdgePathOptions>());
        Add(m.MarkerStartOptionsPath, e => e.MarkerStartOptions, (e, raw) => raw as EdgeMarkerOptions, static (e, v) => e with { MarkerStartOptions = v }, expected: Expectation.Of<EdgeMarkerOptions>());
        Add(m.MarkerEndOptionsPath, e => e.MarkerEndOptions, (e, raw) => raw as EdgeMarkerOptions, static (e, v) => e with { MarkerEndOptions = v }, expected: Expectation.Of<EdgeMarkerOptions>());
        return list;

        void Add<TValue>(string? path, Func<Edge, TValue> get, Func<Edge, object?, TValue> convert, Func<Edge, TValue, Edge> set,
            bool always = false, Expectation? expected = null)
        {
            if (path != null) list.Add(Binding(path, get, convert, set, always, expected));
        }

        // An end designates a node (its id or its ViewModel) or a port, which also gives the handle.
        void AddEnd(string? path, Func<Edge, string> get, Func<Edge, string, Edge> set, Func<Edge, string?> getHandle,
            Func<Edge, string?, Edge> setHandle)
        {
            if (path == null) return;
            list.Add(new ModelBinding<Edge>(path, e => get(e), (to, from) => set(to, get(from)), (e, raw) =>
                {
                    var (node, port) = EdgeEndModels.Resolve(ends, raw);
                    e = With(e, node, get, set);
                    return port == null ? e : With(e, port, getHandle, setHandle);
                }, true,
                ToModel: (model, e) => EdgeEndModels.ValueFor(ends, model, path, get(e), getHandle(e))));
        }
    }
}

/// <summary>
///     The ends of an edge ViewModel may hold the ViewModel of a node rather than its id (as the connections of Nodify):
///     reading gives the id of that node, writing (a reconnection, an undo) puts the node ViewModel back when the property
///     is typed for it.
/// </summary>
internal sealed class EdgeEndModels(Func<NodeSourceAdapter?> nodes)
{
    /// <summary>
    ///     The node an end designates, and the handle when it is a port: a text as is, a node ViewModel by its id, a port by
    ///     its node and its id (see <see cref="FlowPorts" />), anything else by its text (an <c>int</c> id).
    /// </summary>
    public static (string Node, string? Port) Resolve(EdgeEndModels? ends, object? raw)
    {
        if (raw == null) return ("", null);
        if (raw is string s) return (s, null);
        if (ends?.Nodes() is { } nodes)
        {
            if (nodes.IdOfKnown(raw) is { } id) return (id, null);
            if (nodes.PortOf(raw) is { } port) return port;
        }

        return (raw.ToString() ?? "", null);
    }

    private NodeSourceAdapter? Nodes() => nodes();

    /// <summary>
    ///     What to write into <paramref name="path" /> of an edge ViewModel for the node <paramref name="id" /> and the handle
    ///     <paramref name="handle" />: the port when the property can hold it, else the node ViewModel, else the id.
    /// </summary>
    public static object? ValueFor(EdgeEndModels? ends, object model, string path, string id, string? handle)
    {
        if (ends?.Nodes() is not { } nodes || Reflect.TypeOf(model, path) is not { } type) return id;
        if (type == typeof(string) || type.IsPrimitive || type.IsEnum) return id;
        if (type == typeof(object) && Reflect.Get(model, path) is string) return id; // an end that holds ids keeps holding ids
        if (handle != null && nodes.PortAt(id, handle) is { } port && type.IsInstanceOfType(port)) return port;
        return nodes.ModelOf(id) is { } node && type.IsInstanceOfType(node) ? node : id;
    }
}
