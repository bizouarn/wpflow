namespace Wpflow.Core;

/// <summary>
///     A mapped property: how to read it from the ViewModel (<paramref name="Read" />), find it in the record
///     (<paramref name="Value" />) and copy it from one record to another (<paramref name="Copy" />).
///     <paramref name="Always" />: written even at its default value when the view adds an element.
///     <paramref name="ToModel" />: what to write into a given ViewModel for a value of the record (<c>null</c> = the value itself).
/// </summary>
internal sealed record ModelBinding<T>(string Path, Func<T, object?> Value, Func<T, T, T> Copy, Func<T, object?, T> Read, bool Always,
    Func<object, object?, object?>? ToModel = null);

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
        Func<T, TValue, T> set, bool always) =>
        new(path, item => get(item), (to, from) => set(to, get(from)), (item, raw) =>
        {
            var value = convert(item, raw);
            return EqualityComparer<TValue>.Default.Equals(get(item), value) ? item : set(item, value);
        }, always);

    public static List<ModelBinding<Node>> For(NodeMappingBase m)
    {
        var list = new List<ModelBinding<Node>>();

        if (m.PositionPath != null)
            Add(m.PositionPath, n => n.Position, (n, raw) => Reflect.ToPosition(raw) ?? n.Position, static (n, v) => n with { Position = v }, true);
        else
        {
            Add(m.XPath, n => n.Position.X, (n, raw) => Number(raw) ?? n.Position.X, static (n, v) => n with { Position = n.Position with { X = v } }, true);
            Add(m.YPath, n => n.Position.Y, (n, raw) => Number(raw) ?? n.Position.Y, static (n, v) => n with { Position = n.Position with { Y = v } }, true);
        }

        Add(m.TypePath, n => n.Type, (n, raw) => raw?.ToString() ?? "default", static (n, v) => n with { Type = v }, true);
        Add(m.ParentIdPath, n => n.ParentId, (n, raw) => raw?.ToString(), static (n, v) => n with { ParentId = v }, true);
        Add(m.WidthPath, n => n.FixedWidth, (n, raw) => Number(raw), static (n, v) => n with { FixedWidth = v }, true);
        Add(m.HeightPath, n => n.FixedHeight, (n, raw) => Number(raw), static (n, v) => n with { FixedHeight = v }, true);
        Add(m.SelectedPath, n => n.Selected, (n, raw) => Flag(raw, n.Selected), static (n, v) => n with { Selected = v }, true);
        Add(m.DraggablePath, n => n.Draggable, (n, raw) => Flag(raw, n.Draggable), static (n, v) => n with { Draggable = v });
        Add(m.SelectablePath, n => n.Selectable, (n, raw) => Flag(raw, n.Selectable), static (n, v) => n with { Selectable = v });
        Add(m.HiddenPath, n => n.Hidden, (n, raw) => Flag(raw, n.Hidden), static (n, v) => n with { Hidden = v });
        Add(m.ConnectablePath, n => n.Connectable, (n, raw) => Flag(raw, n.Connectable), static (n, v) => n with { Connectable = v });
        Add(m.DeletablePath, n => n.Deletable, (n, raw) => Flag(raw, n.Deletable), static (n, v) => n with { Deletable = v });
        Add(m.ExtentParentPath, n => n.ExtentParent, (n, raw) => Flag(raw, n.ExtentParent), static (n, v) => n with { ExtentParent = v });
        Add(m.ExtentPath, n => n.Extent, (n, raw) => Struct<Rect>(raw), static (n, v) => n with { Extent = v });
        Add(m.ExpandParentPath, n => n.ExpandParent, (n, raw) => Flag(raw, n.ExpandParent), static (n, v) => n with { ExpandParent = v });
        Add(m.SourcePositionPath, n => n.SourcePosition, (n, raw) => Struct<Position>(raw), static (n, v) => n with { SourcePosition = v });
        Add(m.TargetPositionPath, n => n.TargetPosition, (n, raw) => Struct<Position>(raw), static (n, v) => n with { TargetPosition = v });
        Add(m.DragHandlePath, n => n.DragHandle, (n, raw) => raw?.ToString(), static (n, v) => n with { DragHandle = v });
        Add(m.ZIndexPath, n => n.ZIndex, (n, raw) => Integer(raw), static (n, v) => n with { ZIndex = v });
        Add(m.AriaLabelPath, n => n.AriaLabel, (n, raw) => raw?.ToString(), static (n, v) => n with { AriaLabel = v });
        Add(m.OriginPath, n => n.Origin, (n, raw) => Struct<XYPosition>(raw), static (n, v) => n with { Origin = v });
        Add(m.RotationPath, n => n.Rotation, (n, raw) => Number(raw) ?? 0, static (n, v) => n with { Rotation = v });
        Add(m.InitialWidthPath, n => n.InitialWidth, (n, raw) => Number(raw), static (n, v) => n with { InitialWidth = v });
        Add(m.InitialHeightPath, n => n.InitialHeight, (n, raw) => Number(raw), static (n, v) => n with { InitialHeight = v });
        Add(m.HandlesPath, n => n.Handles, (n, raw) => raw as IReadOnlyList<HandleInfo>, static (n, v) => n with { Handles = v });
        return list;

        void Add<TValue>(string? path, Func<Node, TValue> get, Func<Node, object?, TValue> convert, Func<Node, TValue, Node> set,
            bool always = false)
        {
            if (path != null) list.Add(Binding(path, get, convert, set, always));
        }
    }

    /// <param name="m">The names of the properties.</param>
    /// <param name="ends">
    ///     The nodes of the view, for ends that hold a node ViewModel rather than its id (<c>Source = taskA</c>); <c>null</c> = ids only.
    /// </param>
    public static List<ModelBinding<Edge>> For(EdgeMappingBase m, EdgeEndModels? ends = null)
    {
        var list = new List<ModelBinding<Edge>>();

        AddEnd(m.SourcePath, static e => e.Source, static (e, v) => e with { Source = v });
        AddEnd(m.TargetPath, static e => e.Target, static (e, v) => e with { Target = v });
        Add(m.SourceHandlePath, e => e.SourceHandle, (e, raw) => raw?.ToString(), static (e, v) => e with { SourceHandle = v }, true);
        Add(m.TargetHandlePath, e => e.TargetHandle, (e, raw) => raw?.ToString(), static (e, v) => e with { TargetHandle = v }, true);
        Add(m.TypePath, e => e.Type, (e, raw) => raw?.ToString() ?? "default", static (e, v) => e with { Type = v }, true);
        Add(m.LabelPath, e => e.Label, (e, raw) => raw?.ToString(), static (e, v) => e with { Label = v }, true);
        Add(m.AnimatedPath, e => e.Animated, (e, raw) => Flag(raw, e.Animated), static (e, v) => e with { Animated = v }, true);
        Add(m.SelectedPath, e => e.Selected, (e, raw) => Flag(raw, e.Selected), static (e, v) => e with { Selected = v }, true);
        Add(m.MarkerStartPath, e => e.MarkerStart, (e, raw) => Struct<EdgeMarker>(raw) ?? e.MarkerStart, static (e, v) => e with { MarkerStart = v }, true);
        Add(m.MarkerEndPath, e => e.MarkerEnd, (e, raw) => Struct<EdgeMarker>(raw) ?? e.MarkerEnd, static (e, v) => e with { MarkerEnd = v }, true);
        Add(m.HiddenPath, e => e.Hidden, (e, raw) => Flag(raw, e.Hidden), static (e, v) => e with { Hidden = v });
        Add(m.SelectablePath, e => e.Selectable, (e, raw) => Flag(raw, e.Selectable), static (e, v) => e with { Selectable = v });
        Add(m.DeletablePath, e => e.Deletable, (e, raw) => Flag(raw, e.Deletable), static (e, v) => e with { Deletable = v });
        Add(m.ReconnectablePath, e => e.Reconnectable, (e, raw) => Flag(raw, e.Reconnectable), static (e, v) => e with { Reconnectable = v });
        Add(m.MarkerStartKeyPath, e => e.MarkerStartKey, (e, raw) => raw?.ToString(), static (e, v) => e with { MarkerStartKey = v });
        Add(m.MarkerEndKeyPath, e => e.MarkerEndKey, (e, raw) => raw?.ToString(), static (e, v) => e with { MarkerEndKey = v });
        Add(m.InteractionWidthPath, e => e.InteractionWidth, (e, raw) => Number(raw), static (e, v) => e with { InteractionWidth = v });
        Add(m.ZIndexPath, e => e.ZIndex, (e, raw) => Integer(raw), static (e, v) => e with { ZIndex = v });
        Add(m.AriaLabelPath, e => e.AriaLabel, (e, raw) => raw?.ToString(), static (e, v) => e with { AriaLabel = v });
        Add(m.StylePath, e => e.Style, (e, raw) => raw as EdgeStyleOptions, static (e, v) => e with { Style = v });
        Add(m.LabelStylePath, e => e.LabelStyle, (e, raw) => raw as EdgeLabelOptions, static (e, v) => e with { LabelStyle = v });
        Add(m.PathOptionsPath, e => e.PathOptions, (e, raw) => raw as EdgePathOptions, static (e, v) => e with { PathOptions = v });
        Add(m.MarkerStartOptionsPath, e => e.MarkerStartOptions, (e, raw) => raw as EdgeMarkerOptions, static (e, v) => e with { MarkerStartOptions = v });
        Add(m.MarkerEndOptionsPath, e => e.MarkerEndOptions, (e, raw) => raw as EdgeMarkerOptions, static (e, v) => e with { MarkerEndOptions = v });
        return list;

        void Add<TValue>(string? path, Func<Edge, TValue> get, Func<Edge, object?, TValue> convert, Func<Edge, TValue, Edge> set,
            bool always = false)
        {
            if (path != null) list.Add(Binding(path, get, convert, set, always));
        }

        void AddEnd(string? path, Func<Edge, string> get, Func<Edge, string, Edge> set)
        {
            if (path == null) return;
            list.Add(Binding(path, get, (_, raw) => EdgeEndModels.IdOf(ends, raw), set, true) with
            {
                ToModel = (model, value) => EdgeEndModels.ValueFor(ends, model, path, (string)value!)
            });
        }
    }
}

