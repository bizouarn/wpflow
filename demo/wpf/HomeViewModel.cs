using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows.Input;
using Wpflow.Core;

namespace demo;

/// <summary>ViewModel of a node of the home page. <see cref="State" /> (shared) becomes the <c>Node.Data</c> of the templates.</summary>
public sealed class HomeNodeVm : Observable
{
    private double _x, _y;
    private double _width = double.NaN, _height = double.NaN;

    public string Id { get; init; } = "";

    /// <summary>Chooses the template <c>wpflow-node-{Kind}</c>.</summary>
    public string Kind { get; init; } = "";

    public DemoState State { get; init; } = null!;

    public double X
    {
        get => _x;
        set => Set(ref _x, value);
    }

    public double Y
    {
        get => _y;
        set => Set(ref _y, value);
    }

    /// <summary>Explicit size (NaN = automatic); the <c>NodeResizer</c> changes it.</summary>
    public double Width
    {
        get => _width;
        set => Set(ref _width, value);
    }

    public double Height
    {
        get => _height;
        set => Set(ref _height, value);
    }
}

/// <summary>ViewModel of an edge (a "wire" between an input node and the output node).</summary>
public sealed class HomeLinkVm : Observable
{
    private string _target = "", _targetHandle = "";

    public string Id { get; init; } = "";
    public string Source { get; init; } = "";

    public string Target
    {
        get => _target;
        set => Set(ref _target, value);
    }

    /// <summary>Input of the output node (<c>color</c>, <c>shape</c> or <c>zoom</c>); changes if the edge is reconnected.</summary>
    public string TargetHandle
    {
        get => _targetHandle;
        set => Set(ref _targetHandle, value);
    }

    public bool Animated { get; init; } = true;

    /// <summary>Cable path: rounded right angles.</summary>
    public string Type => "smoothstep";
}

/// <summary>
///     All the logic of the home page: the nodes and the edges are collections, the viewport is bound, and
///     the output node only uses color, shape and zoom if the matching link exists — the view has no code for that.
/// </summary>
public sealed class HomeViewModel : Observable
{
    /// <summary>Starting fit: the render in the center below the banner, the three settings in a row below.</summary>
    public static readonly Viewport InitialViewport = new(592, 178, 1.1);

    private Viewport _viewport = InitialViewport;

    public HomeViewModel()
    {
        Nodes =
        [
            new HomeNodeVm { Id = "color", Kind = "color", State = State, X = -320, Y = 318 },
            new HomeNodeVm { Id = "shape", Kind = "shape", State = State, X = -90, Y = 318 },
            new HomeNodeVm { Id = "zoom", Kind = "zoom", State = State, X = 140, Y = 318 },
            new HomeNodeVm { Id = "output", Kind = "output", State = State, X = -180, Y = 0, Width = 360, Height = 245 }
        ];
        Links =
        [
            new HomeLinkVm { Id = "e-color", Source = "color", Target = "output", TargetHandle = "color" },
            new HomeLinkVm { Id = "e-shape", Source = "shape", Target = "output", TargetHandle = "shape" },
            new HomeLinkVm { Id = "e-zoom", Source = "zoom", Target = "output", TargetHandle = "zoom" }
        ];
        Links.CollectionChanged += OnLinksChanged;
        foreach (var link in Links) link.PropertyChanged += OnLinkChanged;
        UpdateConnections();

        LinkFactory = edge => new HomeLinkVm
            { Id = edge.Id, Source = edge.Source, Target = edge.Target, TargetHandle = edge.TargetHandle ?? "" };
        OpenExamplesCommand = new ParamCommand(_ => ExamplesRequested?.Invoke());
    }

    public DemoState State { get; } = new();
    public ObservableCollection<HomeNodeVm> Nodes { get; }
    public ObservableCollection<HomeLinkVm> Links { get; }

    /// <summary>Position and zoom of the view (bound in <c>TwoWay</c>: the wheel and the pan write it here).</summary>
    public Viewport Viewport
    {
        get => _viewport;
        set => Set(ref _viewport, value);
    }

    /// <summary>Creates the ViewModel of an edge drawn with the mouse (bound to <c>FlowView.EdgeFactory</c>).</summary>
    public Func<Edge, object?> LinkFactory { get; }

    public ICommand OpenExamplesCommand { get; }

    /// <summary>Requests the opening of the examples window (the view takes care of it: a ViewModel does not create a window).</summary>
    public event Action? ExamplesRequested;

    private void OnLinksChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems != null)
            foreach (HomeLinkVm link in e.OldItems)
                link.PropertyChanged -= OnLinkChanged;
        if (e.NewItems != null)
            foreach (HomeLinkVm link in e.NewItems)
                link.PropertyChanged += OnLinkChanged;
        UpdateConnections();
    }

    private void OnLinkChanged(object? sender, PropertyChangedEventArgs e) => UpdateConnections();

    // "Link": the output node only uses color, shape and zoom if the matching node is connected to it.
    private void UpdateConnections()
    {
        State.UseColor = Linked("color");
        State.UseShape = Linked("shape");
        State.UseZoom = Linked("zoom");
        return;
        bool Linked(string handle) => Links.Any(l => l.Target == "output" && l.TargetHandle == handle);
    }
}
