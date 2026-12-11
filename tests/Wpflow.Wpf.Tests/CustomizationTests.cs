using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Rect = System.Windows.Rect;
using Path = System.Windows.Shapes.Path;
using Wpflow.Core;

namespace Wpflow.Wpf.Tests;

public class CustomizationTests
{
    internal static FlowView Realize(Action<FlowView>? configure = null, IReadOnlyList<Node>? nodes = null, IReadOnlyList<Edge>? edges = null)
    {
        // Outside a window, the default style (theme) is not applied by itself: we take it from the application's resources.
        var flow = new FlowView { Width = 800, Height = 600, Style = (Style)Application.Current.TryFindResource(typeof(FlowView)) };
        configure?.Invoke(flow);
        flow.Measure(new Size(800, 600));
        flow.Arrange(new Rect(0, 0, 800, 600));
        flow.UpdateLayout();
        flow.Nodes = nodes ??
        [
            new Node("a", new XYPosition(0, 0), Width: 100, Height: 40, FixedWidth: 100, FixedHeight: 40),
            new Node("b", new XYPosition(300, 100), Width: 100, Height: 40, FixedWidth: 100, FixedHeight: 40)
        ];
        flow.Edges = edges ?? [new Edge("e", "a", "b")];
        flow.UpdateLayout();
        return flow;
    }

    private static DataTemplate Template(string text)
    {
        var factory = new FrameworkElementFactory(typeof(TextBlock));
        factory.SetValue(TextBlock.TextProperty, text);
        return new DataTemplate { VisualTree = factory };
    }

    [Fact]
    public void Built_in_node_types_can_be_redefined_by_resources()
    {
        Sta.Run(() =>
        {
            var flow = Realize(f => f.Resources["wpflow-node-default"] = Template("CUSTOM"));

            var texts = FlowView.FindDescendants<NodeHost>(flow).SelectMany(FlowView.FindDescendants<TextBlock>).Select(t => t.Text);
            Assert.Contains("CUSTOM", texts);
        });
    }

    private class CardVm
    {
        public string Title { get; init; } = "";
    }

    private sealed class SpecialCardVm : CardVm;

