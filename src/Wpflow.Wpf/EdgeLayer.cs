using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Wpflow.Core;

namespace Wpflow.Wpf;

/// <summary>Element of the edge layer that belongs to an edge (path or label): used to find the edge under the mouse.</summary>
internal interface IEdgePart
{
    string EdgeId { get; }
    string? LastAria { get; set; }
}

/// <summary>Shape of a custom marker (resource <c>wpflow-marker-{key}</c>): oriented like the built-in arrows (tip at (0,0), towards +x).</summary>
internal sealed record MarkerShape(Geometry Geometry, bool Filled)
{
    /// <summary>Filled if all its figures are closed (a circle, a diamond); an open polyline remains a stroke.</summary>
    public static MarkerShape From(Geometry geometry)
    {
        var figures = geometry.GetFlattenedPathGeometry().Figures;
        return new MarkerShape(geometry, figures.Count > 0 && figures.All(f => f.IsClosed));
    }
}

/// <summary>
///     Drawing of an edge: path, enlarged click area, arrows and animation, all drawn in <c>OnRender</c>.
///     A single visual element per edge (instead of a <c>Canvas</c> and five children before), which matters when
///     the graph contains thousands of them.
/// </summary>
internal sealed class EdgeVisual : FrameworkElement, IEdgePart
{
    private static readonly Pen DefaultHitPen = Frozen(new Pen(Brushes.Transparent, EdgeStyle.DefaultHitWidth));
    private static readonly Geometry OpenArrow = Frozen(Geometry.Parse("M-7,-5 L0,0 L-7,5"));
    private static readonly Geometry ClosedArrow = Frozen(Geometry.Parse("M-7,-5 L0,0 L-7,5 Z"));

    private readonly record struct Marker(EdgeMarker Kind, MarkerShape? Custom, MatrixTransform Transform, Brush? Fill, Pen? Pen);

    private readonly record struct UpdateKey(Edge Edge, string Path, XYPosition Start, Position StartSide, XYPosition End,
        Position EndSide, EdgeStyle Style, MarkerShape? StartShape, MarkerShape? EndShape);

    private UpdateKey? _lastUpdate;
    private Geometry? _geometry;
    private Pen? _linePen, _hitPen = DefaultHitPen;
    private Brush _stroke = Brushes.Gray;
    private Marker _markerStart, _markerEnd;
    private DashStyle? _dash;

    public EdgeVisual(string edgeId)
    {
        EdgeId = edgeId;
    }

    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() =>
        new EdgeAutomationPeer(this, EdgeId);

    public string EdgeId { get; }
    public string? LastAria { get; set; }

    /// <summary>SVG path currently drawn (used by the tests).</summary>
    internal string? PathData => _lastUpdate?.Path;

    /// <summary>True if a custom shape replaces the end arrow.</summary>
    internal bool HasCustomEndMarker => _markerEnd.Custom != null;

    /// <summary>Stroke actually used (used by the tests).</summary>
    internal Pen? LinePen => _linePen;

    internal double HitWidth => _hitPen?.Thickness ?? 0;

    private static T Frozen<T>(T f) where T : Freezable
    {
        f.Freeze();
        return f;
    }

