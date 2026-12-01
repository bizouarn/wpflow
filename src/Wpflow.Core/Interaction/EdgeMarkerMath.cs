namespace Wpflow.Core;

/// <summary>Size, thickness and orientation of an edge marker (arrow), shared by the views.</summary>
public static class EdgeMarkerMath
{
    /// <summary>xyflow's default size: the arrow as drawn (scale 1).</summary>
    public const double DefaultSize = 12.5;

    /// <summary>The vertices of the arrow (tip at (0,0), pointing towards +x): <c>-5,-4 → 0,0 → -5,4</c>.</summary>
    public static readonly IReadOnlyList<XYPosition> ArrowPoints = [new(-5, -4), new(0, 0), new(-5, 4)];

    /// <summary>Horizontal and vertical scale of the arrow for given <see cref="EdgeMarkerOptions.Width" /> / <see cref="EdgeMarkerOptions.Height" />.</summary>
    public static (double X, double Y) Scale(EdgeMarkerOptions? options) =>
        ((options?.Width ?? DefaultSize) / DefaultSize, (options?.Height ?? DefaultSize) / DefaultSize);

    /// <summary>Stroke width of the arrow: the one from the options, otherwise the one of the edge.</summary>
    public static double StrokeWidth(EdgeMarkerOptions? options, double edgeThickness) => options?.StrokeWidth ?? edgeThickness;

    /// <summary>An arrow points towards the node: angle (degrees) opposite to the side where the handle is attached.</summary>
    public static double SideAngle(Position side) => side switch
    {
        Position.Left => 0,
        Position.Top => 90,
        Position.Right => 180,
        _ => 270
    };
}
