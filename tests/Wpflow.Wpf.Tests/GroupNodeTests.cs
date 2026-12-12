using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using Wpflow.Core;

namespace Wpflow.Wpf.Tests;

/// <summary><see cref="GroupNode" />: the nodes inside it follow it, and it stays behind them.</summary>
public class GroupNodeTests
{
    private static Node Sized(string id, double x, double y, double w, double h, string type = "default", bool selected = false) =>
        new(id, new XYPosition(x, y), type, FixedWidth: w, FixedHeight: h, Selected: selected);

    private static void Shown(IReadOnlyList<Node> nodes, Action<FlowView> check)
    {
        var flow = new FlowView { Style = (Style)Application.Current.TryFindResource(typeof(FlowView)) };
        var factory = new FrameworkElementFactory(typeof(GroupNode));
        factory.SetBinding(GroupNode.HeaderProperty, new Binding(nameof(Node.Data)));
        flow.Resources["wpflow-node-frame"] = new DataTemplate { VisualTree = factory };
        flow.Nodes = nodes;
        var window = new Window
        {
            Content = flow, Width = 820, Height = 640, Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false
        };
        window.Show();
        try
        {
            for (var i = 0; i < 4; i++)
            {
                flow.UpdateLayout();
                flow.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
            }

            check(flow);
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public void A_group_carries_the_nodes_inside_it_and_stays_behind_them() => Sta.Run(() => Shown(
    [
        Sized("in", 40, 60, 80, 40), // listed before the group: the group must still stay behind it
        Sized("g", 0, 0, 300, 200, "frame", selected: true) with { Data = "Group" },
        Sized("out", 400, 60, 80, 40)
    ], flow =>
    {
        NodeHost Host(string id) => FlowView.FindDescendants<NodeHost>(flow).Single(h => h.Node?.Id == id);
        Assert.NotNull(Host("g").Grouping);
        Assert.Null(Host("in").Grouping);
        Assert.True(Panel.GetZIndex(Host("g")) < Panel.GetZIndex(Host("in")), "the selected group comes in front of what it holds");
        Assert.Contains("Group", FlowView.FindDescendants<TextBlock>(Host("g")).Select(t => t.Text));

        flow.MoveSelectionByKeyboard(Key.Right, false);
        Assert.Equal(5, flow.GetNode("g")!.Position.X);
        Assert.Equal(45, flow.GetNode("in")!.Position.X);
        Assert.Equal(400, flow.GetNode("out")!.Position.X);

        Host("g").Grouping!.MovesContent = false;
        flow.MoveSelectionByKeyboard(Key.Right, false);
        Assert.Equal(10, flow.GetNode("g")!.Position.X);
        Assert.Equal(45, flow.GetNode("in")!.Position.X);
    }));
}
