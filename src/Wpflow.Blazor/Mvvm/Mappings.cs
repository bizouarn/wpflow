namespace Wpflow.Blazor;

/// <summary>
///     Mapping between the properties of a node ViewModel and a <see cref="Node" />
///     (see <see cref="FlowView.NodesSource" />). The properties are described by <see cref="NodeMappingBase" />.
/// </summary>
public sealed class NodeMapping : NodeMappingBase
{
    internal static readonly NodeMapping Default = new();
}

/// <summary>
///     Mapping between the properties of an edge ViewModel and an <see cref="Edge" />
///     (see <see cref="FlowView.EdgesSource" />). The properties are described by <see cref="EdgeMappingBase" />.
/// </summary>
public sealed class EdgeMapping : EdgeMappingBase
{
    internal static readonly EdgeMapping Default = new();
}

/// <summary>
///     The application's history, in place of the view's one (<see cref="FlowView.History" />): the view calls
///     <see cref="Checkpoint" /> before each change made by a gesture and delegates undo and redo.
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

/// <summary>
///     What a ViewModel can do on the view without knowing it: <c>ControllerChanged="c => vm.Flow = c"</c>.
///     Like the methods of <see cref="FlowView" />, these operations are asynchronous.
/// </summary>
public interface IFlowController
{
    Task<bool> FitView(FitViewOptions? options = null);
    Task ZoomIn();
    Task ZoomOut();

    /// <summary>Absolute zoom, centered on the view.</summary>
    Task ZoomTo(double zoom);

    /// <summary>Centers the view on a node (by its id), without changing the zoom. False if the node is unknown or not yet measured.</summary>
    Task<bool> CenterOn(string nodeId);

    Task SetCenter(double x, double y, double? zoom = null, TimeSpan duration = default);
    Task SelectAll();
    Task ClearSelection();
    Task<bool> DeleteSelection();
    bool Copy();
    Task<bool> Cut();
    Task<bool> Paste();
    Task<bool> Undo();
    Task<bool> Redo();

    /// <summary>Converts a point of the view (pixels, relative to the container) into flow coordinates.</summary>
    XYPosition ScreenToFlow(XYPosition container);

    /// <summary>Converts flow coordinates into a point of the view.</summary>
    XYPosition FlowToScreen(XYPosition flow);
}
