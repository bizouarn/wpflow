using System.Windows;
using System.Windows.Controls;
using Wpflow.Core;

namespace Wpflow.Wpf;

/// <summary>
///     A reroute point, the <c>KnotNode</c> of Nodify: a small dot through which an edge passes, to bend it where the user wants. Nodes of
///     type <c>knot</c> (<see cref="EdgeSplitting.KnotType" />) are drawn with it; <see cref="FlowView.SplitEdge" /> (or a double-click on an
///     edge, with <see cref="FlowGestureMap.SplitEdge" /> of <see cref="FlowView.Gestures" />) puts one on an edge.
/// </summary>
/// <remarks>
///     Its two handles, a target and a source, are at its center and do not take the mouse: dragging the dot moves it, and a wire
///     dropped on it ends there. Give the node <c>Origin = (0.5, 0.5)</c> so that its position is its center. Colors come from the theme
///     (<c>Flow.Edge</c>, <c>Flow.NodeBorderSelected</c>).
/// </remarks>
public class KnotNode : Control
{
    static KnotNode()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(KnotNode), new FrameworkPropertyMetadata(typeof(KnotNode)));
    }
}
