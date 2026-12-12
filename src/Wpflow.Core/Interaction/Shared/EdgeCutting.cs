// Logic shared by both views that is not part of the public API (see ViewLogic.cs for how this folder is compiled).

using System.Globalization;

namespace Wpflow.Core;

/// <summary>
///     The cutting line (Alt + drag on the background, as in Nodify): which edges a straight line crosses. An edge is tested on the
///     path it is drawn with (SVG path data, as built-in and custom path providers give it), its curves flattened into segments.
/// </summary>
internal static class EdgeCutting
{
    private const int CurveSteps = 16;

    /// <summary>Does the segment <paramref name="a" />–<paramref name="b" /> cross the path <paramref name="pathData" />?</summary>
    public static bool Crosses(string? pathData, XYPosition a, XYPosition b)
    {
        if (string.IsNullOrEmpty(pathData)) return false;
        var crossed = false;
        Walk(pathData!, (p, q) => crossed = crossed || SegmentsCross(a, b, p, q));
        return crossed;
    }

    /// <summary>Do the segments p1–p2 and q1–q2 meet (touching counts)?</summary>
    public static bool SegmentsCross(XYPosition p1, XYPosition p2, XYPosition q1, XYPosition q2)
    {
        var d1 = Cross(q1, q2, p1);
        var d2 = Cross(q1, q2, p2);
        var d3 = Cross(p1, p2, q1);
        var d4 = Cross(p1, p2, q2);
        if (((d1 > 0 && d2 < 0) || (d1 < 0 && d2 > 0)) && ((d3 > 0 && d4 < 0) || (d3 < 0 && d4 > 0))) return true;
        return (d1 == 0 && OnSegment(q1, q2, p1)) || (d2 == 0 && OnSegment(q1, q2, p2)) ||
               (d3 == 0 && OnSegment(p1, p2, q1)) || (d4 == 0 && OnSegment(p1, p2, q2));
    }

    private static double Cross(XYPosition a, XYPosition b, XYPosition c) => (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);

    private static bool OnSegment(XYPosition a, XYPosition b, XYPosition c) =>
        Math.Min(a.X, b.X) <= c.X && c.X <= Math.Max(a.X, b.X) && Math.Min(a.Y, b.Y) <= c.Y && c.Y <= Math.Max(a.Y, b.Y);

