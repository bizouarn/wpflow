using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Wpflow.Core;

namespace Wpflow.Wpf;

/// <summary>
///     Custom resize handle (<c>NodeResizeControl</c>): a single <see cref="Thumb" /> that you place
///     and style as you like (<c>Template</c>, <c>Content</c>) in the node template, with the
///     <see cref="Direction" /> it drives. Same logic as <see cref="NodeResizer" /> (min/max sizes, ratio, history).
/// </summary>
public sealed class NodeResizeControl : Thumb
{
    public static readonly DependencyProperty DirectionProperty = DependencyProperty.Register(
        nameof(Direction), typeof(ResizeDirection), typeof(NodeResizeControl), new PropertyMetadata(ResizeDirection.BottomRight));

    // The limits of the size: those of NodeResizer, with the same defaults.
    public static readonly DependencyProperty NodeMinWidthProperty = NodeResizer.NodeMinWidthProperty.AddOwner(typeof(NodeResizeControl));
    public static readonly DependencyProperty NodeMinHeightProperty = NodeResizer.NodeMinHeightProperty.AddOwner(typeof(NodeResizeControl));
    public static readonly DependencyProperty NodeMaxWidthProperty = NodeResizer.NodeMaxWidthProperty.AddOwner(typeof(NodeResizeControl));
    public static readonly DependencyProperty NodeMaxHeightProperty = NodeResizer.NodeMaxHeightProperty.AddOwner(typeof(NodeResizeControl));
    public static readonly DependencyProperty KeepAspectRatioProperty = NodeResizer.KeepAspectRatioProperty.AddOwner(typeof(NodeResizeControl));

    /// <summary>Can refuse a proposed size (<c>shouldResize</c>).</summary>
    public static readonly DependencyProperty ShouldResizeProperty = NodeResizer.ShouldResizeProperty.AddOwner(typeof(NodeResizeControl));

    public NodeResizeControl()
    {
        Width = Height = 12;
        Focusable = false;
        Cursor = Cursors.SizeNWSE;
        var gesture = new ResizeGesture(this);
        DragStarted += (_, _) =>
        {
            if (gesture.Start(Direction) is { } args) ResizeStarted?.Invoke(this, args);
        };
        DragDelta += (_, _) =>
        {
            if (gesture.Move(Direction, NodeMinWidth, NodeMinHeight, NodeMaxWidth, NodeMaxHeight, KeepAspectRatio, ShouldResize) is { } args)
                Resizing?.Invoke(this, args);
        };
        DragCompleted += (_, _) =>
        {
            if (gesture.End(Direction) is { } args) ResizeEnded?.Invoke(this, args);
        };
    }

    public ResizeDirection Direction
    {
        get => (ResizeDirection)GetValue(DirectionProperty);
        set => SetValue(DirectionProperty, value);
    }

    public double NodeMinWidth
    {
        get => (double)GetValue(NodeMinWidthProperty);
        set => SetValue(NodeMinWidthProperty, value);
    }

    public double NodeMinHeight
    {
        get => (double)GetValue(NodeMinHeightProperty);
        set => SetValue(NodeMinHeightProperty, value);
    }

    public double NodeMaxWidth
    {
        get => (double)GetValue(NodeMaxWidthProperty);
        set => SetValue(NodeMaxWidthProperty, value);
    }

    public double NodeMaxHeight
    {
        get => (double)GetValue(NodeMaxHeightProperty);
        set => SetValue(NodeMaxHeightProperty, value);
    }

    public bool KeepAspectRatio
    {
        get => (bool)GetValue(KeepAspectRatioProperty);
        set => SetValue(KeepAspectRatioProperty, value);
    }

    public Func<ResizeDirection, Core.Rect, bool>? ShouldResize
    {
        get => (Func<ResizeDirection, Core.Rect, bool>?)GetValue(ShouldResizeProperty);
        set => SetValue(ShouldResizeProperty, value);
    }

    public event EventHandler<NodeResizeEventArgs>? ResizeStarted;
    public event EventHandler<NodeResizeEventArgs>? Resizing;
    public event EventHandler<NodeResizeEventArgs>? ResizeEnded;
}
