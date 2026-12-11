using System.Reflection;
using Microsoft.AspNetCore.Components;
using WpfView = Wpflow.Wpf.FlowView;
using BlazorView = Wpflow.Blazor.FlowView;

namespace Wpflow.Wpf.Tests;

/// <summary>
///     Both views offer the same events and the same settings. An addition on one side only fails these tests: it
///     must be done on both, or be listed here with the reason why it is specific to a platform.
/// </summary>
public class ViewParityTests
{
    private const BindingFlags Declared = BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;

    /// <summary>WPF event → Blazor callback.</summary>
    private static readonly Dictionary<string, string> Events = new()
    {
        ["FlowInitialized"] = "OnInit", ["NodesReady"] = "OnNodesInitialized", ["ErrorOccurred"] = "OnError",
        ["StateChanged"] = "OnStateChange", ["NodeChangesRequested"] = "OnNodesChange", ["EdgeChangesRequested"] = "OnEdgesChange",
        ["ConnectRequested"] = "OnConnect", ["DropRequested"] = "OnDrop", ["BeforeDelete"] = "OnBeforeDelete",
        ["Deleted"] = "OnDelete", ["SelectionChanged"] = "OnSelectionChange",
        ["NodeClick"] = "OnNodeClick", ["EdgeClick"] = "OnEdgeClick", ["PaneClick"] = "OnPaneClick",
        ["NodeDoubleClick"] = "OnNodeDoubleClick", ["EdgeDoubleClick"] = "OnEdgeDoubleClick",
        ["NodeContextMenuRequested"] = "OnNodeContextMenu", ["EdgeContextMenuRequested"] = "OnEdgeContextMenu",
        ["PaneContextMenuRequested"] = "OnPaneContextMenu", ["SelectionContextMenuRequested"] = "OnSelectionContextMenu",
        ["NodeMouseEnter"] = "OnNodeMouseEnter", ["NodeMouseMove"] = "OnNodeMouseMove", ["NodeMouseLeave"] = "OnNodeMouseLeave",
        ["EdgeMouseEnter"] = "OnEdgeMouseEnter", ["EdgeMouseMove"] = "OnEdgeMouseMove", ["EdgeMouseLeave"] = "OnEdgeMouseLeave",
        ["PaneMouseEnter"] = "OnPaneMouseEnter", ["PaneMouseMove"] = "OnPaneMouseMove", ["PaneMouseLeave"] = "OnPaneMouseLeave",
        ["PaneScroll"] = "OnPaneScroll",
        ["NodeDragStarted"] = "OnNodeDragStart", ["NodeDragging"] = "OnNodeDrag", ["NodeDragStopped"] = "OnNodeDragStop",
        ["SelectionDragStarted"] = "OnSelectionDragStart", ["SelectionDragging"] = "OnSelectionDrag",
        ["SelectionDragStopped"] = "OnSelectionDragStop",
        ["SelectionStarted"] = "OnSelectionStart", ["SelectionEnded"] = "OnSelectionEnd",
        ["ConnectStarted"] = "OnConnectStart", ["ConnectEnded"] = "OnConnectEnd",
        ["ClickConnectStarted"] = "OnClickConnectStart", ["ClickConnectEnded"] = "OnClickConnectEnd",
        ["EdgeReconnected"] = "OnReconnect", ["ReconnectStarted"] = "OnReconnectStart", ["ReconnectEnded"] = "OnReconnectEnd",
        ["ViewportMoveStarted"] = "OnMoveStart", ["ViewportMoved"] = "OnMove", ["ViewportMoveEnded"] = "OnMoveEnd"
    };

    /// <summary>The <c>XChanged</c> callbacks are the two-way property bindings that WPF binds in <c>TwoWay</c>.</summary>
    private static readonly string[] TwoWayBindings =
    [
        "NodesChanged", "EdgesChanged", "ViewportChanged", "IsLockedChanged", "SelectedNodeItemsChanged",
        "SelectedEdgeItemsChanged", "SelectedNodeChanged", "ControllerChanged"
    ];

