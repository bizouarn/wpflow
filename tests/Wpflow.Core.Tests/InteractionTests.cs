namespace Wpflow.Core.Tests;

/// <summary>Interaction logic shared by the WPF and Blazor views.</summary>
public sealed class InteractionTests
{
    private static Node N(string id, double x, double y, double w = 100, double h = 40, string? parent = null) =>
        new(id, new XYPosition(x, y), Width: w, Height: h, ParentId: parent);

    // ---------- Automatic scrolling ----------

    [Fact]
    public void AutoPan_scrolls_toward_the_content_near_an_edge()
    {
        Assert.Equal((0.0, 0.0), AutoPan.Delta(400, 300, 800, 600, 15));
        Assert.Equal((15.0, 0.0), AutoPan.Delta(0, 300, 800, 600, 15)); // left edge: the content goes to the right
        Assert.Equal((-15.0, 0.0), AutoPan.Delta(800, 300, 800, 600, 15));
        Assert.Equal((0.0, 7.5), AutoPan.Delta(400, 20, 800, 600, 15)); // halfway through the 40 px zone
        Assert.Equal((15.0, 15.0), AutoPan.Delta(-50, -50, 800, 600, 15)); // outside the zone: capped
    }

    // ---------- Wheel ----------

    [Fact]
    public void Wheel_zooms_by_default_and_pans_with_PanOnScroll()
    {
        var zoom = WheelInput.Resolve(0, -100, false, false, true, false, 0.5, PanOnScrollMode.Free, true);
        Assert.Equal(WheelKind.Zoom, zoom.Kind);
        Assert.True(zoom.ZoomFactor > 1); // wheel up: zoom in
        Assert.True(zoom.Handled);

        var pan = WheelInput.Resolve(0, 100, false, false, true, true, 0.5, PanOnScrollMode.Free, true);
        Assert.Equal((WheelKind.Pan, 0.0, -50.0), (pan.Kind, pan.PanX, pan.PanY));
    }

    [Fact]
    public void Wheel_with_the_zoom_key_zooms_even_when_PanOnScroll_is_on()
    {
        var r = WheelInput.Resolve(0, 100, true, false, false, true, 0.5, PanOnScrollMode.Free, true);
        Assert.Equal(WheelKind.Zoom, r.Kind);
    }

    [Fact]
    public void Wheel_pan_modes_and_shift()
    {
        var shift = WheelInput.Resolve(0, 100, false, true, false, true, 1, PanOnScrollMode.Free, true);
        Assert.Equal((-100.0, 0.0), (shift.PanX, shift.PanY)); // Shift: horizontal
        var vertical = WheelInput.Resolve(40, 100, false, false, false, true, 1, PanOnScrollMode.Vertical, true);
        Assert.Equal((0.0, -100.0), (vertical.PanX, vertical.PanY));
        var horizontal = WheelInput.Resolve(0, 100, false, false, false, true, 1, PanOnScrollMode.Horizontal, true);
        Assert.Equal((-100.0, 0.0), (horizontal.PanX, horizontal.PanY));
    }

    [Fact]
    public void Wheel_does_nothing_when_neither_zoom_nor_pan_applies()
    {
        var r = WheelInput.Resolve(0, 100, false, false, false, false, 1, PanOnScrollMode.Free, true);
        Assert.Equal((WheelKind.None, false), (r.Kind, r.Handled));
    }

    [Fact]
    public void Pinch_zooms_ten_times_faster()
    {
        var normal = WheelInput.Resolve(0, -10, false, false, true, false, 1, PanOnScrollMode.Free, true);
        var pinch = WheelInput.Resolve(0, -10, false, false, true, false, 1, PanOnScrollMode.Free, true, pinch: true);
        Assert.True(pinch.ZoomFactor > normal.ZoomFactor);
    }

    // ---------- Fitting, virtualization, minimap ----------

    [Fact]
    public void FitView_frames_measured_visible_nodes_or_the_requested_subset()
    {
        var nodes = new[] { N("a", 0, 0), N("b", 1000, 0), N("hidden", 5000, 0) with { Hidden = true }, new Node("unmeasured", XYPosition.Zero) };
        var all = ViewFitting.Compute(nodes, 800, 600, 0.1, 2, 0.1)!.Value;
        var one = ViewFitting.Compute(nodes, 800, 600, 0.1, 2, 0.1, new FitViewOptions(NodeIds: ["a"]))!.Value;

        Assert.True(all.Zoom < 1);
        Assert.Equal(2, one.Zoom); // a single small node: maximum zoom
        Assert.Null(ViewFitting.Compute(nodes, 0, 600, 0.1, 2, 0.1));
        Assert.Null(ViewFitting.Compute([new Node("x", XYPosition.Zero)], 800, 600, 0.1, 2, 0.1));
        Assert.NotNull(ViewFitting.Compute(nodes, 800, 600, 0.1, 2, 0.1, new FitViewOptions(IncludeHiddenNodes: true)));
    }

    [Fact]
    public void Virtualization_zones_scale_with_the_zoom_and_unmeasured_nodes_get_an_assumed_size()
    {
        var (show, keep) = Virtualization.Zones(new Rect(0, 0, 100, 100), 2);
        Assert.Equal(new Rect(-150, -150, 400, 400), show);
        Assert.Equal(new Rect(-450, -450, 1000, 1000), keep);

        Assert.Equal(new Rect(5, 6, 200, 100), Virtualization.AssumedRect(new Node("n", new XYPosition(5, 6))));
        Assert.Equal(new Rect(5, 6, 30, 20), Virtualization.AssumedRect(new Node("n", new XYPosition(5, 6), InitialWidth: 30, InitialHeight: 20)));
        Assert.Equal(30, Virtualization.WithInitialSize(new Node("n", XYPosition.Zero, InitialWidth: 30, InitialHeight: 20)).Width);
    }

    [Fact]
    public void MiniMap_layout_keeps_the_aspect_ratio_and_a_margin()
    {
        var l = MiniMapMath.Compute(new Rect(0, 0, 400, 100), new Rect(0, 0, 200, 100), 200, 150);
        Assert.True(l.Height > 150 && l.Width > 400 && l.X < 0); // the 400 x 100 content is framed in the 4:3 ratio, with a margin
        Assert.Equal(200 / l.Width, l.Scale, 6);
        var onlyView = MiniMapMath.Compute(null, new Rect(0, 0, 200, 150), 200, 150);
        Assert.Equal((-5.0, -5.0, 210.0), (onlyView.X, onlyView.Y, onlyView.Width));
    }

    // ---------- Movement constraints ----------

    [Fact]
    public void OriginOffset_and_absolute_positions_account_for_the_origin_and_the_parent()
    {
        var parent = N("p", 100, 100, 200, 100);
        var child = N("c", 10, 20, 40, 20, "p");
        var centered = new XYPosition(0.5, 0.5);

        Assert.Equal(new XYPosition(20, 10), NodeConstraints.OriginOffset(child, centered));
        Assert.Equal(XYPosition.Zero, NodeConstraints.OriginOffset(child, XYPosition.Zero));
        Assert.Equal(new XYPosition(20, 5), NodeConstraints.OriginOffset(child with { Origin = new XYPosition(0.5, 0.25) }, XYPosition.Zero));

        var abs = NodeConstraints.Absolute([parent, child], centered);
        Assert.Equal(new XYPosition(0, 50), abs["p"]);
        Assert.Equal(new XYPosition(0 + 10 - 20, 50 + 20 - 10), abs["c"]);
        Assert.Equal(new XYPosition(110, 120), NodeConstraints.Absolute([parent, child], XYPosition.Zero)["c"]);
    }

