using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Wpflow.Core;

namespace Wpflow.Wpf.Tests;

/// <summary>
///     With virtualization, the elements that come into the view are created by batches (see <c>FlowView.Pacing</c>): all of them
///     end up created, and a graph without virtualization is created at once.
/// </summary>
public class PacingTests
{
    private static List<Node> Nodes() => Enumerable.Range(0, 250)
        .Select(i => new Node($"n{i}", new XYPosition(i % 25 * 20, i / 25 * 20), InitialWidth: 10, InitialHeight: 10)).ToList();

    private static int Count<T>(DependencyObject root)
    {
        var count = root is T ? 1 : 0;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) count += Count<T>(VisualTreeHelper.GetChild(root, i));
        return count;
    }

    private static void Idle() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    [Fact]
    public void With_virtualization_the_nodes_come_by_batches_until_all_are_created()
    {
        Sta.Run(() =>
        {
            var flow = CustomizationTests.Realize(f => f.OnlyRenderVisibleElements = true, Nodes(), []);

            Assert.InRange(Count<NodeHost>(flow), 1, 249); // not all in one go
            Idle();
            flow.UpdateLayout();

            Assert.Equal(250, Count<NodeHost>(flow));
        });
    }

    [Fact]
    public void Without_virtualization_every_node_is_created_at_once()
    {
        Sta.Run(() => Assert.Equal(250, Count<NodeHost>(CustomizationTests.Realize(null, Nodes(), []))));
    }
}
