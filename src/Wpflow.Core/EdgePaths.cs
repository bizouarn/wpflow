using System.Globalization;
using System.Text;

namespace Wpflow.Core;

/// <summary>Result of a path computation: SVG syntax (usable with <c>Geometry.Parse</c> in WPF) and the center of the label.</summary>
public sealed record EdgePath(string Path, double LabelX, double LabelY, double OffsetX, double OffsetY);

/// <summary>Edge path generation, ported from <c>getBezierPath</c>, <c>getSmoothStepPath</c>, <c>getStraightPath</c>.</summary>
public static class EdgePaths
{
    private static string F(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);

    // ---------- Straight ----------

    public static EdgePath Straight(XYPosition source, XYPosition target)
    {
        var (cx, cy, ox, oy) = EdgeCenter(source, target);
        var writer = new PathWriter(stackalloc char[PathWriter.StackSize]);
        writer.Append("M ");
        writer.AppendNumber(source.X);
        writer.Append(',');
        writer.AppendNumber(source.Y);
        writer.Append('L');
        writer.Append(' ');
        writer.AppendNumber(target.X);
        writer.Append(',');
        writer.AppendNumber(target.Y);
        return new EdgePath(writer.Finish(), cx, cy, ox, oy);
    }

    public static (double X, double Y, double OffsetX, double OffsetY) EdgeCenter(XYPosition source, XYPosition target)
    {
        var xOffset = Math.Abs(target.X - source.X) / 2;
        var yOffset = Math.Abs(target.Y - source.Y) / 2;
        return (target.X < source.X ? target.X + xOffset : target.X - xOffset,
            target.Y < source.Y ? target.Y + yOffset : target.Y - yOffset,
            xOffset, yOffset);
    }

    // ---------- Bezier ----------

    private static double ControlOffset(double distance, double curvature) =>
        distance >= 0 ? 0.5 * distance : curvature * 25 * Math.Sqrt(-distance);

    private static XYPosition Control(Position pos, XYPosition a, XYPosition b, double c) => pos switch
    {
        Position.Left => new XYPosition(a.X - ControlOffset(a.X - b.X, c), a.Y),
        Position.Right => new XYPosition(a.X + ControlOffset(b.X - a.X, c), a.Y),
        Position.Top => new XYPosition(a.X, a.Y - ControlOffset(a.Y - b.Y, c)),
        Position.Bottom => new XYPosition(a.X, a.Y + ControlOffset(b.Y - a.Y, c)),
        _ => throw new ArgumentOutOfRangeException(nameof(pos))
    };

    private static string BezierPath(XYPosition source, XYPosition sourceControl, XYPosition targetControl, XYPosition target)
    {
        var writer = new PathWriter(stackalloc char[PathWriter.StackSize]);
        writer.Append('M');
        writer.AppendNumber(source.X);
        writer.Append(',');
        writer.AppendNumber(source.Y);
        writer.Append(" C");
        writer.AppendNumber(sourceControl.X);
        writer.Append(',');
        writer.AppendNumber(sourceControl.Y);
        writer.Append(' ');
        writer.AppendNumber(targetControl.X);
        writer.Append(',');
        writer.AppendNumber(targetControl.Y);
        writer.Append(' ');
        writer.AppendNumber(target.X);
        writer.Append(',');
        writer.AppendNumber(target.Y);
        return writer.Finish();
    }

    public static EdgePath Bezier(XYPosition source, Position sourcePosition, XYPosition target, Position targetPosition,
        double curvature = 0.25)
    {
        var sc = Control(sourcePosition, source, target, curvature);
        var tc = Control(targetPosition, target, source, curvature);

        // Midpoint of a cubic bezier (t = 0.5).
        var cx = source.X * 0.125 + sc.X * 0.375 + tc.X * 0.375 + target.X * 0.125;
        var cy = source.Y * 0.125 + sc.Y * 0.375 + tc.Y * 0.375 + target.Y * 0.125;

        var path = BezierPath(source, sc, tc, target);
        return new EdgePath(path, cx, cy, Math.Abs(cx - source.X), Math.Abs(cy - source.Y));
    }

    /// <summary>"Simple" bezier (<c>getSimpleBezierPath</c>): control points at half distance on the handle's axis.</summary>
    public static EdgePath SimpleBezier(XYPosition source, Position sourcePosition, XYPosition target, Position targetPosition)
    {
        static XYPosition Ctrl(Position pos, XYPosition a, XYPosition b) =>
            pos is Position.Left or Position.Right ? new XYPosition(0.5 * (a.X + b.X), a.Y) : new XYPosition(a.X, 0.5 * (a.Y + b.Y));

        var sc = Ctrl(sourcePosition, source, target);
        var tc = Ctrl(targetPosition, target, source);
        var cx = source.X * 0.125 + sc.X * 0.375 + tc.X * 0.375 + target.X * 0.125;
        var cy = source.Y * 0.125 + sc.Y * 0.375 + tc.Y * 0.375 + target.Y * 0.125;
        var path = BezierPath(source, sc, tc, target);
        return new EdgePath(path, cx, cy, Math.Abs(cx - source.X), Math.Abs(cy - source.Y));
    }

