namespace Wpflow.Core;

/// <summary>
///     Mapping between the properties of a node ViewModel and a <see cref="Node" /> (see <c>FlowView.NodesSource</c>).
///     Each value is a <b>property name</b> of the ViewModel; <c>null</c> = not mapped (the current value of the node is
///     kept). The views expose their derived class, <c>NodeMapping</c>.
/// </summary>
/// <remarks>The default values follow the convention <c>Id</c>, <c>X</c>, <c>Y</c>: a ViewModel that exposes them has nothing to configure.</remarks>
public class NodeMappingBase
{
    public string IdPath { get; set; } = "Id";
    public string? XPath { get; set; } = "X";
    public string? YPath { get; set; } = "Y";
    public string? TypePath { get; set; }

    /// <summary>Explicit size of the node (<c>FixedWidth</c>); written by resizing. <c>NaN</c> or <c>null</c> = automatic size.</summary>
    public string? WidthPath { get; set; }

    public string? HeightPath { get; set; }
    public string? SelectedPath { get; set; }
    public string? DraggablePath { get; set; }
    public string? SelectablePath { get; set; }
    public string? ParentIdPath { get; set; }
    public string? HiddenPath { get; set; }
    public string? ConnectablePath { get; set; }
    public string? DeletablePath { get; set; }

    /// <summary>Property supplied to <c>Node.Data</c> (DataContext of the templates); <c>null</c> = the ViewModel itself.</summary>
    public string? DataPath { get; set; }

    public string? ExtentParentPath { get; set; }

    /// <summary>Property of type <see cref="Rect" /> (nullable).</summary>
    public string? ExtentPath { get; set; }

    public string? ExpandParentPath { get; set; }

    /// <summary>Property of type <see cref="Position" /> (nullable).</summary>
    public string? SourcePositionPath { get; set; }

    /// <summary>Property of type <see cref="Position" /> (nullable).</summary>
    public string? TargetPositionPath { get; set; }

    public string? DragHandlePath { get; set; }
    public string? ZIndexPath { get; set; }
    public string? AriaLabelPath { get; set; }

    /// <summary>Property of type <see cref="XYPosition" /> (nullable).</summary>
    public string? OriginPath { get; set; }

    /// <summary>Rotation in degrees; written by <c>NodeRotator</c>.</summary>
    public string? RotationPath { get; set; }

    public string? InitialWidthPath { get; set; }
    public string? InitialHeightPath { get; set; }

    /// <summary>Property of type <c>IReadOnlyList&lt;HandleInfo&gt;</c>.</summary>
    public string? HandlesPath { get; set; }
}

/// <summary>Mapping between the properties of an edge ViewModel and an <see cref="Edge" /> (see <c>FlowView.EdgesSource</c>).</summary>
public class EdgeMappingBase
{
    public string IdPath { get; set; } = "Id";
    public string SourcePath { get; set; } = "Source";
    public string TargetPath { get; set; } = "Target";
    public string? SourceHandlePath { get; set; }
    public string? TargetHandlePath { get; set; }
    public string? TypePath { get; set; }
    public string? LabelPath { get; set; }
    public string? AnimatedPath { get; set; }
    public string? HiddenPath { get; set; }
    public string? SelectablePath { get; set; }
    public string? DeletablePath { get; set; }
    public string? SelectedPath { get; set; }

    /// <summary>
    ///     Property supplied to <c>Edge.Data</c> (read by the path providers and the edge templates). Unlike
    ///     <see cref="NodeMappingBase.DataPath" />, <c>null</c> does <b>not</b> put the ViewModel in <c>Data</c>: it is not mapped.
    /// </summary>
    public string? DataPath { get; set; }

    /// <summary>Property of type <see cref="EdgeMarker" /> for the start marker.</summary>
    public string? MarkerStartPath { get; set; }

    /// <summary>Property of type <see cref="EdgeMarker" /> for the end marker.</summary>
    public string? MarkerEndPath { get; set; }

    public string? MarkerStartKeyPath { get; set; }
    public string? MarkerEndKeyPath { get; set; }
    public string? ReconnectablePath { get; set; }
    public string? InteractionWidthPath { get; set; }
    public string? ZIndexPath { get; set; }
    public string? AriaLabelPath { get; set; }

    /// <summary>Property of type <see cref="EdgeStyleOptions" />.</summary>
    public string? StylePath { get; set; }

    /// <summary>Property of type <see cref="EdgeLabelOptions" />.</summary>
    public string? LabelStylePath { get; set; }

    /// <summary>Property of type <see cref="EdgePathOptions" />.</summary>
    public string? PathOptionsPath { get; set; }

    /// <summary>Property of type <see cref="EdgeMarkerOptions" />.</summary>
    public string? MarkerStartOptionsPath { get; set; }

    /// <summary>Property of type <see cref="EdgeMarkerOptions" />.</summary>
    public string? MarkerEndOptionsPath { get; set; }
}