    /// <summary>Updates the path; does nothing (no parsing, no redraw) if nothing changed.</summary>
    public void Update(Edge edge, EdgePath path, XYPosition start, Position startSide, XYPosition end, Position endSide,
        EdgeStyle style, MarkerShape? startShape, MarkerShape? endShape)
    {
        var key = new UpdateKey(edge, path.Path, start, startSide, end, endSide, style, startShape, endShape);
        if (_lastUpdate == key) return;
        var geometryChanged = _lastUpdate?.Path != path.Path;
        var hitWidth = edge.InteractionWidth ?? style.HitWidth;
        var hitChanged = _lastUpdate?.Edge.InteractionWidth != edge.InteractionWidth || _lastUpdate?.Style.HitWidth != style.HitWidth;
        // While a node is dragged, its edges keep the same record and style: only the geometry and the markers move.
        var strokeChanged = _lastUpdate is not { } last || !ReferenceEquals(last.Edge, edge) || !Equals(last.Style, style);
        _lastUpdate = key;

        if (geometryChanged)
        {
            _geometry = Geometry.Parse(path.Path);
            _geometry.Freeze();
        }

        if (hitChanged)
            _hitPen = hitWidth == EdgeStyle.DefaultHitWidth
                ? DefaultHitPen
                : Frozen(new Pen(Brushes.Transparent, hitWidth));

        // The edge's own stroke (edge.style): color, thickness, dashes; a selected edge keeps the selection color.
        var thickness = edge.Style?.StrokeWidth ?? style.Thickness;
        var hasDash = edge.Style?.DashArray is { Count: > 0 } && !edge.Animated;
        if (strokeChanged)
        {
            var own = edge.Style?.Stroke is { } color ? EdgeColors.Parse(color) : null;
            _stroke = edge.Selected ? style.SelectedStroke : own ?? style.Stroke;
            _linePen = new Pen(_stroke, thickness) { LineJoin = PenLineJoin.Round };
            if (hasDash)
            {
                var dashes = new List<double>(edge.Style!.DashArray!.Count);
                foreach (var d in edge.Style.DashArray) dashes.Add(d / Math.Max(thickness, 0.1));
                var ds = new DashStyle(dashes, 0);
                if (ds.CanFreeze) ds.Freeze();
                _linePen.DashStyle = ds;
            }

            SetAnimated(edge.Animated);
            if (!edge.Animated && _linePen.CanFreeze) _linePen.Freeze();
        }
        _markerEnd = MakeMarker(edge.MarkerEnd, endShape, edge.MarkerEndOptions, style, thickness, end, endSide, !edge.Animated && !hasDash);
        _markerStart = MakeMarker(edge.MarkerStart, startShape, edge.MarkerStartOptions, style, thickness, start, startSide, !edge.Animated && !hasDash);
        InvalidateVisual();
    }

    // An arrow takes the color of the edge, unless it has its own color (marker options) or the view's default color.
    private Marker MakeMarker(EdgeMarker kind, MarkerShape? custom, EdgeMarkerOptions? options, EdgeStyle style,
        double thickness, XYPosition at, Position side, bool canReuseLinePen)
    {
        if (kind == EdgeMarker.None && custom == null) return default;
        var fill = options?.Color is { } c && EdgeColors.Parse(c) is { } own ? own : style.MarkerColor ?? _stroke;
        var markerThickness = EdgeMarkerMath.StrokeWidth(options, thickness);
        Pen pen;
        if (canReuseLinePen && _linePen is { IsFrozen: true } && ReferenceEquals(fill, _stroke) && markerThickness == thickness)
        {
            pen = _linePen;
        }
        else
        {
            pen = new Pen(fill, markerThickness) { LineJoin = PenLineJoin.Round }; // most edges have none
            if (pen.CanFreeze) pen.Freeze();
        }
        var transform = options?.Orient is { } angle ? FixedTransform(at, angle) : ArrowTransform(at, side);
        // Size: 12.5 (xyflow's default value) matches the arrow as drawn.
        var (sx, sy) = EdgeMarkerMath.Scale(options);
        if (sx != 1 || sy != 1) transform = Matrix.Multiply(new Matrix(sx, 0, 0, sy, 0, 0), transform);
        return new Marker(kind, custom, Frozen(new MatrixTransform(transform)), fill, pen);
    }

    internal static Matrix FixedTransform(XYPosition at, double angle)
    {
        var m = Matrix.Identity;
        m.Rotate(angle);
        m.Translate(at.X, at.Y);
        return m;
    }

    /// <summary>An arrow points towards the node: direction opposite to the side where the handle is attached.</summary>
    internal static Matrix ArrowTransform(XYPosition at, Position side)
    {
        var m = Matrix.Identity;
        m.Rotate(EdgeMarkerMath.SideAngle(side));
        m.Translate(at.X, at.Y);
        return m;
    }

