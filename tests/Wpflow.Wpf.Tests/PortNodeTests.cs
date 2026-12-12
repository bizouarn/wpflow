using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using Wpflow.Core;

namespace Wpflow.Wpf.Tests;

/// <summary>Ports as ViewModels: <see cref="PortNode" /> shows them, and an edge ViewModel that holds two of them ends on their handles.</summary>
public class PortNodeTests
{
    public sealed class PortVm(string title)
    {
        public string Title { get; } = title;
        public override string ToString() => Title;
    }

    public sealed class OperationVm(string id, double x)
    {
        public string Id { get; } = id;
        public double X { get; set; } = x;
        public double Y { get; set; }
        public string Title => "Operation " + Id;
        public ObservableCollection<PortVm> Inputs { get; } = [new("in 1"), new("in 2")];
        public ObservableCollection<PortVm> Outputs { get; } = [new("out")];
    }

    public sealed class LinkVm(PortVm source, PortVm target)
    {
        public object Source { get; set; } = source;
        public object Target { get; set; } = target;
    }

    private static DataTemplate PortNodeTemplate()
    {
        var factory = new FrameworkElementFactory(typeof(PortNode));
        factory.SetBinding(PortNode.HeaderProperty, new Binding(nameof(OperationVm.Title)));
        factory.SetBinding(PortNode.InputsProperty, new Binding(nameof(OperationVm.Inputs)));
        factory.SetBinding(PortNode.OutputsProperty, new Binding(nameof(OperationVm.Outputs)));
        return new DataTemplate(typeof(OperationVm)) { VisualTree = factory };
    }

    private static void Shown(Action<FlowView> check)
    {
        var flow = new FlowView { Style = (Style)Application.Current.TryFindResource(typeof(FlowView)) };
        flow.Resources[new DataTemplateKey(typeof(OperationVm))] = PortNodeTemplate();
        var window = new Window
        {
            Content = flow, Width = 820, Height = 640, Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false
        };
        window.Show();
        try
        {
            check(flow);
        }
        finally
        {
            window.Close();
        }
    }

    private static void Flush(FlowView flow)
    {
        for (var i = 0; i < 3; i++)
        {
            flow.UpdateLayout();
            flow.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
        }
    }

    [Fact]
    public void An_edge_between_two_ports_ends_on_their_handles() => Sta.Run(() => Shown(flow =>
    {
        var a = new OperationVm("a", 0);
        var b = new OperationVm("b", 400);
        flow.NodesSource = new ObservableCollection<OperationVm> { a, b };
        flow.EdgesSource = new ObservableCollection<LinkVm> { new(a.Outputs[0], b.Inputs[1]) };
        Flush(flow);

        var host = FlowView.FindDescendants<NodeHost>(flow).Single(h => h.Node?.Id == "b");
        Assert.Contains(host.Handles, h => h.Id == FlowPorts.IdOf(b.Inputs[0]) && h.Type == HandleType.Target);
        var handle = FlowView.FindDescendants<Handle>(host).Single(h => h.Port == b.Inputs[1]);
        var shown = handle.TransformToAncestor(flow).Transform(new Point(handle.ActualWidth / 2, handle.ActualHeight / 2));
        var path = Assert.Single(FlowView.FindDescendants<EdgeVisual>(flow)).PathData!;
        Geometry.Parse(path).GetFlattenedPathGeometry().GetPointAtFractionLength(1, out var end, out _);
        var drawn = flow.FlowToScreen(new XYPosition(end.X, end.Y));

        Assert.True((drawn - shown).Length <= handle.ActualWidth / 2 + 1, $"the edge ends at {drawn}, the second input is at {shown}");
    }));

    [Fact]
    public void Handles_show_whether_an_edge_ends_at_them_and_disconnecting_one_deletes_its_edges() => Sta.Run(() => Shown(flow =>
    {
        var a = new OperationVm("a", 0);
        var b = new OperationVm("b", 400);
        var links = new ObservableCollection<LinkVm> { new(a.Outputs[0], b.Inputs[1]) };
        flow.NodesSource = new ObservableCollection<OperationVm> { a, b };
        flow.EdgesSource = links;
        Flush(flow);

        string Connected() => string.Join(",", FlowView.FindDescendants<Handle>(flow).Where(h => h.IsConnected).Select(h => ((PortVm)h.Port!).Title));
        Assert.Equal("out,in 2", Connected());

        Assert.False(flow.DisconnectHandle("b", FlowPorts.IdOf(b.Inputs[0]), HandleType.Target).Result); // no edge there
        Assert.True(flow.DisconnectHandle("b", FlowPorts.IdOf(b.Inputs[1]), HandleType.Target).Result);
        Flush(flow);
        Assert.Empty(links);
        Assert.Empty(flow.Edges);
        Assert.Equal("", Connected());

        links.Add(new LinkVm(a.Outputs[0], b.Inputs[0]));
        Flush(flow);
        Assert.Equal("out,in 1", Connected());
    }));

    [Fact]
    public void A_port_node_shows_the_header_and_a_label_per_port() => Sta.Run(() => Shown(flow =>
    {
        flow.NodesSource = new ObservableCollection<OperationVm> { new("a", 0) };
        Flush(flow);

        var texts = FlowView.FindDescendants<System.Windows.Controls.TextBlock>(flow).Select(t => t.Text).ToList();
        Assert.Contains("Operation a", texts);
        Assert.Contains("in 2", texts);
        Assert.Contains("out", texts);
        Assert.Equal(3, FlowView.FindDescendants<Handle>(flow).Count());
    }));
}
