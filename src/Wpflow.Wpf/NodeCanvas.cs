using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Wpflow.Wpf;

/// <summary>
///     The canvas of the nodes (<c>PART_Nodes</c>). A <see cref="Canvas" /> places every child again whenever one of them
///     moves: with 2000 nodes, a drag step that moves one node placed 2000. This one places all of them only after a measure
///     (a child was added, removed, resized, shown or hidden) or when its own size changes; otherwise only the children that
///     <see cref="NodeHost" /> reported as moved (<see cref="ChildMoved" />). A child whose own arrangement is invalid and that
///     is not placed here is placed again by the layout system at its previous place, which has not changed.
/// </summary>
internal sealed class NodeCanvas : Canvas
{
    private readonly List<UIElement> _moved = [];
    private bool _arrangeAll = true;
    private Size _arrangedSize;

    /// <summary>Called after <see cref="Canvas.LeftProperty" /> or <see cref="Canvas.TopProperty" /> of a child changed.</summary>
    internal void ChildMoved(UIElement child)
    {
        if (_arrangeAll) return;
        if (_moved.Count < InternalChildren.Count) _moved.Add(child);
        else
        {
            // No arrangement for a long time (the view is hidden): the list would only grow; all are placed next time.
            _moved.Clear();
            _arrangeAll = true;
        }
    }

    protected override Size MeasureOverride(Size constraint)
    {
        _arrangeAll = true; // the desired size of children may have changed: they are all placed again
        return base.MeasureOverride(constraint);
    }

    protected override void OnVisualChildrenChanged(DependencyObject visualAdded, DependencyObject visualRemoved)
    {
        _arrangeAll = true;
        base.OnVisualChildrenChanged(visualAdded, visualRemoved);
    }

    protected override Size ArrangeOverride(Size arrangeSize)
    {
        if (_arrangeAll || arrangeSize != _arrangedSize)
        {
            _moved.Clear();
            _arrangeAll = false;
            _arrangedSize = arrangeSize;
            return base.ArrangeOverride(arrangeSize);
        }

        for (var i = 0; i < _moved.Count; i++)
            if (ReferenceEquals(VisualTreeHelper.GetParent(_moved[i]), this)) // not removed since
                Place(_moved[i], arrangeSize);
        _moved.Clear();
        return arrangeSize;
    }

    // As Canvas.ArrangeOverride does for each child.
    private static void Place(UIElement child, Size arrangeSize)
    {
        double x = 0, y = 0;
        var left = GetLeft(child);
        if (!double.IsNaN(left))
        {
            x = left;
        }
        else
        {
            var right = GetRight(child);
            if (!double.IsNaN(right)) x = arrangeSize.Width - child.DesiredSize.Width - right;
        }

        var top = GetTop(child);
        if (!double.IsNaN(top))
        {
            y = top;
        }
        else
        {
            var bottom = GetBottom(child);
            if (!double.IsNaN(bottom)) y = arrangeSize.Height - child.DesiredSize.Height - bottom;
        }

        child.Arrange(new Rect(new Point(x, y), child.DesiredSize));
    }
}
