using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Wpflow.Core;

namespace Wpflow.Wpf;

public sealed class NodeToolbar : ContentControl
{
    public static readonly DependencyProperty ToolbarPositionProperty = DependencyProperty.Register(
        nameof(ToolbarPosition), typeof(Position), typeof(NodeToolbar),
        new PropertyMetadata(Position.Top, (d, _) => ((NodeToolbar)d).UpdatePlacement()));

    /// <summary>Distance between the node and the toolbar.</summary>
    public static readonly DependencyProperty OffsetProperty = DependencyProperty.Register(
        nameof(Offset), typeof(double), typeof(NodeToolbar),
        new PropertyMetadata(10.0, (d, _) => ((NodeToolbar)d).UpdatePlacement()));

    public static readonly DependencyProperty AlignProperty = DependencyProperty.Register(
        nameof(Align), typeof(ToolbarAlign), typeof(NodeToolbar),
        new PropertyMetadata(ToolbarAlign.Center, (d, _) => ((NodeToolbar)d).UpdatePlacement()));

    /// <summary>Forces the visibility (<c>isVisible</c>); <c>null</c> = visible when the node is selected.</summary>
    public static readonly DependencyProperty IsToolbarVisibleProperty = DependencyProperty.Register(
        nameof(IsToolbarVisible), typeof(bool?), typeof(NodeToolbar),
        new PropertyMetadata(null, (d, _) => ((NodeToolbar)d).UpdateVisibility()));

    static NodeToolbar()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(NodeToolbar), new FrameworkPropertyMetadata(typeof(NodeToolbar)));
    }

    public NodeToolbar()
    {
        Focusable = false;
        UpdateVisibility();
        SizeChanged += (_, _) => UpdatePlacement();
        UpdatePlacement();
    }

    public Position ToolbarPosition
    {
        get => (Position)GetValue(ToolbarPositionProperty);
        set => SetValue(ToolbarPositionProperty, value);
    }

    public double Offset
    {
        get => (double)GetValue(OffsetProperty);
        set => SetValue(OffsetProperty, value);
    }

    public ToolbarAlign Align
    {
        get => (ToolbarAlign)GetValue(AlignProperty);
        set => SetValue(AlignProperty, value);
    }

    public bool? IsToolbarVisible
    {
        get => (bool?)GetValue(IsToolbarVisibleProperty);
        set => SetValue(IsToolbarVisibleProperty, value);
    }

    // Visible when the node is selected, unless IsToolbarVisible forces it.
    private void UpdateVisibility()
    {
        if (IsToolbarVisible is { } forced)
        {
            BindingOperations.ClearBinding(this, VisibilityProperty);
            Visibility = forced ? Visibility.Visible : Visibility.Collapsed;
            return;
        }

        SetBinding(VisibilityProperty, new Binding
        {
            Path = new PropertyPath(NodeHost.IsSelectedProperty),
            RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(NodeHost), 1),
            Converter = new BooleanToVisibilityConverter()
        });
    }

    private void UpdatePlacement() => ToolbarPlacement.Apply(this, ToolbarPosition, Align, Offset);
}

/// <summary>Places a toolbar (<see cref="NodeToolbar" />, <see cref="EdgeToolbar" />) outside its anchor, on one side, at a distance.</summary>
internal static class ToolbarPlacement
{
    public static void Apply(FrameworkElement toolbar, Position side, ToolbarAlign align, double gap)
    {
        var (w, h) = (toolbar.ActualWidth + gap, toolbar.ActualHeight + gap);
        var across = align switch { ToolbarAlign.Start => 0, ToolbarAlign.End => 2, _ => 1 }; // start, center, end
        (toolbar.HorizontalAlignment, toolbar.VerticalAlignment, toolbar.RenderTransform) = side switch
        {
            Position.Top => ((HorizontalAlignment)across, VerticalAlignment.Top, (Transform)new TranslateTransform(0, -h)),
            Position.Bottom => ((HorizontalAlignment)across, VerticalAlignment.Bottom, new TranslateTransform(0, h)),
            Position.Left => (HorizontalAlignment.Left, (VerticalAlignment)across, new TranslateTransform(-w, 0)),
            _ => (HorizontalAlignment.Right, (VerticalAlignment)across, new TranslateTransform(w, 0))
        };
    }
}

/// <summary>Anchors its content to a corner or an edge of the surface (equivalent of <c>&lt;Panel position="…"&gt;</c>), in the overlay of a <see cref="FlowView" />.</summary>
public sealed class FlowPanel : ContentControl
{
    public static readonly DependencyProperty PanelPositionProperty = DependencyProperty.Register(
        nameof(PanelPosition), typeof(PanelPosition), typeof(FlowPanel),
        new PropertyMetadata(PanelPosition.TopLeft, (d, _) => ((FlowPanel)d).Apply()));

    public FlowPanel()
    {
        Margin = new Thickness(15);
        Focusable = false;
        Apply();
    }

    public PanelPosition PanelPosition
    {
        get => (PanelPosition)GetValue(PanelPositionProperty);
        set => SetValue(PanelPositionProperty, value);
    }

    private void Apply()
    {
        (HorizontalAlignment, VerticalAlignment) = PanelPosition switch
        {
            PanelPosition.TopLeft => (HorizontalAlignment.Left, VerticalAlignment.Top),
            PanelPosition.TopCenter => (HorizontalAlignment.Center, VerticalAlignment.Top),
            PanelPosition.TopRight => (HorizontalAlignment.Right, VerticalAlignment.Top),
            PanelPosition.CenterLeft => (HorizontalAlignment.Left, VerticalAlignment.Center),
            PanelPosition.CenterRight => (HorizontalAlignment.Right, VerticalAlignment.Center),
            PanelPosition.BottomLeft => (HorizontalAlignment.Left, VerticalAlignment.Bottom),
            PanelPosition.BottomCenter => (HorizontalAlignment.Center, VerticalAlignment.Bottom),
            _ => (HorizontalAlignment.Right, VerticalAlignment.Bottom)
        };
    }
}
