using System.Windows;
using System.Windows.Controls;
using Wpflow.Core;

namespace Wpflow.Wpf;

// Background (advanced settings) and portal layer (content positioned in flow coordinates).
public partial class FlowView
{
    /// <summary>Radius of a dot or half-length of a cross of the background; <c>null</c> = default value (<c>size</c>).</summary>
    public static readonly DependencyProperty BackgroundSizeProperty = DependencyProperty.Register(
        nameof(BackgroundSize), typeof(double?), typeof(FlowView),
        new PropertyMetadata(null, (d, _) => ((FlowView)d).ConfigureBackground()));

    /// <summary>Thickness of the lines and crosses of the background (<c>lineWidth</c>).</summary>
    public static readonly DependencyProperty BackgroundLineWidthProperty = DependencyProperty.Register(
        nameof(BackgroundLineWidth), typeof(double), typeof(FlowView),
        new PropertyMetadata(1.0, (d, _) => ((FlowView)d).ConfigureBackground()));

    /// <summary>Offset of the background, in flow units (<c>offset</c>).</summary>
    public static readonly DependencyProperty BackgroundOffsetProperty = DependencyProperty.Register(
        nameof(BackgroundOffset), typeof(double), typeof(FlowView),
        new PropertyMetadata(0.0, (d, _) => ((FlowView)d).ConfigureBackground()));

    /// <summary>Patterns layered over the main background (several <c>&lt;Background id="…"&gt;</c>).</summary>
    public static readonly DependencyProperty AdditionalBackgroundsProperty = DependencyProperty.Register(
        nameof(AdditionalBackgrounds), typeof(IReadOnlyList<BackgroundLayer>), typeof(FlowView),
        new PropertyMetadata(null, (d, _) => ((FlowView)d).ConfigureBackground()));

    public double? BackgroundSize
    {
        get => (double?)GetValue(BackgroundSizeProperty);
        set => SetValue(BackgroundSizeProperty, value);
    }

    public double BackgroundLineWidth
    {
        get => (double)GetValue(BackgroundLineWidthProperty);
        set => SetValue(BackgroundLineWidthProperty, value);
    }

    public double BackgroundOffset
    {
        get => (double)GetValue(BackgroundOffsetProperty);
        set => SetValue(BackgroundOffsetProperty, value);
    }

    public IReadOnlyList<BackgroundLayer>? AdditionalBackgrounds
    {
        get => (IReadOnlyList<BackgroundLayer>?)GetValue(AdditionalBackgroundsProperty);
        set => SetValue(AdditionalBackgroundsProperty, value);
    }

    private void ConfigureBackground()
    {
        if (_background == null) return;
        var themeDots = ThemeBrush("Flow.Dots");
        var layers = new List<(BackgroundLayer, System.Windows.Media.Brush)>
        {
            (new BackgroundLayer(BackgroundVariant, BackgroundGap, null, BackgroundSize, BackgroundLineWidth, BackgroundOffset),
                BackgroundColor ?? themeDots)
        };
        if (AdditionalBackgrounds is { } extra) layers.AddRange(extra.Select(l => (l, l.Color ?? themeDots)));
        _background.Configure(layers);
    }

    /// <summary>UI Automation text of the nodes without <see cref="Node.AriaLabel" /> (<c>ariaLabelConfig</c>); <c>null</c> = default name.</summary>
    public static readonly DependencyProperty NodeAriaLabelProviderProperty = DependencyProperty.Register(
        nameof(NodeAriaLabelProvider), typeof(Func<Node, string?>), typeof(FlowView),
        new PropertyMetadata(null, (d, _) => ((FlowView)d).OnNodesChanged()));

    public Func<Node, string?>? NodeAriaLabelProvider
    {
        get => (Func<Node, string?>?)GetValue(NodeAriaLabelProviderProperty);
        set => SetValue(NodeAriaLabelProviderProperty, value);
    }

    /// <summary>Text announced by screen readers (UI Automation notification); has no effect if there is none.</summary>
    internal void Announce(string text)
    {
        // The UI Automation notification does not exist in .NET Framework 4.7.2: no announcement on this target.
#if !NETFRAMEWORK
        System.Windows.Automation.Peers.UIElementAutomationPeer.FromElement(this)?.RaiseNotificationEvent(
            System.Windows.Automation.AutomationNotificationKind.Other,
            System.Windows.Automation.AutomationNotificationProcessing.MostRecent, text, "wpflow.selection");
#endif
    }

    #region Portail

    private Canvas? _portal;

    /// <summary>
    ///     Layer whose children follow the viewport, above the nodes (<c>ViewportPortal</c>): place an element with
    ///     <c>Canvas.Left</c> / <c>Canvas.Top</c> in flow coordinates, or use <see cref="AddToPortal" />.
    ///     <c>null</c> until the template is applied.
    /// </summary>
    public Canvas? PortalLayer => _portal;

    /// <summary>Places <paramref name="element" /> at the given flow coordinates; it moves and zooms with the graph.</summary>
    public void AddToPortal(UIElement element, double x, double y)
    {
        if (_portal == null) return;
        Canvas.SetLeft(element, x);
        Canvas.SetTop(element, y);
        if (!_portal.Children.Contains(element)) _portal.Children.Add(element);
    }

    public void RemoveFromPortal(UIElement element) => _portal?.Children.Remove(element);

    #endregion
}
