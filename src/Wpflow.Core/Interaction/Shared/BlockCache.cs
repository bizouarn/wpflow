// Compiled into Wpflow.Core and, through a link, into both views (see ViewLogic.cs).

namespace Wpflow.Core;

/// <summary>
///     A long list of small items split into blocks of <see cref="BlockSize" />, that tells which blocks changed since the
///     last <see cref="Update" />. A view that draws the items redoes only those blocks: moving one node of a graph of thousands
///     redraws about fifty rectangles of the minimap, not all of them.
/// </summary>
/// <typeparam name="T">A value that holds everything the drawing of an item depends on.</typeparam>
internal sealed class BlockCache<T> where T : struct, IEquatable<T>
{
    public const int BlockSize = 50;

    /// <summary>The items of a block and the number that says when it last changed.</summary>
    public sealed class Block
    {
        internal readonly T[] Slots = new T[BlockSize];
        internal bool Changed;

        public int Count { get; internal set; }

        /// <summary>A new number, unique in the cache, each time the block changes (or is made again).</summary>
        public int Version { get; internal set; }

        public ArraySegment<T> Items => new(Slots, 0, Count);
    }

    private readonly List<Block> _blocks = [];
    private int _version;

    public IReadOnlyList<Block> Blocks => _blocks;

    /// <summary>
    ///     Brings the blocks in line with <paramref name="items" />. A block whose items are the same and as many keeps its
    ///     <see cref="Block.Version" />; with <paramref name="force" />, every block changes. Allocates nothing for what has not changed.
    /// </summary>
    public void Update(IEnumerable<T> items, bool force = false)
    {
        var count = 0;
        foreach (var item in items)
        {
            var index = count / BlockSize;
            var slot = count % BlockSize;
            if (index == _blocks.Count) _blocks.Add(new Block());
            var block = _blocks[index];
            if (slot >= block.Count || !block.Slots[slot].Equals(item))
            {
                block.Slots[slot] = item;
                block.Changed = true;
            }

            count++;
        }

        var used = (count + BlockSize - 1) / BlockSize;
        if (_blocks.Count > used) _blocks.RemoveRange(used, _blocks.Count - used);
        for (var i = 0; i < used; i++)
        {
            var block = _blocks[i];
            var length = Math.Min(BlockSize, count - i * BlockSize);
            if (!force && !block.Changed && block.Count == length) continue;
            block.Count = length;
            block.Changed = false;
            block.Version = ++_version;
        }
    }
}
