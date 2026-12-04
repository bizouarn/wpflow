using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Threading;
using Wpflow.Core;

namespace Wpflow.Wpf.Tests;

/// <summary>A group moved through its ViewModels: the view synchronizes once for the whole burst, and never shows stale data.</summary>
public class MvvmBurstTests
{
    private sealed class Model(string id) : INotifyPropertyChanged
    {
        private double _x, _y;
        private bool _selected;
        public string Id { get; } = id;
        public double X { get => _x; set { _x = value; Raise(nameof(X)); } }
        public double Y { get => _y; set { _y = value; Raise(nameof(Y)); } }
        public bool IsSelected { get => _selected; set { _selected = value; Raise(nameof(IsSelected)); } }
        private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        public event PropertyChangedEventHandler? PropertyChanged;
    }

    private static (FlowView Flow, ObservableCollection<Model> Source, Func<int> Replacements) Create()
    {
        var source = new ObservableCollection<Model>(Enumerable.Range(0, 50).Select(i => new Model($"n{i}")));
        var flow = new FlowView { NodeMapping = new NodeMapping { SelectedPath = "IsSelected" }, NodesSource = source };
        var count = 0;
        DependencyPropertyDescriptor.FromProperty(FlowView.NodesProperty, typeof(FlowView)).AddValueChanged(flow, (_, _) => count++);
        return (flow, source, () => count);
    }

    private static void MoveAll(IEnumerable<Model> models)
    {
        foreach (var model in models)
        {
            model.X = 5;
            model.Y = 5;
        }
    }

    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);

    [Fact]
    public void Moving_many_view_models_replaces_the_nodes_twice()
    {
        Sta.Run(() =>
        {
            var (flow, source, replacements) = Create();

            MoveAll(source);
            Pump();

            Assert.Equal(2, replacements());
            Assert.All(flow.Nodes, n => Assert.Equal(new XYPosition(5, 5), n.Position));
        });
    }

    [Fact]
    public void Reading_the_view_during_a_burst_sees_the_latest_values()
    {
        Sta.Run(() =>
        {
            var (flow, source, _) = Create();

            MoveAll(source);

            Assert.All(flow.Nodes, n => Assert.Equal(new XYPosition(5, 5), n.Position));
            source[7].X = 11;
            Assert.Equal(11, flow.GetNode("n7")!.Position.X);
        });
    }

    [Fact]
    public void The_bound_selection_is_up_to_date_during_a_burst()
    {
        Sta.Run(() =>
        {
            var (flow, source, _) = Create();

            source[0].IsSelected = true;
            source[1].IsSelected = true;

            Assert.Equal(2, flow.SelectedNodes.Count);
        });
    }
}
