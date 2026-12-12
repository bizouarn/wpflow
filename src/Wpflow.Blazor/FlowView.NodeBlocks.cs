using System.Runtime.InteropServices;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace Wpflow.Blazor;

public partial class FlowView
{
    /// <summary>Number of nodes (by position in <see cref="Nodes" />) that share a block.</summary>
    private const int NodeBlockSize = 50;

    /// <summary>What the drawing of a node depends on (see <c>FlowNodeHost</c>): equal slots draw the same.</summary>
    private readonly record struct NodeSlot(Node Node, string Classes, string Style, string? Label, RenderFragment<Node>? Template,
        bool Held = false)
    {
        public bool Equals(NodeSlot other) =>
            ReferenceEquals(Node, other.Node) && Classes == other.Classes && Style == other.Style && Label == other.Label
            && Equals(Template, other.Template);

        public override int GetHashCode() => Node.Id.GetHashCode(StringComparison.Ordinal);
    }

    /// <summary>
    ///     The rendered nodes by block: a block is only given to Blazor again when one of its nodes changed, so that moving one node of a
    ///     large graph does not have the framework compare the thousands of others (parameters, keys) at each step.
    /// </summary>
    private sealed class NodeBlock(int index)
    {
        public int Index { get; } = index;

        /// <summary>The <c>@key</c> of the block, boxed once instead of at every render.</summary>
        public object Key { get; } = index;

        /// <summary>What the block draws (see FlowView.razor), made once.</summary>
        public RenderFragment? Content { get; set; }

        public int Version { get; set; }
        public List<NodeSlot> Items { get; } = [];
    }

    private readonly List<NodeBlock> _nodeBlocks = [];
    private readonly List<int> _renderIndex = []; // position in Nodes of each entry of _renderNodes
    private int _nodeBlockVersion;
    private int _slotFlags = -1;

    /// <summary>Settings read by the markup of a node that is not part of its slot: when one changes, every block is redone.</summary>
    private int NodeFlags() =>
        (NodesFocusable && !DisableKeyboardA11y ? 1 : 0)
        | (OnNodeContextMenu.HasDelegate || OnSelectionContextMenu.HasDelegate ? 2 : 0)
        | (OnNodeMouseEnter.HasDelegate || PaneHoverWanted ? 4 : 0)
        | (OnNodeMouseLeave.HasDelegate || PaneHoverWanted ? 8 : 0)
        | (OnNodeMouseMove.HasDelegate ? 16 : 0)
        | (ElevateNodesOnSelect ? 32 : 0)
        | (_useAbs ? 64 : 0)
        | (NodeAriaLabelProvider != null ? 128 : 0)
        | ((int)ZIndexMode << 8);

