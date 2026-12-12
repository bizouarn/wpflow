using System.Windows;
using System.Windows.Controls;
using Wpflow.Core;

namespace Wpflow.Wpf;

/// <summary>
///     A ready-made grouping node, to place in a node template: a header above a translucent area that holds other nodes, as the
///     <c>GroupingNode</c> of Nodify. The nodes that lie entirely inside it follow when it is dragged (or moved with the arrow keys),
///     without being its children: drop a node in it to put it in, drag it out to take it out. It stays behind the nodes of its
///     level, even selected, and it can be resized when selected:
///     <code>&lt;flow:GroupNode Header="{Binding Title}" /&gt;</code>
/// </summary>
/// <remarks>
///     Give the node a size (<see cref="Node.FixedWidth" /> / <see cref="Node.FixedHeight" />, or <c>WidthPath</c> / <c>HeightPath</c>
///     with a ViewModel): its content stretches to it. <see cref="MovesContent" /> = <c>false</c> moves the group alone. Colors come
///     from the theme (<c>Flow.GroupBackground</c>, <c>Flow.NodeBorder</c>, <c>Flow.NodeText</c>).
/// </remarks>
public class GroupNode : ContentControl
{
    public static readonly DependencyProperty HeaderProperty = DependencyProperty.Register(
        nameof(Header), typeof(object), typeof(GroupNode), new PropertyMetadata(null));

    public static readonly DependencyProperty HeaderTemplateProperty = DependencyProperty.Register(
        nameof(HeaderTemplate), typeof(DataTemplate), typeof(GroupNode), new PropertyMetadata(null));

    public static readonly DependencyProperty MovesContentProperty = DependencyProperty.Register(
        nameof(MovesContent), typeof(bool), typeof(GroupNode), new PropertyMetadata(true));

    public static readonly DependencyProperty CanResizeProperty = DependencyProperty.Register(
        nameof(CanResize), typeof(bool), typeof(GroupNode), new PropertyMetadata(true));

    static GroupNode()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(GroupNode), new FrameworkPropertyMetadata(typeof(GroupNode)));
    }

    public GroupNode()
    {
        Loaded += (_, _) => Attach(true);
        Unloaded += (_, _) => Attach(false);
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

    /// <summary>The nodes entirely inside the group follow it when it moves (default <c>true</c>); <c>false</c> moves it alone.</summary>
    public bool MovesContent
    {
        get => (bool)GetValue(MovesContentProperty);
        set => SetValue(MovesContentProperty, value);
    }

    /// <summary>Shows resize handles when the group is selected (default <c>true</c>).</summary>
    public bool CanResize
    {
        get => (bool)GetValue(CanResizeProperty);
        set => SetValue(CanResizeProperty, value);
    }

    private NodeHost? _host;

    private void Attach(bool attached)
    {
        var host = attached ? FlowView.FindAncestor<NodeHost>(this) : _host;
        if (host == null) return;
        _host = attached ? host : null;
        host.SetGrouping(attached ? this : null);
    }
}