    /// <summary>
    ///     Calls <paramref name="segment" /> for each straight piece of an SVG path: M, L, H, V, C, S, Q, T and Z, absolute or relative;
    ///     an arc (A) is taken as the straight line to its end.
    /// </summary>
    public static void Walk(string path, Action<XYPosition, XYPosition> segment)
    {
        var reader = new Reader(path);
        var current = XYPosition.Zero;
        var start = XYPosition.Zero;
        var control = XYPosition.Zero; // last control point, for S and T
        var command = ' ';
        var previous = ' ';
        while (reader.Next(ref command))
        {
            var relative = char.IsLower(command);
            var origin = relative ? current : XYPosition.Zero;
            XYPosition P(double x, double y) => new(origin.X + x, origin.Y + y);
            var upper = char.ToUpperInvariant(command);
            switch (upper)
            {
                case 'M':
                    current = start = P(reader.Number(), reader.Number());
                    command = relative ? 'l' : 'L'; // following pairs are lines
                    break;
                case 'L':
                    Line(P(reader.Number(), reader.Number()));
                    break;
                case 'H':
                    Line(new XYPosition((relative ? current.X : 0) + reader.Number(), current.Y));
                    break;
                case 'V':
                    Line(new XYPosition(current.X, (relative ? current.Y : 0) + reader.Number()));
                    break;
                case 'C':
                {
                    var c1 = P(reader.Number(), reader.Number());
                    var c2 = P(reader.Number(), reader.Number());
                    Cubic(c1, c2, P(reader.Number(), reader.Number()));
                    break;
                }
                case 'S':
                {
                    var c1 = previous is 'C' or 'S' ? Reflect(control) : current;
                    var c2 = P(reader.Number(), reader.Number());
                    Cubic(c1, c2, P(reader.Number(), reader.Number()));
                    break;
                }
                case 'Q':
                {
                    var c = P(reader.Number(), reader.Number());
                    Quadratic(c, P(reader.Number(), reader.Number()));
                    break;
                }
                case 'T':
                    Quadratic(previous is 'Q' or 'T' ? Reflect(control) : current, P(reader.Number(), reader.Number()));
                    break;
                case 'A':
                    for (var i = 0; i < 5; i++) reader.Number(); // radii, rotation, flags
                    Line(P(reader.Number(), reader.Number()));
                    break;
                case 'Z':
                    Line(start);
                    reader.Closed();
                    break;
                default:
                    return; // unknown command: stop there
            }

            if (!reader.Ok) return;
            previous = upper;
        }

        XYPosition Reflect(XYPosition c) => new(2 * current.X - c.X, 2 * current.Y - c.Y);

        void Line(XYPosition to)
        {
            if (!reader.Ok) return;
            segment(current, to);
            control = current = to;
        }

        void Cubic(XYPosition c1, XYPosition c2, XYPosition to)
        {
            if (!reader.Ok) return;
            var from = current;
            var last = from;
            for (var i = 1; i <= CurveSteps; i++)
            {
                var t = (double)i / CurveSteps;
                var u = 1 - t;
                var p = new XYPosition(
                    u * u * u * from.X + 3 * u * u * t * c1.X + 3 * u * t * t * c2.X + t * t * t * to.X,
                    u * u * u * from.Y + 3 * u * u * t * c1.Y + 3 * u * t * t * c2.Y + t * t * t * to.Y);
                segment(last, p);
                last = p;
            }

            current = to;
            control = c2;
        }

        void Quadratic(XYPosition c, XYPosition to)
        {
            if (!reader.Ok) return;
            var from = current;
            var last = from;
            for (var i = 1; i <= CurveSteps; i++)
            {
                var t = (double)i / CurveSteps;
                var u = 1 - t;
                var p = new XYPosition(u * u * from.X + 2 * u * t * c.X + t * t * to.X, u * u * from.Y + 2 * u * t * c.Y + t * t * to.Y);
                segment(last, p);
                last = p;
            }

            current = to;
            control = c;
        }
    }

    /// <summary>Reads the commands and numbers of SVG path data; a command letter may be omitted to repeat the previous one.</summary>
    private sealed class Reader(string text)
    {
        private int _i;
        private bool _closed;

        public bool Ok { get; private set; } = true;

        public void Closed() => _closed = true;

        /// <summary>Moves to the next command: a letter, or more numbers that repeat <paramref name="command" />.</summary>
        public bool Next(ref char command)
        {
            SkipSeparators();
            if (!Ok || _i >= text.Length) return false;
            var c = text[_i];
            if (char.IsLetter(c) && c is not ('e' or 'E'))
            {
                command = c;
                _i++;
                _closed = false;
                return true;
            }

            // Numbers after Z, or before any command: not a valid continuation.
            return command != ' ' && !_closed;
        }

        public double Number()
        {
            SkipSeparators();
            var begin = _i;
            if (_i < text.Length && text[_i] is '+' or '-') _i++;
            var dot = false;
            while (_i < text.Length && (char.IsDigit(text[_i]) || (text[_i] == '.' && !dot)))
            {
                if (text[_i] == '.') dot = true;
                _i++;
            }

            if (_i < text.Length && text[_i] is 'e' or 'E')
            {
                _i++;
                if (_i < text.Length && text[_i] is '+' or '-') _i++;
                while (_i < text.Length && char.IsDigit(text[_i])) _i++;
            }

            if (double.TryParse(text.Substring(begin, _i - begin), NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                return value;
            Ok = false;
            return 0;
        }

        private void SkipSeparators()
        {
            while (_i < text.Length && (char.IsWhiteSpace(text[_i]) || text[_i] == ',')) _i++;
        }
    }
}