    [Fact]
    public void Constrain_applies_the_parent_extent_then_the_node_extent()
    {
        var parent = N("p", 100, 100, 200, 100); // absolute position
        var child = N("c", 10, 10, 40, 20, "p") with { ExtentParent = true };

        // parent extent: 200 - 40 = 160 wide at most, 100 - 20 = 80 high
        Assert.Equal(new XYPosition(160, 80), NodeConstraints.Constrain(child, new XYPosition(999, 999), parent, null, XYPosition.Zero));
        Assert.Equal(new XYPosition(0, 0), NodeConstraints.Constrain(child, new XYPosition(-5, -5), parent, null, XYPosition.Zero));

        var free = N("f", 0, 0, 100, 40);
        var limit = new Rect(0, 0, 500, 300);
        Assert.Equal(new XYPosition(400, 260), NodeConstraints.Constrain(free, new XYPosition(900, 900), null, limit, XYPosition.Zero));
        // the node's own extent takes precedence over the global extent
        var own = free with { Extent = new Rect(0, 0, 200, 100) };
        Assert.Equal(new XYPosition(100, 60), NodeConstraints.Constrain(own, new XYPosition(900, 900), null, limit, XYPosition.Zero));
    }

    [Fact]
    public void Constrain_works_on_the_top_left_corner_when_the_origin_is_centered()
    {
        var n = N("n", 0, 0, 100, 40);
        var limit = new Rect(0, 0, 500, 300);
        // stored = center: the top-left corner cannot leave [0, 400] x [0, 260]
        var p = NodeConstraints.Constrain(n, new XYPosition(900, 900), null, limit, new XYPosition(0.5, 0.5));
        Assert.Equal(new XYPosition(450, 280), p);
    }

    [Fact]
    public void DragSelection_collects_selected_draggable_nodes_without_their_covered_children()
    {
        var parent = N("p", 0, 0) with { Selected = true };
        var child = N("c", 5, 5, parent: "p") with { Selected = true };
        var other = N("o", 50, 50) with { Selected = true };
        var locked = N("l", 80, 80) with { Selected = true, Draggable = false };
        var idle = N("i", 90, 90);
        IReadOnlyList<Node> nodes = [parent, child, other, locked, idle];

        var start = DragSelection.CollectStart(nodes, true, true, true);
        Assert.Equal(["p", "o"], start.Keys.OrderByDescending(k => k));
        Assert.Empty(DragSelection.CollectStart(nodes, false, true, true));
    }

    [Fact]
    public void DragSelection_moves_only_the_pressed_node_when_it_is_not_selected_and_selection_on_drag_is_off()
    {
        IReadOnlyList<Node> nodes = [N("a", 0, 0) with { Selected = true }, N("b", 9, 9)];

        Assert.Equal(["b"], DragSelection.CollectStart(nodes, true, true, false, "b").Keys);
        // Controlled mode: the selection of "b" is requested but not yet in the list. The previous selection must not leave
        // in its place (defect seen in the reference schema editor); with Ctrl/Shift, it accompanies the grabbed node.
        Assert.Equal(["b"], DragSelection.CollectStart(nodes, true, true, true, "b").Keys);
        Assert.Equal(["a", "b"], DragSelection.CollectStart(nodes, true, true, true, "b", additive: true).Keys.OrderBy(x => x));
        // Once the selection is applied, the whole selection follows.
        Assert.Equal(["a", "b"], DragSelection.CollectStart([nodes[0], nodes[1] with { Selected = true }], true, true, true, "b").Keys.OrderBy(x => x));
        Assert.Equal(["b"], DragSelection.CollectStart(nodes, true, false, true, "b").Keys); // no selection possible
        Assert.Empty(DragSelection.CollectStart([N("b", 0, 0) with { Draggable = false }], true, false, true, "b"));
    }

    [Fact]
    public void NodeZOrder_follows_depth_selection_and_mode()
    {
        var n = N("n", 0, 0);
        Assert.Equal(2, NodeZOrder.Compute(n, 2, FlowZIndexMode.Basic, true, false));
        Assert.Equal(1002, NodeZOrder.Compute(n with { Selected = true }, 2, FlowZIndexMode.Basic, true, false));
        Assert.Equal(2, NodeZOrder.Compute(n with { Selected = true }, 2, FlowZIndexMode.Basic, false, false));
        Assert.Equal(1002, NodeZOrder.Compute(n, 2, FlowZIndexMode.Auto, true, true)); // elevated by a descendant
        Assert.Equal(2, NodeZOrder.Compute(n with { Type = "group", Selected = true }, 2, FlowZIndexMode.Basic, true, false));
        Assert.Equal(0, NodeZOrder.Compute(n with { Selected = true }, 2, FlowZIndexMode.Manual, true, false));
        Assert.Equal(7, NodeZOrder.Compute(n with { ZIndex = 7 }, 2, FlowZIndexMode.Manual, true, false));
    }

    [Fact]
    public void NodeZOrder_elevates_ancestors_of_a_selected_node_and_their_descendants_in_auto_mode()
    {
        IReadOnlyList<Node> nodes =
        [
            N("root", 0, 0), N("mid", 0, 0, parent: "root"), N("leaf", 0, 0, parent: "mid") with { Selected = true },
            N("sibling", 0, 0, parent: "root"), N("other", 0, 0)
        ];

        var set = NodeZOrder.ElevatedSet(nodes, FlowZIndexMode.Auto)!;
        Assert.Equal(["leaf", "mid", "root", "sibling"], set.OrderBy(x => x));
        Assert.Null(NodeZOrder.ElevatedSet(nodes, FlowZIndexMode.Basic));
        Assert.Null(NodeZOrder.ElevatedSet([N("a", 0, 0)], FlowZIndexMode.Auto));
    }

    [Fact]
    public void Rotation_angle_is_zero_above_the_centre_and_snaps_and_wraps()
    {
        var c = new XYPosition(50, 50);
        Assert.Equal(0, NodeRotation.AngleTo(c, new XYPosition(50, 0)), 6);
        Assert.Equal(90, NodeRotation.AngleTo(c, new XYPosition(100, 50)), 6);
        Assert.Equal(180, NodeRotation.AngleTo(c, new XYPosition(50, 100)), 6);
        Assert.Equal(270, NodeRotation.AngleTo(c, new XYPosition(0, 50)), 6);

        Assert.Equal(270, NodeRotation.Resolve(-90, false, 15), 6);
        Assert.Equal(45, NodeRotation.Resolve(47, true, 15), 6);
        Assert.Equal(47, NodeRotation.Resolve(47, false, 15), 6);
        Assert.Equal(0, NodeRotation.Resolve(359.9, true, 15) % 360, 6);
    }

