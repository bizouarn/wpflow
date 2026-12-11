namespace Wpflow.Core;

/// <summary>Graph queries (equivalents of <c>getIncomers</c>, <c>getOutgoers</c>, <c>getConnectedEdges</c>, <c>addEdge</c>).</summary>
public static class GraphQueries
{
    /// <summary>Nodes that have an edge <b>to</b> <paramref name="node" /> (its predecessors).</summary>
    public static IReadOnlyList<Node> GetIncomers(Node node, IEnumerable<Node> nodes, IEnumerable<Edge> edges)
    {
        var ids = edges.Where(e => e.Target == node.Id).Select(e => e.Source).ToHashSet();
        return nodes.Where(n => ids.Contains(n.Id)).ToList();
    }

    /// <summary>Nodes to which <paramref name="node" /> has an edge (its successors).</summary>
    public static IReadOnlyList<Node> GetOutgoers(Node node, IEnumerable<Node> nodes, IEnumerable<Edge> edges)
    {
        var ids = edges.Where(e => e.Source == node.Id).Select(e => e.Target).ToHashSet();
        return nodes.Where(n => ids.Contains(n.Id)).ToList();
    }

    /// <summary>Edges with one end on one of the <paramref name="nodes" />.</summary>
    public static IReadOnlyList<Edge> GetConnectedEdges(IEnumerable<Node> nodes, IEnumerable<Edge> edges)
    {
        var ids = nodes.Select(n => n.Id).ToHashSet();
        return edges.Where(e => ids.Contains(e.Source) || ids.Contains(e.Target)).ToList();
    }

    /// <summary>
    ///     Adds an edge without duplicates: returns the list unchanged if the id already exists or if the same connection exists.
    ///     An edge without id (<c>""</c>) receives the React Flow id <c>xy-edge__{source}{handle}-{target}{handle}</c>.
    /// </summary>
    public static IReadOnlyList<Edge> AddEdge(Edge edge, IReadOnlyList<Edge> edges)
    {
        if (edge.Id.Length == 0) edge = edge with { Id = ConnectionId(edge.Source, edge.SourceHandle, edge.Target, edge.TargetHandle) };
        var connection = new Connection(edge.Source, edge.Target, edge.SourceHandle, edge.TargetHandle);
        if (edges.Any(e => e.Id == edge.Id) || GraphUtils.ConnectionExists(connection, edges)) return edges;
        return [.. edges, edge];
    }

    /// <summary>Id of an edge created by a connection (same shape as React Flow).</summary>
    public static string ConnectionId(string source, string? sourceHandle, string target, string? targetHandle) =>
        $"xy-edge__{source}{sourceHandle}-{target}{targetHandle}";

    /// <summary>Node with the given id (<c>getNode</c>), or <c>null</c>.</summary>
    public static Node? GetNode(string id, IEnumerable<Node> nodes) => nodes.FirstOrDefault(n => n.Id == id);

    /// <summary>Edge with the given id (<c>getEdge</c>), or <c>null</c>.</summary>
    public static Edge? GetEdge(string id, IEnumerable<Edge> edges) => edges.FirstOrDefault(e => e.Id == id);

    /// <summary>
    ///     True if the node touches <paramref name="area" /> (<c>isNodeIntersecting</c>); with <paramref name="partially" /> false,
    ///     the node must lie entirely inside the area. A node that is not measured intersects nothing.
    /// </summary>
    public static bool IsNodeIntersecting(Node node, Rect area, bool partially = true) =>
        node.Rect is { } r && (partially ? r.Overlaps(area) : area.Contains(r));

    /// <summary>Nodes that touch the area (<c>getIntersectingNodes</c>); hidden nodes are ignored.</summary>
    public static IReadOnlyList<Node> GetIntersectingNodes(Rect area, IEnumerable<Node> nodes, bool partially = true) =>
        nodes.Where(n => !n.Hidden && IsNodeIntersecting(n, area, partially)).ToList();

    /// <summary>Nodes that touch <paramref name="node" />, itself excluded.</summary>
    public static IReadOnlyList<Node> GetIntersectingNodes(Node node, IEnumerable<Node> nodes, bool partially = true) =>
        node.Rect is { } r ? GetIntersectingNodes(r, nodes.Where(n => n.Id != node.Id), partially) : [];

    /// <summary>Connection carried by an edge (<c>NodeConnection</c>).</summary>
    public sealed record NodeConnection(Connection Connection, string EdgeId);

    /// <summary>
    ///     Connections of a node (<c>getNodeConnections</c>): with <paramref name="type" /> <c>Source</c>, the edges that leave it;
    ///     <c>Target</c>, those that arrive at it; <c>null</c> both. <paramref name="handleId" /> filters on the handle.
    /// </summary>
    public static IReadOnlyList<NodeConnection> GetNodeConnections(string nodeId, IEnumerable<Edge> edges,
        HandleType? type = null, string? handleId = null) =>
        edges.Where(e => (type != HandleType.Target && e.Source == nodeId && (handleId == null || e.SourceHandle == handleId))
                         || (type != HandleType.Source && e.Target == nodeId && (handleId == null || e.TargetHandle == handleId)))
            .Select(e => new NodeConnection(new Connection(e.Source, e.Target, e.SourceHandle, e.TargetHandle), e.Id))
            .ToList();

    /// <summary>
    ///     Changes the ends of an edge (<c>reconnectEdge</c>). With <paramref name="shouldReplaceId" />, the edge receives the id
    ///     of the new connection; otherwise it keeps its own. Returns the list unchanged if the connection already exists.
    /// </summary>
    public static IReadOnlyList<Edge> ReconnectEdge(Edge oldEdge, Connection connection, IReadOnlyList<Edge> edges,
        bool shouldReplaceId = true)
    {
        if (GraphUtils.ConnectionExists(connection, edges.Where(e => e.Id != oldEdge.Id))) return edges;
        var id = shouldReplaceId
            ? ConnectionId(connection.Source, connection.SourceHandle, connection.Target, connection.TargetHandle)
            : oldEdge.Id;
        var updated = oldEdge with
        {
            Id = id, Source = connection.Source, Target = connection.Target,
            SourceHandle = connection.SourceHandle, TargetHandle = connection.TargetHandle
        };
        return edges.Select(e => e.Id == oldEdge.Id ? updated : e).ToList();
    }
}
