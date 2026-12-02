using Wpflow.Core;
using Wpflow.Wpf;

namespace Wpflow.Wpf.Tests;

/// <summary>
///     With virtualization, the nodes far from the first view are never created, so never measured: a node that announces its size
///     (<c>InitialWidth</c>/<c>InitialHeight</c>) must be enough for the initial fitting (as in Blazor).
/// </summary>
public class FitOnInitTests
{
    private static List<Node> Grid(bool announced) => Enumerable.Range(0, 144)
        .Select(i => new Node($"n{i}", new XYPosition(i % 12 * 300, i / 12 * 200),
            InitialWidth: announced ? 100 : null, InitialHeight: announced ? 40 : null)).ToList();

    private static FlowView Open(bool announced) => CustomizationTests.Realize(
        f =>
        {
            f.OnlyRenderVisibleElements = true;
            f.FitViewOnInit = true;
            f.FitViewOptions = new FitViewOptions(MinZoom: 1, MaxZoom: 1);
        },
        Grid(announced), []);

    [Fact]
    public void Nodes_with_an_announced_size_are_fitted_without_the_far_ones_being_measured()
    {
        Sta.Run(() =>
        {
            var flow = Open(announced: true);

            Assert.NotEqual(new Viewport(0, 0, 1), flow.Viewport);
        });
    }

    [Fact]
    public void Nodes_without_a_size_are_not_fitted_before_they_are_all_measured()
    {
        Sta.Run(() =>
        {
            var flow = Open(announced: false);

            Assert.Equal(new Viewport(0, 0, 1), flow.Viewport);
        });
    }
}
