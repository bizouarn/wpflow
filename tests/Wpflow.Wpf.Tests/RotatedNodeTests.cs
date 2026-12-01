using System.Windows;
using System.Windows.Media;
using Wpflow.Core;
using Wpflow.Wpf;

namespace Wpflow.Wpf.Tests;

/// <summary>In the real view, the edge of a rotated node ends at the handle as it is displayed.</summary>
public class RotatedNodeTests
{
    [Theory]
    [InlineData(35)]
    [InlineData(90)]
    [InlineData(-120)]
    public void The_drawn_edge_ends_on_the_displayed_handle(double rotation) => Sta.Run(() =>
    {
        var flow = CustomizationTests.Realize();
        // Handles are only measured in a displayed window: off screen, without taking the focus.
        var window = new Window
        {
            Content = flow, Width = 820, Height = 640, Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false
        };
        window.Show();
        try
        {
            Check(flow, rotation);
        }
        finally
        {
            window.Close();
        }
    });

    private static void Check(FlowView flow, double rotation)
    {
        Flush(flow); // the handles are measured after the layout

        flow.UpdateNode("b", n => n with { Rotation = rotation });
        Flush(flow);

        var host = FlowView.FindDescendants<NodeHost>(flow).Single(h => h.Node?.Id == "b");
        Assert.NotEmpty(host.Handles); // without them, the edge would target the side of the node and the test would prove nothing
        var handle = FlowView.FindDescendants<Handle>(host).Single(h => h.Type == HandleType.Target);
        // The transformation to the view includes the rotation of the node.
        var shown = handle.TransformToAncestor(flow).Transform(new Point(handle.ActualWidth / 2, handle.ActualHeight / 2));
        var path = Assert.Single(FlowView.FindDescendants<EdgeVisual>(flow)).PathData!;
        Geometry.Parse(path).GetFlattenedPathGeometry().GetPointAtFractionLength(1, out var end, out _);
        var drawn = flow.FlowToScreen(new XYPosition(end.X, end.Y));

        var gap = (drawn - shown).Length;
        Assert.True(gap <= handle.ActualWidth / 2 + 1, $"at {rotation}°: {gap:0.0} px between the edge {drawn} and the handle {shown}");
    }

    private static void Flush(FlowView flow)
    {
        flow.UpdateLayout();
        flow.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
        flow.UpdateLayout();
    }
}