    private static DataTemplate TypedTemplate(Type type)
    {
        var factory = new FrameworkElementFactory(typeof(TextBlock));
        factory.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(CardVm.Title)));
        return new DataTemplate(type) { VisualTree = factory };
    }

    private static void AddTyped(FlowView flow, Type type) => flow.Resources[new DataTemplateKey(type)] = TypedTemplate(type);

    private static NodeHost HostOf(FlowView flow, string id) => FlowView.FindDescendants<NodeHost>(flow).Single(h => h.Node!.Id == id);

    private static TextBlock? TypedText(NodeHost host) =>
        FlowView.FindDescendants<TextBlock>(host).FirstOrDefault(t => t.DataContext is CardVm);

    [Fact]
    public void Node_data_is_rendered_with_the_template_of_its_type()
    {
        Sta.Run(() =>
        {
            var vm = new CardVm { Title = "Volume" };
            var flow = Realize(f => AddTyped(f, typeof(CardVm)),
                nodes: [new Node("a", new XYPosition(0, 0), "default", vm), new Node("b", new XYPosition(300, 0), "default", "plain")]);

            var host = HostOf(flow, "a");
            Assert.Same(vm, host.Content); // the DataContext of the template is the ViewModel, not the Node
            Assert.Equal("Volume", TypedText(host)?.Text);
            Assert.Null(TypedText(HostOf(flow, "b"))); // other data keeps the default node
        });
    }

    [Fact]
    public void A_template_of_a_base_class_applies_to_derived_data()
    {
        Sta.Run(() =>
        {
            var flow = Realize(f => AddTyped(f, typeof(CardVm)),
                nodes: [new Node("a", new XYPosition(0, 0), "default", new SpecialCardVm { Title = "Derived" })]);

            Assert.Equal("Derived", TypedText(HostOf(flow, "a"))?.Text);
        });
    }

    [Fact]
    public void A_keyed_node_type_template_wins_over_the_data_type()
    {
        Sta.Run(() =>
        {
            var flow = Realize(f =>
            {
                AddTyped(f, typeof(CardVm));
                f.Resources["wpflow-node-card"] = Template("KEYED");
            }, nodes: [new Node("a", new XYPosition(0, 0), "card", new CardVm { Title = "Volume" })]);

            var host = HostOf(flow, "a");
            Assert.IsType<Node>(host.Content);
            Assert.Contains(FlowView.FindDescendants<TextBlock>(host), t => t.Text == "KEYED");
        });
    }

    [Fact]
    public void String_data_ignores_an_implicit_string_template()
    {
        Sta.Run(() =>
        {
            var flow = Realize(f => f.Resources[new DataTemplateKey(typeof(string))] = Template("HIJACKED"),
                nodes: [new Node("a", new XYPosition(0, 0), "default", "Start")]);

            var texts = FlowView.FindDescendants<TextBlock>(HostOf(flow, "a")).Select(t => t.Text).ToList();
            Assert.Contains("Start", texts);
            Assert.DoesNotContain("HIJACKED", texts);
        });
    }

    [Fact]
    public void Changing_the_data_type_switches_the_template_and_a_new_record_keeps_it()
    {
        Sta.Run(() =>
        {
            var vm = new CardVm { Title = "Volume" };
            var flow = Realize(f => AddTyped(f, typeof(CardVm)), nodes: [new Node("a", new XYPosition(0, 0), "default", "plain")]);
            Assert.Null(TypedText(HostOf(flow, "a")));

            flow.Nodes = [new Node("a", new XYPosition(0, 0), "default", vm)];
            flow.UpdateLayout();
            var text = TypedText(HostOf(flow, "a"));
            Assert.Equal("Volume", text?.Text);

            flow.Nodes = [new Node("a", new XYPosition(50, 0), "default", vm)]; // a move: same data, same visual
            flow.UpdateLayout();
            Assert.Same(text, TypedText(HostOf(flow, "a")));

            flow.Nodes = [new Node("a", new XYPosition(50, 0), "default", "plain again")];
            flow.UpdateLayout();
            Assert.Null(TypedText(HostOf(flow, "a")));
        });
    }

    [Fact]
    public void Nodes_source_view_models_are_rendered_with_the_template_of_their_type()
    {
        Sta.Run(() =>
        {
            var vm = new NodeVm { Id = "a", Title = "From source" };
            var flow = new FlowView { Width = 800, Height = 600, Style = (Style)Application.Current.TryFindResource(typeof(FlowView)) };
            flow.Resources[new DataTemplateKey(typeof(NodeVm))] = TypedTemplate(typeof(NodeVm));
            flow.NodesSource = new System.Collections.ObjectModel.ObservableCollection<NodeVm> { vm };
            flow.Measure(new Size(800, 600));
            flow.Arrange(new Rect(0, 0, 800, 600));
            flow.UpdateLayout();

            var host = HostOf(flow, "a");
            Assert.Same(vm, host.Content);
            var text = FlowView.FindDescendants<TextBlock>(host).Single(t => t.DataContext == vm);
            Assert.Equal("From source", text.Text);
            vm.Title = "Renamed"; // a live binding on the ViewModel, without the Data. prefix
            Assert.Equal("Renamed", text.Text);
        });
    }

    private static FlowView RealizeSource(Action<FlowView> configure)
    {
        var flow = new FlowView { Width = 800, Height = 600, Style = (Style)Application.Current.TryFindResource(typeof(FlowView)) };
        configure(flow);
        flow.Measure(new Size(800, 600));
        flow.Arrange(new Rect(0, 0, 800, 600));
        flow.UpdateLayout();
        return flow;
    }

    [Fact]
    public void With_nodes_source_a_keyed_template_gets_the_view_model()
    {
        Sta.Run(() =>
        {
            var vm = new NodeVm { Id = "a", Kind = "card", Title = "From source" };
            var flow = RealizeSource(f =>
            {
                f.Resources["wpflow-node-card"] = TypedTemplate(typeof(NodeVm));
                f.NodeMapping = new NodeMapping { TypePath = "Kind" };
                f.NodesSource = new System.Collections.ObjectModel.ObservableCollection<NodeVm> { vm };
            });

            var host = HostOf(flow, "a");
            Assert.Same(vm, host.Content);
            var text = FlowView.FindDescendants<TextBlock>(host).Single(t => t.DataContext == vm);
            Assert.Equal("From source", text.Text); // {Binding Title}, without Data.
            vm.X = 40; // a move projects a new record: the same ViewModel, the same visual
            Assert.Equal(40, flow.Nodes[0].Position.X);
            flow.UpdateLayout();
            Assert.Same(text, FlowView.FindDescendants<TextBlock>(HostOf(flow, "a")).Single(t => t.DataContext == vm));
        });
    }

    [Fact]
    public void With_a_data_path_a_keyed_template_gets_the_mapped_data()
    {
        Sta.Run(() =>
        {
            var vm = new NodeVm { Id = "a", Kind = "card", Title = "Mapped" };
            var flow = RealizeSource(f =>
            {
                f.Resources["wpflow-node-card"] = Template("CARD");
                f.NodeMapping = new NodeMapping { TypePath = "Kind", DataPath = "Title" };
                f.NodesSource = new System.Collections.ObjectModel.ObservableCollection<NodeVm> { vm };
            });

            Assert.Equal("Mapped", HostOf(flow, "a").Content);
        });
    }

    [Fact]
    public void Removing_the_source_gives_the_node_back_to_the_templates()
    {
        Sta.Run(() =>
        {
            var vm = new NodeVm { Id = "a", Kind = "card", Title = "T" };
            var flow = RealizeSource(f =>
            {
                f.Resources["wpflow-node-card"] = Template("CARD");
                f.NodeMapping = new NodeMapping { TypePath = "Kind" };
                f.NodesSource = new System.Collections.ObjectModel.ObservableCollection<NodeVm> { vm };
            });
            Assert.Same(vm, HostOf(flow, "a").Content);

            flow.NodesSource = null;
            flow.UpdateLayout();
            Assert.IsType<Node>(HostOf(flow, "a").Content);
        });
    }

    [Fact]
    public void Without_a_source_a_keyed_template_still_gets_the_node()
    {
        Sta.Run(() =>
        {
            var flow = Realize(f => f.Resources["wpflow-node-card"] = Template("CARD"),
                nodes: [new Node("a", new XYPosition(0, 0), "card", new CardVm { Title = "x" })]);

            Assert.IsType<Node>(HostOf(flow, "a").Content);
        });
    }

    private sealed class PlacedVm : INotifyPropertyChanged
    {
        private Point _location;
        public string Id { get; init; } = "";

        public Point Location
        {
            get => _location;
            set
            {
                _location = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Location)));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    /// <summary>No Id: a link is only its two ends.</summary>
    private sealed record BareLink(string Source, string Target);

    [Fact]
    public void A_wpf_point_is_the_position_and_links_need_no_id()
    {
        Sta.Run(() =>
        {
            var vm = new PlacedVm { Id = "a", Location = new Point(10, 20) };
            var flow = RealizeSource(f =>
            {
                f.NodeMapping = new NodeMapping { PositionPath = "Location" };
                f.NodesSource = new System.Collections.ObjectModel.ObservableCollection<PlacedVm>
                    { vm, new() { Id = "b", Location = new Point(300, 0) } };
                f.EdgesSource = new System.Collections.ObjectModel.ObservableCollection<BareLink> { new("a", "b") };
            });
            Assert.Equal(new XYPosition(10, 20), flow.Nodes[0].Position);
            var edge = Assert.Single(flow.Edges); // not drawn: outside a window, the nodes are never measured
            Assert.False(string.IsNullOrEmpty(edge.Id));
            Assert.Equal(("a", "b"), (edge.Source, edge.Target));

            flow.ApplyNodeChanges([new NodePositionChange("a", new XYPosition(40, 60))]);

            Assert.Equal(new Point(40, 60), vm.Location);
        });
    }

    [Fact]
    public void Custom_edge_type_uses_the_path_provider_from_resources()
    {
        Sta.Run(() =>
        {
            var provider = new DelegateEdgePathProvider(g => new EdgePath($"M{g.Source.X},{g.Source.Y} L{g.Target.X},{g.Source.Y} L{g.Target.X},{g.Target.Y}", 1, 2, 0, 0));
            var flow = Realize(f => f.Resources["wpflow-edge-elbow"] = provider, edges: [new Edge("e", "a", "b", Type: "elbow")]);

            var visual = Assert.Single(FlowView.FindDescendants<EdgeVisual>(flow));
            Assert.Matches(@"^M[\d.]+,[\d.]+ L[\d.]+,[\d.]+ L[\d.]+,[\d.]+$", visual.PathData);
        });
    }

    [Fact]
    public void A_built_in_edge_type_can_be_overridden()
    {
        Sta.Run(() =>
        {
            var flow = Realize(f => f.Resources["wpflow-edge-straight"] = new DelegateEdgePathProvider(_ => new EdgePath("M0,0 L1,1", 0, 0, 0, 0)),
                edges: [new Edge("e", "a", "b", Type: "straight")]);

            Assert.Equal("M0,0 L1,1", Assert.Single(FlowView.FindDescendants<EdgeVisual>(flow)).PathData);
        });
    }

    [Fact]
    public void Edge_template_renders_the_edge_with_a_context()
    {
        Sta.Run(() =>
        {
            var flow = Realize(f => f.Resources["wpflow-edge-template-fancy"] = Template("edge"),
                edges: [new Edge("e", "a", "b", Type: "fancy"), new Edge("plain", "a", "b")]);

            var templated = Assert.Single(FlowView.FindDescendants<EdgeTemplateVisual>(flow));
            var context = Assert.IsType<EdgeRenderContext>(templated.Content);
            Assert.Equal("e", context.Edge.Id);
            Assert.StartsWith("M", context.PathData);
            Assert.Single(FlowView.FindDescendants<EdgeVisual>(flow)); // the other edge keeps the direct rendering
        });
    }

    private static DataTemplate ModelTemplate(Type type)
    {
        var factory = new FrameworkElementFactory(typeof(TextBlock));
        factory.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Model." + nameof(CardVm.Title)));
        return new DataTemplate(type) { VisualTree = factory };
    }

    private static EdgeRenderContext ContextOf(FlowView flow, string id) =>
        (EdgeRenderContext)FlowView.FindDescendants<EdgeTemplateVisual>(flow).Single(v => v.EdgeId == id).Content;

    [Fact]
    public void Edge_data_is_rendered_with_the_template_of_its_type()
    {
        Sta.Run(() =>
        {
            var vm = new SpecialCardVm { Title = "Cable" };
            var flow = Realize(f => f.Resources[new DataTemplateKey(typeof(CardVm))] = ModelTemplate(typeof(CardVm)),
                edges: [new Edge("e", "a", "b", Data: vm), new Edge("plain", "a", "b", Data: "text")]);

            var context = ContextOf(flow, "e"); // a base class template applies to derived data
            Assert.Same(vm, context.Model);
            Assert.StartsWith("M", context.PathData);
            var visual = FlowView.FindDescendants<EdgeTemplateVisual>(flow).Single();
            Assert.Contains(FlowView.FindDescendants<TextBlock>(visual), t => t.Text == "Cable"); // {Binding Model.Title}
            Assert.Single(FlowView.FindDescendants<EdgeVisual>(flow)); // a string keeps the direct rendering
        });
    }

    [Fact]
    public void A_keyed_edge_template_wins_over_the_data_type()
    {
        Sta.Run(() =>
        {
            var keyed = Template("KEYED");
            var flow = Realize(f =>
            {
                f.Resources[new DataTemplateKey(typeof(CardVm))] = ModelTemplate(typeof(CardVm));
                f.Resources["wpflow-edge-template-fancy"] = keyed;
            }, edges: [new Edge("e", "a", "b", Type: "fancy", Data: new CardVm())]);

            Assert.Same(keyed, FlowView.FindDescendants<EdgeTemplateVisual>(flow).Single().ContentTemplate);
        });
    }

    [Fact]
    public void Changing_the_edge_data_switches_between_template_and_direct_rendering()
    {
        Sta.Run(() =>
        {
            var flow = Realize(f => f.Resources[new DataTemplateKey(typeof(CardVm))] = ModelTemplate(typeof(CardVm)));
            Assert.Single(FlowView.FindDescendants<EdgeVisual>(flow));

            flow.Edges = [new Edge("e", "a", "b", Data: new CardVm { Title = "T" })];
            Assert.Empty(FlowView.FindDescendants<EdgeVisual>(flow));
            Assert.Single(FlowView.FindDescendants<EdgeTemplateVisual>(flow));

            flow.Edges = [new Edge("e", "a", "b")];
            Assert.Single(FlowView.FindDescendants<EdgeVisual>(flow));
            Assert.Empty(FlowView.FindDescendants<EdgeTemplateVisual>(flow));
        });
    }

    private sealed class CableVm : CardVm, INotifyPropertyChanged
    {
        public string Source { get; init; } = "";
        public string Target { get; init; } = "";
        public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
    }

    [Fact]
    public void Edges_source_view_models_choose_the_template_and_are_the_model()
    {
        Sta.Run(() =>
        {
            var vm = new CableVm { Source = "a", Target = "b", Title = "From source" };
            var flow = Realize(f => f.Resources[new DataTemplateKey(typeof(CableVm))] = ModelTemplate(typeof(CableVm)));
            flow.EdgesSource = new System.Collections.ObjectModel.ObservableCollection<CableVm> { vm };
            flow.UpdateLayout();

            var visual = Assert.Single(FlowView.FindDescendants<EdgeTemplateVisual>(flow));
            var context = Assert.IsType<EdgeRenderContext>(visual.Content);
            Assert.Same(vm, context.Model); // the ViewModel, although Edge.Data stays empty without DataPath
            Assert.Null(context.Edge.Data);
            Assert.Contains(FlowView.FindDescendants<TextBlock>(visual), t => t.Text == "From source");
        });
    }

    [Fact]
    public void Changing_an_edge_type_switches_the_rendering_mode()
    {
        Sta.Run(() =>
        {
            var flow = Realize(f => f.Resources["wpflow-edge-template-fancy"] = Template("edge"));
            Assert.Single(FlowView.FindDescendants<EdgeVisual>(flow));

            flow.Edges = [new Edge("e", "a", "b", Type: "fancy")];
            Assert.Empty(FlowView.FindDescendants<EdgeVisual>(flow));
            Assert.Single(FlowView.FindDescendants<EdgeTemplateVisual>(flow));
        });
    }

    [Fact]
    public void Custom_marker_comes_from_a_geometry_resource()
    {
        Sta.Run(() =>
        {
            var flow = Realize(f => f.Resources["wpflow-marker-dot"] = Geometry.Parse("M-6,0 A3,3 0 1 1 0,0 A3,3 0 1 1 -6,0 Z"),
                edges: [new Edge("e", "a", "b", MarkerEndKey: "dot"), new Edge("f", "a", "b", MarkerEndKey: "absent")]);

            var visuals = FlowView.FindDescendants<EdgeVisual>(flow).ToDictionary(v => v.EdgeId);
            Assert.True(visuals["e"].HasCustomEndMarker);
            Assert.False(visuals["f"].HasCustomEndMarker); // unknown key: falls back to MarkerEnd
        });
    }

    [Fact]
    public void Closed_marker_geometries_are_filled_open_ones_are_not()
    {
        Sta.Run(() =>
        {
            Assert.True(MarkerShape.From(Geometry.Parse("M-6,-4 L0,0 L-6,4 Z")).Filled);
            Assert.True(MarkerShape.From(new EllipseGeometry(new Point(-3, 0), 3, 3)).Filled);
            Assert.False(MarkerShape.From(Geometry.Parse("M-6,-4 L0,0 L-6,4")).Filled);
        });
    }

    [Fact]
    public void Label_template_can_be_chosen_per_edge_type()
    {
        Sta.Run(() =>
        {
            var flow = Realize(f => f.Resources["wpflow-edge-label-fancy"] = Template("LABEL"),
                edges: [new Edge("e", "a", "b", Type: "fancy"), new Edge("plain", "a", "b")]);

            var label = Assert.Single(FlowView.FindDescendants<EdgeLabel>(flow));
            Assert.Equal("e", label.EdgeId); // only the "fancy" type has a label
        });
    }

    [Fact]
    public void Handle_size_and_template_are_customizable()
    {
        Sta.Run(() =>
        {
            var handle = new Handle { Position = Position.Left };
            Assert.Equal(8, handle.Width);
            Assert.Equal(-4, handle.Margin.Left);

            handle.Width = handle.Height = 14;
            Assert.Equal(-7, handle.Margin.Left);

            Assert.Null(handle.Template);
            handle.Template = new ControlTemplate(typeof(Handle)) { VisualTree = new FrameworkElementFactory(typeof(Border)) };
            Assert.NotNull(handle.Template);
        });
    }

    [Fact]
    public void Connection_line_style_and_hit_width_are_exposed()
    {
        Sta.Run(() =>
        {
            var flow = Realize();
            var line = FlowView.FindDescendants<Path>(flow).First(p => p.Name == "PART_Connection");
            Assert.Equal(1.5, line.StrokeThickness);

            var style = new Style(typeof(Path));
            style.Setters.Add(new Setter(Shape.StrokeThicknessProperty, 4.0));
            flow.ConnectionLineStyle = style;
            Assert.Equal(4.0, line.StrokeThickness);

            Assert.Equal(10, flow.EdgeHitWidth);
            flow.EdgeHitWidth = 20;
            Assert.Equal(20, flow.EdgeHitWidth);
        });
    }
}
