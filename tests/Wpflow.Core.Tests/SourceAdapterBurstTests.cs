using System.Collections.ObjectModel;
using System.ComponentModel;

namespace Wpflow.Core.Tests;

/// <summary>A burst of ViewModel notifications (a group moved by the application) must not replace the view's list once per property.</summary>
public class SourceAdapterBurstTests
{
    private sealed class Model(string id) : INotifyPropertyChanged
    {
        private double _x, _y;
        public string Id { get; set; } = id;

        public double X { get => _x; set { _x = value; Raise(nameof(X)); } }
        public double Y { get => _y; set { _y = value; Raise(nameof(Y)); } }

        public void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        public event PropertyChangedEventHandler? PropertyChanged;
    }

    private sealed class View
    {
        public IReadOnlyList<Node> Nodes = [];
        public int Pushes;
        public readonly Queue<Action> Later = new();
        public readonly List<(Node Before, Node After)> Changed = [];
        public readonly NodeSourceAdapter Adapter;
        public readonly ObservableCollection<Model> Source = new(Enumerable.Range(0, 50).Select(i => new Model($"n{i}")));

        public View(bool defers = true)
        {
            Adapter = new NodeSourceAdapter(Source, new NodeMappingBase(), () => Nodes, items => { Nodes = items; Pushes++; }, () => null);
            if (defers) Adapter.Defer = Later.Enqueue;
            Adapter.ChangedBySource += (before, after) => Changed.Add((before, after));
            Pushes = 0;
        }

        public void MoveAll(double to)
        {
            foreach (var model in Source)
            {
                model.X = to;
                model.Y = to;
            }
        }

        public void Run()
        {
            while (Later.Count > 0) Later.Dequeue()();
        }
    }

    [Fact]
    public void Without_a_scheduler_each_notification_is_applied_at_once()
    {
        var view = new View(defers: false);

        view.MoveAll(5);

        Assert.Equal(100, view.Pushes);
        Assert.All(view.Nodes, n => Assert.Equal(new XYPosition(5, 5), n.Position));
    }

    [Fact]
    public void A_burst_replaces_the_list_twice_the_first_change_at_once()
    {
        var view = new View();

        view.MoveAll(5);

        Assert.Equal(1, view.Pushes);
        Assert.Equal(new XYPosition(5, 0), view.Nodes[0].Position);
        Assert.Single(view.Later);

        view.Run();

        Assert.Equal(2, view.Pushes);
        Assert.All(view.Nodes, n => Assert.Equal(new XYPosition(5, 5), n.Position));
        Assert.Equal(new XYPosition(5, 5), view.Changed.Last(c => c.After.Id == "n0").After.Position);
        Assert.Equal(51, view.Changed.Count); // the first change, then one per node
    }

    [Fact]
    public void After_the_burst_a_change_is_applied_at_once_again()
    {
        var view = new View();
        view.MoveAll(5);
        view.Run();

        view.Source[3].X = 9;

        Assert.Equal(9, view.Nodes[3].Position.X);
    }

    [Fact]
    public void Flush_applies_the_waiting_changes()
    {
        var view = new View();
        view.MoveAll(5);

        view.Adapter.Flush();

        Assert.All(view.Nodes, n => Assert.Equal(new XYPosition(5, 5), n.Position));
        view.Run();
        Assert.Equal(2, view.Pushes);
    }

    [Fact]
    public void A_change_of_the_collection_or_of_an_id_applies_the_waiting_changes_first()
    {
        var view = new View();
        view.MoveAll(5);
        view.Source.RemoveAt(49);

        Assert.Equal(49, view.Nodes.Count);
        Assert.All(view.Nodes, n => Assert.Equal(new XYPosition(5, 5), n.Position));
        Assert.Contains(view.Changed, c => c.After.Id == "n1" && c.After.Position == new XYPosition(5, 5));

        view.Source[1].X = 7;
        view.Source[1].Id = "other";
        view.Source[1].Raise("Id");

        Assert.Equal(7, view.Nodes.Single(n => n.Id == "other").Position.X);
    }

    [Fact]
    public void A_notification_from_another_thread_is_not_queued()
    {
        var view = new View();
        view.Source[0].X = 1;

        var thread = new Thread(() => view.Source[1].X = 2);
        thread.Start();
        thread.Join();

        Assert.Equal(2, view.Nodes[1].Position.X);
    }
}
