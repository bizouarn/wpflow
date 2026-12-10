// Logic shared by both views that is not part of the public API (see ViewLogic.cs for how this folder is compiled).

namespace Wpflow.Core;

/// <summary>
///     Lookups on the node and edge lists, written as plain loops: unlike <c>FirstOrDefault(n =&gt; n.Id == id)</c> or
///     <c>Where(n =&gt; n.Selected)</c>, they allocate no closure, no delegate and no enumerator.
/// </summary>
internal static class GraphLists
{
    /// <summary>The node with this id, or <c>null</c>.</summary>
    public static Node? FindById(this IReadOnlyList<Node> nodes, string? id)
    {
        if (id == null) return null;
        for (var i = 0; i < nodes.Count; i++)
            if (nodes[i].Id == id)
                return nodes[i];
        return null;
    }

    /// <summary>The edge with this id, or <c>null</c>.</summary>
    public static Edge? FindById(this IReadOnlyList<Edge> edges, string? id)
    {
        if (id == null) return null;
        for (var i = 0; i < edges.Count; i++)
            if (edges[i].Id == id)
                return edges[i];
        return null;
    }

    public static bool AnySelected(this IReadOnlyList<Node> nodes)
    {
        for (var i = 0; i < nodes.Count; i++)
            if (nodes[i].Selected)
                return true;
        return false;
    }

    /// <summary>True when at least two nodes are selected; stops at the second one.</summary>
    public static bool ManySelected(this IReadOnlyList<Node> nodes)
    {
        var found = false;
        for (var i = 0; i < nodes.Count; i++)
        {
            if (!nodes[i].Selected) continue;
            if (found) return true;
            found = true;
        }

        return false;
    }

    public static bool AnySelected(this IReadOnlyList<Edge> edges)
    {
        for (var i = 0; i < edges.Count; i++)
            if (edges[i].Selected)
                return true;
        return false;
    }

    /// <summary>The selected nodes, in order.</summary>
    public static List<Node> SelectedItems(this IReadOnlyList<Node> nodes)
    {
        var selected = new List<Node>();
        for (var i = 0; i < nodes.Count; i++)
            if (nodes[i].Selected)
                selected.Add(nodes[i]);
        return selected;
    }

    /// <summary>The selected edges, in order.</summary>
    public static List<Edge> SelectedItems(this IReadOnlyList<Edge> edges)
    {
        var selected = new List<Edge>();
        for (var i = 0; i < edges.Count; i++)
            if (edges[i].Selected)
                selected.Add(edges[i]);
        return selected;
    }

    /// <summary>The elements (ViewModels or records) of these ids, skipping the unknown ones.</summary>
    public static List<object> ElementsOf(IEnumerable<string> ids, Func<string, object?> elementOf)
    {
        var elements = new List<object>();
        foreach (var id in ids)
            if (elementOf(id) is { } element)
                elements.Add(element);
        return elements;
    }

    /// <summary>The ids of the selected nodes, in order.</summary>
    public static List<string> SelectedIds(this IReadOnlyList<Node> nodes)
    {
        var ids = new List<string>();
        for (var i = 0; i < nodes.Count; i++)
            if (nodes[i].Selected)
                ids.Add(nodes[i].Id);
        return ids;
    }

    /// <summary>The ids of the selected edges, in order.</summary>
    public static List<string> SelectedIds(this IReadOnlyList<Edge> edges)
    {
        var ids = new List<string>();
        for (var i = 0; i < edges.Count; i++)
            if (edges[i].Selected)
                ids.Add(edges[i].Id);
        return ids;
    }
}