    private void SetAnimated(bool animated)
    {
        if (!animated)
        {
            _dash?.BeginAnimation(DashStyle.OffsetProperty, null);
            _dash = null;
            return;
        }

        // Dashes that scroll from the source to the target (like React Flow's animated edges).
        if (_dash == null) // the animation continues from one refresh to the next instead of restarting from zero
        {
            _dash = new DashStyle([5, 5], 0);
            _dash.BeginAnimation(DashStyle.OffsetProperty,
                new DoubleAnimation(10, 0, TimeSpan.FromSeconds(0.5)) { RepeatBehavior = RepeatBehavior.Forever });
        }

        _linePen!.DashStyle = _dash;
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (_geometry == null || _linePen == null) return;
        dc.DrawGeometry(null, _hitPen, _geometry); // wide and transparent: used for clicks
        dc.DrawGeometry(null, _linePen, _geometry);
        DrawMarker(dc, _markerEnd);
        DrawMarker(dc, _markerStart);
    }

    private static void DrawMarker(DrawingContext dc, Marker marker)
    {
        Geometry geometry;
        bool filled;
        if (marker.Custom is { } custom)
        {
            (geometry, filled) = (custom.Geometry, custom.Filled);
        }
        else
        {
            if (marker.Kind == EdgeMarker.None) return;
            filled = marker.Kind == EdgeMarker.ArrowClosed;
            geometry = filled ? ClosedArrow : OpenArrow;
        }

        dc.PushTransform(marker.Transform);
        dc.DrawGeometry(filled ? marker.Fill : null, marker.Pen, geometry);
        dc.Pop();
    }
}

/// <summary>
///     Context of an edge rendered by a template (<c>wpflow-edge-template-{type}</c>, or the implicit <c>DataTemplate</c> of the
///     type of <see cref="Model" />): it is the <c>DataContext</c> of the template.
///     The path is already computed (by the type's provider); the template only has to draw it.
/// </summary>
public sealed record EdgeRenderContext(Edge Edge, Geometry Geometry, string PathData, Point Start, Point End,
    Position StartSide, Position EndSide, Point LabelPosition, bool IsSelected, bool IsAnimated, Brush Stroke,
    double StrokeThickness)
{
    /// <summary>The ViewModel of the edge with <c>EdgesSource</c>, else <see cref="Wpflow.Core.Edge.Data" />.</summary>
    public object? Model { get; init; }
}

/// <summary>Edge drawn by a <c>DataTemplate</c>: more flexible than <see cref="EdgeVisual" />, but a real visual tree per edge.</summary>
internal sealed class EdgeTemplateVisual : ContentControl, IEdgePart
{
    private string? _pathData;
    private Geometry? _geometry;
    private (Edge, object?, string, XYPosition, Position, XYPosition, Position, EdgeStyle)? _last;

    public EdgeTemplateVisual(string edgeId)
    {
        EdgeId = edgeId;
        Focusable = false;
        IsTabStop = false;
    }

    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() =>
        new EdgeAutomationPeer(this, EdgeId);

    public string EdgeId { get; }
    public string? LastAria { get; set; }

    public void Update(Edge edge, EdgePath path, XYPosition start, Position startSide, XYPosition end, Position endSide,
        EdgeStyle style, DataTemplate template, object? model)
    {
        var key = (edge, model, path.Path, start, startSide, end, endSide, style);
        if (_last == key && ReferenceEquals(ContentTemplate, template)) return;
        _last = key;

        if (_pathData != path.Path)
        {
            _pathData = path.Path;
            _geometry = Geometry.Parse(path.Path);
            _geometry.Freeze();
        }

        if (!ReferenceEquals(ContentTemplate, template)) ContentTemplate = template;
        Content = new EdgeRenderContext(edge, _geometry!, path.Path, new Point(start.X, start.Y), new Point(end.X, end.Y),
            startSide, endSide, new Point(path.LabelX, path.LabelY), edge.Selected, edge.Animated,
            edge.Selected ? style.SelectedStroke : style.Stroke, style.Thickness) { Model = model };
    }
}

