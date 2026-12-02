using System.Windows;
using System.Windows.Media;
using Wpflow.Core;
using Wpflow.Wpf;
using Rect = System.Windows.Rect;

namespace Wpflow.Wpf.Tests;

/// <summary>The minimap keeps its rectangles by blocks: only what changed is drawn again, and nothing stays outdated.</summary>
public class MiniMapTests
{
    private static List<Node> Row(int count) => Enumerable.Range(0, count)
        .Select(i => new Node($"n{i}", new XYPosition(i * 200, 0), Width: 100, Height: 40, FixedWidth: 100, FixedHeight: 40))
        .ToList();

    private static (FlowView Flow, MiniMap Map) Realize(int count, Action<MiniMap>? configure = null)
    {
        var flow = CustomizationTests.Realize(nodes: Row(count), edges: []);
        var map = new MiniMap { Flow = flow };
        configure?.Invoke(map);
        map.Measure(new Size(200, 150));
        map.Arrange(new Rect(0, 0, 200, 150));
        map.UpdateLayout();
        return (flow, map);
    }

    private static List<GeometryDrawing[]> Blocks(MiniMap map) =>
        map.NodeBlocks.Select(b => b.Children.Cast<GeometryDrawing>().ToArray()).ToList();

    private static Rect[] Drawn(MiniMap map) => Blocks(map).SelectMany(b => b).Select(d => d.Geometry.Bounds).ToArray();

    private static Rect[] Expected(FlowView flow) =>
        flow.AbsoluteNodes.Select(n => new Rect(n.Position.X, n.Position.Y, n.Width!.Value, n.Height!.Value)).ToArray();

    // A redrawn block holds new drawings; a kept one holds the same objects.
    private static bool[] Redrawn(List<GeometryDrawing[]> before, MiniMap map) =>
        Blocks(map).Select((block, i) => i >= before.Count || !block.SequenceEqual(before[i], ReferenceEqualityComparer.Instance)).ToArray();

    private static void Apply(FlowView flow, MiniMap map, NodeChange change)
    {
        flow.Nodes = Changes.Apply([change], flow.Nodes);
        flow.UpdateLayout();
        map.UpdateLayout();
    }

    [Fact]
    public void Panning_and_zooming_keep_every_rectangle()
    {
        Sta.Run(() =>
        {
            var (flow, map) = Realize(120);
            var before = Blocks(map);

            flow.Viewport = new Viewport(-40, 15, 1);
            map.UpdateLayout();
            flow.Viewport = new Viewport(-40, 15, 1.02);
            map.UpdateLayout();

            Assert.Equal(3, before.Count);
            Assert.Equal([false, false, false], Redrawn(before, map));
            Assert.Equal(Expected(flow), Drawn(map));
        });
    }

    [Fact]
    public void A_moved_node_redraws_only_its_block()
    {
        Sta.Run(() =>
        {
            var (flow, map) = Realize(120);
            var before = Blocks(map);

            Apply(flow, map, new NodePositionChange("n75", new XYPosition(15000, 20)));

            Assert.Equal([false, true, false], Redrawn(before, map));
            Assert.Equal(Expected(flow), Drawn(map));
        });
    }

    [Fact]
    public void Removals_and_additions_reach_the_right_rectangles()
    {
        Sta.Run(() =>
        {
            var (flow, map) = Realize(120);

            Apply(flow, map, new NodeRemoveChange("n10")); // every following rectangle shifts
            Assert.Equal(Expected(flow), Drawn(map));

            Apply(flow, map, new NodeAddChange(new Node("added", new XYPosition(33, 90), Width: 100, Height: 40)));
            Assert.Equal(Expected(flow), Drawn(map));

            flow.Nodes = flow.Nodes.Take(50).ToList(); // down to a single block
            flow.UpdateLayout();
            map.UpdateLayout();
            Assert.Single(Blocks(map));
            Assert.Equal(Expected(flow), Drawn(map));
        });
    }

    [Fact]
    public void A_selection_changes_the_color_of_its_rectangle()
    {
        Sta.Run(() =>
        {
            var (flow, map) = Realize(3);
            var plain = Blocks(map)[0][1].Brush;

            Apply(flow, map, new NodeSelectChange("n1", true));

            Assert.NotSame(plain, Blocks(map)[0][1].Brush);
            Assert.Same(plain, Blocks(map)[0][0].Brush);
        });
    }

    /// <summary>The delegate may read the state of the application: redrawing the minimap must ask it again.</summary>
    [Fact]
    public void A_color_that_depends_on_the_application_follows_it()
    {
        Sta.Run(() =>
        {
            Brush current = Brushes.Red;
            var (_, map) = Realize(120, m => m.NodeColor = n => n.Id == "n60" ? current : null);
            var before = Blocks(map);
            Assert.Same(Brushes.Red, before[1][10].Brush);

            current = Brushes.Blue;
            map.InvalidateVisual();
            map.UpdateLayout();

            Assert.Equal([false, true, false], Redrawn(before, map));
            Assert.Same(Brushes.Blue, Blocks(map)[1][10].Brush);
        });
    }
}
