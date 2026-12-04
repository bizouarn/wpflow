using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Wpflow.Core;

namespace Wpflow.Wpf.Tests;

/// <summary>
///     Virtualization: what gets an element, and the elements held for their return once they are beyond the keep zone
///     (see <c>FlowView.Retention</c>). The view is 800 × 600.
/// </summary>
public class VirtualizationTests
{
    private static readonly Viewport Away = new(-20000, 0, 1);

    private static Node Box(string id, double x, string label = "node") =>
        new(id, new XYPosition(x, 100), "default", label, InitialWidth: 150, InitialHeight: 40);

    private static FlowView Realize(params Node[] nodes) =>
        CustomizationTests.Realize(f => f.OnlyRenderVisibleElements = true, nodes,
            nodes.Length > 1 ? [new Edge("e", nodes[0].Id, nodes[1].Id)] : []);

    private static void Look(FlowView flow, Viewport viewport)
    {
        flow.Viewport = viewport;
        flow.UpdateLayout();
    }

    private static IEnumerable<T> All<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T found) yield return found;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        foreach (var child in All<T>(VisualTreeHelper.GetChild(root, i)))
            yield return child;
    }

    private static NodeHost Host(FlowView flow, string id) => All<NodeHost>(flow).Single(h => h.Node?.Id == id);

    [Fact]
    public void A_node_in_the_keep_zone_that_was_never_displayed_has_no_element()
    {
        Sta.Run(() =>
        {
            var flow = Realize(Box("near", 100), Box("kept", 1400));

            Assert.Equal(["near"], All<NodeHost>(flow).Select(h => h.Node!.Id));
        });
    }

    [Fact]
    public void Elements_that_went_too_far_are_hidden_and_used_again_on_return()
    {
        Sta.Run(() =>
        {
            var flow = Realize(Box("a", 100), Box("b", 400));
            var host = Host(flow, "a");
            var edge = All<EdgeVisual>(flow).Single();

            Look(flow, Away);

            Assert.Equal(Visibility.Collapsed, host.Visibility);
            Assert.Equal(Visibility.Collapsed, edge.Visibility);

            Look(flow, Viewport.Identity);

            Assert.Same(host, Host(flow, "a"));
            Assert.Same(edge, All<EdgeVisual>(flow).Single());
            Assert.Equal(Visibility.Visible, host.Visibility);
            Assert.Equal(Visibility.Visible, edge.Visibility);
        });
    }

    [Fact]
    public void Without_retention_the_elements_that_went_too_far_are_removed()
    {
        Sta.Run(() =>
        {
            var flow = Realize(Box("a", 100), Box("b", 400));
            flow.RetentionLimit = 0;
            var host = Host(flow, "a");

            Look(flow, Away);

            Assert.Empty(All<NodeHost>(flow));
            Assert.Empty(All<EdgeVisual>(flow));

            Look(flow, Viewport.Identity);

            Assert.NotSame(host, Host(flow, "a"));
            Assert.Single(All<EdgeVisual>(flow));
        });
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Lowering_the_retention_limit_removes_the_elements_beyond_it(int limit)
    {
        Sta.Run(() =>
        {
            var flow = Realize(Box("a", 100), Box("b", 400));
            Look(flow, Away);

            flow.RetentionLimit = limit;

            Assert.Equal(limit, All<NodeHost>(flow).Count());
            Assert.Equal(limit, All<EdgeVisual>(flow).Count());
        });
    }

    [Fact]
    public void A_node_changed_while_its_element_was_held_comes_back_up_to_date()
    {
        Sta.Run(() =>
        {
            var flow = Realize(Box("a", 100), Box("b", 400));
            var path = All<EdgeVisual>(flow).Single().PathData;
            Look(flow, Away);

            flow.Nodes = [Box("a", 120, "renamed"), flow.Nodes[1]];
            Look(flow, Viewport.Identity);

            var host = Host(flow, "a");
            Assert.Equal(120, Canvas.GetLeft(host));
            Assert.Contains(All<TextBlock>(host), t => t.Text == "renamed");
            Assert.NotEqual(path, All<EdgeVisual>(flow).Single().PathData);
        });
    }

    [Fact]
    public void Removing_a_node_or_an_edge_also_removes_the_element_held_for_it()
    {
        Sta.Run(() =>
        {
            var flow = Realize(Box("a", 100), Box("b", 400));
            Look(flow, Away);

            flow.Edges = [];
            flow.Nodes = [flow.Nodes[1]];

            Assert.Equal(["b"], All<NodeHost>(flow).Select(h => h.Node!.Id));
            Assert.Empty(All<EdgeVisual>(flow));
        });
    }

    [Fact]
    public void Turning_virtualization_off_displays_the_held_elements_again()
    {
        Sta.Run(() =>
        {
            var flow = Realize(Box("a", 100), Box("b", 400));
            var host = Host(flow, "a");
            Look(flow, Away);

            flow.OnlyRenderVisibleElements = false;
            flow.UpdateLayout();

            Assert.Same(host, Host(flow, "a"));
            Assert.Equal(Visibility.Visible, host.Visibility);
            Assert.Equal(2, All<NodeHost>(flow).Count());
        });
    }

    [Fact]
    public void Redrawing_the_edges_keeps_the_virtualization()
    {
        Sta.Run(() =>
        {
            var flow = Realize(Box("a", 100), Box("b", 400));
            var edge = All<EdgeVisual>(flow).Single();
            Look(flow, Away);

            flow.EdgeStrokeThickness = 3;
            flow.UpdateLayout();

            Assert.Equal(Visibility.Collapsed, edge.Visibility);
        });
    }

    [Fact]
    public void A_view_that_moves_little_by_little_still_displays_what_comes_close()
    {
        Sta.Run(() =>
        {
            var flow = Realize(Box("near", 100), Box("far", 1500));

            for (var x = 0; x <= 1000; x += 10)
            {
                Look(flow, new Viewport(-x, 0, 1));
                // At least what is within the display margin (300) minus the distance travelled without a new look (100).
                if (1500 < x + 800 + 200)
                    Assert.Equal(Visibility.Visible, Host(flow, "far").Visibility);
            }
        });
    }
}
