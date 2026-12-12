using System.Windows;
using System.Windows.Media;
using Wpflow.Core;

namespace Wpflow.Wpf.Tests;

/// <summary><see cref="KnotNode" /> and <see cref="FlowView.SplitEdge" />: a reroute point that an edge passes through.</summary>
public class KnotNodeTests
{
    private static void Shown(Action<FlowView> check)
    {
        var flow = new FlowView
        {
            Style = (Style)Application.Current.TryFindResource(typeof(FlowView)),
            Nodes =
            [
                new Node("a", new XYPosition(0, 0), "input", "A", SourcePosition: Position.Right),
                new Node("b", new XYPosition(400, 0), "output", "B", TargetPosition: Position.Left)
            ],
            Edges = [new Edge("e", "a", "b", MarkerEnd: EdgeMarker.Arrow)]
        };
        var window = new Window
        {
            Content = flow, Width = 820, Height = 640, Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false
        };
        window.Show();
        try
        {
            Flush(flow);
            check(flow);
        }
        finally
        {
            window.Close();
        }
    }

    private static void Flush(FlowView flow)
    {
        for (var i = 0; i < 4; i++)
        {
            flow.UpdateLayout();
            flow.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
        }
    }

    [Fact]
    public void SplitEdge_puts_a_knot_that_both_halves_of_the_edge_go_through() => Sta.Run(() => Shown(flow =>
    {
        var at = new XYPosition(250, 120);
        var id = flow.SplitEdge("e", at);
        Flush(flow);

        Assert.Equal("knot-1", id);
        Assert.Equal(EdgeSplitting.KnotType, flow.GetNode(id!)!.Type);
        Assert.Equal(["e", "e-2"], flow.Edges.Select(e => e.Id));
        var host = FlowView.FindDescendants<NodeHost>(flow).Single(h => h.Node?.Id == id);
        Assert.Single(FlowView.FindDescendants<KnotNode>(host));

        // Both halves meet at the center of the dot.
        foreach (var visual in FlowView.FindDescendants<EdgeVisual>(flow))
        {
            var geometry = Geometry.Parse(visual.PathData!).GetFlattenedPathGeometry();
            geometry.GetPointAtFractionLength(visual.EdgeId == "e" ? 1 : 0, out var end, out _);
            Assert.True(Math.Abs(end.X - at.X) <= 1.5 && Math.Abs(end.Y - at.Y) <= 1.5, $"{visual.EdgeId} ends at {end}, the knot is at {at}");
        }

        flow.Undo();
        Assert.Equal(["e"], flow.Edges.Select(e => e.Id));
        Assert.Null(flow.GetNode(id!));
        Assert.Equal("b", flow.Edges[0].Target);

        flow.Gestures = FlowGestureMap.Default with { SplitEdge = FlowGesture.DoubleClick };
        flow.IsLocked = true;
        Assert.Null(flow.SplitEdge("e", at)); // a locked view does not change
    }));
}
