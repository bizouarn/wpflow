namespace Wpflow.Core;

/// <summary>Automatic viewport scrolling when the pointer gets close to an edge during a gesture.</summary>
public static class AutoPan
{
    /// <summary>Distance from the edge (pixels) from which the view scrolls.</summary>
    public const double Edge = 40;

    /// <summary>Scroll amount (in pixels, sign of the <b>content</b> movement) for a given pointer position.</summary>
    public static (double X, double Y) Delta(double x, double y, double width, double height, double speed)
    {
        return (Axis(x, width), Axis(y, height));

        double Axis(double p, double size)
        {
            if (p < Edge) return speed * Math.Min(1, (Edge - Math.Max(p, 0)) / Edge);
            if (p > size - Edge) return -speed * Math.Min(1, (Edge - Math.Max(size - p, 0)) / Edge);
            return 0;
        }
    }
}

public enum WheelKind
{
    None,
    Zoom,
    Pan
}

/// <summary>What a wheel notch does: zoom (factor), scroll (pixels) or nothing; <see cref="Handled" /> = the page does not scroll.</summary>
public readonly record struct WheelResult(WheelKind Kind, double ZoomFactor, double PanX, double PanY, bool Handled);

/// <summary>Interpretation of the wheel (<c>zoomOnScroll</c>, <c>panOnScroll</c>, zoom activation key).</summary>
public static class WheelInput
{
    /// <summary>
    ///     <paramref name="deltaY" /> and <paramref name="deltaX" /> are positive when the wheel scrolls down / right
    ///     (browser convention; in WPF, pass <c>-e.Delta</c>). <paramref name="pinch" />: pinch gesture of the touchpad
    ///     (Ctrl + wheel in a browser), more sensitive.
    /// </summary>
    public static WheelResult Resolve(double deltaX, double deltaY, bool zoomKeyHeld, bool shift, bool zoomOnScroll, bool panOnScroll,
        double panOnScrollSpeed, PanOnScrollMode panMode, bool preventScrolling, bool pinch = false)
    {
        if (panOnScroll && !zoomKeyHeld)
        {
            var stepY = -deltaY * panOnScrollSpeed;
            var stepX = -deltaX * panOnScrollSpeed;
            // Shift + wheel: horizontal scrolling, as in most applications.
            var horizontal = panMode == PanOnScrollMode.Horizontal || (panMode == PanOnScrollMode.Free && shift);
            var (dx, dy) = horizontal ? (stepY != 0 ? stepY : stepX, 0.0) : (stepX, stepY);
            if (panMode == PanOnScrollMode.Vertical) dx = 0;
            return new WheelResult(WheelKind.Pan, 1, dx, dy, preventScrolling);
        }

        if (zoomOnScroll || zoomKeyHeld)
            return new WheelResult(WheelKind.Zoom, ViewportMath.WheelZoomFactor(deltaY, pinch), 0, 0, preventScrolling);
        return new WheelResult(WheelKind.None, 1, 0, 0, false);
    }
}

/// <summary>Fitting (<c>fitView</c>): computes the viewport for a set of measured nodes.</summary>
public static class ViewFitting
{
    /// <summary>The viewport that fits the requested nodes, or <c>null</c> if the area is empty or no node is measured.</summary>
    public static Viewport? Compute(IEnumerable<Node> nodes, double width, double height, double minZoom, double maxZoom,
        double defaultPadding, FitViewOptions? options = null)
    {
        if (width <= 0 || height <= 0) return null;
        var ids = options?.NodeIds?.ToHashSet();
        var picked = nodes.Where(n => (options?.IncludeHiddenNodes == true || !n.Hidden) && n.Rect != null && (ids == null || ids.Contains(n.Id)));
        if (GraphUtils.GetNodesBounds(picked) is not { } bounds) return null;
        return ViewportMath.GetViewportForBounds(bounds, width, height, options?.MinZoom ?? minZoom, options?.MaxZoom ?? maxZoom,
            options?.Padding ?? defaultPadding);
    }
}

/// <summary>Virtualization: creation zones of the elements around the view.</summary>
public static class Virtualization
{
    /// <summary>Shown: the view + 300 px (we measure a little before entry).</summary>
    public const double ShowMargin = 300;

    /// <summary>Kept: + 900 px, so as not to recreate a node on every back-and-forth of the pan.</summary>
    public const double KeepMargin = 900;

    public static (Rect Show, Rect Keep) Zones(Rect view, double zoom) => (Inflate(view, ShowMargin / zoom), Inflate(view, KeepMargin / zoom));

    public static Rect Inflate(Rect r, double m) => new(r.X - m, r.Y - m, r.Width + 2 * m, r.Height + 2 * m);

    /// <summary>Assumed size of a node never measured, to decide whether it must be created.</summary>
    public static Rect AssumedRect(Node n, XYPosition? position = null) =>
        new((position ?? n.Position).X, (position ?? n.Position).Y, n.Width ?? n.InitialWidth ?? 200, n.Height ?? n.InitialHeight ?? 100);

    /// <summary>The node with its announced initial size (<c>initialWidth</c>/<c>initialHeight</c>) as long as it is not measured.</summary>
    public static Node WithInitialSize(Node n) =>
        n.Rect == null && n.InitialWidth is { } w && n.InitialHeight is { } h ? n with { Width = w, Height = h } : n;
}

/// <summary>Minimap framing: the displayed flow area, at the minimap's ratio, with a margin.</summary>
public static class MiniMapMath
{
    public readonly record struct Layout(double X, double Y, double Width, double Height, double Padding, double Scale);

    /// <summary>Same logic as xyflow: the content (nodes ∪ visible area) is centered and framed, keeping the minimap's ratio.</summary>
    public static Layout Compute(Rect? nodesBounds, Rect visible, double width, double height)
    {
        var bounds = nodesBounds is { } nb ? Rect.Union(nb, visible) : visible;
        var viewScale = Math.Max(bounds.Width / width, bounds.Height / height);
        var viewW = viewScale * width;
        var viewH = viewScale * height;
        var padding = 5 * viewScale;
        var vbX = bounds.X - (viewW - bounds.Width) / 2 - padding;
        var vbY = bounds.Y - (viewH - bounds.Height) / 2 - padding;
        return new Layout(vbX, vbY, viewW + 2 * padding, viewH + 2 * padding, padding, width / (viewW + 2 * padding));
    }
}
