using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using Wpflow.Core;
using Wpflow.Wpf;

namespace demo;

/// <summary>Minimal base of an observable object.</summary>
public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}

/// <summary>ViewModel of a node: the graph reads and writes these properties, without code-behind.</summary>
/// <summary>The optional interfaces let the view read and write the position and the selection without reflection.</summary>
public sealed class TaskVm : Observable, IFlowNodeModel, IFlowSelectable
{
    private string _title = "";
    private double _x, _y;
    private bool _done, _selected;

    public string Id { get; init; } = "";

    /// <summary>Node type: chooses the template <c>wpflow-node-task</c>.</summary>
    public string Kind => "task";

    public string Title
    {
        get => _title;
        set => Set(ref _title, value);
    }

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

    public bool Done
    {
        get => _done;
        set => Set(ref _done, value);
    }

    public bool IsSelected
    {
        get => _selected;
        set => Set(ref _selected, value);
    }
}

/// <summary>A link holds its two tasks, not their ids, and needs no id of its own (the view generates one).</summary>
public sealed class LinkVm(TaskVm source, TaskVm target) : Observable
{
    private TaskVm _source = source, _target = target;

    /// <summary>Written by the view when the link is reconnected.</summary>
    public TaskVm Source
    {
        get => _source;
        set => Set(ref _source, value);
    }

    public TaskVm Target
    {
        get => _target;
        set => Set(ref _target, value);
    }
}

/// <summary>
///     ViewModel of the MVVM tab: the view (<c>MvvmExample.xaml</c>) has no code-behind. Everything goes through collections,
///     commands and the <see cref="IFlowController" /> that the control hands over through a binding.
/// </summary>
public sealed class MvvmViewModel : Observable
{
    private int _next = 4;
    private string _summary = "", _hint = "Click a node or the background.";
    private double _zoom = 1;
    private IFlowController? _flow;

    public MvvmViewModel()
    {
        Tasks =
        [
            new TaskVm { Id = "1", Title = "Write the ViewModel", X = 0, Y = 40 },
            new TaskVm { Id = "2", Title = "Bind NodesSource", X = 280, Y = 0 },
            new TaskVm { Id = "3", Title = "Drag the nodes", X = 280, Y = 120 }
        ];
        Links =
        [
            new LinkVm(Tasks[0], Tasks[1]),
            new LinkVm(Tasks[0], Tasks[2])
        ];
        Selection.CollectionChanged += (_, _) => UpdateSummary();
        Tasks.CollectionChanged += (_, _) => UpdateSummary();
        UpdateSummary();

        AddCommand = new ParamCommand(_ => AddTask(40 * (_next % 6), 60 + 40 * (_next % 5)));
        ShuffleCommand = new ParamCommand(_ =>
        {
            var i = 0;
            foreach (var task in Tasks)
            {
                task.X = 60 * i;
                task.Y = 50 * (i++ % 3);
            }
        });
        FitCommand = new ParamCommand(_ => Flow?.FitView());
        CenterLastCommand = new ParamCommand(_ => Flow?.CenterOn(Tasks.LastOrDefault()?.Id ?? ""), _ => Tasks.Count > 0);

        // Commands that the control executes on our behalf (see MvvmExample.xaml).
        ConnectCommand = new ParamCommand(p => AddLink((Connection)p!), CanConnect);
        NodesDeleteCommand = new ParamCommand(p => DeleteTasks((IReadOnlyList<object>)p!));
        NodeClickCommand = new ParamCommand(p => Hint = $"clicked \"{((TaskVm)p!).Title}\"");
        PaneClickCommand = new ParamCommand(p => Hint = $"background click at {(XYPosition)p!}");
        NodeDragStopCommand = new ParamCommand(p => Hint = $"{((IReadOnlyList<object>)p!).Count} node(s) moved");
        // Links the view creates (a paste): the ends are written by the view as the TaskVm of each node.
        LinkFactory = edge => new LinkVm(TaskOf(edge.Source), TaskOf(edge.Target));
    }

    public ObservableCollection<TaskVm> Tasks { get; }
    public ObservableCollection<LinkVm> Links { get; }

    /// <summary>Updated by the view (selected nodes); the ViewModel can also add elements to it to select them.</summary>
    public ObservableCollection<TaskVm> Selection { get; } = new();

    /// <summary>Handed over by the control (<c>Controller</c>, <c>OneWayToSource</c> binding): lets it drive the view without knowing it.</summary>
    public IFlowController? Flow
    {
        get => _flow;
        set => Set(ref _flow, value);
    }

    /// <summary>Zoom of the view, bound in <c>TwoWay</c> (the toolbar slider and the wheel follow each other).</summary>
    public double Zoom
    {
        get => _zoom;
        set => Set(ref _zoom, value);
    }

    public string Summary
    {
        get => _summary;
        private set => Set(ref _summary, value);
    }

    /// <summary>Last event reported by the click, move and connection commands.</summary>
    public string Hint
    {
        get => _hint;
        private set => Set(ref _hint, value);
    }

    public ICommand AddCommand { get; }
    public ICommand ShuffleCommand { get; }
    public ICommand FitCommand { get; }
    public ICommand CenterLastCommand { get; }
    public ICommand ConnectCommand { get; }
    public ICommand NodesDeleteCommand { get; }
    public ICommand NodeClickCommand { get; }
    public ICommand PaneClickCommand { get; }
    public ICommand NodeDragStopCommand { get; }
    public Func<Edge, object?> LinkFactory { get; }

    private void AddTask(double x, double y)
    {
        var n = _next++;
        Tasks.Add(new TaskVm { Id = n.ToString(), Title = $"Task {n}", X = x, Y = y });
    }

    private TaskVm TaskOf(string id) => Tasks.First(t => t.Id == id);

    // Business rule: we do not connect to the first task, nor twice the same link. The control refuses the
    // connection when CanExecute is false: that is the validator on the ViewModel side. The connection carries the
    // TaskVm of both ends (SourceModel, TargetModel): no lookup by id.
    private bool CanConnect(object? p) =>
        p is Connection { SourceModel: TaskVm source, TargetModel: TaskVm target }
        && target.Id != "1" && !Links.Any(l => l.Source == source && l.Target == target);

    private void AddLink(Connection c)
    {
        var (source, target) = ((TaskVm)c.SourceModel!, (TaskVm)c.TargetModel!);
        Links.Add(new LinkVm(source, target));
        Hint = $"link {source.Id} → {target.Id} created";
    }

    private void DeleteTasks(IReadOnlyList<object> tasks)
    {
        foreach (var task in tasks.Cast<TaskVm>())
        {
            foreach (var link in Links.Where(l => l.Source == task || l.Target == task).ToList()) Links.Remove(link);
            Tasks.Remove(task);
        }

        Hint = $"{tasks.Count} node(s) deleted";
    }

    private void UpdateSummary() =>
        Summary = $"{Tasks.Count} nodes, {Selection.Count} selected" +
                  (Selection.Count > 0 ? ": " + string.Join(", ", Selection.Select(t => t.Title)) : "");
}