/// <summary>Label of an edge: plain text or content from a template, centered on the path.</summary>
internal sealed class EdgeLabel : Border, IEdgePart
{
    private readonly TextBlock _text = new() { FontSize = 10 };
    private readonly ContentPresenter _custom = new();
    private XYPosition _position;

    public EdgeLabel(string edgeId)
    {
        EdgeId = edgeId;
        CornerRadius = new CornerRadius(2);
        Panel.SetZIndex(this, 1); // above the edges
        SizeChanged += (_, _) => Place();
    }

    public string EdgeId { get; }
    public string? LastAria { get; set; }

    public void Update(Edge edge, EdgePath path, EdgeStyle style, DataTemplate? template)
    {
        if (template != null)
        {
            // Free content (equivalent of EdgeLabelRenderer): the DataContext is the edge.
            _custom.ContentTemplate = template;
            _custom.Content = edge;
            Child = _custom;
            Background = Brushes.Transparent;
            Padding = new Thickness(0);
        }
        else
        {
            var o = edge.LabelStyle;
            _text.Text = edge.Label;
            _text.Foreground = EdgeColors.Parse(o?.Foreground) ?? style.LabelForeground;
            _text.FontSize = o?.FontSize ?? 10;
            Child = _text;
            Background = o is { ShowBackground: false } ? Brushes.Transparent : EdgeColors.Parse(o?.Background) ?? style.LabelBackground;
            Padding = new Thickness(o?.Padding ?? 2);
            CornerRadius = new CornerRadius(o?.CornerRadius ?? 2);
        }

        _position = new XYPosition(path.LabelX, path.LabelY);
        Place();
    }

    private void Place()
    {
        Canvas.SetLeft(this, _position.X - ActualWidth / 2);
        Canvas.SetTop(this, _position.Y - ActualHeight / 2);
    }
}

/// <summary>Layer grouping the edge elements (one per <see cref="Edge" />) and their <see cref="EdgeLabel" />.</summary>
public sealed class EdgeLayer : Canvas
{
    private readonly Dictionary<string, FrameworkElement> _visuals = new(); // EdgeVisual or EdgeTemplateVisual
    private readonly Dictionary<string, EdgeLabel> _labels = new();
    private readonly RetentionPool<FrameworkElement> _retained = new(0); // edges that went too far (see HoldAtMost)
    private readonly HashSet<string> _seen = new();
    private readonly List<string> _stale = new();

    /// <summary>What the view's resources define for an edge type; resolved only once per refresh.</summary>
    private readonly record struct TypeInfo(IEdgePathProvider Provider, DataTemplate? Template, DataTemplate? Label);

    // One for the whole life of the layer: a drag refreshes at each mouse move, and must not allocate it anew each time.
    private sealed class Resolver
    {
        private readonly Dictionary<string, TypeInfo> _types = new();
        private readonly Dictionary<string, MarkerShape?> _markers = new();
        private readonly Dictionary<Type, DataTemplate?> _byModel = new();
        private FlowView _flow = null!;

        /// <summary>Forgets what was resolved: the resources may have changed since the last refresh.</summary>
        public Resolver Reset(FlowView flow)
        {
            _flow = flow;
            _types.Clear();
            _markers.Clear();
            _byModel.Clear();
            return this;
        }

        public TypeInfo Type(string type)
        {
            if (_types.TryGetValue(type, out var info)) return info;
            info = new TypeInfo(
                _flow.TryFindResource("wpflow-edge-" + type) as IEdgePathProvider ?? EdgePathProviders.ForType(type),
                _flow.TryFindResource("wpflow-edge-template-" + type) as DataTemplate,
                _flow.TryFindResource("wpflow-edge-label-" + type) as DataTemplate ?? _flow.EdgeLabelTemplate);
            return _types[type] = info;
        }