    private void UpdateNodeBlocks()
    {
        var flags = NodeFlags();
        var all = flags != _slotFlags || _groupingsChanged; // a grouping node came or went: its stacking changed
        _groupingsChanged = false;
        _slotFlags = flags;
        var blockCount = (Nodes.Count + NodeBlockSize - 1) / NodeBlockSize;
        while (_nodeBlocks.Count < blockCount) _nodeBlocks.Add(new NodeBlock(_nodeBlocks.Count));
        if (_nodeBlocks.Count > blockCount) _nodeBlocks.RemoveRange(blockCount, _nodeBlocks.Count - blockCount);

        // On a flat graph without a label provider, everything a slot holds but its template comes from the node and from settings that
        // are in the flags: the same node in the same place has nothing to compose again.
        var composed = !all && !_useAbs && NodeAriaLabelProvider == null;
        var position = 0;
        var (nodes, indexes, holds) = ElementNodes();
        for (var b = 0; b < blockCount; b++)
        {
            var block = _nodeBlocks[b];
            var changed = all;
            var slot = 0;
            while (position < nodes.Count && indexes[position] / NodeBlockSize == b)
            {
                var held = holds != null && holds[position]; // not asked to the pool: a drag step would hash every id
                var n = nodes[position++];
                var template = TemplateFor(n);
                var shown = slot < block.Items.Count;
                if (shown)
                {
                    // Read in place: copying each slot (a struct with five references) at every step of a drag showed up in profiles.
                    ref readonly var drawn = ref CollectionsMarshal.AsSpan(block.Items)[slot]; // what the slot showed
                    if (composed && ReferenceEquals(drawn.Node, n) && Equals(drawn.Template, template) && drawn.Held == held)
                    {
                        slot++;
                        continue;
                    }
                }

                var next = held
                    ? new NodeSlot(n, NodeClasses(n) + " wf-held", NodeStyle(n) + "display:none;", NodeLabel(n), template, true)
                    : new NodeSlot(n, NodeClasses(n), NodeStyle(n), NodeLabel(n), template);
                if (!shown)
                {
                    block.Items.Add(next);
                    changed = true;
                }
                else if (!CollectionsMarshal.AsSpan(block.Items)[slot].Equals(next))
                {
                    block.Items[slot] = next;
                    changed = true;
                }

                slot++;
            }

            if (block.Items.Count > slot)
            {
                block.Items.RemoveRange(slot, block.Items.Count - slot);
                changed = true;
            }

            if (changed) block.Version = ++_nodeBlockVersion;
        }
    }

    // The nodes of the last complete pass that drew every node of a flat graph without virtualization, in their slots: block
    // i / NodeBlockSize, slot i % NodeBlockSize (see RedrawChangedNodesOnly).
    private Node[] _prepared = [];
    private bool _preparedFlat;
    private RenderFragment<Node>? _preparedTemplate;
    private KeyValuePair<string, RenderFragment<Node>>[]? _preparedTemplates;
    private readonly List<int> _changedSlots = [];

    /// <summary>After a complete pass: can the next render only look at the nodes that are new objects?</summary>
    private void RememberFlatPass(bool notVirtualized)
    {
        _preparedFlat = notVirtualized && !_retaining && _held.Count == 0 && _renderNodes.Count == Nodes.Count;
        if (!_preparedFlat) return;
        Remember(Nodes, ref _prepared);
        if (SameTemplates()) return;
        _preparedTemplate = NodeTemplate;
        _preparedTemplates = NodeTemplates?.ToArray();
    }

    private bool SameTemplates()
    {
        if (!Equals(NodeTemplate, _preparedTemplate)) return false;
        if (NodeTemplates == null || _preparedTemplates == null) return NodeTemplates == null && _preparedTemplates == null;
        if (NodeTemplates.Count != _preparedTemplates.Length) return false;
        foreach (var (type, template) in _preparedTemplates)
            if (!NodeTemplates.TryGetValue(type, out var now) || !Equals(now, template))
                return false;
        return true;
    }

    /// <summary>
    ///     A render of a flat graph without virtualization whose nodes have the same ids in the same order as at the last complete
    ///     pass, none hidden (a drag step, a selection, a measurement): only the slots of the nodes that are new objects are composed
    ///     again, instead of walking every node to gather, compare and place them. Under the conditions where
    ///     <see cref="UpdateNodeBlocks" /> already keeps the slot of an unchanged node as it is. False: a complete pass is needed.
    /// </summary>
    private bool RedrawChangedNodesOnly()
    {
        if (!_preparedFlat || _groupingsChanged || WaitsForViewSize || Virtualizes || _retaining || _held.Count > 0 || _useAbs
            || NodeAriaLabelProvider != null || Nodes.Count != _prepared.Length || NodeFlags() != _slotFlags || !SameTemplates())
            return false;
        _changedSlots.Clear();
        for (var i = 0; i < _prepared.Length; i++)
        {
            var n = Nodes[i];
            if (ReferenceEquals(n, _prepared[i])) continue;
            if (n.Hidden || n.Id != _prepared[i].Id) return false;
            _changedSlots.Add(i);
        }

        foreach (var i in _changedSlots)
        {
            var n = Nodes[i];
            _prepared[i] = n;
            _renderNodes[i] = n;
            var block = _nodeBlocks[i / NodeBlockSize];
            var next = new NodeSlot(n, NodeClasses(n), NodeStyle(n), NodeLabel(n), TemplateFor(n));
            if (CollectionsMarshal.AsSpan(block.Items)[i % NodeBlockSize].Equals(next)) continue;
            block.Items[i % NodeBlockSize] = next;
            block.Version = ++_nodeBlockVersion;
        }

        return true;
    }

