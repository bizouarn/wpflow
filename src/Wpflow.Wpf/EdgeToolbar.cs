using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Wpflow.Core;

namespace Wpflow.Wpf;

/// <summary>
///     Toolbar attached to an edge (equivalent of <c>&lt;EdgeToolbar&gt;</c>): visible when the edge is selected,
///     centered on its label point. To place in a label template (<c>EdgeLabelTemplate</c>,
///     <c>wpflow-edge-label-{type}</c>) or of an edge (<c>wpflow-edge-template-{type}</c>): the <c>DataContext</c> is the
///     <see cref="Edge" /> (or an <see cref="EdgeRenderContext" />).
/// </summary>
public sealed class EdgeToolbar : ContentControl
{
    /// <summary>Forces the visibility; <c>null</c> = visible when the edge is selected.</summary>
    public static readonly DependencyProperty IsToolbarVisibleProperty = DependencyProperty.Register(
        nameof(IsToolbarVisible), typeof(bool?), typeof(EdgeToolbar),
        new PropertyMetadata(null, (d, _) => ((EdgeToolbar)d).UpdateVisibility()));

    public static readonly DependencyProperty ToolbarPositionProperty = DependencyProperty.Register(
        nameof(ToolbarPosition), typeof(Position), typeof(EdgeToolbar),
        new PropertyMetadata(Position.Top, (d, _) => ((EdgeToolbar)d).UpdatePlacement()));

    /// <summary>Distance between the label point and the toolbar.</summary>
    public static readonly DependencyProperty OffsetProperty = DependencyProperty.Register(
        nameof(Offset), typeof(double), typeof(EdgeToolbar),
        new PropertyMetadata(10.0, (d, _) => ((EdgeToolbar)d).UpdatePlacement()));

    static EdgeToolbar()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(EdgeToolbar), new FrameworkPropertyMetadata(typeof(EdgeToolbar)));
    }

    public EdgeToolbar()
    {
        Focusable = false;
        Panel.SetZIndex(this, 10);
        DataContextChanged += (_, _) => UpdateVisibility();
        SizeChanged += (_, _) => UpdatePlacement();
        UpdateVisibility();
        UpdatePlacement();
    }

    public bool? IsToolbarVisible
    {
        get => (bool?)GetValue(IsToolbarVisibleProperty);
        set => SetValue(IsToolbarVisibleProperty, value);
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

    private void UpdateVisibility()
    {
        var selected = DataContext switch
        {
            Edge e => e.Selected,
            EdgeRenderContext c => c.IsSelected,
            _ => false
        };
        Visibility = IsToolbarVisible ?? selected ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdatePlacement()
    {
        var gap = Offset;
        (HorizontalAlignment, VerticalAlignment, RenderTransform) = ToolbarPosition switch
        {
            Position.Top => (HorizontalAlignment.Center, VerticalAlignment.Top, (Transform)new TranslateTransform(0, -(ActualHeight + gap))),
            Position.Bottom => (HorizontalAlignment.Center, VerticalAlignment.Bottom, new TranslateTransform(0, ActualHeight + gap)),
            Position.Left => (HorizontalAlignment.Left, VerticalAlignment.Center, new TranslateTransform(-(ActualWidth + gap), 0)),
            _ => (HorizontalAlignment.Right, VerticalAlignment.Center, new TranslateTransform(ActualWidth + gap, 0))
        };
    }
}