        /// <summary>
        ///     Implicit template (<c>DataType</c>, no key) of the type of the edge's model or of one of its base classes, as
        ///     for the nodes. Not for strings and primitives.
        /// </summary>
        public DataTemplate? ByModel(object? model)
        {
            var type = model?.GetType();
            if (type == null || type == typeof(string) || type.IsPrimitive) return null;
            if (_byModel.TryGetValue(type, out var found)) return found;
            for (var t = type; t != null && t != typeof(object) && found == null; t = t.BaseType)
                found = _flow.TryFindResource(new DataTemplateKey(t)) as DataTemplate;
            return _byModel[type] = found;
        }

        public MarkerShape? Marker(string? key)
        {
            if (key == null) return null;
            if (_markers.TryGetValue(key, out var shape)) return shape;
            shape = _flow.TryFindResource("wpflow-marker-" + key) is Geometry g ? MarkerShape.From(g) : null;
            return _markers[key] = shape;
        }
    }

    private readonly Resolver _resolver = new();
    private EdgeStyle? _style;

    /// <summary>The display settings of the edges; the same object as at the last refresh as long as none of them changed.</summary>
    private EdgeStyle StyleOf(FlowView flow)
    {
        // Brushes read once for all the edges: a resource lookup per edge would cost too much.
        var stroke = flow.EdgeStroke ?? flow.ThemeBrush("Flow.Edge");
        var selected = flow.ThemeBrush("Flow.EdgeSelected");
        var thickness = flow.EdgeStrokeThickness;
        var labelBackground = flow.ThemeBrush("Flow.NodeBackground");
        var labelForeground = flow.ThemeBrush("Flow.NodeText");
        var hitWidth = flow.EdgeHitWidth;
        var markerColor = flow.DefaultMarkerColor;
        var elevate = flow.ElevateEdgesOnSelect;
        if (_style is { } last && last.Stroke == stroke && last.SelectedStroke == selected && last.Thickness.Equals(thickness) &&
            last.LabelBackground == labelBackground && last.LabelForeground == labelForeground &&
            last.HitWidth.Equals(hitWidth) && last.MarkerColor == markerColor && last.ElevateSelected == elevate)
            return last;
        return _style = new EdgeStyle(stroke, selected, thickness, labelBackground, labelForeground, hitWidth, markerColor,
            elevate);
    }

    /// <summary>
    ///     Updates the edges. With <paramref name="touchedNodes" />, only the edges connected to these nodes (or without a visual)
    ///     existing one) are recomputed; without it, all edges are, and obsolete visuals are removed.
    ///     With <paramref name="show" /> and <paramref name="keep" /> (virtualization), an edge exists only if it touches the
    ///     <paramref name="keep" /> area, and is displayed only if it touches <paramref name="show" />.
    /// </summary>
    /// <returns>With virtualization, whether new edges were left for a next pass (see <c>FlowView.Pacing</c>).</returns>
    internal bool Refresh(FlowView flow, ISet<string>? touchedNodes = null, Core.Rect? show = null,
        Core.Rect? keep = null)
    {
        // With virtualization, the new edges are set aside during the pass: only a batch of them is then created.
        _newEdges.Clear();
        HoldAtMost(flow.RetentionLimit);
        var style = StyleOf(flow);
        var resolver = _resolver.Reset(flow);
        if (touchedNodes != null && show == null && TryRefreshTouched(flow, touchedNodes, style, resolver)) return false;
        HashSet<string>? seen = null;
        if (touchedNodes == null)
        {
            _seen.Clear();
            seen = _seen;
        }

        foreach (var edge in flow.Edges)
        {
            seen?.Add(edge.Id);

            var visibility = Visibility.Visible;
            if (show is { } shown && keep is { } kept)
            {
                if (flow.ViewRectOf(edge.Source) is not { } a || flow.ViewRectOf(edge.Target) is not { } b)
                {
                    Remove(edge.Id);
                    continue;
                }

                var presence = VirtualizationRule.OfEdge(a, b, shown, kept);
                if (presence == VirtualizationRule.Presence.Absent)
                {
                    Retire(edge); // too far
                    continue;
                }

                if (presence == VirtualizationRule.Presence.Kept) visibility = Visibility.Collapsed;
            }

            var exists = _visuals.TryGetValue(edge.Id, out var visual);
            if (!exists)
            {
                // Only what is to be displayed gets an element: the keep zone holds on to what exists (VirtualizationRule).
                if (visibility != Visibility.Visible) continue;
                if (_retained.Take(edge.Id) is { } held)
                {
                    // Whatever happened while it was held (nodes moved, theme): it is brought up to date.
                    _visuals[edge.Id] = held;
                    Draw(flow, style, resolver, edge, held, visibility);
                    continue;
                }
            }

            if (exists && touchedNodes != null && !touchedNodes.Contains(edge.Source) && !touchedNodes.Contains(edge.Target))
            {
                SetVisibility(edge.Id, visual!, visibility);
                continue;
            }

            if (!exists && show != null)
            {
                _newEdges.Add(edge); // created at the end of the pass, or later
                continue;
            }

            Draw(flow, style, resolver, edge, visual, visibility);
        }

        var deferred = show is { } around && DrawNewEdges(flow, around, style, resolver);

        if (seen == null) return deferred;
        _stale.Clear();
        foreach (var k in _visuals.Keys)
            if (!seen.Contains(k))
                _stale.Add(k);
        foreach (var k in _retained.Ids)
            if (!seen.Contains(k))
                _stale.Add(k);
        for (var i = 0; i < _stale.Count; i++) Remove(_stale[i]);
        _stale.Clear();
        return deferred;
    }

