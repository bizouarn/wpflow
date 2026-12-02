using System.Windows;
using System.Windows.Media;
using Wpflow.Core;
using Rect = System.Windows.Rect;

namespace Wpflow.Wpf;

/// <summary>
///     The rectangles of the <see cref="MiniMap" />, kept from one frame to the next in flow coordinates: a pan only moves
///     them. They are split into blocks so that a moved node only redraws its own block, not the thousands of others.
/// </summary>
internal sealed class MiniMapNodeDrawing
{
    internal const int BlockSize = 50;

    // A delegate that makes a new brush at each call would otherwise grow the pens without end.
    private const int MaxPens = 64;

    /// <summary>What a rectangle shows: its block is redrawn when one of these values changes.</summary>
    private readonly record struct Item(Rect Bounds, Brush Fill, Brush? Stroke);

    private sealed class Block
    {
        public readonly Item[] Items = new Item[BlockSize];
        public DrawingGroup Drawing = new();
        public int Count;
        public bool Changed;
    }

    private readonly List<Block> _blocks = new();
    private readonly Dictionary<Brush, Pen> _pens = new();
    private double _radius = double.NaN, _strokeWidth = double.NaN;

    /// <summary>Draws the rectangles, in flow coordinates.</summary>
    public void Render(DrawingContext dc)
    {
        for (var i = 0; i < _blocks.Count; i++) dc.DrawDrawing(_blocks[i].Drawing);
    }

    /// <summary>The drawing of each block; replaced, never modified, when the block changes.</summary>
    public IEnumerable<DrawingGroup> Blocks => _blocks.Select(b => b.Drawing);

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

        var count = 0;
        foreach (var node in nodes)
        {
            if (node.Rect is not { } r) continue;
            var item = new Item(new Rect(r.X, r.Y, r.Width, r.Height),
                color?.Invoke(node) ?? (node.Selected ? selectedFill : fill), stroke?.Invoke(node));
            var index = count / BlockSize;
            var slot = count % BlockSize;
            if (index == _blocks.Count) _blocks.Add(new Block());

            var block = _blocks[index];
            if (slot >= block.Count || block.Items[slot] != item)
            {
                block.Items[slot] = item;
                block.Changed = true;
            }

            count++;
        }

        var used = (count + BlockSize - 1) / BlockSize;
        while (_blocks.Count > used) _blocks.RemoveAt(_blocks.Count - 1);

        for (var i = 0; i < used; i++)
        {
            var block = _blocks[i];
            var length = Math.Min(BlockSize, count - i * BlockSize);
            if (!restyled && !block.Changed && block.Count == length) continue;
            block.Count = length;
            block.Changed = false;
            Draw(block);
        }
    }

    private void Draw(Block block)
    {
        // A new frozen drawing: updating one that WPF already displays costs several milliseconds more at each frame.
        var drawing = new DrawingGroup();
        using (var dc = drawing.Open())
            for (var i = 0; i < block.Count; i++)
            {
                var item = block.Items[i];
                dc.DrawRoundedRectangle(item.Fill, item.Stroke is { } s ? PenFor(s) : null, item.Bounds, _radius, _radius);
            }

        if (drawing.CanFreeze) drawing.Freeze(); // not with a brush that the application animates
        block.Drawing = drawing;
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