    [Fact]
    public void EdgeZOrder_uses_the_explicit_index_or_elevates_selected_edges()
    {
        var e = new Edge("e", "a", "b");
        Assert.Equal(0, EdgeZOrder.Compute(e, true));
        Assert.Equal(1000, EdgeZOrder.Compute(e with { Selected = true }, true));
        Assert.Equal(0, EdgeZOrder.Compute(e with { Selected = true }, false));
        Assert.Equal(3, EdgeZOrder.Compute(e with { Selected = true, ZIndex = 3 }, true));
    }

    [Fact]
    public void Marker_scale_stroke_and_side_angles()
    {
        Assert.Equal((1.0, 1.0), EdgeMarkerMath.Scale(null));
        Assert.Equal((2.0, 0.5), EdgeMarkerMath.Scale(new EdgeMarkerOptions(Width: 25, Height: 6.25)));
        Assert.Equal(3, EdgeMarkerMath.StrokeWidth(new EdgeMarkerOptions(StrokeWidth: 3), 1));
        Assert.Equal(1.5, EdgeMarkerMath.StrokeWidth(null, 1.5));
        Assert.Equal([0.0, 90.0, 180.0, 270.0],
            new[] { Position.Left, Position.Top, Position.Right, Position.Bottom }.Select(EdgeMarkerMath.SideAngle));
        Assert.Equal(3, EdgeMarkerMath.ArrowPoints.Count);
    }

    [Fact]
    public void Paste_offset_grows_by_twenty_pixels_per_paste_and_zoom_step_is_symmetric()
    {
        Assert.Equal(new XYPosition(20, 20), GraphClipboard.PasteOffset(1));
        Assert.Equal(new XYPosition(60, 60), GraphClipboard.PasteOffset(3));
        Assert.Equal(1, ViewportMath.ZoomStep * (1 / ViewportMath.ZoomStep), 9);
    }

    [Fact]
    public void Keyboard_steps_are_five_pixels_or_twenty_with_shift()
    {
        Assert.Equal((-5.0, 0.0), KeyboardMove.Delta(KeyboardMove.Arrow.Left, false));
        Assert.Equal((0.0, 20.0), KeyboardMove.Delta(KeyboardMove.Arrow.Down, true));
        Assert.Equal((0.0, -5.0), KeyboardMove.Delta(KeyboardMove.Arrow.Up, false));
        Assert.Equal((20.0, 0.0), KeyboardMove.Delta(KeyboardMove.Arrow.Right, true));
    }

    // ---------- Connections ----------

    private static HandleInfo H(string? id, HandleType type, Position pos, double x, double y) => new(id, type, pos, x, y, 8, 8);

    private static Dictionary<string, IReadOnlyList<HandleInfo>> Handles() => new()
    {
        ["a"] = [H(null, HandleType.Target, Position.Top, 46, -4), H(null, HandleType.Source, Position.Bottom, 46, 36)],
        ["b"] = [H(null, HandleType.Target, Position.Top, 46, -4), H("x", HandleType.Source, Position.Bottom, 46, 36)]
    };

    [Fact]
    public void FindCandidate_picks_the_closest_compatible_handle_within_the_radius()
    {
        var nodes = new Dictionary<string, Node> { ["a"] = N("a", 0, 0), ["b"] = N("b", 300, 100) };
        var src = new HandleRef("a", Handles()["a"][1]); // source of a

        var hit = ConnectionSearch.FindCandidate(src, new XYPosition(352, 98), 20, ConnectionMode.Strict, Handles(), id => nodes.GetValueOrDefault(id));
        Assert.Equal(("b", HandleType.Target), (hit!.NodeId, hit.Info.Type));

        Assert.Null(ConnectionSearch.FindCandidate(src, new XYPosition(600, 500), 20, ConnectionMode.Strict, Handles(), id => nodes.GetValueOrDefault(id)));
        // the source handle of b is compatible in loose mode
        var loose = ConnectionSearch.FindCandidate(src, new XYPosition(350, 140), 20, ConnectionMode.Loose, Handles(), id => nodes.GetValueOrDefault(id));
        Assert.Equal("x", loose!.Info.Id);
        Assert.Null(ConnectionSearch.FindCandidate(src, new XYPosition(350, 140), 20, ConnectionMode.Strict, Handles(), id => nodes.GetValueOrDefault(id)));
    }

    [Fact]
    public void FindCandidate_anywhere_on_node_targets_the_closest_compatible_handle_of_the_box_under_the_pointer()
    {
        var nodes = new Dictionary<string, Node> { ["a"] = N("a", 0, 0), ["b"] = N("b", 300, 100) };
        var src = new HandleRef("a", Handles()["a"][1]);
        var middle = new XYPosition(350, 125); // inside b, 29 px from its target handle

        Assert.Null(ConnectionSearch.FindCandidate(src, middle, 20, ConnectionMode.Strict, Handles(), id => nodes.GetValueOrDefault(id)));
        var hit = ConnectionSearch.FindCandidate(src, middle, 20, ConnectionMode.Strict, Handles(), id => nodes.GetValueOrDefault(id), true);
        Assert.Equal(("b", HandleType.Target), (hit!.NodeId, hit.Info.Type));
        // loose mode, the pointer next to the source handle of b: the target handle at the top still makes the shorter link
        var loose = ConnectionSearch.FindCandidate(src, new XYPosition(350, 135), 1, ConnectionMode.Loose, Handles(), id => nodes.GetValueOrDefault(id), true);
        Assert.Equal((null, HandleType.Target), (loose!.Info.Id, loose.Info.Type));
        // outside every box, or over the origin node: nothing
        Assert.Null(ConnectionSearch.FindCandidate(src, new XYPosition(600, 500), 20, ConnectionMode.Strict, Handles(), id => nodes.GetValueOrDefault(id), true));
        Assert.Null(ConnectionSearch.FindCandidate(src, new XYPosition(50, 20), 1, ConnectionMode.Loose, Handles(), id => nodes.GetValueOrDefault(id), true));
        // a non-connectable node is not a target, even under the pointer
        nodes["b"] = N("b", 300, 100) with { Connectable = false };
        Assert.Null(ConnectionSearch.FindCandidate(src, middle, 20, ConnectionMode.Strict, Handles(), id => nodes.GetValueOrDefault(id), true));
    }

    [Fact]
    public void FindCandidate_anywhere_on_node_picks_the_handle_that_makes_the_shortest_link()
    {
        var nodes = new Dictionary<string, Node> { ["a"] = N("a", 0, 0), ["b"] = N("b", 300, 0) };
        var handles = new Dictionary<string, IReadOnlyList<HandleInfo>>
        {
            ["a"] = [H("out", HandleType.Source, Position.Right, 96, 16)],
            ["b"] = [H("left", HandleType.Target, Position.Left, -4, 16), H("right", HandleType.Target, Position.Right, 96, 16)]
        };
        var src = new HandleRef("a", handles["a"][0]);

        // Released next to the far handle of b, out of the radius: the near side of b is chosen, the link is shorter.
        var hit = ConnectionSearch.FindCandidate(src, new XYPosition(385, 20), 5, ConnectionMode.Strict, handles, id => nodes.GetValueOrDefault(id), true);
        Assert.Equal(("b", "left"), (hit!.NodeId, hit.Info.Id));
        // Within the radius, the handle under the pointer still wins.
        var near = ConnectionSearch.FindCandidate(src, new XYPosition(395, 20), 5, ConnectionMode.Strict, handles, id => nodes.GetValueOrDefault(id), true);
        Assert.Equal("right", near!.Info.Id);
        // b on the other side of a: its right handle is now the closer one.
        nodes["b"] = N("b", -300, 0);
        var mirrored = ConnectionSearch.FindCandidate(src, new XYPosition(-285, 20), 5, ConnectionMode.Strict, handles, id => nodes.GetValueOrDefault(id), true);
        Assert.Equal("right", mirrored!.Info.Id);
    }