    // Edges by node id (positions in the edge list), for the list they were built from; built when a pass first needs them,
    // so a change of the edges alone (a selection) does not pay for it.
    private readonly Dictionary<string, List<int>> _edgesOfNode = new();
    private IReadOnlyList<Edge>? _edgesOfNodeFor;
    private int[] _drawnAt = [];
    private int _pass;

    /// <summary>
    ///     Redraws only the edges of <paramref name="touched" />, found by node instead of by walking every edge: a drag step
    ///     that moves one node of 2000 redraws its two edges without looking at the others. Only when that gives the same result
    ///     as the walk: no virtualization (every element stays displayed) and every edge already has its element (none waits to
    ///     be created: those are retried by the walk). Draws nothing and returns false otherwise.
    /// </summary>
    private bool TryRefreshTouched(FlowView flow, ISet<string> touched, EdgeStyle style, Resolver resolver)
    {
        var edges = flow.Edges;
        if (_visuals.Count != edges.Count || edges.Count == 0) return false;
        IndexEdgesByNode(edges);
        if (++_pass == int.MaxValue)
        {
            Array.Clear(_drawnAt, 0, _drawnAt.Length);
            _pass = 1;
        }

        if (touched is HashSet<string> set)
            foreach (var id in set) DrawEdgesOf(flow, id, edges, style, resolver); // the struct enumerator: no allocation
        else
            foreach (var id in touched) DrawEdgesOf(flow, id, edges, style, resolver);
        return true;
    }

    private void DrawEdgesOf(FlowView flow, string nodeId, IReadOnlyList<Edge> edges, EdgeStyle style, Resolver resolver)
    {
        if (!_edgesOfNode.TryGetValue(nodeId, out var positions)) return;
        for (var k = 0; k < positions.Count; k++)
        {
            var i = positions[k];
            if (_drawnAt[i] == _pass) continue; // both ends moved: drawn once
            _drawnAt[i] = _pass;
            var edge = edges[i];
            if (_visuals.TryGetValue(edge.Id, out var visual)) Draw(flow, style, resolver, edge, visual, Visibility.Visible);
        }
    }

