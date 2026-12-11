namespace Wpflow.Core;

/// <summary>
///     Optional, for speed: a node ViewModel that implements it is read and written without reflection for its id and its
///     position, the properties a drag writes at every frame and reads back. The view uses it as long as the
///     <c>NodeMapping</c> keeps the names <c>Id</c>, <c>X</c> and <c>Y</c> (and no <c>PositionPath</c>); the other mapped
///     properties are still found by name. A ViewModel that does not implement it works the same, by reflection.
/// </summary>
public interface IFlowNodeModel
{
    /// <summary>The id of the node; <c>null</c> or empty: the view generates one.</summary>
    string? Id { get; }

    double X { get; set; }
    double Y { get; set; }
}

/// <summary>
///     Optional, for speed: a node or edge ViewModel whose selection is read and written without reflection (a box
///     selection writes it on many elements at once), as long as the mapping's <c>SelectedPath</c> is <c>IsSelected</c>.
/// </summary>
public interface IFlowSelectable
{
    bool IsSelected { get; set; }
}
