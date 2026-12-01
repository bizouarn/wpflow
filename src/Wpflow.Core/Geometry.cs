namespace Wpflow.Core;

/// <summary>Side of a node to which a handle is attached (equivalent of <c>Position</c> in xyflow).</summary>
public enum Position
{
    Left,
    Top,
    Right,
    Bottom
}

/// <summary>Point in "flow" coordinates (or screen, depending on the context).</summary>
public readonly record struct XYPosition(double X, double Y)
{
    public static readonly XYPosition Zero = new(0, 0);

    public static XYPosition operator +(XYPosition a, XYPosition b) => new(a.X + b.X, a.Y + b.Y);
    public static XYPosition operator -(XYPosition a, XYPosition b) => new(a.X - b.X, a.Y - b.Y);
}

/// <summary>Rectangle defined by its top-left corner and its size.</summary>
public readonly record struct Rect(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;
    public double Bottom => Y + Height;
    public XYPosition Center => new(X + Width / 2, Y + Height / 2);

    public static Rect Union(Rect a, Rect b)
    {
        var x = Math.Min(a.X, b.X);
        var y = Math.Min(a.Y, b.Y);
        return new Rect(x, y, Math.Max(a.Right, b.Right) - x, Math.Max(a.Bottom, b.Bottom) - y);
    }

    public bool Contains(XYPosition p) => p.X >= X && p.X <= Right && p.Y >= Y && p.Y <= Bottom;

    /// <summary>True if <paramref name="other" /> lies entirely inside this rectangle.</summary>
    public bool Contains(Rect other) => other.X >= X && other.Right <= Right && other.Y >= Y && other.Bottom <= Bottom;

    public bool Overlaps(Rect other) =>
        X < other.Right && Right > other.X && Y < other.Bottom && Bottom > other.Y;
}

/// <summary>
///     Viewport transform: <c>screen = flow * Zoom + (X, Y)</c>.
///     Equivalent of xyflow's <c>Viewport</c> / <c>Transform</c>.
/// </summary>
public readonly record struct Viewport(double X, double Y, double Zoom)
{
    public static readonly Viewport Identity = new(0, 0, 1);
}
