// Logic shared by both views that is not part of the public API (see ViewLogic.cs for how this folder is compiled).

namespace Wpflow.Core;

/// <summary>
///     Lookups on the node and edge lists, written as plain loops: unlike <c>FirstOrDefault(n =&gt; n.Id == id)</c> or
///     <c>Where(n =&gt; n.Selected)</c>, they allocate no closure, no delegate and no enumerator. Written once for nodes and edges
///     (<see cref="IFlowElement" />): they run on a command or an event, not at every frame of a gesture, where the generic
///     code shared by reference types would cost.
/// </summary>
internal static class GraphLists
{
    /// <summary>The element with this id, or <c>null</c>.</summary>
    public static T? FindById<T>(this IReadOnlyList<T> items, string? id) where T : class, IFlowElement
    {
        if (id == null) return null;
        for (var i = 0; i < items.Count; i++)
            if (items[i].Id == id)
                return items[i];
        return null;
    }

    public static bool AnySelected<T>(this IReadOnlyList<T> items) where T : IFlowElement
    {
        for (var i = 0; i < items.Count; i++)
            if (items[i].Selected)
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

    /// <summary>The selected elements, in order.</summary>
    public static List<T> SelectedItems<T>(this IReadOnlyList<T> items) where T : IFlowElement
    {
        var selected = new List<T>();
        for (var i = 0; i < items.Count; i++)
            if (items[i].Selected)
                selected.Add(items[i]);
        return selected;
    }

    /// <summary>The ids of the selected elements, in order.</summary>
    public static List<string> SelectedIds<T>(this IReadOnlyList<T> items) where T : IFlowElement
    {
        var ids = new List<string>();
        for (var i = 0; i < items.Count; i++)
            if (items[i].Selected)
                ids.Add(items[i].Id);
        return ids;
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
}
