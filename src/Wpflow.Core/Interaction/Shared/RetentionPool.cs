// Compiled into Wpflow.Core and, through a link, into both views (see ViewLogic.cs).

namespace Wpflow.Core;

/// <summary>
///     Virtualization: the elements that left the keep zone, held (hidden by the view) so that coming back to them costs no
///     creation. Zooming in then out again would otherwise destroy and create hundreds of them each time. The pool is bounded:
///     when it is full, the element that left longest ago goes for good. With a capacity of zero or less, it holds nothing.
/// </summary>
internal sealed class RetentionPool<T>(int capacity) where T : class
{
    private readonly LinkedList<(string Id, T Element)> _oldestFirst = new();
    private readonly Dictionary<string, LinkedListNode<(string Id, T Element)>> _byId = new();

    /// <summary>The most elements held. After lowering it, remove those that <see cref="TakeExcess" /> returns.</summary>
    public int Capacity { get; set; } = capacity;

    public int Count => _byId.Count;

    // The concrete type: going through the ids with foreach then allocates no enumerator.
    public Dictionary<string, LinkedListNode<(string Id, T Element)>>.KeyCollection Ids => _byId.Keys;

    public bool Contains(string id) => _byId.ContainsKey(id);

    /// <summary>The held elements, the oldest first.</summary>
    public IEnumerable<T> Elements => _oldestFirst.Select(held => held.Element);

    /// <summary>
    ///     Holds an element. Returns the one that the view must now remove: the oldest when the pool overflows (the element
    ///     itself with a capacity of zero), or the one already held under this id; otherwise <c>null</c>.
    /// </summary>
    public T? Add(string id, T element)
    {
        var replaced = Take(id);
        if (Capacity <= 0) return element;
        _byId[id] = _oldestFirst.AddLast((id, element));
        return replaced ?? TakeExcess();
    }

    /// <summary>Takes out the oldest element beyond the capacity; <c>null</c> once the pool is within it.</summary>
    public T? TakeExcess() => _byId.Count > Math.Max(Capacity, 0) ? TakeOldest() : null;

    /// <summary>Takes an element out of the pool, to use it again or to remove it; <c>null</c> if none has this id.</summary>
    public T? Take(string id)
    {
        if (!_byId.TryGetValue(id, out var node)) return null;
        _byId.Remove(id);
        _oldestFirst.Remove(node);
        return node.Value.Element;
    }

    /// <summary>Takes any element out, the oldest first; <c>null</c> once the pool is empty.</summary>
    public T? TakeOldest() => _oldestFirst.First is { } first ? Take(first.Value.Id) : null;
}
