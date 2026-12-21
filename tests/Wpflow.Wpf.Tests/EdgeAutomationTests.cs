using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using Wpflow.Core;

namespace Wpflow.Wpf.Tests;

public class EdgeAutomationTests
{
    private static AutomationPeer PeerOf(FlowView flow, string edgeId) =>
        UIElementAutomationPeer.CreatePeerForElement(FlowView.FindDescendants<EdgeVisual>(flow).Single(v => v.EdgeId == edgeId));

    [Fact]
    public void An_edge_has_a_peer_with_a_default_name_and_its_id()
    {
        Sta.Run(() =>
        {
            var flow = CustomizationTests.Realize();

            var peer = Assert.IsType<EdgeAutomationPeer>(PeerOf(flow, "e"));
            Assert.Equal("Edge from a to b", peer.GetName());
            Assert.Equal("edge-e", peer.GetAutomationId());
            Assert.Equal(AutomationControlType.ListItem, peer.GetAutomationControlType());
            Assert.Equal("Edge", peer.GetClassName());
        });
    }

    [Fact]
    public void The_peer_name_follows_the_aria_label_then_the_provider()
    {
        Sta.Run(() =>
        {
            var flow = CustomizationTests.Realize(f => f.EdgeAriaLabelProvider = e => $"Wire {e.Id}",
                edges: [new Edge("e", "a", "b"), new Edge("own", "b", "a") { AriaLabel = "Return wire" }]);

            Assert.Equal("Wire e", PeerOf(flow, "e").GetName());
            Assert.Equal("Return wire", PeerOf(flow, "own").GetName());
        });
    }

    [Fact]
    public void The_peer_selects_and_deselects_its_edge()
    {
        Sta.Run(() =>
        {
            var flow = CustomizationTests.Realize(edges: [new Edge("e", "a", "b"), new Edge("f", "b", "a")]);
            var e = (ISelectionItemProvider)PeerOf(flow, "e").GetPattern(PatternInterface.SelectionItem)!;
            var f = (ISelectionItemProvider)PeerOf(flow, "f").GetPattern(PatternInterface.SelectionItem)!;

            e.Select();
            Assert.True(e.IsSelected);
            f.AddToSelection();
            Assert.Equal(["e", "f"], flow.Edges.Where(x => x.Selected).Select(x => x.Id));
            e.RemoveFromSelection();
            Assert.False(e.IsSelected);
            Assert.True(f.IsSelected);
        });
    }

    [Fact]
    public void The_edges_are_children_of_the_surface_peer()
    {
        Sta.Run(() =>
        {
            var flow = CustomizationTests.Realize();
            var surface = UIElementAutomationPeer.CreatePeerForElement(flow);

            Assert.Contains(Descendants(surface), p => p is EdgeAutomationPeer { EdgeId: "e" });
        });

        static IEnumerable<AutomationPeer> Descendants(AutomationPeer peer)
        {
            foreach (var child in peer.GetChildren() ?? [])
            {
                yield return child;
                foreach (var d in Descendants(child)) yield return d;
            }
        }
    }

    [Fact]
    public void A_template_edge_has_the_same_peer()
    {
        Sta.Run(() =>
        {
            var template = new System.Windows.DataTemplate { VisualTree = new System.Windows.FrameworkElementFactory(typeof(System.Windows.Controls.Border)) };
            var flow = CustomizationTests.Realize(f => f.Resources["wpflow-edge-template-fancy"] = template,
                edges: [new Edge("e", "a", "b", Type: "fancy")]);

            var visual = Assert.Single(FlowView.FindDescendants<EdgeTemplateVisual>(flow));
            var peer = Assert.IsType<EdgeAutomationPeer>(UIElementAutomationPeer.CreatePeerForElement(visual));
            Assert.Equal("Edge from a to b", peer.GetName());
            Assert.Equal(AutomationProperties.GetAutomationId(visual) is { Length: > 0 } id ? id : "edge-e", peer.GetAutomationId());
        });
    }
}