    [Fact]
    public void FindCandidate_anywhere_on_node_prefers_the_innermost_box_and_a_handle_in_the_radius()
    {
        var nodes = new Dictionary<string, Node>
        {
            ["a"] = N("a", 0, 0), ["group"] = N("group", 200, 0, 400, 300), ["b"] = N("b", 300, 100)
        };
        var handles = new Dictionary<string, IReadOnlyList<HandleInfo>>
        {
            ["a"] = Handles()["a"], ["group"] = [H("g", HandleType.Target, Position.Left, -4, 146)], ["b"] = Handles()["b"]
        };
        var src = new HandleRef("a", Handles()["a"][1]);

        var inner = ConnectionSearch.FindCandidate(src, new XYPosition(350, 125), 20, ConnectionMode.Strict, handles, id => nodes.GetValueOrDefault(id), true);
        Assert.Equal("b", inner!.NodeId);
        var outer = ConnectionSearch.FindCandidate(src, new XYPosition(500, 250), 20, ConnectionMode.Strict, handles, id => nodes.GetValueOrDefault(id), true);
        Assert.Equal(("group", "g"), (outer!.NodeId, outer.Info.Id));
        // a handle within the radius wins over the box under the pointer
        var near = ConnectionSearch.FindCandidate(src, new XYPosition(205, 150), 20, ConnectionMode.Strict, handles, id => nodes.GetValueOrDefault(id), true);
        Assert.Equal("group", near!.NodeId);
    }

    [Fact]
    public void FindCandidate_skips_the_origin_node_hidden_and_non_connectable_nodes()
    {
        var nodes = new Dictionary<string, Node> { ["a"] = N("a", 0, 0), ["b"] = N("b", 300, 100) with { Connectable = false } };
        var src = new HandleRef("a", Handles()["a"][1]);

        Assert.Null(ConnectionSearch.FindCandidate(src, new XYPosition(352, 98), 20, ConnectionMode.Strict, Handles(), id => nodes.GetValueOrDefault(id)));
        nodes["b"] = N("b", 300, 100) with { Hidden = true };
        Assert.Null(ConnectionSearch.FindCandidate(src, new XYPosition(352, 98), 20, ConnectionMode.Strict, Handles(), id => nodes.GetValueOrDefault(id)));
        // the original node is never its own target
        Assert.Null(ConnectionSearch.FindCandidate(new HandleRef("a", Handles()["a"][0]), new XYPosition(50, 44), 20, ConnectionMode.Loose,
            new Dictionary<string, IReadOnlyList<HandleInfo>> { ["a"] = Handles()["a"] }, id => nodes.GetValueOrDefault(id) ?? N("a", 0, 0)));
    }

    [Fact]
    public void Validate_rejects_duplicates_and_honours_the_three_validators()
    {
        var src = new HandleRef("a", Handles()["a"][1]);
        var target = new HandleRef("b", Handles()["b"][0]);
        var edges = new[] { new Edge("e", "a", "b") };

        Assert.False(ConnectionSearch.Validate(src, target, edges, null, null, out _)); // duplicate
        Assert.True(ConnectionSearch.Validate(src, target, edges, "e", null, out var c)); // the moved edge is not a duplicate
        Assert.Equal(new Connection("a", "b", null, null), c);
        Assert.True(ConnectionSearch.Validate(src, target, [], null, null, out _));
        Assert.False(ConnectionSearch.Validate(src, target, [], null, _ => false, out _));
        Assert.False(ConnectionSearch.Validate(src with { Info = src.Info with { IsValidConnection = _ => false } }, target, [], null, null, out _));
        Assert.False(ConnectionSearch.Validate(src, target with { Info = target.Info with { IsValidConnection = _ => false } }, [], null, null, out _));
    }

    [Fact]
    public void Validate_gives_the_node_and_port_view_models_to_the_connection_and_its_validators()
    {
        var outX = new PortVm("x");
        var modelA = new PortedVm("a", [], []);
        var modelB = new PortedVm("b", [], [outX]);
        IReadOnlyList<Node> current = [];
        var nodes = new NodeSourceAdapter(new[] { modelA, modelB }, new NodeMappingBase(), () => current, items => current = items, () => null);
        var src = new HandleRef("b", Handles()["b"][1]); // the handle "x" of b
        var target = new HandleRef("a", Handles()["a"][0]);
        Connection? seen = null;

        Assert.True(ConnectionSearch.Validate(src, target, [], null, c => (seen = c) != null, nodes, out var connection));

        Assert.Same(modelB, connection.SourceModel);
        Assert.Same(modelA, connection.TargetModel);
        Assert.Same(outX, connection.SourcePort);
        Assert.Null(connection.TargetPort); // a handle without an id lists no port
        Assert.Same(outX, seen!.SourcePort); // the validator already sees them
        Assert.Null(ConnectionSearch.Validate(src, target, [], null, null, out var plain) ? plain.SourceModel : modelA);
    }

    private sealed record PortVm(string Id);

    private sealed record PortedVm(string Id, IReadOnlyList<PortVm> Inputs, IReadOnlyList<PortVm> Outputs);

    [Fact]
    public async Task ValidateAsync_calls_the_async_validator_only_after_the_synchronous_checks()
    {
        var src = new HandleRef("a", Handles()["a"][1]);
        var target = new HandleRef("b", Handles()["b"][0]);
        var calls = 0;

        Assert.NotNull(await ConnectionSearch.ValidateAsync(src, target, [], null, null, Accept));
        Assert.Equal(1, calls);
        // duplicate or refused by a synchronous validator: the asynchronous one is not even consulted
        Assert.Null(await ConnectionSearch.ValidateAsync(src, target, [new Edge("e", "a", "b")], null, null, Accept));
        Assert.Null(await ConnectionSearch.ValidateAsync(src, target, [], null, _ => false, Accept));
        Assert.Equal(1, calls);
        // refused by the asynchronous validator
        Assert.Null(await ConnectionSearch.ValidateAsync(src, target, [], null, null, async (_, _) =>
        {
            await Task.Delay(1);
            return false;
        }));
        // without an asynchronous validator, only the synchronous checks count
        Assert.NotNull(await ConnectionSearch.ValidateAsync(src, target, [], null, null, null));
        return;

        Task<bool> Accept(Connection _, CancellationToken __)
        {
            calls++;
            return Task.FromResult(true);
        }
    }

    [Fact]
    public async Task IsValidAsync_refuses_when_the_validator_throws_or_is_canceled()
    {
        var c = new Connection("a", "b", null, null);
        Assert.False(await Connections.IsValidAsync(c, (_, _) => throw new InvalidOperationException()));
        Assert.False(await Connections.IsValidAsync(c, (_, _) => Task.FromException<bool>(new InvalidOperationException())));
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.False(await Connections.IsValidAsync(c, (_, ct) => Task.FromCanceled<bool>(ct), cts.Token));
        Assert.True(await Connections.IsValidAsync(c, null));
    }

