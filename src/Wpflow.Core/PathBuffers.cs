using System.Buffers;
using System.Globalization;

namespace Wpflow.Core;

/// <summary>
///     Builds the text of an SVG path in a buffer that lives on the stack (<c>stackalloc</c>): the only allocation of a path is its
///     final string. Edge paths are computed in batches, for every edge that moved at each step of a gesture. A path longer than
///     the initial buffer moves to a pooled array, so no length is refused.
/// </summary>
internal ref struct PathWriter
{
    /// <summary>Characters of the stack buffer that edge paths ask for: enough for the longest usual path (a smooth step with its bends).</summary>
    public const int StackSize = 384;

    private Span<char> _buffer;
    private char[]? _rented;
    private int _length;

    public PathWriter(Span<char> initial)
    {
        _buffer = initial;
        _rented = null;
        _length = 0;
    }

    public void Append(char c)
    {
        if (_length == _buffer.Length) Grow(1);
        _buffer[_length++] = c;
    }

    public void Append(string text)
    {
        if (_length + text.Length > _buffer.Length) Grow(text.Length);
        text.AsSpan().CopyTo(_buffer.Slice(_length));
        _length += text.Length;
    }

    /// <summary>A number as <c>0.####</c> with the invariant culture, like the paths built with a string.</summary>
    public void AppendNumber(double value)
    {
#if NET8_0_OR_GREATER
        int written;
        while (!value.TryFormat(_buffer.Slice(_length), out written, "0.####", CultureInfo.InvariantCulture)) Grow(32);
        _length += written;
#else
        Append(value.ToString("0.####", CultureInfo.InvariantCulture));
#endif
    }

    /// <summary>A point as <c>x,y</c>.</summary>
    public void AppendPoint(double x, double y)
    {
        AppendNumber(x);
        Append(',');
        AppendNumber(y);
    }

    private void Grow(int extra)
    {
        var next = ArrayPool<char>.Shared.Rent(Math.Max(_buffer.Length * 2, _length + extra));
        _buffer.Slice(0, _length).CopyTo(next);
        if (_rented != null) ArrayPool<char>.Shared.Return(_rented);
        _rented = next;
        _buffer = next;
    }

    /// <summary>The text written; releases the pooled array if there was one. The writer is not used afterwards.</summary>
    public string Finish()
    {
        var text = _buffer.Slice(0, _length).ToString();
        if (_rented != null) ArrayPool<char>.Shared.Return(_rented);
        _rented = null;
        return text;
    }
}

/// <summary>
///     The points of a step path, held in the struct itself (a step path never has more than six): no list and no array per edge.
///     Aligned points are dropped as they are added, as in xyflow's <c>getPoints</c>.
/// </summary>
internal struct StepBuffer
{
    public const int Capacity = 6;

    private XYPosition _0, _1, _2, _3, _4, _5;

    public int Count { get; private set; }

    public XYPosition this[int index]
    {
        readonly get => index switch
        {
            0 => _0, 1 => _1, 2 => _2, 3 => _3, 4 => _4, 5 => _5,
            _ => throw new ArgumentOutOfRangeException(nameof(index))
        };
        set
        {
            switch (index)
            {
                case 0: _0 = value; break;
                case 1: _1 = value; break;
                case 2: _2 = value; break;
                case 3: _3 = value; break;
                case 4: _4 = value; break;
                case 5: _5 = value; break;
                default: throw new ArgumentOutOfRangeException(nameof(index));
            }
        }
    }

    public readonly XYPosition Last => this[Count - 1];

    public void Add(XYPosition point)
    {
        if (Count >= 2 && IsBetween(this[Count - 2], this[Count - 1], point)) Count--;
        this[Count++] = point;
    }

    // Is b on the straight segment a -> c (b == c included)?
    private static bool IsBetween(XYPosition a, XYPosition b, XYPosition c) =>
        (a.X == b.X && b.X == c.X && (b.Y - a.Y) * (c.Y - b.Y) >= 0) ||
        (a.Y == b.Y && b.Y == c.Y && (b.X - a.X) * (c.X - b.X) >= 0);

    public readonly List<XYPosition> ToList()
    {
        var list = new List<XYPosition>(Count);
        for (var i = 0; i < Count; i++) list.Add(this[i]);
        return list;
    }
}