    private void IndexEdgesByNode(IReadOnlyList<Edge> edges)
    {
        if (ReferenceEquals(_edgesOfNodeFor, edges)) return;
        _edgesOfNodeFor = edges;
        // The lists are kept for the next list of edges (often the same nodes); ids that are gone are dropped when too many.
        if (_edgesOfNode.Count > 2 * edges.Count + 64) _edgesOfNode.Clear();
        foreach (var list in _edgesOfNode.Values) list.Clear();
        for (var i = 0; i < edges.Count; i++)
        {
            var edge = edges[i];
            EdgesOf(edge.Source).Add(i);
            if (edge.Target != edge.Source) EdgesOf(edge.Target).Add(i);
        }

        if (_drawnAt.Length < edges.Count) _drawnAt = new int[Math.Max(edges.Count, _drawnAt.Length * 2)];
    }

    private List<int> EdgesOf(string nodeId)
    {
        if (!_edgesOfNode.TryGetValue(nodeId, out var list)) _edgesOfNode[nodeId] = list = new List<int>(2);
        return list;
    }

    // A method and not a local function: handed over as a delegate, it would allocate a closure at each refresh.
    /// <summary>Creates (without <paramref name="visual" />) or brings up to date the element of an edge.</summary>
    private void Draw(FlowView flow, EdgeStyle style, Resolver resolver, Edge edge, FrameworkElement? visual, Visibility visibility)
    {
        var exists = visual != null;
        if (flow.GetEdgeEnds(edge) is not var (s, sp, t, tp))
        {
            Remove(edge.Id);
            return;
        }

        var info = resolver.Type(edge.Type);
        var path = info.Provider.GetPath(new EdgeGeometry(s, sp, t, tp, edge));
        // The keyed template of the type wins; else the implicit template of the edge's model, if its type has one.
        var model = flow.EdgeModelOf(edge);
        var template = info.Template ?? resolver.ByModel(model);

        // The type changed its rendering mode (direct path <-> template): we start again with a new element.
        if (exists && visual is EdgeTemplateVisual != (template != null))
        {
            RemoveVisual(edge.Id);
            exists = false;
        }

        if (!exists)
        {
            visual = template != null ? new EdgeTemplateVisual(edge.Id) : new EdgeVisual(edge.Id);
            _visuals[edge.Id] = visual;
            Children.Add(visual);
        }

        if (visual is EdgeTemplateVisual templated)
            templated.Update(edge, path, s, sp, t, tp, style, template!, model);
        else
            ((EdgeVisual)visual!).Update(edge, path, s, sp, t, tp, style, resolver.Marker(edge.MarkerStartKey),
                resolver.Marker(edge.MarkerEndKey));
        UpdateLabel(edge, path, style, info.Label);
        var z = EdgeZOrder.Compute(edge, style.ElevateSelected);
        // Written only when it changes: a write boxes the value, for every edge redrawn by a drag step.
        if (Panel.GetZIndex(visual!) != z) Panel.SetZIndex(visual!, z);
        if (_labels.TryGetValue(edge.Id, out var labelVisual) && Panel.GetZIndex(labelVisual) != z + 1) Panel.SetZIndex(labelVisual, z + 1);
        var aria = edge.AriaLabel ?? flow.EdgeAriaLabelProvider?.Invoke(edge);
        var part = (IEdgePart)visual!;
        if (aria != part.LastAria)
        {
            part.LastAria = aria;
            if (aria != null) System.Windows.Automation.AutomationProperties.SetName(visual!, aria);
            else visual!.ClearValue(System.Windows.Automation.AutomationProperties.NameProperty);
        }
        SetVisibility(edge.Id, visual!, visibility);
    }

    private readonly List<Edge> _newEdges = []; // those of the current pass that have no element yet
    private readonly NearestBatch _nearestEdges = new();