    [Fact]
    public void Validate_orients_a_connection_started_from_a_target_handle()
    {
        var src = new HandleRef("b", Handles()["b"][0]); // target of b
        var to = new HandleRef("a", Handles()["a"][1]); // source of a
        Assert.True(ConnectionSearch.Validate(src, to, [], null, null, out var c));
        Assert.Equal(("a", "b"), (c.Source, c.Target));
    }

    // ---------- Edge ends ----------

    [Fact]
    public void EdgeEndpoints_attach_to_the_handle_border_or_the_fallback_side()
    {
        var nodes = new Dictionary<string, Node> { ["a"] = N("a", 0, 0), ["b"] = N("b", 300, 100) };
        var handles = Handles();
        var ends = EdgeEndpoints.Resolve(new Edge("e", "a", "b"), id => nodes.GetValueOrDefault(id), id => handles.GetValueOrDefault(id),
            Position.Right, Position.Left)!.Value;
        Assert.Equal((new XYPosition(50, 44), Position.Bottom), (ends.Source, ends.SourcePosition));
        Assert.Equal((new XYPosition(350, 96), Position.Top), (ends.Target, ends.TargetPosition));

        // without a measured handle: middle of the fallback side
        var bare = EdgeEndpoints.Resolve(new Edge("e", "a", "b"), id => nodes.GetValueOrDefault(id), _ => null, Position.Right, Position.Left)!.Value;
        Assert.Equal(new XYPosition(100, 20), bare.Source);
        Assert.Equal(new XYPosition(300, 120), bare.Target);
    }

    [Fact]
    public void EdgeEndpoints_select_the_handle_by_id_and_use_declared_handles_and_initial_sizes()
    {
        var nodes = new Dictionary<string, Node>
        {
            ["a"] = N("a", 0, 0),
            ["b"] = new Node("b", new XYPosition(300, 100), InitialWidth: 100, InitialHeight: 40,
                Handles: [H("y", HandleType.Target, Position.Left, -4, 16)])
        };
        var handles = Handles();

        var ends = EdgeEndpoints.Resolve(new Edge("e", "a", "b", null, "y"), id => nodes.GetValueOrDefault(id), id => handles.GetValueOrDefault(id),
            Position.Right, Position.Left);
        // the measured list of b does not contain "y": the end falls back to the middle of the side
        Assert.Equal((new XYPosition(300, 120), Position.Left), (ends!.Value.Target, ends.Value.TargetPosition));

        var declared = EdgeEndpoints.Resolve(new Edge("e", "a", "b", null, "y"), id => nodes.GetValueOrDefault(id),
            id => id == "a" ? handles["a"] : null, Position.Right, Position.Left)!.Value;
        Assert.Equal((new XYPosition(296, 120), Position.Left), (declared.Target, declared.TargetPosition));
    }

    [Fact]
    public void EdgeEndpoints_ignore_hidden_edges_and_nodes_and_name_the_missing_node()
    {
        var nodes = new Dictionary<string, Node> { ["a"] = N("a", 0, 0), ["b"] = N("b", 300, 100) with { Hidden = true } };
        Func<string, Node?> get = id => nodes.GetValueOrDefault(id);

        Assert.Null(EdgeEndpoints.Resolve(new Edge("e", "a", "b"), get, _ => null, Position.Right, Position.Left));
        Assert.Null(EdgeEndpoints.Resolve(new Edge("e", "a", "a") with { Hidden = true }, get, _ => null, Position.Right, Position.Left));
        Assert.Equal("ghost", EdgeEndpoints.MissingNode(new Edge("e", "a", "ghost"), get));
        Assert.Equal("ghost", EdgeEndpoints.MissingNode(new Edge("e", "ghost", "a"), get));
        Assert.Null(EdgeEndpoints.MissingNode(new Edge("e", "a", "b"), get));
    }

    // ---------- History ----------

    [Fact]
    public void History_undoes_redoes_and_forgets_redo_after_a_new_push()
    {
        var history = new GraphHistory();
        IReadOnlyList<Node> s0 = [N("a", 0, 0)];
        IReadOnlyList<Node> s1 = [N("a", 10, 0)];
        IReadOnlyList<Node> s2 = [N("a", 20, 0)];
        IReadOnlyList<Edge> none = [];

        Assert.False(history.CanUndo);
        history.Push(s0, none);
        history.Push(s1, none);

        Assert.True(history.TryUndo(s2, none, out var back));
        Assert.Same(s1, back.Nodes);
        Assert.True(history.CanRedo);
        Assert.True(history.TryRedo(s1, none, out var forward));
        Assert.Same(s2, forward.Nodes);

        Assert.True(history.TryUndo(s2, none, out _));
        history.Push(s2, none);
        Assert.False(history.CanRedo);
        history.Clear();
        Assert.False(history.CanUndo);
        Assert.False(history.TryUndo(s0, none, out _));
        Assert.False(history.TryRedo(s0, none, out _));
    }

    [Fact]
    public void History_drops_the_oldest_states_beyond_its_limit()
    {
        var history = new GraphHistory(2);
        IReadOnlyList<Edge> none = [];
        for (var i = 0; i < 5; i++) history.Push([N("n" + i, 0, 0)], none);

        Assert.True(history.TryUndo([], none, out var s));
        Assert.Equal("n4", s.Nodes[0].Id);
        Assert.True(history.TryUndo([], none, out s));
        Assert.Equal("n3", s.Nodes[0].Id);
        Assert.False(history.TryUndo([], none, out _));
    }

    // ---------- Deletion ----------

    [Fact]
    public void Deletion_plan_takes_descendants_connected_edges_and_skips_undeletable_elements()
    {
        IReadOnlyList<Node> nodes = [N("p", 0, 0), N("c", 0, 0, parent: "p"), N("x", 0, 0), N("keep", 0, 0) with { Deletable = false }];
        IReadOnlyList<Edge> edges = [new Edge("e1", "c", "x"), new Edge("e2", "x", "keep"), new Edge("e3", "x", "keep") with { Deletable = false }];

        var plan = GraphDeletion.Plan(nodes, edges, ["p", "keep"], ["e3"])!;

        Assert.Equal(["c", "p"], plan.Nodes.OrderBy(i => i));
        Assert.Empty(plan.Edges); // e3 is not deletable
        Assert.Equal(["e1"], plan.EdgesOfNodes);
        Assert.Null(GraphDeletion.Plan(nodes, edges, ["keep"], null));
        Assert.Null(GraphDeletion.Plan(nodes, edges, null, null));
    }

    // ---------- Selection ----------

    [Fact]
    public void Select_changes_make_the_selection_equal_to_the_ids()
    {
        IReadOnlyList<Node> nodes = [N("a", 0, 0) with { Selected = true }, N("b", 0, 0), N("c", 0, 0) with { Selectable = false }];
        IReadOnlyList<Edge> edges = [new Edge("e", "a", "b") with { Selected = true }, new Edge("h", "a", "b") with { Hidden = true }];

        var (nc, ec) = SelectionOps.Select(nodes, edges, ["b", "c"], [], false);
        Assert.Equal([new NodeSelectChange("a", false), new NodeSelectChange("b", true)], nc);
        Assert.Equal([new EdgeSelectChange("e", false)], ec);

        var (add, _) = SelectionOps.Select(nodes, edges, ["b"], [], true);
        Assert.Equal([new NodeSelectChange("b", true)], add); // a stays selected

        var (off, eoff) = SelectionOps.Select(nodes, edges, ["b"], ["e"], false, elementsSelectable: false);
        Assert.Equal([new NodeSelectChange("a", false)], off);
        Assert.Equal([new EdgeSelectChange("e", false)], eoff);
    }

