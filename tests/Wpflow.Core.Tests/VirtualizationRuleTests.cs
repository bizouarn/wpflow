using Wpflow.Core;
using Presence = Wpflow.Core.VirtualizationRule.Presence;

namespace Wpflow.Core.Tests;

public class VirtualizationRuleTests
{
    private static readonly Rect Show = new(0, 0, 100, 100);
    private static readonly Rect Keep = new(-50, -50, 200, 200);

    private static Rect At(double x) => new(x, 10, 10, 10);

    private static string Name(Presence presence) => presence.ToString();

    [Theory]
    [InlineData(50, "Shown")]
    [InlineData(120, "Kept")]
    [InlineData(400, "Absent")]
    public void A_node_is_shown_kept_or_absent(double x, string expected) =>
        Assert.Equal(expected, Name(VirtualizationRule.OfNode(false, At(x), Show, Keep)));

    [Fact]
    public void A_selected_node_is_always_shown() =>
        Assert.Equal(Presence.Shown, VirtualizationRule.OfNode(true, At(4000), Show, Keep));

    [Theory]
    [InlineData(-400, 400, "Shown")]   // both ends far away, but the link crosses the view
    [InlineData(115, 130, "Kept")]
    [InlineData(400, 500, "Absent")]
    public void An_edge_follows_the_box_around_its_two_nodes(double from, double to, string expected) =>
        Assert.Equal(expected, Name(VirtualizationRule.OfEdge(At(from), At(to), Show, Keep)));

    [Theory]
    [InlineData(0, 0, 1, false)]
    [InlineData(99, 0, 1, false)]
    [InlineData(100, 0, 1, true)]
    [InlineData(0, -100, 1, true)]
    [InlineData(60, 0, 2, true)]    // 60 flow units are 120 pixels
    [InlineData(150, 0, 0.5, false)] // and 150 are 75
    public void The_elements_are_looked_at_again_once_the_view_has_travelled(double dx, double dy, double zoom, bool expected) =>
        Assert.Equal(expected, VirtualizationRule.NeedsRecheck(new Rect(0, 0, 800, 600), zoom, new Rect(dx, dy, 800, 600), zoom));

    [Fact]
    public void A_zoom_that_moves_an_edge_of_the_view_counts_as_travel()
    {
        var before = new Rect(0, 0, 800, 600);
        Assert.False(VirtualizationRule.NeedsRecheck(before, 1, new Rect(20, 15, 760, 570), 800d / 760));
        Assert.True(VirtualizationRule.NeedsRecheck(before, 1, new Rect(-200, -150, 1200, 900), 800d / 1200));
    }

    [Fact]
    public void The_distance_without_a_new_look_stays_below_the_display_margin() =>
        Assert.True(VirtualizationRule.RecheckDistance < Virtualization.ShowMargin / 2);

    [Fact]
    public void The_drawing_changes_only_when_an_element_appears_or_leaves_the_kept_zone()
    {
        Assert.True(VirtualizationRule.IsOutdated(false, Presence.Shown));
        Assert.True(VirtualizationRule.IsOutdated(true, Presence.Absent));
        Assert.False(VirtualizationRule.IsOutdated(true, Presence.Shown));
        Assert.False(VirtualizationRule.IsOutdated(true, Presence.Kept));
        Assert.False(VirtualizationRule.IsOutdated(false, Presence.Kept));
        Assert.False(VirtualizationRule.IsOutdated(false, Presence.Absent));
    }

    /// <summary>The presence of an edge is the same box as <see cref="GraphUtils.IsEdgeVisible" />, made once.</summary>
    [Theory]
    [InlineData(-400, 400)]   // crosses the view
    [InlineData(115, 130)]    // only in the kept zone
    [InlineData(400, 500)]    // far
    [InlineData(50, 50)]      // two nodes at the same place
    public void An_edge_is_shown_when_its_box_is_visible_and_kept_when_it_is_in_the_kept_zone(double from, double to)
    {
        var shown = GraphUtils.IsEdgeVisible(At(from), At(to), Show);
        var kept = GraphUtils.IsEdgeVisible(At(from), At(to), Keep);
        Assert.Equal(shown, VirtualizationRule.OfEdge(At(from), At(to), Show, Keep) == Presence.Shown);
        Assert.Equal(!shown && kept, VirtualizationRule.OfEdge(At(from), At(to), Show, Keep) == Presence.Kept);
    }

    [Fact]
    public void A_flat_edge_between_two_nodes_on_a_line_can_still_be_seen()
    {
        var flat = new Rect(10, 50, 0, 0);
        Assert.Equal(Presence.Shown, VirtualizationRule.OfEdge(flat, flat, Show, Keep));
    }
}