    // ---------- Smooth step / step ----------

    private static XYPosition Dir(Position p) => p switch
    {
        Position.Left => new XYPosition(-1, 0),
        Position.Right => new XYPosition(1, 0),
        Position.Top => new XYPosition(0, -1),
        Position.Bottom => new XYPosition(0, 1),
        _ => throw new ArgumentOutOfRangeException(nameof(p))
    };

    private static XYPosition DirectionBetween(XYPosition source, Position sourcePosition, XYPosition target) =>
        sourcePosition is Position.Left or Position.Right
            ? source.X < target.X ? new XYPosition(1, 0) : new XYPosition(-1, 0)
            : source.Y < target.Y
                ? new XYPosition(0, 1)
                : new XYPosition(0, -1);

    private static double Get(XYPosition p, bool x) => x ? p.X : p.Y;
    private static XYPosition With(XYPosition p, bool x, double v) => x ? p with { X = v } : p with { Y = v };

    private static double Dist(XYPosition a, XYPosition b)
    {
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }


    /// <summary>
    ///     Points of the "step" path (port of xyflow's <c>getPoints</c>, recent version: <c>stepPosition</c>,
    ///     <c>centerX/centerY</c> and removal of aligned points).
    /// </summary>
    public static (List<XYPosition> Points, double CenterX, double CenterY, double OffsetX, double OffsetY) StepPoints(
        XYPosition source, Position sourcePosition, XYPosition target, Position targetPosition, double offset = 20,
        double stepPosition = 0.5, double? centerX = null, double? centerY = null)
    {
        var (points, cx, cy, ox, oy) = StepPointsCore(source, sourcePosition, target, targetPosition, offset, stepPosition, centerX, centerY);
        return (points.ToList(), cx, cy, ox, oy);
    }

    // The same, without allocating the points: the paths are computed in batches (every edge that moved, at each step of a gesture).
    private static (StepBuffer Points, double CenterX, double CenterY, double OffsetX, double OffsetY) StepPointsCore(
        XYPosition source, Position sourcePosition, XYPosition target, Position targetPosition, double offset,
        double stepPosition, double? centerX, double? centerY)
    {
        var sourceDir = Dir(sourcePosition);
        var targetDir = Dir(targetPosition);
        var sourceGapped = new XYPosition(source.X + sourceDir.X * offset, source.Y + sourceDir.Y * offset);
        var targetGapped = new XYPosition(target.X + targetDir.X * offset, target.Y + targetDir.Y * offset);

        var dir = DirectionBetween(sourceGapped, sourcePosition, targetGapped);
        var onX = dir.X != 0;
        var currDir = Get(dir, onX);
        var (_, _, defaultOx, defaultOy) = EdgeCenter(source, target);

        double cx, cy;
        var sourceGapOffset = XYPosition.Zero;
        var targetGapOffset = XYPosition.Zero;
        var path = new StepBuffer();

        if (Get(sourceDir, onX) * Get(targetDir, onX) == -1)
        {
            // Opposite handles: two bends, positioned by stepPosition.
            if (onX)
            {
                cx = centerX ?? sourceGapped.X + (targetGapped.X - sourceGapped.X) * stepPosition;
                cy = centerY ?? (sourceGapped.Y + targetGapped.Y) / 2;
            }
            else
            {
                cx = centerX ?? (sourceGapped.X + targetGapped.X) / 2;
                cy = centerY ?? sourceGapped.Y + (targetGapped.Y - sourceGapped.Y) * stepPosition;
            }

            var vertical = Get(sourceDir, onX) == currDir ? onX : !onX;
            var mid1 = vertical ? new XYPosition(cx, sourceGapped.Y) : new XYPosition(sourceGapped.X, cy);
            var mid2 = vertical ? new XYPosition(cx, targetGapped.Y) : new XYPosition(targetGapped.X, cy);

            path.Add(source);
            path.Add(sourceGapped);
            path.Add(mid1);
            path.Add(mid2);
            path.Add(targetGapped);
            path.Add(target);
        }
        else
        {
            var useSourceTarget = onX ? sourceDir.X != currDir : sourceDir.Y == currDir;

            if (sourcePosition == targetPosition)
            {
                var diff = Math.Abs(Get(source, onX) - Get(target, onX));
                if (diff <= offset)
                {
                    var gapOffset = Math.Min(offset - 1, offset - diff);
                    if (Get(sourceDir, onX) == currDir)
                        sourceGapOffset = With(sourceGapOffset, onX,
                            (Get(sourceGapped, onX) > Get(source, onX) ? -1 : 1) * gapOffset);
                    else
                        targetGapOffset = With(targetGapOffset, onX,
                            (Get(targetGapped, onX) > Get(target, onX) ? -1 : 1) * gapOffset);
                }
            }

            if (sourcePosition != targetPosition)
            {
                var opposite = !onX;
                var isSameDir = Get(sourceDir, onX) == Get(targetDir, opposite);
                var sourceGt = Get(sourceGapped, opposite) > Get(targetGapped, opposite);
                var sourceLt = Get(sourceGapped, opposite) < Get(targetGapped, opposite);
                var flip = Get(sourceDir, onX) == 1
                    ? (!isSameDir && sourceGt) || (isSameDir && sourceLt)
                    : (!isSameDir && sourceLt) || (isSameDir && sourceGt);
                if (flip) useSourceTarget = onX;
            }

            var mid = useSourceTarget
                ? new XYPosition(sourceGapped.X, targetGapped.Y)
                : new XYPosition(targetGapped.X, sourceGapped.Y);

            var sourceGapPoint = sourceGapped + sourceGapOffset;
            var targetGapPoint = targetGapped + targetGapOffset;
            var maxX = Math.Max(Math.Abs(sourceGapPoint.X - mid.X), Math.Abs(targetGapPoint.X - mid.X));
            var maxY = Math.Max(Math.Abs(sourceGapPoint.Y - mid.Y), Math.Abs(targetGapPoint.Y - mid.Y));

            // The label goes on the longest segment.
            if (maxX >= maxY)
            {
                cx = (sourceGapPoint.X + targetGapPoint.X) / 2;
                cy = mid.Y;
            }
            else
            {
                cx = mid.X;
                cy = (sourceGapPoint.Y + targetGapPoint.Y) / 2;
            }

            path.Add(source);
            path.Add(sourceGapPoint);
            path.Add(mid);
            path.Add(targetGapPoint);
            path.Add(target);
        }

        return (path, cx, cy, defaultOx, defaultOy);
    }