    /// <summary>WPF property without a namesake in Blazor: the reason, or the equivalent.</summary>
    private static readonly Dictionary<string, string> WpfOnly = new()
    {
        ["ColorMode"] = "Dark", ["SnapToGrid"] = "SnapGrid", ["ConnectionState"] = "CurrentConnection",
        ["BeforeDeleteAsync"] = "OnBeforeDelete",
        ["EdgeStroke"] = "CSS", ["EdgeStrokeThickness"] = "CSS", ["SelectionOutlineGap"] = "CSS",
        ["SelectionOutlineThickness"] = "CSS", ["ConnectionLineStyle"] = "CSS",
        ["PortalLayer"] = "WPF layer; in Blazor, any content is placed in ChildContent",
        ["SelectedNodes"] = "SelectedNodeItems (SelectedNodes gives the records in Blazor)",
        ["SelectedEdges"] = "SelectedEdgeItems",
        ["CommandsReceiveEventArgs"] = "the EventCallbacks always receive the arguments"
    };

    /// <summary>Blazor parameter without a namesake in WPF: the reason, or the equivalent.</summary>
    private static readonly Dictionary<string, string> BlazorOnly = new()
    {
        ["Dark"] = "ColorMode", ["DefaultEdgeType"] = "DefaultEdgeOptions", ["DeleteKeyEnabled"] = "DeleteKeys (liste vide)",
        ["ChildContent"] = "Content", ["Class"] = "Style",
        ["NodeTemplate"] = "ressources wpflow-node-*", ["NodeTemplates"] = "ressources wpflow-node-*",
        ["EdgeTemplates"] = "ressources wpflow-edge-template-*", ["EdgeTemplate"] = "implicit DataTemplate of the edge model type", ["EdgeTypes"] = "ressources wpflow-edge-*",
        ["MarkerTemplates"] = "wpflow-marker-* resources", ["ShowBackground"] = "FlowBackground element",
        ["SelectedNodeItems"] = "SelectedNodes", ["SelectedEdgeItems"] = "SelectedEdges"
    };

    // The WPF commands: in Blazor, the EventCallbacks (compared by Every_event_exists_on_both_sides) take their place.
    private static bool IsCommand(string name) => name.EndsWith("Command");

    private static bool IsParameter(PropertyInfo p) => p.GetCustomAttribute<ParameterAttribute>() != null;

    private static bool IsCallback(Type type) =>
        type == typeof(EventCallback) || (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(EventCallback<>));

    [Fact]
    public void Every_event_exists_on_both_sides()
    {
        var wpf = typeof(WpfView).GetEvents(Declared).Select(e => e.Name).ToHashSet();
        var blazor = typeof(BlazorView).GetProperties(Declared).Where(IsParameter).ToDictionary(p => p.Name, p => p.PropertyType);

        var problems = new List<string>();
        problems.AddRange(wpf.Where(e => !Events.ContainsKey(e)).Select(e => "WPF without match: " + e));
        foreach (var (wpfEvent, callback) in Events)
        {
            if (!wpf.Contains(wpfEvent)) problems.Add("absent de WPF : " + wpfEvent);
            if (!blazor.ContainsKey(callback)) problems.Add("absent de Blazor : " + callback);
        }

        problems.AddRange(blazor.Where(p => IsCallback(p.Value) && !TwoWayBindings.Contains(p.Key) && !Events.ContainsValue(p.Key))
            .Select(p => "Blazor without match: " + p.Key));
        Assert.True(problems.Count == 0, string.Join("\n", problems.Order()));
    }

    [Fact]
    public void Every_setting_exists_on_both_sides()
    {
        var wpf = typeof(WpfView).GetProperties(Declared).Select(p => p.Name).ToHashSet();
        var blazor = typeof(BlazorView).GetProperties(Declared).Select(p => p.Name).ToHashSet();
        var parameters = typeof(BlazorView).GetProperties(Declared).Where(p => IsParameter(p) && !IsCallback(p.PropertyType))
            .Select(p => p.Name);

        var problems = wpf.Where(n => !IsCommand(n) && !blazor.Contains(n) && !WpfOnly.ContainsKey(n))
            .Select(n => "absent de Blazor : " + n)
            .Concat(parameters.Where(n => n != "OnBeforeDelete" && !BlazorOnly.ContainsKey(n) &&
                                          typeof(WpfView).GetProperty(n) == null)
                .Select(n => "absent de WPF : " + n))
            .Order().ToList();
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }
}
