namespace Wpflow.Core;

/// <summary>Viewport computations (pan / zoom / fit), ported from <c>@xyflow/system</c>.</summary>
public static class ViewportMath
{
    /// <summary>Factor of a click on "zoom in" ("zoom out" divides by the same value).</summary>
    public const double ZoomStep = 1.2;

    public const double DefaultMinZoom = 0.5;
    public const double DefaultMaxZoom = 2;

    public static XYPosition ScreenToFlow(Viewport v, XYPosition screen, bool snapToGrid = false, double gridX = 15, double gridY = 15)
    {
        var p = new XYPosition((screen.X - v.X) / v.Zoom, (screen.Y - v.Y) / v.Zoom);
        return snapToGrid ? SnapPosition(p, gridX, gridY) : p;
    }

    public static XYPosition FlowToScreen(Viewport v, XYPosition flow) =>
        new(flow.X * v.Zoom + v.X, flow.Y * v.Zoom + v.Y);

    public static XYPosition SnapPosition(XYPosition p, double gridX, double gridY) =>
        new(gridX * Math.Round(p.X / gridX, MidpointRounding.AwayFromZero),
            gridY * Math.Round(p.Y / gridY, MidpointRounding.AwayFromZero));

    public static double Clamp(double value, double min, double max) => Math.Max(min, Math.Min(max, value));

    public static Viewport PanBy(Viewport v, double dx, double dy) => v with { X = v.X + dx, Y = v.Y + dy };

    /// <summary>Changes the zoom keeping the screen point <paramref name="screenPoint" /> fixed (zoom towards the cursor).</summary>
    public static Viewport ZoomAt(Viewport v, XYPosition screenPoint, double newZoom,
        double minZoom = DefaultMinZoom, double maxZoom = DefaultMaxZoom)
    {
        var zoom = Clamp(newZoom, minZoom, maxZoom);
        var ratio = zoom / v.Zoom;
        return new Viewport(
            screenPoint.X - (screenPoint.X - v.X) * ratio,
            screenPoint.Y - (screenPoint.Y - v.Y) * ratio,
            zoom);
    }

    /// <summary>
    ///     Zoom factor for one wheel notch (d3-zoom behavior used by xyflow:
    ///     <c>2^(-deltaY * 0.002)</c>, ×10 if Ctrl/pinch).
    /// </summary>
    public static double WheelZoomFactor(double deltaY, bool ctrlKey = false) =>
        Math.Pow(2, -deltaY * 0.002 * (ctrlKey ? 10 : 1));

    /// <summary>Viewport that fits <paramref name="bounds" /> into an area of <paramref name="width" />×<paramref name="height" />.</summary>
    public static Viewport GetViewportForBounds(Rect bounds, double width, double height,
        double minZoom = DefaultMinZoom, double maxZoom = DefaultMaxZoom, double padding = 0.1)
    {
        var xZoom = width / (bounds.Width * (1 + padding));
        var yZoom = height / (bounds.Height * (1 + padding));
        var zoom = Clamp(Math.Min(xZoom, yZoom), minZoom, maxZoom);

        var center = bounds.Center;
        return new Viewport(width / 2 - center.X * zoom, height / 2 - center.Y * zoom, zoom);
    }

    /// <summary>
    ///     Constrains the viewport so that the visible area stays inside <paramref name="extent" /> (<c>translateExtent</c>,
    ///     same algorithm as d3-zoom: if the extent is smaller than the view, it is centered).
    /// </summary>
    public static Viewport ClampToExtent(Viewport v, double width, double height, Rect extent)
    {
        var k = v.Zoom;
        var dx0 = -v.X / k - extent.X;
        var dx1 = (width - v.X) / k - extent.Right;
        var dy0 = -v.Y / k - extent.Y;
        var dy1 = (height - v.Y) / k - extent.Bottom;

        return new Viewport(v.X + k * Shift(dx0, dx1), v.Y + k * Shift(dy0, dy1), k);

        static double Shift(double d0, double d1) =>
            d1 > d0 ? (d0 + d1) / 2 : Math.Min(0, d0) != 0 ? Math.Min(0, d0) : Math.Max(0, d1);
    }

    /// <summary>Viewport that places the flow point (<paramref name="x" />, <paramref name="y" />) at the center of an area (<c>setCenter</c>).</summary>
    public static Viewport GetViewportForCenter(double x, double y, double zoom, double width, double height) =>
        new(width / 2 - x * zoom, height / 2 - y * zoom, zoom);

    /// <summary>Interpolation between two viewports (<paramref name="t" /> from 0 to 1): geometric zoom, linear translation.</summary>
    public static Viewport Interpolate(Viewport from, Viewport to, double t)
    {
        t = Clamp(t, 0, 1);
        var zoom = from.Zoom * Math.Pow(to.Zoom / from.Zoom, t);
        return new Viewport(from.X + (to.X - from.X) * t, from.Y + (to.Y - from.Y) * t, zoom);
    }

    /// <summary>Acceleration then deceleration curve (cubic ease-in-out) of a viewport transition.</summary>
    public static double EaseInOut(double t) =>
        t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;

    /// <summary>Visible rectangle (in flow coordinates) for a given viewport and control size.</summary>
    public static Rect GetVisibleRect(Viewport v, double width, double height) =>
        new(-v.X / v.Zoom, -v.Y / v.Zoom, width / v.Zoom, height / v.Zoom);
}
