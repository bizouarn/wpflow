using System.Windows;
using System.Windows.Controls;
using Wpflow.Core;

namespace Wpflow.Wpf;

/// <summary>
///     Toolbar for a multiple selection (example "Multi Select toolbar"): appears above the rectangle that
///     encloses the selected nodes as soon as <see cref="MinSelected" /> nodes are selected. To place in the content (overlay)
///     of a <see cref="FlowView" />, or elsewhere with <c>Flow="{Binding ElementName=Flow}"</c>.
/// </summary>
public sealed class SelectionToolbar : ContentControl
{
    private FlowView? _flow;

    public static readonly DependencyProperty FlowProperty = DependencyProperty.Register(
        nameof(Flow), typeof(FlowView), typeof(SelectionToolbar), new PropertyMetadata(null, (d, _) => ((SelectionToolbar)d).Attach()));

    /// <summary>Minimum number of selected nodes to display the toolbar.</summary>
    public static readonly DependencyProperty MinSelectedProperty = DependencyProperty.Register(
        nameof(MinSelected), typeof(int), typeof(SelectionToolbar), new PropertyMetadata(2, (d, _) => ((SelectionToolbar)d).Update()));

    /// <summary>Distance between the top of the selection and the toolbar.</summary>
    public static readonly DependencyProperty OffsetProperty = DependencyProperty.Register(
        nameof(Offset), typeof(double), typeof(SelectionToolbar), new PropertyMetadata(10.0, (d, _) => ((SelectionToolbar)d).Update()));

    /// <summary>Nodes concerned (<c>nodeId</c> as an array); <c>null</c> = the selected nodes. With a list, the toolbar is shown as soon as one of them is selected.</summary>
    public static readonly DependencyProperty NodeIdsProperty = DependencyProperty.Register(
        nameof(NodeIds), typeof(IEnumerable<string>), typeof(SelectionToolbar), new PropertyMetadata(null, (d, _) => ((SelectionToolbar)d).Update()));

    /// <summary>Forces the visibility; <c>null</c> = automatic.</summary>
    public static readonly DependencyProperty IsToolbarVisibleProperty = DependencyProperty.Register(
        nameof(IsToolbarVisible), typeof(bool?), typeof(SelectionToolbar), new PropertyMetadata(null, (d, _) => ((SelectionToolbar)d).Update()));

    static SelectionToolbar()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(SelectionToolbar), new FrameworkPropertyMetadata(typeof(SelectionToolbar)));
    }

    public SelectionToolbar()
    {
        Focusable = false;
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Top;
        Visibility = Visibility.Collapsed;
        Loaded += (_, _) => Attach();
        Unloaded += (_, _) => Detach();
        SizeChanged += (_, _) => Update();
    }

    public FlowView? Flow
    {
        get => (FlowView?)GetValue(FlowProperty);
        set => SetValue(FlowProperty, value);
    }

    public IEnumerable<string>? NodeIds
    {
        get => (IEnumerable<string>?)GetValue(NodeIdsProperty);
        set => SetValue(NodeIdsProperty, value);
    }

    public bool? IsToolbarVisible
    {
        get => (bool?)GetValue(IsToolbarVisibleProperty);
        set => SetValue(IsToolbarVisibleProperty, value);
    }

    public int MinSelected
    {
        get => (int)GetValue(MinSelectedProperty);
        set => SetValue(MinSelectedProperty, value);
    }

    public double Offset
    {
        get => (double)GetValue(OffsetProperty);
        set => SetValue(OffsetProperty, value);
    }

    private void Attach()
    {
        Detach();
        _flow = Flow ?? (IsLoaded ? FlowView.FindAncestor<FlowView>(this) : null);
        if (_flow != null) _flow.StateChanged += OnFlowChanged;
        Update();
    }

    private void Detach()
    {
        if (_flow != null) _flow.StateChanged -= OnFlowChanged;
        _flow = null;
    }

    private void OnFlowChanged(object? sender, EventArgs e) => Update();

    private void Update()
    {
        if (_flow == null) return;
        var ids = NodeIds?.ToHashSet();
        var nodes = (ids == null ? _flow.AbsoluteNodes.Where(n => n.Selected) : _flow.AbsoluteNodes.Where(n => ids.Contains(n.Id))).ToList();
        var show = IsToolbarVisible ?? (ids == null ? nodes.Count >= MinSelected : nodes.Any(n => n.Selected));
        if (!show || GraphUtils.GetNodesBounds(nodes) is not { } bounds)
        {
            Visibility = Visibility.Collapsed;
            return;
        }

        var topCenter = ViewportMath.FlowToScreen(_flow.Viewport, new XYPosition(bounds.X + bounds.Width / 2, bounds.Y));
        Margin = new Thickness(topCenter.X - ActualWidth / 2, Math.Max(0, topCenter.Y - ActualHeight - Offset), 0, 0);
        Visibility = Visibility.Visible;
    }
}