    /// <summary>Creates the new edges closest to the center of the view, one batch of them. True if some are left.</summary>
    private bool DrawNewEdges(FlowView flow, Core.Rect show, EdgeStyle style, Resolver resolver)
    {
        var paced = _newEdges.Count > FlowView.EdgeBatch;
        if (paced)
        {
            _nearestEdges.Clear(show.Center);
            for (var i = 0; i < _newEdges.Count; i++)
            {
                var edge = _newEdges[i];
                _nearestEdges.Add(i, Core.Rect.Union(flow.ViewRectOf(edge.Source)!.Value, flow.ViewRectOf(edge.Target)!.Value));
            }

            for (var places = FlowView.EdgeBatch; places > 0 && _nearestEdges.TryTakeNext(out var i);)
                // An edge without ends (hidden, or waiting for the measurement of a node) takes no place.
                if (flow.GetEdgeEnds(_newEdges[i]) != null)
                    places--;
        }

        for (var i = 0; i < _newEdges.Count; i++)
            if (!paced || !_nearestEdges.Leaves(i))
                Draw(flow, style, resolver, _newEdges[i], null, Visibility.Visible);
        _newEdges.Clear();
        return paced && _nearestEdges.LeavesSome;
    }

    private void SetVisibility(string id, UIElement visual, Visibility visibility)
    {
        if (visual.Visibility != visibility) visual.Visibility = visibility;
        if (_labels.TryGetValue(id, out var label) && label.Visibility != visibility) label.Visibility = visibility;
    }

    // Labels are created on demand: most edges have none.
    private void UpdateLabel(Edge edge, EdgePath path, EdgeStyle style, DataTemplate? template)
    {
        if (template == null && string.IsNullOrEmpty(edge.Label))
        {
            if (_labels.Remove(edge.Id, out var stale)) Children.Remove(stale);
            return;
        }

        if (!_labels.TryGetValue(edge.Id, out var label))
        {
            label = new EdgeLabel(edge.Id);
            _labels[edge.Id] = label;
            Children.Add(label);
        }

        label.Update(edge, path, style, template);
    }

    private void RemoveVisual(string id)
    {
        if (_visuals.Remove(id, out var visual)) Children.Remove(visual);
    }

    /// <summary>How many edges that left the keep zone are held; those beyond it are removed, the oldest first.</summary>
    internal void HoldAtMost(int limit)
    {
        _retained.Capacity = limit;
        while (_retained.TakeExcess() is { } gone) Children.Remove(gone);
    }

    /// <summary>
    ///     An edge that left the keep zone: its element is held, collapsed, for its return (<see cref="RetentionPool{T}" />).
    ///     Not an animated one, whose animation would go on running, nor its label.
    /// </summary>
    private void Retire(Edge edge)
    {
        if (!_visuals.TryGetValue(edge.Id, out var visual)) return; // nothing, or already held
        if (edge.Animated)
        {
            Remove(edge.Id);
            return;
        }

        _visuals.Remove(edge.Id);
        if (_labels.Remove(edge.Id, out var label)) Children.Remove(label);
        visual.Visibility = Visibility.Collapsed;
        if (_retained.Add(edge.Id, visual) is { } gone) Children.Remove(gone);
    }

    private void Remove(string id)
    {
        if (_retained.Take(id) is { } held) Children.Remove(held);
        RemoveVisual(id);
        if (_labels.Remove(id, out var label)) Children.Remove(label);
    }
}

/// <summary>Brushes and display settings of the edges, resolved only once per refresh (and not per edge).</summary>
internal sealed record EdgeStyle(Brush Stroke, Brush SelectedStroke, double Thickness, Brush LabelBackground,
    Brush LabelForeground, double HitWidth, Brush? MarkerColor = null, bool ElevateSelected = false)
{
    public const double DefaultHitWidth = 10;
}

/// <summary>Conversion of the text colors of an <see cref="Edge" /> (<c>#rrggbb</c>, names) into frozen, cached brushes.</summary>
internal static class EdgeColors
{
    private static readonly Dictionary<string, Brush?> Cache = new();

    public static Brush? Parse(string? color)
    {
        if (string.IsNullOrWhiteSpace(color)) return null;
        lock (Cache)
        {
            if (Cache.TryGetValue(color, out var known)) return known;
            Brush? brush = null;
            try
            {
                if (ColorConverter.ConvertFromString(color) is Color c)
                {
                    brush = new SolidColorBrush(c);
                    brush.Freeze();
                }
            }
            catch (FormatException)
            {
                // unknown color: falls back to the default color
            }

            return Cache[color] = brush;
        }
    }
}
