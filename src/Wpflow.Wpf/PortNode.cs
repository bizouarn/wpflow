using System.Collections;
using System.Windows;
using System.Windows.Controls;

namespace Wpflow.Wpf;

/// <summary>
///     A ready-made node with ports, to place in a node template: a header, then one row per port, the inputs on the left and
///     the outputs on the right, each with its <see cref="Handle" /> (<see cref="Handle.Port" /> = the port). An edge ViewModel
///     that holds two ports then ends on these handles:
///     <code>&lt;flow:PortNode Header="{Binding Title}" Inputs="{Binding Inputs}" Outputs="{Binding Outputs}" /&gt;</code>
/// </summary>
/// <remarks>
///     A port shows its label with <see cref="PortTemplate" />, else the implicit <c>DataTemplate</c> of its type, else its text.
///     Colors come from the theme (<c>Flow.NodeBackground</c>, <c>Flow.NodeBorder</c>, <c>Flow.NodeText</c>).
/// </remarks>
public class PortNode : Control
{
    public static readonly DependencyProperty HeaderProperty = DependencyProperty.Register(
        nameof(Header), typeof(object), typeof(PortNode), new PropertyMetadata(null));

    public static readonly DependencyProperty HeaderTemplateProperty = DependencyProperty.Register(
        nameof(HeaderTemplate), typeof(DataTemplate), typeof(PortNode), new PropertyMetadata(null));

    public static readonly DependencyProperty InputsProperty = DependencyProperty.Register(
        nameof(Inputs), typeof(IEnumerable), typeof(PortNode), new PropertyMetadata(null));

    public static readonly DependencyProperty OutputsProperty = DependencyProperty.Register(
        nameof(Outputs), typeof(IEnumerable), typeof(PortNode), new PropertyMetadata(null));

    public static readonly DependencyProperty PortTemplateProperty = DependencyProperty.Register(
        nameof(PortTemplate), typeof(DataTemplate), typeof(PortNode), new PropertyMetadata(null));

    static PortNode()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(PortNode), new FrameworkPropertyMetadata(typeof(PortNode)));
    }

    /// <summary>Content of the header (a title, any content); no header when <c>null</c>.</summary>
    public object? Header
    {
        get => GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    public DataTemplate? HeaderTemplate
    {
        get => (DataTemplate?)GetValue(HeaderTemplateProperty);
        set => SetValue(HeaderTemplateProperty, value);
    }

    /// <summary>The input ports: one target handle each, on the left.</summary>
    public IEnumerable? Inputs
    {
        get => (IEnumerable?)GetValue(InputsProperty);
        set => SetValue(InputsProperty, value);
    }

    /// <summary>The output ports: one source handle each, on the right.</summary>
    public IEnumerable? Outputs
    {
        get => (IEnumerable?)GetValue(OutputsProperty);
        set => SetValue(OutputsProperty, value);
    }

    /// <summary>The label of a port (its <c>DataContext</c> is the port).</summary>
    public DataTemplate? PortTemplate
    {
        get => (DataTemplate?)GetValue(PortTemplateProperty);
        set => SetValue(PortTemplateProperty, value);
    }
}