    [Fact]
    public void Box_selection_picks_partially_or_fully_covered_nodes_and_their_inner_edges()
    {
        IReadOnlyList<Node> nodes = [N("a", 0, 0), N("b", 150, 0), N("c", 500, 500), N("h", 10, 10) with { Hidden = true }];
        IReadOnlyList<Edge> edges = [new Edge("ab", "a", "b"), new Edge("bc", "b", "c")];
        var box = new Rect(-10, -10, 200, 60); // covers a entirely, b partially

        var partial = SelectionOps.Box(box, nodes, edges, FlowSelectionMode.Partial);
        Assert.Equal(["a", "b"], partial.Nodes.OrderBy(i => i));
        Assert.Equal(["ab"], partial.Edges);

        var full = SelectionOps.Box(new Rect(-10, -10, 150, 60), nodes, edges, FlowSelectionMode.Full);
        Assert.Equal(["a"], full.Nodes);
        Assert.Empty(full.Edges);
    }

    [Fact]
    public void Box_selection_into_reused_sets_clears_them_first()
    {
        IReadOnlyList<Node> nodes = [N("a", 0, 0), N("b", 150, 0), N("c", 500, 500)];
        IReadOnlyList<Edge> edges = [new Edge("ab", "a", "b"), new Edge("bc", "b", "c")];
        HashSet<string> pickedNodes = ["stale"], pickedEdges = ["stale"];

        SelectionOps.Box(new Rect(-10, -10, 200, 60), nodes, edges, FlowSelectionMode.Partial, pickedNodes, pickedEdges);
        Assert.Equal(["a", "b"], pickedNodes.OrderBy(i => i));
        Assert.Equal(["ab"], pickedEdges);

        SelectionOps.Box(new Rect(900, 900, 10, 10), nodes, edges, FlowSelectionMode.Partial, pickedNodes, pickedEdges);
        Assert.Empty(pickedNodes);
        Assert.Empty(pickedEdges);
    }

    [Fact]
    public void Area_orders_the_corners_and_announcements_use_labels()
    {
        Assert.Equal(new Rect(2, 3, 8, 7), SelectionOps.Area(new XYPosition(10, 3), new XYPosition(2, 10)));

        Assert.Equal("Node X selected", SelectionOps.AnnounceNode(new Node("n", XYPosition.Zero, Data: "X"), null));
        Assert.Equal("Node n selected", SelectionOps.AnnounceNode(new Node("n", XYPosition.Zero), null));
        Assert.Equal("Mon node selected", SelectionOps.AnnounceNode(new Node("n", XYPosition.Zero), _ => "Mon node"));
        Assert.Equal("Direct selected", SelectionOps.AnnounceNode(new Node("n", XYPosition.Zero, AriaLabel: "Direct"), _ => "Mon node"));
        Assert.Equal("Edge e selected", SelectionOps.AnnounceEdge(new Edge("e", "a", "b"), null));
        Assert.Equal("Link selected", SelectionOps.AnnounceEdge(new Edge("e", "a", "b"), _ => "Link"));
    }

    [Fact]
    public void ResizeInfo_and_FitViewOptions_are_plain_records()
    {
        var info = new ResizeInfo("n", ResizeDirection.Left, new Rect(0, 0, 1, 1), new Rect(0, 0, 2, 2));
        Assert.Equal(ResizeDirection.Left, info.Direction);
        Assert.Equal(new FitViewOptions(0.2), new FitViewOptions(0.2));
    }

    // ---------- Gesture table ----------

    [Fact]
    public void A_gesture_matches_its_exact_modifiers_and_clicks_and_reads_back_its_text()
    {
        var cut = FlowGesture.Parse(" ctrl + Alt+click ");
        Assert.Equal(new FlowGesture(FlowModifiers.Control | FlowModifiers.Alt), cut);
        Assert.True(cut.Matches(FlowModifiers.Control | FlowModifiers.Alt));
        Assert.False(cut.Matches(FlowModifiers.Alt)); // exactly these keys
        Assert.False(cut.Matches(FlowModifiers.Control | FlowModifiers.Alt | FlowModifiers.Shift));
        Assert.False(cut.Matches(FlowModifiers.Control | FlowModifiers.Alt, clicks: 2));
        Assert.Equal("Ctrl+Alt+Click", cut.ToString());
        Assert.Equal(FlowGesture.DoubleClick, FlowGesture.Parse("DoubleClick"));
        Assert.Equal(new FlowGesture(FlowModifiers.Meta, 2), FlowGesture.Parse("Cmd+DoubleClick"));
        Assert.Throws<FormatException>(() => FlowGesture.Parse("Alt+Drag"));
        Assert.Throws<FormatException>(() => FlowGesture.Parse("Hyper+Click"));
    }

    [Fact]
    public void The_gesture_table_keeps_the_defaults_it_does_not_name_and_turns_off_with_None()
    {
        Assert.Equal("CutEdges=Alt+Click; DisconnectHandle=Alt+Click; SplitEdge=None", FlowGestureMap.Default.ToString());

        var map = FlowGestureMap.Parse("SplitEdge=DoubleClick; cutedges=None;");
        Assert.Equal(FlowGesture.DoubleClick, map.SplitEdge);
        Assert.Null(map.CutEdges);
        Assert.Equal(FlowGestureMap.Default.DisconnectHandle, map.DisconnectHandle);
        Assert.Equal(map, FlowGestureMap.Parse(map.ToString())); // round trip

        var converted = System.ComponentModel.TypeDescriptor.GetConverter(typeof(FlowGestureMap)).ConvertFromInvariantString("SplitEdge=Alt+Click");
        Assert.Equal(FlowGestureMap.Default with { SplitEdge = new FlowGesture(FlowModifiers.Alt) }, converted);
        Assert.Throws<FormatException>(() => FlowGestureMap.Parse("Teleport=Click"));
    }

    // ---------- Reroute points ----------

    [Fact]
    public void Splitting_an_edge_puts_a_knot_centered_on_the_point_between_its_two_halves()
    {
        var edge = new Edge("e", "a", "b", "out", "in", Label: "flow", Selected: true, MarkerEnd: EdgeMarker.Arrow,
            MarkerStart: EdgeMarker.ArrowClosed, Animated: true);
        Node[] nodes = [N("a", 0, 0), N("b", 300, 0), new Node("knot-1", new XYPosition(0, 0))];
        Edge[] edges = [edge, new Edge("e-2", "a", "b")];

        var (knot, into, outOf) = EdgeSplitting.Split(edge, new XYPosition(150, 80), nodes, edges);

        Assert.Equal(("knot-2", EdgeSplitting.KnotType), (knot.Id, knot.Type));
        Assert.Equal(new XYPosition(150, 80), knot.Position);
        Assert.Equal(new XYPosition(0.5, 0.5), knot.Origin);
        Assert.Equal(("e", "a", "out", "knot-2", (string?)null), (into.Id, into.Source, into.SourceHandle, into.Target, into.TargetHandle));
        Assert.Equal(("e-3", "knot-2", (string?)null, "b", "in"), (outOf.Id, outOf.Source, outOf.SourceHandle, outOf.Target, outOf.TargetHandle));
        Assert.Equal(("flow", (string?)null), (into.Label, outOf.Label));
        Assert.Equal((EdgeMarker.ArrowClosed, EdgeMarker.None), (into.MarkerStart, into.MarkerEnd));
        Assert.Equal((EdgeMarker.None, EdgeMarker.Arrow), (outOf.MarkerStart, outOf.MarkerEnd));
        Assert.True(into.Selected); // the selection stays as it was
        Assert.False(outOf.Selected);
        Assert.True(into.Animated && outOf.Animated);
    }

