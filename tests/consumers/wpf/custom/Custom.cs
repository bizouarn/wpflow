using System.Windows.Controls;
using System.Windows.Media;
using Wpflow.Core;
using Wpflow.Wpf;

namespace Consumer;

/// <summary>An application path provider: counts its calls to prove that it is used.</summary>
public sealed class WaveEdge : IEdgePathProvider
{
    public static int Calls { get; private set; }

    public EdgePath GetPath(EdgeGeometry geometry)
    {
        Calls++;
        return EdgePaths.SmoothStep(geometry.Source, geometry.SourcePosition, geometry.Target, geometry.TargetPosition,
            geometry.Edge?.PathOptions?.BorderRadius ?? 12);
    }
}

internal static class Custom
{
    public static void Fill(FlowView flow)
    {
        flow.Nodes =
        [
            new Node("a", new XYPosition(0, 0), "card", "A"),
            new Node("b", new XYPosition(300, 120), "card", "B")
        ];
        flow.Edges = [new Edge("a-b", "a", "b", Type: "wave", MarkerEndKey: "dot")];
    }

    public static void Check(FlowView view, Action<string, bool> check)
    {
        check("application node template used", Probe.Find<TextBlock>(view).Count(t => Equals(t.Tag, "card")) == 2);
        check("application path provider called", WaveEdge.Calls > 0);
        check("application marker resolved", view.TryFindResource("wpflow-marker-dot") is Geometry);
    }
}
