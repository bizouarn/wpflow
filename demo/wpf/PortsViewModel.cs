using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using Wpflow.Core;

namespace demo;

/// <summary>A port: its <c>Id</c> becomes the id of its handle, unique within its node.</summary>
public sealed class PortVm(string id) : Observable
{
    private double? _value;

    public string Id { get; } = id;

    public double? Value
    {
        get => _value;
        set
        {
            Set(ref _value, value);
            OnPropertyChanged(nameof(ValueText));
        }
    }

    public string ValueText => Value is { } v ? $" = {v:0.##}" : "";
}

/// <summary>A node lists its ports in <c>Inputs</c> and <c>Outputs</c>: the view finds the node of a port by itself.</summary>
public abstract class CalcNodeVm : Observable, IFlowNodeModel
{
    private double _x, _y;

    public string? Id => null; // the view generates one
    public string Title { get; init; } = "";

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

    public ObservableCollection<PortVm> Inputs { get; } = [];
    public ObservableCollection<PortVm> Outputs { get; } = [];
}

public sealed class NumberVm : CalcNodeVm
{
    public NumberVm(double value) => Outputs.Add(new PortVm("value") { Value = value });

    public double Number
    {
        get => Outputs[0].Value ?? 0;
        set
        {
            Outputs[0].Value = value;
            OnPropertyChanged();
        }
    }
}

public sealed class OperationVm : CalcNodeVm
{
    private readonly Func<double, double, double>? _apply;

    /// <param name="apply">The operation on the two inputs; <c>null</c>: a result node, with one input and no output.</param>
    public OperationVm(string title, Func<double, double, double>? apply)
    {
        Title = title;
        _apply = apply;
        Inputs.Add(new PortVm("a"));
        if (apply == null) return;
        Inputs.Add(new PortVm("b"));
        Outputs.Add(new PortVm("result"));
    }

    public void Compute()
    {
        if (_apply != null) Outputs[0].Value = Inputs[0].Value is { } a && Inputs[1].Value is { } b ? _apply(a, b) : null;
    }
}

/// <summary>A link holds two ports, as a Nodify connection holds two connectors.</summary>
public sealed class PortLinkVm : Observable
{
    private PortVm? _source, _target;

    public PortVm? Source
    {
        get => _source;
        set => Set(ref _source, value);
    }

    public PortVm? Target
    {
        get => _target;
        set => Set(ref _target, value);
    }
}

/// <summary>A small calculator: the values flow from the outputs to the inputs along the links.</summary>
public sealed class PortsViewModel
{
    public PortsViewModel()
    {
        A = new NumberVm(3) { X = 0, Y = 0 };
        B = new NumberVm(4) { X = 0, Y = 160 };
        Sum = new OperationVm("Add", (x, y) => x + y) { X = 240, Y = 0 };
        Product = new OperationVm("Multiply", (x, y) => x * y) { X = 240, Y = 160 };
        Total = new OperationVm("Result", null) { X = 480, Y = 80 };
        Nodes = [A, B, Sum, Product, Total];
        A.PropertyChanged += (_, _) => Recompute();
        B.PropertyChanged += (_, _) => Recompute();

        // A link drawn, reconnected or deleted with the mouse changes the result.
        Links.CollectionChanged += OnLinksChanged;
        Links.Add(Link(A.Outputs[0], Sum.Inputs[0]));
        Links.Add(Link(B.Outputs[0], Sum.Inputs[1]));
        Links.Add(Link(A.Outputs[0], Product.Inputs[0]));
        Links.Add(Link(B.Outputs[0], Product.Inputs[1]));
        Links.Add(Link(Sum.Outputs[0], Total.Inputs[0]));
    }

    public NumberVm A { get; }
    public NumberVm B { get; }
    public OperationVm Sum { get; }
    public OperationVm Product { get; }
    public OperationVm Total { get; }

    public ObservableCollection<CalcNodeVm> Nodes { get; }
    public ObservableCollection<PortLinkVm> Links { get; } = [];

    /// <summary>The links the view creates (a mouse connection): it writes their two ports.</summary>
    public Func<Edge, object?> LinkFactory { get; } = _ => new PortLinkVm();

    private static PortLinkVm Link(PortVm source, PortVm target) => new() { Source = source, Target = target };

    private void OnLinksChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        foreach (var link in e.NewItems?.Cast<PortLinkVm>() ?? []) link.PropertyChanged += OnLinkChanged;
        foreach (var link in e.OldItems?.Cast<PortLinkVm>() ?? []) link.PropertyChanged -= OnLinkChanged;
        Recompute();
    }

    private void OnLinkChanged(object? sender, PropertyChangedEventArgs e) => Recompute();

    private void Recompute()
    {
        var operations = Nodes.OfType<OperationVm>().ToList();
        for (var pass = 0; pass < operations.Count; pass++)
            foreach (var operation in operations)
            {
                foreach (var input in operation.Inputs)
                    input.Value = Links.FirstOrDefault(l => l.Target == input)?.Source?.Value;
                operation.Compute();
            }
    }
}
