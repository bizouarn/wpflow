// Compiled into Wpflow.Core and, through a link, into both views (see ViewLogic.cs).

namespace Wpflow.Core;

/// <summary>
///     Which elements to create first when they are created by batches (virtualization): those closest to the center of the view,
///     so that the graph fills in from where the user looks towards its edges. Elements are named by a number of the caller
///     (from 0, small: a position in a list), which then creates the taken ones in its own order.
/// </summary>
/// <remarks>
///     A batch is a small part of the candidates: they are not sorted, only arranged as a heap from which the closest are drawn
///     (linear in the candidates, then logarithmic per element taken). The two arrays are kept from a use to the next: nothing
///     is allocated once they are large enough.
/// </remarks>
internal sealed class NearestBatch
{
    private Candidate[] _candidates = [];
    private bool[] _waiting = []; // by number of the caller: added and not taken
    private int _count;
    private int _left; // the candidates not taken: _candidates[0.._left], a heap once _heaped
    private bool _heaped;
    private XYPosition _center;

    private readonly record struct Candidate(double Distance, int Index)
    {
        /// <summary>At the same distance, the lower number comes first.</summary>
        public bool Before(in Candidate other) => Distance < other.Distance || (Distance == other.Distance && Index < other.Index);
    }

    /// <summary>Were some candidates left for a next batch?</summary>
    public bool LeavesSome => _left > 0;

    /// <summary>Forgets the candidates; the next ones are ranked by their distance to <paramref name="center" /> (flow coordinates).</summary>
    public void Clear(XYPosition center)
    {
        for (var i = 0; i < _count; i++) _waiting[_candidates[i].Index] = false;
        _count = _left = 0;
        _heaped = false;
        _center = center;
    }

    /// <summary>A candidate, added before any is taken, under a number of its own.</summary>
    public void Add(int index, Rect element)
    {
        if (_count == _candidates.Length) Array.Resize(ref _candidates, Math.Max(64, _count * 2));
        if (index >= _waiting.Length) Array.Resize(ref _waiting, Math.Max(index + 1, Math.Max(64, _waiting.Length * 2)));
        var middle = element.Center;
        double x = middle.X - _center.X, y = middle.Y - _center.Y;
        _candidates[_count++] = new Candidate(x * x + y * y, index);
        _waiting[index] = true;
        _left = _count;
    }

    /// <summary>Takes the <paramref name="size" /> closest candidates, or all of them if there are no more.</summary>
    public void Take(int size)
    {
        if (TakeAllIfNoMoreThan(size)) return;
        while (size-- > 0) TryTakeNext(out _);
    }

    /// <summary>Takes every candidate if they fit in a batch of <paramref name="size" />: nothing to rank then.</summary>
    public bool TakeAllIfNoMoreThan(int size)
    {
        if (_left > size) return false;
        for (var i = 0; i < _left; i++) _waiting[_candidates[i].Index] = false;
        _left = 0;
        return true;
    }

    /// <summary>
    ///     Takes the closest candidate left. For a caller that fills its batch itself, because some candidates may come to nothing
    ///     and must not take a place: otherwise enough of them near the center would keep the others waiting for ever.
    /// </summary>
    public bool TryTakeNext(out int index)
    {
        if (_left == 0)
        {
            index = -1;
            return false;
        }

        if (!_heaped)
        {
            for (var i = _left / 2 - 1; i >= 0; i--) SiftDown(i);
            _heaped = true;
        }

        var first = _candidates[0];
        _candidates[0] = _candidates[--_left];
        _candidates[_left] = first; // kept past the heap, for Clear
        SiftDown(0);
        index = first.Index;
        _waiting[index] = false;
        return true;
    }

    /// <summary>Is this number a candidate that was not taken?</summary>
    public bool Leaves(int index) => index < _waiting.Length && _waiting[index];

    private void SiftDown(int at)
    {
        if (at >= _left) return;
        var moved = _candidates[at];
        while (true)
        {
            var child = 2 * at + 1;
            if (child >= _left) break;
            if (child + 1 < _left && _candidates[child + 1].Before(_candidates[child])) child++;
            if (!_candidates[child].Before(moved)) break;
            _candidates[at] = _candidates[child];
            at = child;
        }

        _candidates[at] = moved;
    }
}
