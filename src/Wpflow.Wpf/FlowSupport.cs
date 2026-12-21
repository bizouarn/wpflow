using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using Wpflow.Core;

namespace Wpflow.Wpf;

public enum ColorMode
{
    Light,
    Dark
}

public sealed class FlowDropEventArgs(XYPosition position, IDataObject data) : EventArgs
{
    /// <summary>Drop position in flow coordinates.</summary>
    public XYPosition Position { get; } = position;

    public IDataObject Data { get; } = data;
}

/// <summary>UI Automation peer of the surface: a named container whose children are the nodes.</summary>
public sealed class FlowViewAutomationPeer(FlowView owner) : FrameworkElementAutomationPeer(owner)
{
    protected override string GetClassNameCore() => nameof(FlowView);
    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Pane;

    protected override string GetNameCore()
    {
        var name = base.GetNameCore();
        return string.IsNullOrEmpty(name) ? "Flow diagram" : name;
    }
}

/// <summary>Peer of a node: exposes its name and its selection state (SelectionItem pattern).</summary>
public sealed class NodeHostAutomationPeer(NodeHost owner) : FrameworkElementAutomationPeer(owner), ISelectionItemProvider
{
    private NodeHost Host => (NodeHost)Owner;

    protected override string GetClassNameCore() => nameof(NodeHost);
    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ListItem;

    protected override string GetNameCore()
    {
        var name = base.GetNameCore();
        if (!string.IsNullOrEmpty(name)) return name;
        return Host.Node is { } n ? $"Node {n.Data as string ?? n.Id}" : "Node";
    }

    public override object? GetPattern(PatternInterface patternInterface) =>
        patternInterface == PatternInterface.SelectionItem ? this : base.GetPattern(patternInterface);

    public bool IsSelected => Host.IsSelected;
    public IRawElementProviderSimple? SelectionContainer => null;

    public void Select() => Host.RequestSelect(false);
    public void AddToSelection() => Host.RequestSelect(true);
    public void RemoveFromSelection() => Host.RequestDeselect();
}

/// <summary>
///     Peer of an edge (drawn path or template): exposes its name (<see cref="Edge.AriaLabel" />, then
///     <see cref="FlowView.EdgeAriaLabelProvider" />, else "Edge from A to B"), its id as <c>AutomationId</c> and its selection
///     state (SelectionItem pattern), as the nodes do.
/// </summary>
public sealed class EdgeAutomationPeer : FrameworkElementAutomationPeer, ISelectionItemProvider
{
    internal EdgeAutomationPeer(FrameworkElement owner, string edgeId) : base(owner)
    {
        EdgeId = edgeId;
    }

    /// <summary>Id of the edge this peer stands for.</summary>
    public string EdgeId { get; }

    private FlowView? Flow => FlowView.FindAncestor<FlowView>(Owner);

    private Edge? Edge => Flow?.GetEdge(EdgeId);

    protected override string GetClassNameCore() => "Edge";
    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ListItem;

    protected override string GetNameCore()
    {
        // AutomationProperties.Name, set by the edge layer from the aria label. Not base.GetNameCore(): for a template edge (a
        // ContentControl), it would give the text of its content.
        var name = System.Windows.Automation.AutomationProperties.GetName(Owner);
        if (!string.IsNullOrEmpty(name)) return name;
        return Edge is { } edge ? SelectionOps.EdgeName(edge, Flow?.EdgeAriaLabelProvider) : "Edge";
    }

    protected override string GetAutomationIdCore()
    {
        var id = base.GetAutomationIdCore();
        return string.IsNullOrEmpty(id) ? "edge-" + EdgeId : id;
    }

    public override object? GetPattern(PatternInterface patternInterface) =>
        patternInterface == PatternInterface.SelectionItem ? this : base.GetPattern(patternInterface);

    public bool IsSelected => Edge?.Selected == true;
    public IRawElementProviderSimple? SelectionContainer => null;

    public void Select() => Flow?.SelectEdge(EdgeId, false);
    public void AddToSelection() => Flow?.SelectEdge(EdgeId, true);
    public void RemoveFromSelection() => Flow?.ApplyEdgeChanges([new EdgeSelectChange(EdgeId, false)]);
}
