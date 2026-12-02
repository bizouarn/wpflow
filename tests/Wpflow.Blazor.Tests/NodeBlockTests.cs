using Bunit;
using Wpflow.Core;

namespace Wpflow.Blazor.Tests;

/// <summary>
///     The nodes are given to Blazor by blocks of 50 (see <c>FlowView.NodeBlocks</c>): a block that did not change is skipped. Whatever the
///     block, a node must still follow its changes, and inserting or removing one must not lose or reorder the others.
/// </summary>
public sealed class NodeBlockTests : FlowViewTestContext
{
    private static List<Node> Nodes(int count) =>
        Enumerable.Range(0, count).Select(i => new Node("n" + i, new XYPosition(i * 10, 0))).ToList();

    private static string Style(IRenderedComponent<FlowView> cut, string id) => cut.Find(Css.OfNode(id)).GetAttribute("style")!;

    private static List<string?> Ids(IRenderedComponent<FlowView> cut) =>
        cut.FindAll("[data-node-id]").Select(e => e.GetAttribute("data-node-id")).ToList();

    private static void Parent(IRenderedComponent<FlowView> cut, IReadOnlyList<Node> nodes) => cut.Render(p => p.Add(f => f.Nodes, nodes));

    [Fact]
    public async Task A_change_is_drawn_in_whichever_block_the_node_is_and_the_others_stay()
    {
        var h = RenderHarness(Nodes(120), [], null, false);
        await Measure(h);
        var before = Style(h.Cut, "n3");
        var nodes = Nodes(120);

        nodes[77] = nodes[77] with { Position = new XYPosition(5, 6) };
        Parent(h.Cut, nodes);
        Assert.Contains("translate(5px,6px)", Style(h.Cut, "n77"));

        nodes[119] = nodes[119] with { Position = new XYPosition(7, 8) };
        Parent(h.Cut, nodes);
        Assert.Contains("translate(7px,8px)", Style(h.Cut, "n119"));
        Assert.Contains("translate(5px,6px)", Style(h.Cut, "n77"));
        Assert.Equal(before, Style(h.Cut, "n3"));
    }

    [Fact]
    public async Task Removing_a_node_moves_the_following_ones_between_blocks_without_losing_any()
    {
        var h = RenderHarness(Nodes(120), [], null, false);
        await Measure(h);
        var nodes = Nodes(120);
        nodes.RemoveAt(10);

        Parent(h.Cut, nodes);

        var ids = Ids(h.Cut);
        Assert.Equal(119, ids.Count);
        Assert.DoesNotContain("n10", ids);
        Assert.Equal(nodes.Select(n => n.Id), ids); // the order is that of the list
        nodes[59] = nodes[59] with { Position = new XYPosition(1, 2) };
        Parent(h.Cut, nodes);
        Assert.Contains("translate(1px,2px)", Style(h.Cut, nodes[59].Id));
    }

    [Fact]
    public async Task A_node_added_in_the_middle_keeps_the_order_of_the_list()
    {
        var h = RenderHarness(Nodes(60), [], null, false);
        await Measure(h);
        var nodes = Nodes(60);
        nodes.Insert(5, new Node("fresh", new XYPosition(0, 100)));

        Parent(h.Cut, nodes);

        Assert.Equal(nodes.Select(n => n.Id), Ids(h.Cut));
    }
}
