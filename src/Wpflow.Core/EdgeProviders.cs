namespace Wpflow.Core;

/// <summary>
///     Ends of an edge: attachment points and sides of the handles (in flow coordinates). <paramref name="Edge" /> is
///     the edge being drawn (its <c>Data</c> lets a single type produce different paths, and the built-in providers
///     read <c>PathOptions</c> from it); <c>null</c> without an edge, as for the wire of a connection in progress.
/// </summary>
public readonly record struct EdgeGeometry(XYPosition Source, Position SourcePosition, XYPosition Target,
    Position TargetPosition, Edge? Edge = null);

/// <summary>
///     Computes the path of an edge type (equivalent of a <c>getXxxPath</c> function of xyflow).
///     Implement it to create a custom edge type (<c>Edge.Type</c>).
/// </summary>
public interface IEdgePathProvider
{
    EdgePath GetPath(EdgeGeometry geometry);
}

/// <summary>Provider defined by a delegate.</summary>
public sealed class DelegateEdgePathProvider(Func<EdgeGeometry, EdgePath> getPath) : IEdgePathProvider
{
    public EdgePath GetPath(EdgeGeometry geometry) => getPath(geometry);
}

public static class EdgePathProviders
{
    private static readonly IEdgePathProvider StraightProvider =
        new DelegateEdgePathProvider(g => EdgePaths.Straight(g.Source, g.Target));

    private static readonly IEdgePathProvider StepProvider =
        new DelegateEdgePathProvider(g => EdgePaths.Step(g.Source, g.SourcePosition, g.Target, g.TargetPosition,
            g.Edge?.PathOptions?.Offset ?? 20, g.Edge?.PathOptions?.StepPosition ?? 0.5));

    private static readonly IEdgePathProvider SmoothStepProvider =
        new DelegateEdgePathProvider(g => EdgePaths.SmoothStep(g.Source, g.SourcePosition, g.Target, g.TargetPosition,
            g.Edge?.PathOptions?.BorderRadius ?? 5, g.Edge?.PathOptions?.Offset ?? 20, g.Edge?.PathOptions?.StepPosition ?? 0.5));

    private static readonly IEdgePathProvider BezierProvider =
        new DelegateEdgePathProvider(g => EdgePaths.Bezier(g.Source, g.SourcePosition, g.Target, g.TargetPosition,
            g.Edge?.PathOptions?.Curvature ?? 0.25));

    private static readonly IEdgePathProvider SimpleBezierProvider =
        new DelegateEdgePathProvider(g => EdgePaths.SimpleBezier(g.Source, g.SourcePosition, g.Target, g.TargetPosition));

    /// <summary>Provider of a built-in type (<c>straight</c>, <c>step</c>, <c>smoothstep</c>); any other name gives the default bezier.</summary>
    public static IEdgePathProvider ForType(string type) => type switch
    {
        "straight" => StraightProvider,
        "step" => StepProvider,
        "smoothstep" => SmoothStepProvider,
        "simplebezier" => SimpleBezierProvider,
        _ => BezierProvider
    };

    /// <summary>True for the types whose path is provided by the library.</summary>
    public static bool IsBuiltIn(string type) => type is "default" or "straight" or "step" or "smoothstep" or "simplebezier";
}
