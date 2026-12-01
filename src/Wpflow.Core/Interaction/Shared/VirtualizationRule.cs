// Compiled into Wpflow.Core and, through a link, into both views (see ViewLogic.cs).

namespace Wpflow.Core;

/// <summary>
///     Virtualization: "should this element be displayed?". The zones come from <see cref="Virtualization.Zones" />: an
///     element appears when entering the display zone and is only removed when leaving the wider keep zone,
///     so that it is not recreated on every back-and-forth. Each view decides what it does with an element that is only kept (WPF
///     hides it; Blazor only removes it at the next rebuild).
/// </summary>
internal static class VirtualizationRule
{
    internal enum Presence
    {
        Absent, // nothing to create, and what exists may be removed
        Kept,   // not to be created; what exists is kept
        Shown
    }

    public static Presence Of(Rect element, Rect show, Rect keep) =>
        element.Overlaps(show) ? Presence.Shown : element.Overlaps(keep) ? Presence.Kept : Presence.Absent;

    /// <summary>A selected node is always displayed.</summary>
    public static Presence OfNode(bool selected, Rect node, Rect show, Rect keep) =>
        selected ? Presence.Shown : Of(node, show, keep);

    /// <summary>An edge follows the rectangle that encloses its two nodes.</summary>
    public static Presence OfEdge(Rect source, Rect target, Rect show, Rect keep) =>
        GraphUtils.IsEdgeVisible(source, target, show) ? Presence.Shown
        : GraphUtils.IsEdgeVisible(source, target, keep) ? Presence.Kept
        : Presence.Absent;

    /// <summary>
    ///     Is what is drawn no longer suitable? An element to display is missing, or a drawn element has left the keep zone.
    /// </summary>
    public static bool IsOutdated(bool drawn, Presence presence) => drawn ? presence == Presence.Absent : presence == Presence.Shown;
}
