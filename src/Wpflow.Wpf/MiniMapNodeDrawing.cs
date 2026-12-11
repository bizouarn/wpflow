using System.Windows.Media;
using Wpflow.Core;
using Rect = System.Windows.Rect;

namespace Wpflow.Wpf;

/// <summary>
///     The rectangles of the <see cref="MiniMap" />, kept from one frame to the next in flow coordinates: a pan only moves
///     them. They are split into blocks (<see cref="BlockCache{T}" />) so that a moved node only redraws its own block, not the
///     thousands of others. Each block has its own <see cref="DrawingVisual" /> in <see cref="Visual" />: drawing the blocks
///     again in <c>OnRender</c> at each frame would send every rectangle to the render thread again.
/// </summary>
internal sealed class MiniMapNodeDrawing
{
    // A delegate that makes a new brush at each call would otherwise grow the pens without end.
    private const int MaxPens = 64;

    /// <summary>What a rectangle shows: its block is redrawn when one of these values changes.</summary>
    private readonly record struct Item(Rect Bounds, Brush Fill, Brush? Stroke)
    {
        // The generated comparison would box each System.Windows.Rect, which is not IEquatable: thousands per frame.
        public bool Equals(Item other) =>
            Bounds.Equals(other.Bounds) && ReferenceEquals(Fill, other.Fill) && ReferenceEquals(Stroke, other.Stroke);

        public override int GetHashCode() => Bounds.GetHashCode();
    }

    private readonly BlockCache<Item> _cache = new();
    private readonly List<(int Version, DrawingGroup Drawing)> _drawn = new();
    private readonly Dictionary<Brush, Pen> _pens = new();
    private double _radius = double.NaN, _strokeWidth = double.NaN;

    /// <summary>The drawing of each block; replaced, never modified, when the block changes.</summary>
    public IEnumerable<DrawingGroup> Blocks => _drawn.Select(d => d.Drawing);

    /// <summary>The rectangles, in flow coordinates: one child per block, redrawn only when its block changes.</summary>
    public ContainerVisual Visual { get; } = new();

    /// <summary>
    ///     Brings the drawing in line with <paramref name="nodes" /> (absolute positions). <paramref name="radius" /> and
    ///     <paramref name="strokeWidth" /> are in flow units. Allocates nothing for what has not changed.
    /// </summary>
    public void Update(IEnumerable<Node> nodes, Brush fill, Brush selectedFill, Func<Node, Brush?>? color,
        Func<Node, Brush?>? stroke, double radius, double strokeWidth)
    {
        var restyled = radius != _radius || strokeWidth != _strokeWidth;
        if (restyled)
        {
            (_radius, _strokeWidth) = (radius, strokeWidth);
            _pens.Clear();
        }

        _cache.Update(Items(nodes, fill, selectedFill, color, stroke), restyled);

        var count = _cache.Blocks.Count;
        if (_drawn.Count > count)
        {
            _drawn.RemoveRange(count, _drawn.Count - count);
            Visual.Children.RemoveRange(count, Visual.Children.Count - count);
        }

        for (var i = 0; i < count; i++)
        {
            var block = _cache.Blocks[i];
            if (i < _drawn.Count && _drawn[i].Version == block.Version) continue;
            var entry = (block.Version, Draw(block.Items));
            if (i < _drawn.Count) _drawn[i] = entry;
            else
            {
                _drawn.Add(entry);
                Visual.Children.Add(new DrawingVisual());
            }

            using var dc = ((DrawingVisual)Visual.Children[i]).RenderOpen();
            dc.DrawDrawing(entry.Item2);
        }
    }

    private static IEnumerable<Item> Items(IEnumerable<Node> nodes, Brush fill, Brush selectedFill, Func<Node, Brush?>? color,
        Func<Node, Brush?>? stroke)
    {
        foreach (var node in nodes)
            if (node.Rect is { } r)
                yield return new Item(new Rect(r.X, r.Y, r.Width, r.Height),
                    color?.Invoke(node) ?? (node.Selected ? selectedFill : fill), stroke?.Invoke(node));
    }

    private DrawingGroup Draw(ArraySegment<Item> items)
    {
        // A new frozen drawing: updating one that WPF already displays costs several milliseconds more at each frame.
        var drawing = new DrawingGroup();
        using (var dc = drawing.Open())
            foreach (var item in items)
                dc.DrawRoundedRectangle(item.Fill, item.Stroke is { } s ? PenFor(s) : null, item.Bounds, _radius, _radius);

        if (drawing.CanFreeze) drawing.Freeze(); // not with a brush that the application animates
        return drawing;
    }

    private Pen PenFor(Brush brush)
    {
        if (_pens.TryGetValue(brush, out var pen)) return pen;
        if (_pens.Count >= MaxPens) _pens.Clear();
        pen = new Pen(brush, _strokeWidth);
        if (pen.CanFreeze) pen.Freeze();
        return _pens[brush] = pen;
    }
}
