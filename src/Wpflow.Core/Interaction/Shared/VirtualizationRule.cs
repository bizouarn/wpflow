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
    public static Presence OfEdge(Rect source, Rect target, Rect show, Rect keep)
    {
        // The box of GraphUtils.IsEdgeVisible, made once for both zones: this runs for every edge of the graph.
        var box = Rect.Union(source, target);
        box = new Rect(box.X, box.Y, Math.Max(box.Width, 1), Math.Max(box.Height, 1));
        return box.Overlaps(show) ? Presence.Shown : box.Overlaps(keep) ? Presence.Kept : Presence.Absent;
    }

    /// <summary>
    ///     Is what is drawn no longer suitable? An element to display is missing, or a drawn element has left the keep zone.
    /// </summary>
    public static bool IsOutdated(bool drawn, Presence presence) => drawn ? presence == Presence.Absent : presence == Presence.Shown;

    /// <summary>
    ///     Screen pixels an edge of the view may travel before the elements are looked at again. Looking at them walks the
    ///     whole graph; skipping it is safe as long as this stays well below <see cref="Virtualization.ShowMargin" />.
    /// </summary>
    public const double RecheckDistance = 100;

    /// <summary>
    ///     Has the visible area moved enough, since <paramref name="checkedView" /> (when everything to display was drawn),
    ///     to look at the elements again? Until then, everything within <see cref="Virtualization.ShowMargin" /> −
    ///     <see cref="RecheckDistance" /> pixels of the view is still drawn. Areas are in flow coordinates; the larger of the
    ///     two zooms measures the distance, so that this also holds across a zoom.
    /// </summary>
    public static bool NeedsRecheck(Rect checkedView, double checkedZoom, Rect view, double zoom)
    {
        var travelled = Math.Max(
            Math.Max(Math.Abs(view.X - checkedView.X), Math.Abs(view.Right - checkedView.Right)),
            Math.Max(Math.Abs(view.Y - checkedView.Y), Math.Abs(view.Bottom - checkedView.Bottom)));
        return travelled * Math.Max(zoom, checkedZoom) >= RecheckDistance;
    }
}