/// <summary>
///     The ends of an edge ViewModel may hold the ViewModel of a node rather than its id (as the connections of Nodify):
///     reading gives the id of that node, writing (a reconnection, an undo) puts the node ViewModel back when the property
///     is typed for it.
/// </summary>
internal sealed class EdgeEndModels(Func<object, string?> idOf, Func<string, object?> modelOf)
{
    private readonly Func<object, string?> _idOf = idOf;
    private readonly Func<string, object?> _modelOf = modelOf;

    /// <summary>The id an end designates: a text as is, a node ViewModel by its id, anything else by its text (an <c>int</c> id).</summary>
    public static string IdOf(EdgeEndModels? ends, object? raw) => raw switch
    {
        null => "",
        string s => s,
        _ => (ends != null ? ends._idOf(raw) : null) ?? raw.ToString() ?? ""
    };

    /// <summary>What to write into <paramref name="path" /> of an edge ViewModel for the node <paramref name="id" />.</summary>
    public static object? ValueFor(EdgeEndModels? ends, object model, string path, string id)
    {
        if (ends == null || Reflect.TypeOf(model, path) is not { } type) return id;
        if (type == typeof(string) || type.IsPrimitive || type.IsEnum) return id;
        if (type == typeof(object) && Reflect.Get(model, path) is string) return id; // an end that holds ids keeps holding ids
        return ends._modelOf(id) is { } node && type.IsInstanceOfType(node) ? node : id;
    }
}
