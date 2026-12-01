using Wpflow.Core;

namespace Scenarios;

/// <summary>
///     The sequence of events received by a reference application (ROADMAP-TESTS, batch 3). An entry is "Name" or
///     "Name subject"; the names are those of <see cref="EventCatalog" />, shared by both views.
/// </summary>
public sealed class EventJournal
{
    private readonly List<string> _entries = [];
    private readonly object _gate = new();

    public event Action? Changed;

    public void Add(string name, string? subject = null)
    {
        lock (_gate) _entries.Add(string.IsNullOrEmpty(subject) ? name : name + " " + subject);
        Changed?.Invoke();
    }

    public void Clear()
    {
        lock (_gate) _entries.Clear();
        Changed?.Invoke();
    }

    public IReadOnlyList<string> Entries
    {
        get
        {
            lock (_gate) return _entries.ToList();
        }
    }

    // ---------------- the subjects, written the same way on both sides ----------------

    public static string Ids(IEnumerable<string> ids) => string.Join(",", ids.Order(StringComparer.Ordinal));

    /// <summary>« nodes|edges ».</summary>
    public static string Selection(IEnumerable<Node> nodes, IEnumerable<Edge> edges) =>
        Ids(nodes.Select(n => n.Id)) + "|" + Ids(edges.Select(e => e.Id));

    public static string Handle(string node, string? handle) => $"{node}.{handle}";

    public static string Link(Connection c) => $"{Handle(c.Source, c.SourceHandle)}>{Handle(c.Target, c.TargetHandle)}";

    /// <summary>The end of a wire: its start, then the connection made or "-".</summary>
    public static string End(string node, string? handle, Connection? connection) =>
        Handle(node, handle) + " " + (connection == null ? "-" : Link(connection));
}
