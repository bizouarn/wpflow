// Logic shared by both views that is not part of the public API (see ViewLogic.cs for how this folder is compiled).

namespace Wpflow.Core;

/// <summary>
///     Which handles have an edge: drives <c>Handle.IsConnected</c> and the Alt+click that disconnects a handle. An edge end without
///     a handle id goes to the node's handle without an id of that type, else to its first handle of that type (as the views draw it).
/// </summary>
internal sealed class HandleLinks
{
    private HashSet<(string Node, string Handle, HandleType Type)> _ends = new();
    private HashSet<(string Node, string Handle, HandleType Type)> _next = new();
    private IReadOnlyList<Edge>? _for;

    /// <summary>
    ///     Reads the ends of the visible edges again when the list is a new one. Returns <c>true</c> if a handle became connected or
    ///     disconnected (selecting an edge or moving a label changes nothing).
    /// </summary>
    public bool Update(IReadOnlyList<Edge> edges)
    {
        if (ReferenceEquals(_for, edges)) return false;
        _for = edges;
        _next.Clear();
        for (var i = 0; i < edges.Count; i++)
        {
            var e = edges[i];
            if (e.Hidden) continue;
            _next.Add((e.Source, e.SourceHandle ?? "", HandleType.Source));
            _next.Add((e.Target, e.TargetHandle ?? "", HandleType.Target));
        }

        if (_next.SetEquals(_ends)) return false;
        (_ends, _next) = (_next, _ends);
        return true;
    }

    /// <summary>Does a visible edge end at this handle? <paramref name="handles" /> are the node's handles (for the ends without id).</summary>
    public bool IsConnected(string nodeId, string? handleId, HandleType type, IReadOnlyList<HandleInfo>? handles) =>
        _ends.Contains((nodeId, handleId ?? "", type)) ||
        (!string.IsNullOrEmpty(handleId) && _ends.Contains((nodeId, "", type)) && AnonymousEnd(handles, type) == handleId);

    /// <summary>Does the end <paramref name="end" /> (a handle id of an edge) land on the handle <paramref name="handleId" />?</summary>
    public static bool EndsAt(string? end, string? handleId, HandleType type, IReadOnlyList<HandleInfo>? handles) =>
        string.IsNullOrEmpty(end)
            ? string.IsNullOrEmpty(handleId) || AnonymousEnd(handles, type) == handleId
            : end == handleId;

    /// <summary>The ids of the edges that end at a handle, in list order.</summary>
    public static List<string> EdgesAt(IReadOnlyList<Edge> edges, string nodeId, string? handleId, HandleType type,
        IReadOnlyList<HandleInfo>? handles)
    {
        var result = new List<string>();
        for (var i = 0; i < edges.Count; i++)
        {
            var e = edges[i];
            if (type == HandleType.Source ? e.Source == nodeId && EndsAt(e.SourceHandle, handleId, type, handles)
                    : e.Target == nodeId && EndsAt(e.TargetHandle, handleId, type, handles))
                result.Add(e.Id);
        }

        return result;
    }

    // The handle an end without id goes to: the one without id, else the first of the type; its id (null when none has one).
    private static string? AnonymousEnd(IReadOnlyList<HandleInfo>? handles, HandleType type)
    {
        if (handles == null) return null;
        string? first = null;
        var found = false;
        for (var i = 0; i < handles.Count; i++)
        {
            var h = handles[i];
            if (h.Type != type) continue;
            if (string.IsNullOrEmpty(h.Id)) return null;
            if (!found) (first, found) = (h.Id, true);
        }

        return first;
    }
}
