using Wpflow.Core;

namespace Wpflow.Wpf;

public partial class FlowView
{
    /// <summary>
    ///     Simplified vector drawing of the graph (see <see cref="SvgExport" />): nodes as rectangles with their text, edges
    ///     with their path and arrows. For a faithful image (custom templates, theme), use
    ///     <see cref="SaveImage" />. The nodes must have been measured by the view.
    /// </summary>
    public string ExportSvg(double padding = 20, string? background = null)
    {
        var edges = new List<SvgEdge>();
        foreach (var edge in Edges)
        {
            if (edge.Hidden || GetEdgeEnds(edge) is not var (s, sp, t, tp)) continue;
            var provider = TryFindResource("wpflow-edge-" + edge.Type) as IEdgePathProvider ?? EdgePathProviders.ForType(edge.Type);
            edges.Add(new SvgEdge(edge, provider.GetPath(new EdgeGeometry(s, sp, t, tp, edge)),
                edge.MarkerStart != EdgeMarker.None || edge.MarkerStartKey != null,
                edge.MarkerEnd != EdgeMarker.None || edge.MarkerEndKey != null));
        }

        return SvgExport.Build(AbsoluteNodes, edges, ColorMode == ColorMode.Dark, padding, background);
    }
}
