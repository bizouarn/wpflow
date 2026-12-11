using System.Collections.ObjectModel;
using System.ComponentModel;

namespace Wpflow.Core.Tests;

/// <summary>Mapped properties that ViewModels lack are reported; the optional interfaces replace reflection.</summary>
public class SourceAdapterWarningTests
{
    private sealed class Plain
    {
        public string Id { get; set; } = "";
        public double X { get; set; }
        public double Y { get; set; }
        public string IsSelected { get; set; } = "no"; // not a bool
    }

    private sealed class NoPosition
    {
        public string Id { get; set; } = "a";
    }

    private sealed class Link
    {
        public string From { get; set; } = "a";
        public string Target { get; set; } = "b";
    }

    /// <summary>Explicit implementations: reflection cannot see them, only the interfaces reach the values.</summary>
    private sealed class Hidden(string id, double x, double y) : IFlowNodeModel, IFlowSelectable, INotifyPropertyChanged
    {
        private double _x = x, _y = y;
        private bool _selected;
        public int Reads, Writes;

        string? IFlowNodeModel.Id => id;

        double IFlowNodeModel.X
        {
            get { Reads++; return _x; }
            set { Writes++; _x = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("X")); }
        }

        double IFlowNodeModel.Y
        {
            get { Reads++; return _y; }
            set { Writes++; _y = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Y")); }
        }

        bool IFlowSelectable.IsSelected
        {
            get => _selected;
            set { _selected = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("IsSelected")); }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    /// <summary>Implements the interface, but the mapping names other properties: they win.</summary>
    private sealed class Renamed : IFlowNodeModel
    {
        public string Id { get; set; } = "a";
        public double X { get; set; } = 1;
        public double Y { get; set; } = 2;
        public double Left { get; set; } = 10;
        public double Top { get; set; } = 20;
    }

    private static (NodeSourceAdapter Adapter, Func<IReadOnlyList<Node>> Nodes) NodesOf<T>(IEnumerable<T> source, NodeMappingBase mapping)
    {
        IReadOnlyList<Node> nodes = [];
        var adapter = new NodeSourceAdapter(source, mapping, () => nodes, n => nodes = n, () => null);
        return (adapter, () => nodes);
    }

    [Fact]
    public void A_mapped_property_the_view_model_lacks_is_reported_once_per_type()
    {
        var source = new ObservableCollection<Plain> { new() { Id = "a" }, new() { Id = "b" } };
        var (adapter, _) = NodesOf(source, new NodeMappingBase { WidthPath = "Widht" });

        var warning = Assert.Single(adapter.Warnings);
        Assert.Equal((typeof(Plain), "Widht"), (warning.ModelType, warning.Path));
        Assert.Contains("NodeMapping: Plain has no public property 'Widht'", warning.Message);

        var later = new List<MappingWarning>();
        adapter.Warned += later.Add;
        source.Add(new Plain { Id = "c" });
        Assert.Empty(later); // the type was already checked
    }

    [Fact]
    public void A_mapped_property_of_the_wrong_type_is_reported()
    {
        var (adapter, nodes) = NodesOf([new Plain { Id = "a" }], new NodeMappingBase { SelectedPath = "IsSelected" });

        var warning = Assert.Single(adapter.Warnings);
        Assert.Equal("NodeMapping: Plain.IsSelected is a String, not a bool; it is ignored.", warning.Message);
        Assert.False(nodes()[0].Selected);
    }

    [Fact]
    public void The_conventional_names_may_be_absent()
    {
        var (adapter, nodes) = NodesOf([new NoPosition()], new NodeMappingBase());

        Assert.Empty(adapter.Warnings);
        Assert.Equal(XYPosition.Zero, nodes()[0].Position);
    }

    [Fact]
    public void A_renamed_id_or_end_that_is_missing_is_reported()
    {
        IReadOnlyList<Edge> edges = [];
        var adapter = new EdgeSourceAdapter(new[] { new Link() }, new EdgeMappingBase { IdPath = "Key" }, () => edges, e => edges = e, () => null);

        Assert.Equal(["Key", "Source"], adapter.Warnings.Select(w => w.Path));
        Assert.All(adapter.Warnings, w => Assert.StartsWith("EdgeMapping: Link has no public property", w.Message));
    }

    [Fact]
    public void A_view_model_implementing_the_interfaces_is_read_and_written_through_them()
    {
        var vm = new Hidden("a", 5, 6);
        var (adapter, nodes) = NodesOf(new ObservableCollection<Hidden> { vm }, new NodeMappingBase { SelectedPath = "IsSelected" });

        Assert.Empty(adapter.Warnings); // IsSelected is implemented explicitly: no public property, yet no warning
        Assert.Equal(("a", new XYPosition(5, 6)), (nodes()[0].Id, nodes()[0].Position));

        NodeChange[] changes = [new NodePositionChange("a", new XYPosition(7, 8)), new NodeSelectChange("a", true)];
        var applied = Changes.Apply(changes, nodes());
        adapter.WriteBack(changes);

        IFlowNodeModel model = vm;
        Assert.Equal((7d, 8d, true), (model.X, model.Y, ((IFlowSelectable)vm).IsSelected));
        Assert.Equal(2, vm.Writes);
        Assert.Equal(applied[0], nodes()[0]);

        model.X = 30; // a change by the ViewModel, read back through the interface
        Assert.Equal(30, nodes()[0].Position.X);
    }

    [Fact]
    public void A_mapping_with_other_names_ignores_the_interface()
    {
        var vm = new Renamed();
        var (adapter, nodes) = NodesOf([vm], new NodeMappingBase { XPath = "Left", YPath = "Top" });

        Assert.Equal(new XYPosition(10, 20), nodes()[0].Position);
        adapter.WriteBack([new NodePositionChange("a", new XYPosition(11, 21))]);
        Assert.Equal((11d, 21d, 1d, 2d), (vm.Left, vm.Top, vm.X, vm.Y));
    }
}
