using System.Windows.Input;
using Wpflow.Core;

namespace Wpflow.Wpf;

/// <summary>
///     Routed commands of <see cref="FlowView" />, usable in XAML without code-behind:
///     <c>&lt;Button Command="{x:Static flow:FlowCommands.FitView}" CommandTarget="{Binding ElementName=Flow}" /&gt;</c>.
///     A button placed <b>in</b> the <see cref="FlowView" /> (overlay) does not need a <c>CommandTarget</c>.
///     <c>CanExecute</c> follows the state (Undo grayed out without history, Delete without selection…).
/// </summary>
public static class FlowCommands
{
    private static RoutedUICommand Create(string text, string name, Key? key = null, ModifierKeys modifiers = ModifierKeys.None) =>
        new(text, name, typeof(FlowCommands), key is { } k ? [new KeyGesture(k, modifiers)] : null);

    public static RoutedUICommand FitView { get; } = Create("Fit the graph", nameof(FitView));
    public static RoutedUICommand ZoomIn { get; } = Create("Zoom in", nameof(ZoomIn));
    public static RoutedUICommand ZoomOut { get; } = Create("Zoom out", nameof(ZoomOut));
    public static RoutedUICommand Undo { get; } = Create("Annuler", nameof(Undo));
    public static RoutedUICommand Redo { get; } = Create("Redo", nameof(Redo));
    public static RoutedUICommand SelectAll { get; } = Create("Select all", nameof(SelectAll));
    public static RoutedUICommand ClearSelection { get; } = Create("Clear selection", nameof(ClearSelection));
    public static RoutedUICommand DeleteSelection { get; } = Create("Delete selection", nameof(DeleteSelection));
    public static RoutedUICommand Copy { get; } = Create("Copier", nameof(Copy));
    public static RoutedUICommand Cut { get; } = Create("Couper", nameof(Cut));
    public static RoutedUICommand Paste { get; } = Create("Coller", nameof(Paste));

    /// <summary>Bascule <see cref="FlowView.IsLocked" />.</summary>
    public static RoutedUICommand ToggleLock { get; } = Create("Lock", nameof(ToggleLock));
}

/// <summary>
///     What a ViewModel can ask of the view without knowing its type (<c>OneWayToSource</c> binding on
///     <see cref="FlowView.Controller" />).
/// </summary>
public interface IFlowController
{
    void FitView();
    void ZoomIn();
    void ZoomOut();

    /// <summary>Absolute zoom, centered on the view.</summary>
    void ZoomTo(double zoom);

    /// <summary>Centers the view on a node (by its id), without changing the zoom. Returns <c>false</c> if the node is unknown or not yet measured.</summary>
    bool CenterOn(string nodeId);

    void SelectAll();
    void ClearSelection();
    void DeleteSelection();
    bool Copy();
    bool Cut();
    bool Paste();

    /// <summary>Fits the nodes with options (padding, zoom bounds, subset, transition duration).</summary>
    bool FitView(FitViewOptions? options);

    /// <summary>Centers the view on a flow point (<c>setCenter</c>).</summary>
    void SetCenter(double x, double y, double? zoom = null, System.TimeSpan duration = default);
    void Undo();
    void Redo();

    /// <summary>Converts a point of the view (pixels) into flow coordinates.</summary>
    Wpflow.Core.XYPosition ScreenToFlow(System.Windows.Point point);

    /// <summary>Converts flow coordinates into a point of the view (pixels).</summary>
    System.Windows.Point FlowToScreen(Wpflow.Core.XYPosition position);
}

/// <summary>
///     History provided by the ViewModel (application undo/redo). When <see cref="FlowView.History" /> is set, the view
///     no longer has its own history: it asks for <see cref="Checkpoint" /> before each change made by a gesture
///     (move, deletion, connection) and delegates Ctrl+Z / Ctrl+Y to <see cref="Undo" /> / <see cref="Redo" />.
/// </summary>
public interface IFlowHistory
{
    bool CanUndo { get; }
    bool CanRedo { get; }

    /// <summary>The state is about to change: record what is needed to be able to go back.</summary>
    void Checkpoint();

    void Undo();
    void Redo();
}

/// <summary>Controller handed to the ViewModel: it only exposes <see cref="IFlowController" />, not the control.</summary>
internal sealed class FlowController(FlowView flow) : IFlowController
{
    public void FitView() => flow.FitView();
    public void ZoomIn() => flow.ZoomIn();
    public void ZoomOut() => flow.ZoomOut();
    public void ZoomTo(double zoom) => flow.Zoom = zoom;
    public bool CenterOn(string nodeId) => flow.CenterOn(nodeId);
    public void SelectAll() => flow.SelectAll();
    public void ClearSelection() => flow.ClearSelection();
    public void DeleteSelection() => flow.DeleteSelection();
    public bool Copy() => flow.Copy();
    public bool Cut() => flow.Cut();
    public bool Paste() => flow.Paste();
    public bool FitView(FitViewOptions? options) => flow.FitView(options);
    public void SetCenter(double x, double y, double? zoom = null, System.TimeSpan duration = default) => flow.SetCenter(x, y, zoom, duration);
    public void Undo() => flow.Undo();
    public void Redo() => flow.Redo();
    public Wpflow.Core.XYPosition ScreenToFlow(System.Windows.Point point) => flow.ScreenToFlow(point);

    public System.Windows.Point FlowToScreen(Wpflow.Core.XYPosition position)
    {
        var v = flow.Viewport;
        return new System.Windows.Point(position.X * v.Zoom + v.X, position.Y * v.Zoom + v.Y);
    }
}