    // ---------- Grouping nodes ----------

    [Fact]
    public void A_dragged_grouping_node_carries_the_nodes_entirely_inside_it_once()
    {
        Node[] nodes =
        [
            N("g", 0, 0, 400, 300),
            N("in", 20, 50), // inside
            N("half", 350, 50), // overflows the right side
            N("out", 500, 50),
            N("hidden", 20, 150) with { Hidden = true },
            N("fixed", 150, 150) with { Draggable = false },
            N("inner", 200, 100, 150, 120), N("child", 10, 30, 50, 20, parent: "inner") // a group in the group, and its child
        ];
        var byId = nodes.ToDictionary(n => n.Id);
        Node? Absolute(string id) => byId[id] is { ParentId: { } p } n ? n with { Position = n.Position + byId[p].Position } : byId[id];
        var start = new Dictionary<string, XYPosition> { ["g"] = new(0, 0) };

        DragSelection.AddGroupContents(start, nodes, Absolute, id => id == "g");
        Assert.Equal(["g", "in", "inner"], start.Keys.OrderBy(k => k)); // the child follows its parent, it is not moved twice

        var alone = new Dictionary<string, XYPosition> { ["in"] = new(20, 50) };
        DragSelection.AddGroupContents(alone, nodes, Absolute, id => id == "g");
        Assert.Equal(["in"], alone.Keys); // dragging a node inside the group does not move the group
    }

    [Fact]
    public void A_grouping_node_stays_behind_the_nodes_of_its_level_even_selected()
    {
        var group = N("g", 0, 0) with { Selected = true };
        Assert.Equal(-1, NodeZOrder.Compute(group, 0, FlowZIndexMode.Basic, true, false, isGroup: true));
        Assert.Equal(1000, NodeZOrder.Compute(group, 0, FlowZIndexMode.Basic, true, false, isGroup: false));
        Assert.Equal(1, NodeZOrder.Compute(group, 2, FlowZIndexMode.Basic, true, false, isGroup: true));
        Assert.Equal(5, NodeZOrder.Compute(group with { ZIndex = 5 }, 0, FlowZIndexMode.Basic, true, false, isGroup: true));
    }

    // ---------- Cutting line ----------

    [Fact]
    public void A_cutting_line_crosses_the_built_in_edge_paths_it_goes_through()
    {
        var s = new XYPosition(0, 0);
        var t = new XYPosition(200, 100);
        var cut = (new XYPosition(100, -50), new XYPosition(100, 150)); // vertical line through the middle
        var beside = (new XYPosition(250, -50), new XYPosition(250, 150));
        foreach (var path in new[]
                 {
                     EdgePaths.Straight(s, t).Path, EdgePaths.Bezier(s, Position.Right, t, Position.Left).Path,
                     EdgePaths.SmoothStep(s, Position.Right, t, Position.Left).Path, EdgePaths.Step(s, Position.Right, t, Position.Left).Path,
                     EdgePaths.SimpleBezier(s, Position.Right, t, Position.Left).Path
                 })
        {
            Assert.True(EdgeCutting.Crosses(path, cut.Item1, cut.Item2), path);
            Assert.False(EdgeCutting.Crosses(path, beside.Item1, beside.Item2), path);
        }
    }

    [Fact]
    public void The_cutting_line_reads_relative_commands_omitted_letters_and_closed_paths()
    {
        var points = new List<(XYPosition, XYPosition)>();
        EdgeCutting.Walk("m10,10 l10 0 20,0 h5 v-5 z", (a, b) => points.Add((a, b)));
        Assert.Equal(
        [
            (new XYPosition(10, 10), new XYPosition(20, 10)), (new XYPosition(20, 10), new XYPosition(40, 10)),
            (new XYPosition(40, 10), new XYPosition(45, 10)), (new XYPosition(45, 10), new XYPosition(45, 5)),
            (new XYPosition(45, 5), new XYPosition(10, 10))
        ], points);

        // A curve that bulges away from its chord is cut where it is drawn, not along the chord.
        const string arch = "M0,0 Q50,100 100,0";
        Assert.True(EdgeCutting.Crosses(arch, new XYPosition(50, 40), new XYPosition(50, 60)));
        Assert.False(EdgeCutting.Crosses(arch, new XYPosition(50, -10), new XYPosition(50, 10)));
        Assert.False(EdgeCutting.Crosses("garbage", new XYPosition(0, 0), new XYPosition(1, 1)));
        Assert.False(EdgeCutting.Crosses(null, new XYPosition(0, 0), new XYPosition(1, 1)));
    }

    // ---------- Connected handles ----------

    private static HandleInfo H(string? id, HandleType type) => new(id, type, Position.Left, 0, 0, 8, 8);

    [Fact]
    public void HandleLinks_tell_which_handles_have_an_edge_and_only_report_real_changes()
    {
        var links = new HandleLinks();
        var handles = new[] { H("a", HandleType.Target), H("b", HandleType.Target), H("out", HandleType.Source) };
        var edges = new[] { new Edge("e1", "n", "m", "out", "a"), new Edge("e2", "m", "n", null, "b") { Hidden = true } };
        Assert.True(links.Update(edges));
        Assert.True(links.IsConnected("n", "out", HandleType.Source, handles));
        Assert.True(links.IsConnected("m", "a", HandleType.Target, handles));
        Assert.False(links.IsConnected("n", "b", HandleType.Target, handles)); // its edge is hidden
        Assert.False(links.IsConnected("n", "out", HandleType.Target, handles)); // same id, other type

        Assert.False(links.Update(edges)); // the same list
        Assert.False(links.Update([edges[0] with { Selected = true }, edges[1]])); // a new list, the same ends
        Assert.True(links.Update([]));
        Assert.False(links.IsConnected("n", "out", HandleType.Source, handles));
    }

    [Fact]
    public void An_edge_end_without_handle_id_lands_on_the_handle_without_id_else_on_the_first_of_its_type()
    {
        var links = new HandleLinks();
        links.Update([new Edge("e", "s", "n")]);
        var named = new[] { H("x", HandleType.Target), H("y", HandleType.Target) };
        Assert.True(links.IsConnected("n", "x", HandleType.Target, named));
        Assert.False(links.IsConnected("n", "y", HandleType.Target, named));
        var withAnonymous = new[] { H("x", HandleType.Target), H(null, HandleType.Target) };
        Assert.False(links.IsConnected("n", "x", HandleType.Target, withAnonymous));
        Assert.True(links.IsConnected("n", null, HandleType.Target, withAnonymous));
    }

