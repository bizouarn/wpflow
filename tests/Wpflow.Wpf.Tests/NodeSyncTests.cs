using System.Windows;
using System.Windows.Media;
using Wpflow.Core;

namespace Wpflow.Wpf.Tests;

/// <summary>
///     When <see cref="FlowView.Nodes" /> is replaced by a list with the same ids in the same order, only the nodes that are new
///     objects are synced, and the node canvas places again only the hosts that moved. The result must be the one of a full pass.
/// </summary>
public class NodeSyncTests
{
    private static Node Box(string id, double x, double y = 0) =>
        new(id, new XYPosition(x, y), Width: 100, Height: 40, FixedWidth: 100, FixedHeight: 40);

    private static IEnumerable<T> All<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T found) yield return found;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        foreach (var child in All<T>(VisualTreeHelper.GetChild(root, i)))
            yield return child;
    }

    private static NodeHost Host(FlowView flow, string id) => All<NodeHost>(flow).Single(h => h.Node?.Id == id);

    private static Point Placed(FlowView flow, string id)
    {
        var offset = VisualTreeHelper.GetOffset(Host(flow, id));
        return new Point(offset.X, offset.Y);
    }

    private static FlowView Realize(params Node[] nodes) =>
        CustomizationTests.Realize(null, nodes, [new Edge("e", nodes[0].Id, nodes[1].Id)]);

    [Fact]
    public void Moving_one_node_places_its_host_and_redraws_its_edge_only()
    {
        Sta.Run(() =>
        {
            var flow = Realize(Box("a", 0), Box("b", 300), Box("c", 600));
            var path = All<EdgeVisual>(flow).Single().PathData;
            var untouched = Host(flow, "c");

            flow.Nodes = Changes.Apply([new NodePositionChange("a", new XYPosition(50, 70))], flow.Nodes);
            flow.UpdateLayout();

            Assert.Equal(new Point(50, 70), Placed(flow, "a"));
            Assert.Equal(new Point(300, 0), Placed(flow, "b"));
            Assert.Same(untouched, Host(flow, "c"));
            Assert.NotEqual(path, All<EdgeVisual>(flow).Single().PathData);
            Assert.Equal(new XYPosition(50, 70), Host(flow, "a").Node!.Position);
        });
    }

    [Fact]
    public void Successive_steps_keep_placing_the_moved_hosts()
    {
        Sta.Run(() =>
        {
            var flow = Realize(Box("a", 0), Box("b", 300));
            for (var i = 1; i <= 5; i++)
            {
                var path = All<EdgeVisual>(flow).Single().PathData;
                flow.Nodes = Changes.Apply([new NodePositionChange("b", new XYPosition(300 + i * 10, i * 5))], flow.Nodes);
                flow.UpdateLayout();
                Assert.Equal(new Point(300 + i * 10, i * 5), Placed(flow, "b"));
                Assert.NotEqual(path, All<EdgeVisual>(flow).Single().PathData); // the edge follows its target
            }

            Assert.Equal(new Point(0, 0), Placed(flow, "a"));
        });
    }

    [Fact]
    public void A_list_changed_by_its_owner_after_it_was_given_is_still_synced()
    {
        Sta.Run(() =>
        {
            var list = new List<Node> { Box("a", 0), Box("b", 300) };
            var flow = Realize(list.ToArray());
            flow.Nodes = list;
            flow.UpdateLayout();

            list[0] = Box("a", 40, 20); // outside the contract (immutable lists), but it must not leave a stale host
            flow.Nodes = list.ToList();
            flow.UpdateLayout();

            Assert.Equal(new Point(40, 20), Placed(flow, "a"));
        });
    }

    [Fact]
    public void Selection_resize_addition_and_removal_still_apply()
    {
        Sta.Run(() =>
        {
            var flow = Realize(Box("a", 0), Box("b", 300));

            flow.SelectNode("b");
            flow.UpdateLayout();
            Assert.True(Host(flow, "b").IsSelected);

            flow.Nodes = Changes.Apply([new NodeResizeChange("a", 160, 60)], flow.Nodes);
            flow.UpdateLayout();
            Assert.Equal(160, Host(flow, "a").ActualWidth);

            flow.Nodes = [..flow.Nodes, Box("c", 500, 200)];
            flow.UpdateLayout();
            Assert.Equal(new Point(500, 200), Placed(flow, "c"));

            flow.Nodes = flow.Nodes.Where(n => n.Id != "a").ToList();
            flow.UpdateLayout();
            Assert.DoesNotContain(All<NodeHost>(flow), h => h.Node?.Id == "a");

            flow.Nodes = Changes.Apply([new NodePositionChange("c", new XYPosition(10, 10))], flow.Nodes);
            flow.UpdateLayout();
            Assert.Equal(new Point(10, 10), Placed(flow, "c"));
        });
    }

    [Fact]
    public void A_duplicate_id_gives_the_same_host_as_a_full_pass()
    {
        Sta.Run(() =>
        {
            var flow = Realize(Box("a", 0), Box("b", 300), Box("a", 600));

            flow.Nodes = [Box("a", 10), flow.Nodes[1], flow.Nodes[2]];
            flow.UpdateLayout();

            // A full pass gives the host of an id the last node of the list with that id.
            Assert.Equal(new XYPosition(600, 0), Host(flow, "a").Node!.Position);
        });
    }
}
