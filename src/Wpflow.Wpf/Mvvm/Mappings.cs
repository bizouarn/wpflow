using Wpflow.Core;

namespace Wpflow.Wpf;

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
