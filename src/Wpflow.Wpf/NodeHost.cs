using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Wpflow.Core;
using Rect = System.Windows.Rect;

namespace Wpflow.Wpf;

/// <summary>
///     Visual container of a node. The content comes from the <c>DataTemplate</c> keyed <c>wpflow-node-{type}</c>
///     (DataContext = the <see cref="Node" />, or <see cref="Node.Data" /> with <see cref="FlowView.NodesSource" />); else from a <c>DataTemplate</c> whose <c>DataType</c> is the type of
///     <see cref="Node.Data" /> or one of its base classes (DataContext = <see cref="Node.Data" />); else it is built by
///     default according to <see cref="Node.Type" />.
/// </summary>
public sealed class NodeHost : ContentControl
{

    public static readonly DependencyProperty IsSelectedProperty = DependencyProperty.Register(
        nameof(IsSelected), typeof(bool), typeof(NodeHost),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Shows an outline around the nodes with a custom template when they are selected.</summary>
    public static readonly DependencyProperty ShowOutlineProperty = DependencyProperty.Register(
        nameof(ShowOutline), typeof(bool), typeof(NodeHost),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty OutlineCornerRadiusProperty = DependencyProperty.Register(
        nameof(OutlineCornerRadius), typeof(CornerRadius), typeof(NodeHost),
        new FrameworkPropertyMetadata(new CornerRadius(0), FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Marks the element of the template that serves as the drag handle; the value must equal <see cref="Node.DragHandle" />.</summary>
    public static readonly DependencyProperty DragHandleProperty = DependencyProperty.RegisterAttached(
        "DragHandle", typeof(string), typeof(NodeHost), new PropertyMetadata(null));

    public static string? GetDragHandle(DependencyObject d) => (string?)d.GetValue(DragHandleProperty);

    public static void SetDragHandle(DependencyObject d, string? value) => d.SetValue(DragHandleProperty, value);

    private readonly FlowView _flow;
    private Border? _defaultBorder;
    private bool _measureQueued;
    private string? _contentKind; // "template" (DataContext = Node), "data" (DataContext = Node.Data) or "default"
    private Type? _dataType; // type of Node.Data when the content was built
    private bool _templatesGetData; // FlowView.NodeTemplatesGetData when the content was built
    private string? _lastAria;

    // The selection outline is drawn here rather than by a template: no extra visual element per node.
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (!IsSelected || !ShowOutline || ActualWidth <= 0) return;
        double gap = _flow.SelectionOutlineGap, thickness = _flow.SelectionOutlineThickness;
        var pen = _flow.OutlinePen(thickness);
        var inset = gap - thickness / 2;
        var radius = OutlineCornerRadius.TopLeft > 0 ? OutlineCornerRadius.TopLeft + gap : 0; // square corners by default
        dc.DrawRoundedRectangle(null, pen, new Rect(-inset, -inset, ActualWidth + 2 * inset, ActualHeight + 2 * inset),
            radius, radius);
    }

    public bool IsSelected
    {
        get => (bool)GetValue(IsSelectedProperty);
        private set => SetValue(IsSelectedProperty, value);
    }

    public bool ShowOutline
    {
        get => (bool)GetValue(ShowOutlineProperty);
        set => SetValue(ShowOutlineProperty, value);
    }

    public CornerRadius OutlineCornerRadius
    {
        get => (CornerRadius)GetValue(OutlineCornerRadiusProperty);
        set => SetValue(OutlineCornerRadiusProperty, value);
    }

    internal NodeHost(FlowView flow)
    {
        _flow = flow;
        Focusable = false;
        SizeChanged += (_, _) => RequestMeasure();
        Loaded += (_, _) => RequestMeasure();
    }

    public Node? Node { get; private set; }

    /// <summary>Measured handles, relative to the corner of the node.</summary>
    internal IReadOnlyList<HandleInfo> Handles { get; private set; } = Array.Empty<HandleInfo>();

    /// <summary>The <see cref="Handle" /> elements measured with <see cref="Handles" /> (to show <see cref="Handle.IsConnected" />).</summary>
    internal IReadOnlyList<Handle> HandleElements { get; private set; } = Array.Empty<Handle>();

    /// <summary>Absolute position (flow coordinates) currently applied; differs from <see cref="Node.Position" /> for a child.</summary>
    internal XYPosition AbsolutePosition { get; private set; }

    /// <summary>True if the node was elevated because one of its descendants is selected (<see cref="FlowZIndexMode.Auto" />).</summary>
    internal bool Elevated { get; private set; }

    /// <summary>The <see cref="GroupNode" /> shown in this node, if any: the node then stays behind its level and carries what it holds.</summary>
    internal GroupNode? Grouping { get; private set; }

    private int _depth;

    internal void SetGrouping(GroupNode? grouping)
    {
        if (Grouping == grouping) return;
        Grouping = grouping;
        if (Node != null) ApplyZIndex(Node);
    }

    private void ApplyZIndex(Node node)
    {
        var z = NodeZOrder.Compute(node, _depth, _flow.ZIndexMode, _flow.ElevateNodesOnSelect, Elevated, Grouping != null);
        if (Panel.GetZIndex(this) != z) Panel.SetZIndex(this, z);
    }

    internal void SetNode(Node node, XYPosition absolute, int depth, bool elevated = false)
    {
        var rebuild = Node?.Type != node.Type || node.Data?.GetType() != _dataType;
        Node = node;
        AbsolutePosition = absolute;
        // Each property is written only when its value changes: a write boxes the value and walks the property system,
        // and every node that a drag step moves comes through here.
        if (!Canvas.GetLeft(this).Equals(absolute.X) || !Canvas.GetTop(this).Equals(absolute.Y))
        {
            Canvas.SetLeft(this, absolute.X);
            Canvas.SetTop(this, absolute.Y);
            (Parent as NodeCanvas)?.ChildMoved(this); // only this node is placed again
        }
        // A parent is below its children; a selected node comes in front (except groups, which would hide their children).
        Elevated = elevated;
        _depth = depth;
        ApplyZIndex(node);
        if (IsSelected != node.Selected) IsSelected = node.Selected;
        if (_rotation != node.Rotation)
        {
            _rotation = node.Rotation;
            RenderTransformOrigin = new Point(0.5, 0.5);
            RenderTransform = node.Rotation == 0 ? Transform.Identity : new RotateTransform(node.Rotation);
        }

        var aria = node.AriaLabel ?? _flow.NodeAriaLabelProvider?.Invoke(node);
        if (aria != _lastAria)
        {
            _lastAria = aria;
            if (aria != null) System.Windows.Automation.AutomationProperties.SetName(this, aria);
            else ClearValue(System.Windows.Automation.AutomationProperties.NameProperty);
        }

        // Explicit size (resizing): null => natural size of the content.
        var width = node.FixedWidth ?? double.NaN;
        var height = node.FixedHeight ?? double.NaN;
        if (!Width.Equals(width)) Width = width; // Equals and not !=: NaN equals NaN
        if (!Height.Equals(height)) Height = height;

        if (rebuild || _contentKind == null || _templatesGetData != _flow.NodeTemplatesGetData) BuildContent(node);
        else if (_contentKind == "template") Content = node; // updates the DataContext
        else if (_contentKind == "data")
        {
            if (!ReferenceEquals(Content, node.Data)) Content = node.Data; // same object: nothing to re-evaluate
        }
        else UpdateDefaultVisual(node);
        var outline = _contentKind != "default";
        if (ShowOutline != outline) ShowOutline = outline;
    }

    /// <summary>Reapplies the theme colors (when <see cref="ColorMode" /> changes).</summary>
    internal void RefreshTheme()
    {
        if (Node != null) UpdateDefaultVisual(Node);
        InvalidateVisual();
    }

    /// <summary>Builds the content again when the context of the templates changed (<see cref="FlowView.NodesSource" /> set or removed).</summary>
    internal void RefreshContent()
    {
        if (Node != null && _templatesGetData != _flow.NodeTemplatesGetData) BuildContent(Node);
    }

    private void BuildContent(Node node)
    {
        _dataType = node.Data?.GetType();
        _templatesGetData = _flow.NodeTemplatesGetData;
        if (_flow.TryFindResource("wpflow-node-" + node.Type) is DataTemplate template)
        {
            // With NodesSource, the template sees the ViewModel ({Binding Title}); otherwise the Node ({Binding Data.Title}).
            _contentKind = _templatesGetData ? "data" : "template";
            ContentTemplate = template;
            Content = _templatesGetData ? node.Data : node;
            return;
        }

        if (FindDataTemplate(_dataType) is { } typed)
        {
            _contentKind = "data";
            ContentTemplate = typed;
            Content = node.Data;
            return;
        }

        _contentKind = "default";
        ContentTemplate = null;
        Content = node.Type switch
        {
            "group" => BuildGroup(node),
            EdgeSplitting.KnotType => new KnotNode(),
            _ => BuildDefault(node)
        };
        UpdateDefaultVisual(node);
    }

    /// <summary>
    ///     Implicit template (<c>DataType</c>, no key) of the data type or of one of its base classes, as WPF looks it up.
    ///     Not for strings and primitives: <c>Data</c> is also the text of a default node.
    /// </summary>
    private DataTemplate? FindDataTemplate(Type? type)
    {
        if (type == null || type == typeof(string) || type.IsPrimitive) return null;
        for (; type != null && type != typeof(object); type = type.BaseType)
            if (_flow.TryFindResource(new DataTemplateKey(type)) is DataTemplate template)
                return template;
        return null;
    }

    private UIElement BuildDefault(Node node)
    {
        // The handles are siblings of the border (not its children): otherwise the padding would shift them inward.
        var root = new Grid { Width = 150 };
        _defaultText = new TextBlock
        {
            Text = TextOf(node),
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12
        };
        _defaultBorder = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(0),
            Padding = new Thickness(10),
            Child = _defaultText
        };
        root.Children.Add(_defaultBorder);

        // As in React Flow: "input" = source only, "output" = target only, "default" = both.
        _defaultTarget = _defaultSource = null;
        if (node.Type != "input")
            root.Children.Add(_defaultTarget = new Handle { Type = HandleType.Target, Position = node.TargetPosition ?? Position.Top });
        if (node.Type != "output")
            root.Children.Add(_defaultSource = new Handle { Type = HandleType.Source, Position = node.SourcePosition ?? Position.Bottom });

        return root;
    }

    /// <summary>Group (<c>type: "group"</c>): translucent area with a thin border, without handles, that contains other nodes.</summary>
    private UIElement BuildGroup(Node node)
    {
        _defaultText = new TextBlock
        {
            Text = TextOf(node),
            FontSize = 11,
            Margin = new Thickness(8, 4, 8, 0),
            VerticalAlignment = VerticalAlignment.Top
        };
        _defaultBorder = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(0),
            MinWidth = 120,
            MinHeight = 80,
            Child = _defaultText
        };
        return _defaultBorder;
    }

    private double _rotation;
    private TextBlock? _defaultText;
    private object? _shownData; // what the text of the default node or group was made from
    private Handle? _defaultTarget, _defaultSource; // handles of the default node: their side follows Node.Target/SourcePosition

    private string TextOf(Node node)
    {
        _shownData = node.Data;
        return node.Data?.ToString() ?? (node.Type == "group" ? "" : node.Id);
    }

    private void UpdateDefaultVisual(Node node)
    {
        if (_defaultBorder == null) return;
        if (_defaultTarget != null) _defaultTarget.Position = node.TargetPosition ?? Position.Top;
        if (_defaultSource != null) _defaultSource.Position = node.SourcePosition ?? Position.Bottom;
        var group = node.Type == "group";
        // Brushes are assigned only when they change: not at each step of a drag.
        var background = _flow.ThemeBrush(group ? "Flow.GroupBackground" : "Flow.NodeBackground");
        if (!ReferenceEquals(_defaultBorder.Background, background)) _defaultBorder.Background = background;
        var border = _flow.ThemeBrush(node.Selected ? "Flow.NodeBorderSelected" : "Flow.NodeBorder");
        if (!ReferenceEquals(_defaultBorder.BorderBrush, border)) _defaultBorder.BorderBrush = border;
        if (_defaultText == null) return;
        if (!ReferenceEquals(_shownData, node.Data)) _defaultText.Text = TextOf(node); // not at each step of a drag
        var text = _flow.ThemeBrush("Flow.NodeText");
        if (!ReferenceEquals(_defaultText.Foreground, text)) _defaultText.Foreground = text;
    }

    internal void RequestSelect(bool additive)
    {
        if (Node != null) _flow.SelectNode(Node.Id, additive);
    }

    internal void RequestDeselect()
    {
        if (Node != null) _flow.ApplyNodeChanges([new NodeSelectChange(Node.Id, false)]);
    }

    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() =>
        new NodeHostAutomationPeer(this);

    /// <summary>Schedules (only once per layout pass) the measurement of the node and its handles.</summary>
    internal void RequestMeasure()
    {
        if (_measureQueued) return;
        _measureQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            _measureQueued = false;
            MeasureNow();
        });
    }

    private void MeasureNow()
    {
        if (Node == null || !IsLoaded || ActualWidth <= 0) return;

        var handles = new List<HandleInfo>();
        var elements = new List<Handle>();
        foreach (var h in FlowView.FindDescendants<Handle>(this))
            if (h.Measure(this) is { } info)
            {
                handles.Add(info);
                elements.Add(h);
            }
        Handles = handles;
        HandleElements = elements;
        _flow.OnNodeMeasured(this, ActualWidth, ActualHeight);
    }
}