    private static void AppendBend(ref PathWriter sb, XYPosition a, XYPosition b, XYPosition c, double size)
    {
        var bendSize = Math.Min(Math.Min(Dist(a, b) / 2, Dist(b, c) / 2), size);
        var (x, y) = (b.X, b.Y);

        // Aligned: no bend.
        if ((a.X == x && x == c.X) || (a.Y == y && y == c.Y))
        {
            sb.Append('L');
            sb.AppendNumber(x);
            sb.Append(' ');
            sb.AppendNumber(y);
            return;
        }

        if (a.Y == y)
        {
            var xDir = a.X < c.X ? -1 : 1;
            var yDir = a.Y < c.Y ? 1 : -1;
            sb.Append("L ");
            sb.AppendNumber(x + bendSize * xDir);
            sb.Append(',');
            sb.AppendNumber(y);
            sb.Append("Q ");
            sb.AppendNumber(x);
            sb.Append(',');
            sb.AppendNumber(y);
            sb.Append(' ');
            sb.AppendNumber(x);
            sb.Append(',');
            sb.AppendNumber(y + bendSize * yDir);
            return;
        }

        var xd = a.X < c.X ? 1 : -1;
        var yd = a.Y < c.Y ? -1 : 1;
        sb.Append("L ");
        sb.AppendNumber(x);
        sb.Append(',');
        sb.AppendNumber(y + bendSize * yd);
        sb.Append("Q ");
        sb.AppendNumber(x);
        sb.Append(',');
        sb.AppendNumber(y);
        sb.Append(' ');
        sb.AppendNumber(x + bendSize * xd);
        sb.Append(',');
        sb.AppendNumber(y);
    }

    /// <summary>Right-angled path; <paramref name="borderRadius" /> = 0 gives the "step" edge type.</summary>
    public static EdgePath SmoothStep(XYPosition source, Position sourcePosition, XYPosition target,
        Position targetPosition, double borderRadius = 5, double offset = 20, double stepPosition = 0.5,
        double? centerX = null, double? centerY = null)
    {
        var (points, cx, cy, ox, oy) =
            StepPointsCore(source, sourcePosition, target, targetPosition, offset, stepPosition, centerX, centerY);

        var sb = new PathWriter(stackalloc char[PathWriter.StackSize]);
        sb.Append('M');
        sb.AppendNumber(points[0].X);
        sb.Append(' ');
        sb.AppendNumber(points[0].Y);
        for (var i = 1; i < points.Count - 1; i++)
            AppendBend(ref sb, points[i - 1], points[i], points[i + 1], borderRadius);
        sb.Append('L');
        sb.AppendNumber(points.Last.X);
        sb.Append(' ');
        sb.AppendNumber(points.Last.Y);

        return new EdgePath(sb.Finish(), cx, cy, ox, oy);
    }

    public static EdgePath Step(XYPosition source, Position sourcePosition, XYPosition target, Position targetPosition,
        double offset = 20, double stepPosition = 0.5) =>
        SmoothStep(source, sourcePosition, target, targetPosition, 0, offset, stepPosition);
}