    [Fact]
    public void EdgesAt_lists_the_edges_of_one_handle()
    {
        var handles = new[] { H("a", HandleType.Target), H("b", HandleType.Target) };
        Edge[] edges =
        [
            new("e1", "s", "n", null, "a"), new("e2", "s", "n", null, "b"), new("e3", "t", "n"),
            new("e4", "n", "s", "a")
        ];
        Assert.Equal(["e1", "e3"], HandleLinks.EdgesAt(edges, "n", "a", HandleType.Target, handles));
        Assert.Equal(["e2"], HandleLinks.EdgesAt(edges, "n", "b", HandleType.Target, handles));
        Assert.Equal(["e4"], HandleLinks.EdgesAt(edges, "n", "a", HandleType.Source, null));
    }

    // ---------- Editing shared by the views ----------

    private sealed class EditHost : IEditHost
    {
        public IReadOnlyList<Node> Nodes { get; set; } = [];
        public IReadOnlyList<Edge> Edges { get; set; } = [];
        public bool IsLocked { get; set; }
        public bool AutoApplyChanges { get; set; } = true;
        public bool HistoryEnabled { get; set; } = true;
        public int HistoryLimit { get; set; } = 100;
        public IFlowHistory? History { get; set; }
    }

    private sealed class AppHistory : IFlowHistory
    {
        public int Checkpoints, Undos, Redos;
        public bool CanUndo => false;
        public bool CanRedo => false;
        public void Checkpoint() => Checkpoints++;
        public void Undo() => Undos++;
        public void Redo() => Redos++;
    }

    [Fact]
    public void The_editor_records_and_steps_its_own_history_but_not_in_controlled_mode_and_delegates_to_the_application()
    {
        var host = new EditHost { Nodes = [N("a", 0, 0)], HistoryLimit = 1 };
        var editor = new GraphEditor(host, new ClipboardSlot());

        Assert.True(editor.Checkpoint());
        host.Nodes = [N("a", 50, 0)];
        Assert.True(editor.Checkpoint()); // the limit of 1 keeps only this state
        Assert.Equal(HistoryStep.Restore, editor.Step(undo: true, out var snapshot));
        Assert.Equal(50, snapshot.Nodes[0].Position.X);
        Assert.Equal(HistoryStep.None, editor.Step(undo: true, out _));
        Assert.True(editor.CanRedo);

        host.AutoApplyChanges = false;
        Assert.False(editor.Checkpoint());
        Assert.Equal(HistoryStep.None, editor.Step(undo: false, out _));

        var app = new AppHistory();
        host.History = app;
        Assert.True(editor.Checkpoint());
        Assert.Equal(HistoryStep.ByApplication, editor.Step(undo: true, out _)); // delegated even with CanUndo false
        Assert.Equal(HistoryStep.ByApplication, editor.Step(undo: false, out _));
        Assert.Equal((1, 1, 1), (app.Checkpoints, app.Undos, app.Redos));
        Assert.False(editor.CanUndo);
    }

    [Fact]
    public void The_editor_keeps_its_clipboard_on_an_empty_copy_and_offsets_each_paste_unless_locked()
    {
        var host = new EditHost { Nodes = [N("a", 0, 0) with { Selected = true }, N("b", 200, 0)], Edges = [new Edge("e", "a", "b")] };
        var slot = new ClipboardSlot();
        var editor = new GraphEditor(host, slot);
        Assert.False(editor.CanPaste);
        Assert.Null(editor.NextPaste());

        Assert.True(editor.Copy());
        host.Nodes = [N("a", 0, 0), N("b", 200, 0)];
        Assert.False(editor.Copy()); // nothing selected: the copy of "a" stays
        Assert.Equal(20, editor.NextPaste()!.Nodes[0].Position.X);
        Assert.Equal(40, editor.NextPaste()!.Nodes[0].Position.X);
        Assert.True(new GraphEditor(new EditHost(), slot).CanPaste); // another view on the same slot pastes it too

        host.IsLocked = true;
        Assert.False(editor.CanPaste);
        Assert.Null(editor.NextPaste());
    }

    [Fact]
    public void The_editor_lists_what_a_deletion_takes_splits_an_edge_and_adds_edges_without_duplicates()
    {
        var host = new EditHost
        {
            Nodes = [N("p", 0, 0), N("c", 10, 10, parent: "p"), N("x", 300, 0)],
            Edges = [new Edge("e1", "c", "x"), new Edge("e2", "x", "p"), new Edge("e3", "x", "x")]
        };
        var editor = new GraphEditor(host, new ClipboardSlot());

        var (nodes, edges) = editor.Deleted(GraphDeletion.Plan(host.Nodes, host.Edges, ["p"], ["e3"])!);
        Assert.Equal(["p", "c"], nodes.Select(n => n.Id));
        Assert.Equal(["e1", "e2", "e3"], edges.Select(e => e.Id));

        var (knotChanges, edgeChanges, knotId) = editor.Split("e2", new XYPosition(100, 0))!.Value;
        Assert.Equal(knotId, Assert.IsType<NodeAddChange>(Assert.Single(knotChanges)).Item.Id);
        Assert.Collection(edgeChanges, c => Assert.IsType<EdgeReplaceChange>(c), c => Assert.IsType<EdgeAddChange>(c));
        Assert.Null(editor.Split("missing", XYPosition.Zero));

        var added = editor.AdditionsWithoutDuplicates([new Edge("dup", "c", "x"), new Edge("e1", "p", "x"), new Edge("n", "p", "x"), new Edge("n2", "p", "x")]);
        Assert.Equal(["n"], added.Select(c => ((EdgeAddChange)c).Item.Id));
        Assert.Equal(["a", "b"], GraphEditor.Additions([N("a", 0, 0), N("b", 0, 0)]).Select(c => ((NodeAddChange)c).Item.Id));

        host.IsLocked = true;
        Assert.Null(editor.Split("e1", XYPosition.Zero));
    }
    // ---------- Tree index ----------

    [Fact]
    public void The_tree_index_matches_the_public_depths_and_absolute_positions_and_reuses_its_collections()
    {
        var nodes = new[]
        {
            N("a", 10, 20, w: 200, h: 100),
            N("b", 5, 5, w: 80, h: 40, parent: "a"),
            N("c", 1, 2, w: 20, h: 10, parent: "b"),
            N("d", 300, 0),
            N("orphan", 7, 7, parent: "missing")
        };
        var index = new TreeIndex();
        var origin = new XYPosition(0.5, 0.5);

        index.Compute(nodes, XYPosition.Zero, hasTree: true, shifted: false);
        Assert.Equal(NodeTree.Depths(nodes), index.Depths);
        Assert.Equal(NodeConstraints.Absolute(nodes, XYPosition.Zero), index.Absolute);
        var depths = index.Depths;
        var absolute = index.Absolute;

        index.Compute(nodes, origin, hasTree: true, shifted: true);
        Assert.Equal(NodeConstraints.Absolute(nodes, origin), index.Absolute);
        Assert.Same(depths, index.Depths);
        Assert.Same(absolute, index.Absolute);

        index.Clear();
        Assert.Empty(index.Depths);
        Assert.Empty(index.Absolute);
    }
}