    private sealed class EdgeBlock(int index)
    {
        public int Index { get; } = index;

        /// <summary>The <c>@key</c>s of the block and of its labels, made once instead of at every render.</summary>
        public object Key { get; } = index;

        public string LabelKey { get; } = "l" + index;

        /// <summary>What the block draws: its edges, then their labels (see FlowView.razor), made once.</summary>
        public RenderFragment? Content { get; set; }

        public RenderFragment? LabelContent { get; set; }

        public int Version { get; set; }
        public List<EdgeView> Items { get; } = [];
    }

    private readonly List<EdgeBlock> _edgeBlocks = [];
    private int _edgeBlockVersion;
    private int[] _edgeBlockStarts = []; // position in the drawn edges of the first edge of each block, at the last complete update

    /// <summary>
    ///     The same for the edges, by position in the list they come from (<see cref="Edges" />, or its stacking order), not among
    ///     those drawn: edges that come into the view (or leave it) would otherwise shift all the following ones into other
    ///     blocks, where Blazor creates their elements again. An unchanged edge keeps its <see cref="EdgeView" />.
    /// </summary>
    private void UpdateEdgeBlocks(List<DrawnEdge> drawn)
    {
        if (_edgeViewsPatched && ReferenceEquals(drawn, _edgeViews))
        {
            // Only some views of the last complete pass were replaced (see RedrawEdgesOfChangedNodes): the blocks hold the same edges.
            foreach (var p in _changedEdges)
            {
                var (index, view) = drawn[p];
                var b = index / NodeBlockSize;
                var block = _edgeBlocks[b];
                var slot = p - _edgeBlockStarts[b];
                if (ReferenceEquals(block.Items[slot], view)) continue;
                block.Items[slot] = view;
                block.Version = ++_edgeBlockVersion;
            }

            return;
        }

        var blockCount = (Edges.Count + NodeBlockSize - 1) / NodeBlockSize;
        if (_edgeBlockStarts.Length != blockCount) _edgeBlockStarts = new int[blockCount];
        while (_edgeBlocks.Count < blockCount) _edgeBlocks.Add(new EdgeBlock(_edgeBlocks.Count));
        if (_edgeBlocks.Count > blockCount) _edgeBlocks.RemoveRange(blockCount, _edgeBlocks.Count - blockCount);
        var position = 0;
        for (var b = 0; b < blockCount; b++)
        {
            var block = _edgeBlocks[b];
            var changed = false;
            var slot = 0;
            _edgeBlockStarts[b] = position;
            for (; position < drawn.Count && drawn[position].Index / NodeBlockSize == b; position++, slot++)
            {
                var view = drawn[position].View;
                if (slot == block.Items.Count) block.Items.Add(view);
                else if (!ReferenceEquals(block.Items[slot], view)) block.Items[slot] = view;
                else continue;
                changed = true;
            }

            if (block.Items.Count > slot)
            {
                block.Items.RemoveRange(slot, block.Items.Count - slot);
                changed = true;
            }

            if (changed) block.Version = ++_edgeBlockVersion;
        }
    }

    /// <summary>A node element was just created: if its size was being observed, it was on an element that is gone.</summary>
    internal void NodeHostCreated(string id)
    {
        if (_module != null && _observed.Contains(id)) _ = _module.InvokeVoidAsync("observeNode", _root, id).AsTask();
    }
}
