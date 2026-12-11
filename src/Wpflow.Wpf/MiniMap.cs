using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Wpflow.Core;
using Rect = System.Windows.Rect;

namespace Wpflow.Wpf;

/// <summary>Click on a node in the <see cref="MiniMap" /> (<c>onNodeClick</c>).</summary>
public sealed class MiniMapNodeClickEventArgs(Node node) : EventArgs
{
    public Node Node { get; } = node;
}

/// <summary>Overview of the graph; clicking/dragging moves the viewport. To place in the content (overlay) of a <see cref="FlowView" />.</summary>
public sealed class MiniMap : FrameworkElement
{
    private static readonly Pen BorderPen = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(0x30, 0, 0, 0)), 1));

    private FlowView? _flow;
    private double _scale = 1;
    private double _originX, _originY;
    private Point _dragStart;
    private XYPosition _dragCenter;
    private RectangleGeometry? _clipGeometry;
    private double _clipW, _clipH;
    private readonly MiniMapNodeDrawing _nodes = new();
    private readonly MatrixTransform _nodesTransform = new(); // flow coordinates -> minimap
    private readonly ContainerVisual _clipLayer = new(); // the kept rectangles, clipped to the minimap
    private readonly DrawingVisual _frameLayer = new(); // redrawn at each frame: free node drawings, then the mask
    private NodesState? _drawnNodes;
    private int _boundsVersion = -1;
    private Core.Rect? _bounds;

    /// <summary>What the kept rectangles depend on, apart from the <see cref="NodeColor" /> and <see cref="NodeStrokeColor" /> results.</summary>
    private readonly record struct NodesState(int Version, int ScaleStep, Brush Fill, Brush SelectedFill, double Radius,
        double StrokeWidth, Func<Node, Brush?>? Color, Func<Node, Brush?>? Stroke);

    /// <summary>The kept rectangles, one drawing per block (used by the tests).</summary>
    internal IEnumerable<DrawingGroup> NodeBlocks => _nodes.Blocks;

    public MiniMap()
    {
        Width = 200;
        Height = 150;
        HorizontalAlignment = HorizontalAlignment.Right;
        VerticalAlignment = VerticalAlignment.Bottom;
        Margin = new Thickness(15);
        Cursor = Cursors.Hand;
        Effect = new System.Windows.Media.Effects.DropShadowEffect
            { BlurRadius = 6, ShadowDepth = 0, Opacity = 0.15 };
        Loaded += (_, _) => Attach();
        Unloaded += (_, _) => Detach();
        _nodes.Visual.Transform = _nodesTransform;
        _clipLayer.Children.Add(_nodes.Visual);
        AddVisualChild(_clipLayer);
        AddVisualChild(_frameLayer);
    }

    protected override int VisualChildrenCount => 2;

    protected override Visual GetVisualChild(int index) => index == 0 ? _clipLayer : _frameLayer;

    /// <summary>The <see cref="FlowView" /> represented; by default, the view that contains the minimap. To set outside the view: <c>Flow="{Binding ElementName=Flow}"</c>.</summary>
    public static readonly DependencyProperty FlowProperty = DependencyProperty.Register(
        nameof(Flow), typeof(FlowView), typeof(MiniMap), new PropertyMetadata(null, (d, _) => ((MiniMap)d).Attach()));

    /// <summary>Color of a node (<c>nodeColor</c>); <c>null</c> or a <c>null</c> result = theme color.</summary>
    public static readonly DependencyProperty NodeColorProperty = DependencyProperty.Register(
        nameof(NodeColor), typeof(Func<Node, Brush?>), typeof(MiniMap), new PropertyMetadata(null, Redraw));

    /// <summary>Outline of a node (<c>nodeStrokeColor</c>).</summary>
    public static readonly DependencyProperty NodeStrokeColorProperty = DependencyProperty.Register(
        nameof(NodeStrokeColor), typeof(Func<Node, Brush?>), typeof(MiniMap), new PropertyMetadata(null, Redraw));

    public static readonly DependencyProperty NodeStrokeWidthProperty = DependencyProperty.Register(
        nameof(NodeStrokeWidth), typeof(double), typeof(MiniMap), new PropertyMetadata(2.0, Redraw));

    public static readonly DependencyProperty NodeBorderRadiusProperty = DependencyProperty.Register(
        nameof(NodeBorderRadius), typeof(double), typeof(MiniMap), new PropertyMetadata(3.0, Redraw));

    /// <summary>Free drawing of a node (<c>nodeComponent</c>): receives the context, the node and its rectangle in the minimap.</summary>
    public static readonly DependencyProperty NodeRendererProperty = DependencyProperty.Register(
        nameof(NodeRenderer), typeof(Action<DrawingContext, Node, Rect>), typeof(MiniMap), new PropertyMetadata(null, Redraw));

    /// <summary>Veil that masks what is outside the view (<c>maskColor</c>); <c>null</c> = theme color.</summary>
    public static readonly DependencyProperty MaskColorProperty = DependencyProperty.Register(
        nameof(MaskColor), typeof(Brush), typeof(MiniMap), new PropertyMetadata(null, Redraw));

    /// <summary>Dragging in the minimap moves the view (<c>pannable</c>).</summary>
    public static readonly DependencyProperty PannableProperty = DependencyProperty.Register(
        nameof(Pannable), typeof(bool), typeof(MiniMap), new PropertyMetadata(true));

    /// <summary>The wheel zooms the view (<c>zoomable</c>).</summary>
    public static readonly DependencyProperty ZoomableProperty = DependencyProperty.Register(
        nameof(Zoomable), typeof(bool), typeof(MiniMap), new PropertyMetadata(false));

    /// <summary>Dragging moves the view in the opposite direction (<c>inversePan</c>).</summary>
    public static readonly DependencyProperty InversePanProperty = DependencyProperty.Register(
        nameof(InversePan), typeof(bool), typeof(MiniMap), new PropertyMetadata(false));

    /// <summary>Wheel sensitivity (<c>zoomStep</c>); 10 = like the surface.</summary>
    public static readonly DependencyProperty ZoomStepProperty = DependencyProperty.Register(
        nameof(ZoomStep), typeof(double), typeof(MiniMap), new PropertyMetadata(10.0));

    /// <summary>A node of the minimap was clicked (<c>onNodeClick</c>).</summary>
    public event EventHandler<MiniMapNodeClickEventArgs>? NodeClick;

    private static void Redraw(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((MiniMap)d).InvalidateVisual();

    public FlowView? Flow
    {
        get => (FlowView?)GetValue(FlowProperty);
        set => SetValue(FlowProperty, value);
    }

    public Func<Node, Brush?>? NodeColor
    {
        get => (Func<Node, Brush?>?)GetValue(NodeColorProperty);
        set => SetValue(NodeColorProperty, value);
    }

    public Func<Node, Brush?>? NodeStrokeColor
    {
        get => (Func<Node, Brush?>?)GetValue(NodeStrokeColorProperty);
        set => SetValue(NodeStrokeColorProperty, value);
    }

    public double NodeStrokeWidth
    {
        get => (double)GetValue(NodeStrokeWidthProperty);
        set => SetValue(NodeStrokeWidthProperty, value);
    }

    public double NodeBorderRadius
    {
        get => (double)GetValue(NodeBorderRadiusProperty);
        set => SetValue(NodeBorderRadiusProperty, value);
    }

    public Action<DrawingContext, Node, Rect>? NodeRenderer
    {
        get => (Action<DrawingContext, Node, Rect>?)GetValue(NodeRendererProperty);
        set => SetValue(NodeRendererProperty, value);
    }

    public Brush? MaskColor
    {
        get => (Brush?)GetValue(MaskColorProperty);
        set => SetValue(MaskColorProperty, value);
    }

    public bool Pannable
    {
        get => (bool)GetValue(PannableProperty);
        set => SetValue(PannableProperty, value);
    }

    public bool Zoomable
    {
        get => (bool)GetValue(ZoomableProperty);
        set => SetValue(ZoomableProperty, value);
    }

    public bool InversePan
    {
        get => (bool)GetValue(InversePanProperty);
        set => SetValue(InversePanProperty, value);
    }

    public double ZoomStep
    {
        get => (double)GetValue(ZoomStepProperty);
        set => SetValue(ZoomStepProperty, value);
    }

    private void Attach()
    {
        Detach();
        _flow = Flow ?? (IsLoaded ? FlowView.FindAncestor<FlowView>(this) : null);
        // The versions of two views have nothing in common.
        _drawnNodes = null;
        _boundsVersion = -1;
        if (_flow != null) _flow.StateChanged += OnFlowChanged;
        InvalidateVisual();
    }

    private void Detach()
    {
        if (_flow != null) _flow.StateChanged -= OnFlowChanged;
        _flow = null;
    }

    private static T Frozen<T>(T f) where T : Freezable
    {
        f.Freeze();
        return f;
    }

    private void OnFlowChanged(object? sender, EventArgs e) => InvalidateVisual();

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        dc.DrawRoundedRectangle(_flow?.ThemeBrush("Flow.MiniMapBackground") ?? Brushes.White, BorderPen, new Rect(0, 0, w, h), 4, 4);
        // Only the background is drawn here; the rectangles and the mask are child visuals drawn above it.
        using var frame = _frameLayer.RenderOpen();
        if (_flow == null || w <= 0 || h <= 0)
        {
            _nodes.Visual.Opacity = 0;
            return;
        }

        var visible = ViewportMath.GetVisibleRect(_flow.Viewport, _flow.ActualWidth, _flow.ActualHeight);
        if (_boundsVersion != _flow.NodesVersion) // walking every node is only needed once they have changed
        {
            _boundsVersion = _flow.NodesVersion;
            _bounds = BoundsOf(_flow.AbsoluteNodes);
        }

        var layout = MiniMapMath.Compute(_bounds, visible, w, h);
        _scale = layout.Scale;
        _originX = layout.X;
        _originY = layout.Y;

        // The brushes are read once: a resource lookup per node and per frame would cost far too much.
        var nodeBrush = _flow.ThemeBrush("Flow.MiniMapNode");
        var selectedBrush = _flow.ThemeBrush("Flow.MiniMapNodeSelected");
        var color = NodeColor;
        var stroke = NodeStrokeColor;
        var renderer = NodeRenderer;
        var radius = NodeBorderRadius;
        if (_clipGeometry == null || _clipW != w || _clipH != h)
        {
            _clipW = w;
            _clipH = h;
            _clipGeometry = Frozen(new RectangleGeometry(new Rect(0, 0, w, h)));
        }

        _clipLayer.Clip = _clipGeometry;
        frame.PushClip(_clipGeometry);
        _nodes.Visual.Opacity = renderer != null ? 0 : 1;
        if (renderer != null)
        {
            // A free drawing may depend on anything: it is redone at each frame, in minimap coordinates.
            foreach (var node in _flow.AbsoluteNodes)
                if (node.Rect is { } r)
                    renderer(frame, node, new Rect((r.X - layout.X) * _scale, (r.Y - layout.Y) * _scale, r.Width * _scale,
                        r.Height * _scale));
        }
        else
        {
            // The scale only sets the roundings and strokes, in steps of about 28%: each step redraws every rectangle, and
            // a node dragged out of the graph changes the scale continuously.
            var step = (int)Math.Round(Math.Log(Math.Max(_scale, 1e-6)) * 4);
            var state = new NodesState(_flow.NodesVersion, step, nodeBrush, selectedBrush, radius, NodeStrokeWidth, color, stroke);
            // A color delegate may read something else than the node: its results are looked at again at each frame.
            if (color != null || stroke != null || state != _drawnNodes)
            {
                var drawnScale = Math.Exp(step / 4.0);
                _nodes.Update(_flow.AbsoluteNodes, nodeBrush, selectedBrush, color, stroke, radius / drawnScale,
                    NodeStrokeWidth / drawnScale);
                _drawnNodes = state;
            }

            _nodesTransform.Matrix = new Matrix(_scale, 0, 0, _scale, -layout.X * _scale, -layout.Y * _scale);
        }

        var view = new Rect((visible.X - layout.X) * _scale, (visible.Y - layout.Y) * _scale, visible.Width * _scale,
            visible.Height * _scale);
        var maskBrush = MaskColor ?? _flow.ThemeBrush("Flow.MiniMapMask");
        var x0 = Math.Max(0, view.X);
        var y0 = Math.Max(0, view.Y);
        var x1 = Math.Min(w, view.Right);
        var y1 = Math.Min(h, view.Bottom);
        if (x1 <= x0 || y1 <= y0)
        {
            frame.DrawRectangle(maskBrush, null, new Rect(0, 0, w, h));
        }
        else
        {
            if (y0 > 0) frame.DrawRectangle(maskBrush, null, new Rect(0, 0, w, y0));
            if (y1 < h) frame.DrawRectangle(maskBrush, null, new Rect(0, y1, w, h - y1));
            if (x0 > 0) frame.DrawRectangle(maskBrush, null, new Rect(0, y0, x0, y1 - y0));
            if (x1 < w) frame.DrawRectangle(maskBrush, null, new Rect(x1, y0, w - x1, y1 - y0));
        }
        frame.Pop();
    }

    /// <summary>
    ///     The rectangle around the drawn nodes. Their positions are already absolute: <see cref="GraphUtils.GetNodesBounds" />
    ///     would add the parents again, and copy the nodes into a list at each change.
    /// </summary>
    private static Core.Rect? BoundsOf(IEnumerable<Node> nodes)
    {
        Core.Rect? bounds = null;
        foreach (var node in nodes)
            if (node.Rect is { } r)
                bounds = bounds is { } b ? Core.Rect.Union(b, r) : r;
        return bounds;
    }

    private XYPosition ToFlow(Point p) => new(_originX + p.X / _scale, _originY + p.Y / _scale);

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        var p = e.GetPosition(this);
        e.Handled = true;
        if (_flow == null) return;

        var at = ToFlow(p);
        if (NodeClick != null && _flow.AbsoluteNodes.LastOrDefault(n => n.Rect is { } r && r.Contains(at)) is { } hit)
            NodeClick(this, new MiniMapNodeClickEventArgs(hit));

        if (!Pannable) return;
        CaptureMouse();
        _dragStart = p;
        CenterOn(at);
        _dragCenter = at;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!IsMouseCaptured || _flow == null) return;
        var p = e.GetPosition(this);
        var sign = InversePan ? -1 : 1;
        CenterOn(new XYPosition(_dragCenter.X + sign * (p.X - _dragStart.X) / _scale,
            _dragCenter.Y + sign * (p.Y - _dragStart.Y) / _scale));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        ReleaseMouseCapture();
        e.Handled = true;
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (!Zoomable || _flow == null) return;
        _flow.ZoomBy(ViewLogic.MiniMapZoomFactor(-e.Delta, ZoomStep));
        e.Handled = true;
    }

    private void CenterOn(XYPosition flowPoint)
    {
        if (_flow == null) return;
        var z = _flow.Viewport.Zoom;
        _flow.Viewport = new Viewport(_flow.ActualWidth / 2 - flowPoint.X * z, _flow.ActualHeight / 2 - flowPoint.Y * z, z);
    }
}
