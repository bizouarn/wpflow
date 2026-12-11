using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using Nodify;
using Wpflow.Core;
using Wpflow.Wpf;
using Node = Wpflow.Core.Node;

namespace Bench;

/// <summary>The same operations on each library, each written the way its documentation does it.</summary>
public interface IGraph
{
    FrameworkElement View { get; }
    void Load(int count);
    bool Ready { get; }
    void Move(int moved, double dx, double dy);
    void SetView(double x, double y, double zoom);

    /// <summary>A value that follows the first node as drawn on screen: proves that a frame really did the work.</summary>
    string Probe();
}

public static class Layout
{
    public static (double X, double Y) At(int i, int count)
    {
        var cols = (int)Math.Ceiling(Math.Sqrt(count));
        return (i % cols * 220, i / cols * 110);
    }
}

public sealed class WpflowGraph(bool virtualize, bool minimap = false) : IGraph
{
    private readonly FlowView _flow = new() { OnlyRenderVisibleElements = virtualize, Content = minimap ? new MiniMap() : null };
    public FrameworkElement View => _flow;

    public void Load(int count)
    {
        var nodes = Enumerable.Range(0, count).Select(i =>
        {
            var (x, y) = Layout.At(i, count);
            return new Node($"n{i}", new XYPosition(x, y), "default", $"Node {i}")
                { SourcePosition = Position.Right, TargetPosition = Position.Left };
        }).ToList();
        var edges = Enumerable.Range(1, count - 1).Select(i => new Edge($"e{i}", $"n{i - 1}", $"n{i}", MarkerEnd: EdgeMarker.ArrowClosed)).ToList();
        _flow.Viewport = new Viewport(0, 0, 0.5);
        _flow.Edges = edges;
        _flow.Nodes = nodes;
    }

    // With virtualization, nodes out of view are never measured: ready once every node in the view is.
    public bool Ready => virtualize
        ? _flow.ActualWidth > 0 && _flow.Nodes.Where(InView).All(n => n.Rect != null)
        : _flow.Nodes.All(n => n.Rect != null);

    private bool InView(Node node)
    {
        var view = _flow.Viewport;
        return node.Position.X * view.Zoom + view.X < _flow.ActualWidth && node.Position.Y * view.Zoom + view.Y < _flow.ActualHeight;
    }

    public void Move(int moved, double dx, double dy)
    {
        var changes = new List<NodeChange>(moved);
        for (var i = 0; i < moved; i++)
        {
            var (x, y) = Layout.At(i, _flow.Nodes.Count);
            changes.Add(new NodePositionChange($"n{i}", new XYPosition(x + dx, y + dy)));
        }

        _flow.Nodes = Changes.Apply(changes, _flow.Nodes);
    }

    public void SetView(double x, double y, double zoom) => _flow.Viewport = new Viewport(-x * zoom, -y * zoom, zoom);

    public string Probe() => $"{_flow.Nodes[0].Position} {_flow.Viewport}";
}

public class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}

public sealed class WpflowNodeVm : Observable
{
    private double _x, _y;
    public string Id { get; init; } = "";
    public string Title { get; init; } = "";
    public double X { get => _x; set => Set(ref _x, value); }
    public double Y { get => _y; set => Set(ref _y, value); }
    public Position Out => Position.Right;
    public Position In => Position.Left;
}

public sealed record WpflowLinkVm(string Id, string Source, string Target)
{
    public EdgeMarker Marker => EdgeMarker.ArrowClosed;
}

public sealed class WpflowMvvmGraph : IGraph
{
    private readonly FlowView _flow = new();
    private readonly ObservableCollection<WpflowNodeVm> _nodes = [];
    private readonly ObservableCollection<WpflowLinkVm> _links = [];
    public FrameworkElement View => _flow;

    public void Load(int count)
    {
        for (var i = 0; i < count; i++)
        {
            var (x, y) = Layout.At(i, count);
            _nodes.Add(new WpflowNodeVm { Id = $"n{i}", Title = $"Node {i}", X = x, Y = y });
        }

        for (var i = 1; i < count; i++) _links.Add(new WpflowLinkVm($"e{i}", $"n{i - 1}", $"n{i}"));
        _flow.Viewport = new Viewport(0, 0, 0.5);
        _flow.NodeMapping = new Wpflow.Wpf.NodeMapping { SourcePositionPath = "Out", TargetPositionPath = "In", DataPath = "Title" };
        _flow.EdgeMapping = new Wpflow.Wpf.EdgeMapping { MarkerEndPath = "Marker" };
        _flow.NodesSource = _nodes;
        _flow.EdgesSource = _links;
    }

    public bool Ready => _flow.Nodes.Count == _nodes.Count && _flow.Nodes.All(n => n.Rect != null);

    public void Move(int moved, double dx, double dy)
    {
        for (var i = 0; i < moved; i++)
        {
            var (x, y) = Layout.At(i, _nodes.Count);
            _nodes[i].X = x + dx;
            _nodes[i].Y = y + dy;
        }
    }

    public void SetView(double x, double y, double zoom) => _flow.Viewport = new Viewport(-x * zoom, -y * zoom, zoom);

    public string Probe() => $"{_flow.Nodes[0].Position} {_flow.Viewport}";
}

public sealed class ConnectorVm : Observable
{
    private Point _anchor;
    public Point Anchor { get => _anchor; set => Set(ref _anchor, value); }
}

public sealed class NodifyNodeVm : Observable
{
    private Point _location;
    public string Title { get; init; } = "";
    public Point Location { get => _location; set => Set(ref _location, value); }
    public ConnectorVm In { get; } = new();
    public ConnectorVm Out { get; } = new();
    public ConnectorVm[] Inputs => [In];
    public ConnectorVm[] Outputs => [Out];
}

public sealed record NodifyLinkVm(ConnectorVm Source, ConnectorVm Target);

public sealed class NodifyGraph(bool minimap = false) : IGraph
{
    private NodifyView? _view;
    private NodifyEditor Editor => ((NodifyView)View).Editor;
    public ObservableCollection<NodifyNodeVm> Nodes { get; } = [];
    public ObservableCollection<NodifyLinkVm> Links { get; } = [];
    public FrameworkElement View => _view ??= new NodifyView(minimap);

    public void Load(int count)
    {
        var nodes = Enumerable.Range(0, count).Select(i =>
        {
            var (x, y) = Layout.At(i, count);
            return new NodifyNodeVm { Title = $"Node {i}", Location = new Point(x, y) };
        }).ToList();
        Editor.ViewportZoom = 0.5;
        foreach (var node in nodes) Nodes.Add(node);
        for (var i = 1; i < count; i++) Links.Add(new NodifyLinkVm(nodes[i - 1].Out, nodes[i].In));
        Editor.DataContext = this;
    }

    // Connections are only placed once both connectors have published their anchor.
    public bool Ready => Nodes.Count > 0 && Nodes.All(n => n.In.Anchor != default && n.Out.Anchor != default);

    public void Move(int moved, double dx, double dy)
    {
        for (var i = 0; i < moved; i++)
        {
            var (x, y) = Layout.At(i, Nodes.Count);
            Nodes[i].Location = new Point(x + dx, y + dy);
        }
    }

    public void SetView(double x, double y, double zoom)
    {
        Editor.ViewportZoom = zoom;
        Editor.ViewportLocation = new Point(x, y);
    }

    public string Probe() => $"{Nodes[0].Out.Anchor} {Editor.ViewportLocation} {Editor.ViewportZoom}";
}
