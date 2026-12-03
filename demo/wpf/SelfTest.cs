using static demo.Sim;
using System.Windows;
using System.Windows.Media;
using Wpflow.Core;
using Wpflow.Wpf;

namespace demo;

/// <summary>
///     Visual self-test (enabled by WPFLOW_SELFTEST=1 with WPFLOW_SCREENSHOT): drives the real Windows mouse to
///     move a node then create a connection, in order to check the interactive behavior end to end.
/// </summary>
internal static class SelfTest
{


    public static async Task Run(FlowView flow, Action<string> log)
    {
        await Task.Delay(1000);

        // 1. Move the "shape" node by (-40, +20) screen pixels (far from the edges, so as not to trigger the auto-pan).
        var shape = Find<NodeHost>(flow).First(h => h.Node?.Id == "shape");
        var before = flow.Nodes.First(n => n.Id == "shape").Position;
        var center = Screen(shape, new Point(30, 10)); // the title bar; the socket is in the middle of the top edge
        await Drag(center, (center.X - 40, center.Y + 20));
        var after = flow.Nodes.First(n => n.Id == "shape").Position;
        Check("drag: the node follows the mouse", Near(after.X - before.X, -40 / flow.Viewport.Zoom) && Near(after.Y - before.Y, 20 / flow.Viewport.Zoom),
            $"{before} -> {after} (zoom {flow.Viewport.Zoom})");

        // 2. Connection color -> output (handle "zoom"): a 4th edge must appear.
        var edgesBefore = flow.Edges.Count;
        var src = Find<Handle>(Find<NodeHost>(flow).First(h => h.Node?.Id == "color")).First();
        var dst = Find<Handle>(Find<NodeHost>(flow).First(h => h.Node?.Id == "output"))
            .First(h => h.HandleId == "zoom");
        var from = Screen(src, new Point(src.ActualWidth / 2, src.ActualHeight / 2));
        var to = Screen(dst, new Point(dst.ActualWidth / 2 + 4, dst.ActualHeight / 2));
        await Drag(from, (to.X, to.Y));
        Check("connection: one more edge", flow.Edges.Count == edgesBefore + 1, $"edges {edgesBefore} -> {flow.Edges.Count}");

        // 3. Wheel zoom at the center of the view.
        var zoomBefore = flow.Viewport.Zoom;
        var c = Screen(flow, new Point(flow.ActualWidth / 2, flow.ActualHeight / 2));
        MoveTo(c);
        Wheel(120);
        await Task.Delay(300);
        Check("wheel: zoom in", flow.Viewport.Zoom > zoomBefore, $"{zoomBefore:0.00} -> {flow.Viewport.Zoom:0.00}");

        // 4. Pan by dragging the background.
        var vpBefore = flow.Viewport;
        var empty = Screen(flow, new Point(100, 300));
        await Drag(empty, (empty.X + 50, empty.Y + 30));
        Check("pan: the view follows the mouse without zooming",
            Near(flow.Viewport.X - vpBefore.X, 50) && Near(flow.Viewport.Y - vpBefore.Y, 30) && flow.Viewport.Zoom == vpBefore.Zoom,
            $"({vpBefore.X:0},{vpBefore.Y:0}) -> ({flow.Viewport.X:0},{flow.Viewport.Y:0})");

        // 5. Selection then deletion with the Delete key.
        var zoomNode = Find<NodeHost>(flow).First(h => h.Node?.Id == "zoom");
        var zc = Screen(zoomNode, new Point(30, 10));
        await Drag(zc, (zc.X, zc.Y)); // simple clic
        Check("click: the node is selected", flow.Nodes.First(n => n.Id == "zoom").Selected);

        // 6. Reconnection: we grab the edge "e-shape" near its target and drop it on the handle "color".
        var output = Find<NodeHost>(flow).First(h => h.Node?.Id == "output");
        var shapeHandle = Find<Handle>(output).First(h => h.HandleId == "shape");
        var colorHandle = Find<Handle>(output).First(h => h.HandleId == "color");
        var zoomLevel = flow.Viewport.Zoom;
        var grab = Screen(shapeHandle, new Point(shapeHandle.ActualWidth / 2, shapeHandle.ActualHeight));
        grab = grab with { Y = grab.Y + 12 * zoomLevel }; // the cable arrives from below
        var drop = Screen(colorHandle, new Point(colorHandle.ActualWidth / 2, colorHandle.ActualHeight / 2));
        await Drag(grab, (drop.X, drop.Y));
        var reconnected = flow.Edges.First(e => e.Id == "e-shape");
        Check("reconnection: the end changes handle", reconnected.TargetHandle == "color", $"handle = {reconnected.TargetHandle}");

        // 7. Undo x3: reconnection, connection, movement.
        flow.Undo();
        var undoneHandle = flow.Edges.First(e => e.Id == "e-shape").TargetHandle;
        Check("undo 1: the reconnection", undoneHandle == "shape", $"handle = {undoneHandle}");
        flow.Undo();
        Check("undo 2: the connection", flow.Edges.Count == edgesBefore, $"edges = {flow.Edges.Count}");
        flow.Undo();
        var undonePosition = flow.Nodes.First(n => n.Id == "shape").Position;
        Check("undo 3: the movement", undonePosition == before, $"{undonePosition} (attendu {before})");
        flow.Redo();
        var redonePosition = flow.Nodes.First(n => n.Id == "shape").Position;
        Check("redo: the movement", redonePosition == after, $"{redonePosition} (attendu {after})");

        // 8. Resize: we select "output" (click on its title) then drag its bottom-right corner.
        flow.Viewport = HomeViewModel.InitialViewport; // the node must be fully visible
        await Task.Delay(300);
        var outHost = Find<NodeHost>(flow).First(h => h.Node?.Id == "output");
        var oc = Screen(outHost, new Point(40, 10));
        await Drag(oc, (oc.X, oc.Y));
        var resizer = Find<NodeResizer>(outHost).First();
        var corner = resizer.GetThumb(ResizeDirection.BottomRight)!;
        var sizeBefore = flow.Nodes.First(n => n.Id == "output");
        var cp = Screen(corner, new Point(corner.ActualWidth / 2, corner.ActualHeight / 2));
        var z = flow.Viewport.Zoom;
        await Drag(cp, (cp.X + 44, cp.Y + 33));
        var sizeAfter = flow.Nodes.First(n => n.Id == "output");
        Check("redimensionnement: coin bas-droit",
            Near(sizeAfter.Width!.Value - sizeBefore.Width!.Value, 44 / z) && Near(sizeAfter.Height!.Value - sizeBefore.Height!.Value, 33 / z),
            $"{sizeBefore.Width:0.#}x{sizeBefore.Height:0.#} -> {sizeAfter.Width:0.#}x{sizeAfter.Height:0.#} (attendu +{44 / z:0.#} / +{33 / z:0.#})");

        // 9. Top-left corner: the size increases AND the position moves.
        var tl = resizer.GetThumb(ResizeDirection.TopLeft)!;
        var tp = Screen(tl, new Point(tl.ActualWidth / 2, tl.ActualHeight / 2));
        await Drag(tp, (tp.X - 22, tp.Y - 11));
        var s2 = flow.Nodes.First(n => n.Id == "output");
        Check("resize: the top-left corner enlarges and moves",
            s2.Position.X < sizeAfter.Position.X && s2.Position.Y < sizeAfter.Position.Y && s2.Width > sizeAfter.Width && s2.Height > sizeAfter.Height,
            $"pos {sizeAfter.Position} -> {s2.Position}, taille {s2.Width:0.#}x{s2.Height:0.#}");
        Check("resize: the node stays selected", s2.Selected);

        // 10. Cube animation: the angle advances and the image changes from one capture to the next.
        flow.Viewport = HomeViewModel.InitialViewport;
        await Task.Delay(300);
        var field = Find<demo.CubeField>(Find<NodeHost>(flow).First(h => h.Node?.Id == "output")).First();
        var angle0 = field.Angle;
        var frameA = Snapshot(field);
        await Task.Delay(400);
        var frameB = Snapshot(field);
        Check("cubes: animated", field.Angle != angle0 && !frameA.SequenceEqual(frameB), $"angle {angle0:0.00} -> {field.Angle:0.00}");

        // 11. Linked zoom: we drag the real slider; the displayed zoom of the cubes follows; without an edge it falls back to the default value.
        var state = (DemoState)flow.Nodes.First(n => n.Id == "zoom").Data!;
        var slider = Find<System.Windows.Controls.Slider>(Find<NodeHost>(flow).First(h => h.Node?.Id == "zoom")).First();
        var thumb = Find<System.Windows.Controls.Primitives.Thumb>(slider).First();
        var thumbFrom = Screen(thumb, new Point(thumb.ActualWidth / 2, thumb.ActualHeight / 2));
        var zoomBefore2 = state.Zoom;
        await Drag(thumbFrom, (thumbFrom.X + 200, thumbFrom.Y));
        await Task.Delay(1200);
        Check("slider: dragging changes the zoom of the cubes", state.Zoom != zoomBefore2 && Near(field.DisplayedZoom, state.Zoom, 0.05),
            $"state.Zoom {zoomBefore2:0.00} -> {state.Zoom:0.00}, displayed {field.DisplayedZoom:0.00}");

        var vm = (HomeViewModel)flow.DataContext;
        var allLinks = vm.Links.ToList();
        vm.Links.Remove(vm.Links.First(l => l.Id == "e-zoom"));
        await Task.Delay(1500);
        Check("zoom edge removed: back to the default value", !state.UseZoom && Near(field.DisplayedZoom, DemoState.DefaultZoom, 0.05),
            $"UseZoom={state.UseZoom}, displayed {field.DisplayedZoom:0.00} (expected {DemoState.DefaultZoom:0.00})");
        RestoreLinks();
        await Task.Delay(1500);
        Check("zoom edge restored: the slider value comes back", state.UseZoom && Near(field.DisplayedZoom, state.Zoom, 0.05),
            $"UseZoom={state.UseZoom}, displayed {field.DisplayedZoom:0.00} (expected {state.Zoom:0.00})");

        // Color and shape also follow their edges.
        foreach (var link in vm.Links.Where(l => l.Id is "e-color" or "e-shape").ToList()) vm.Links.Remove(link);
        await Task.Delay(200);
        Check("color and shape edges removed: the cubes no longer follow them", !state.UseColor && !state.UseShape,
            $"UseColor={state.UseColor}, UseShape={state.UseShape}, couleur effective {state.EffectiveColor}");
        RestoreLinks();

        // 12. Color picker: we open the swatch, click a preset, the cubes change color.
        var colorHost = Find<NodeHost>(flow).First(h => h.Node?.Id == "color");
        var swatch = Find<System.Windows.Controls.Primitives.ToggleButton>(colorHost).First();
        var sp = Screen(swatch, new Point(swatch.ActualWidth / 2, swatch.ActualHeight / 2));
        await Drag(sp, (sp.X, sp.Y));
        await Task.Delay(500);
        var popup = Find<System.Windows.Controls.Primitives.Popup>(colorHost).First();
        Check("picker: the swatch opens the popup", popup.IsOpen);
        var presetButtons = Find<System.Windows.Controls.Button>(popup.Child).ToList();
        var blue = presetButtons[5];
        var bp = Screen(blue, new Point(blue.ActualWidth / 2, blue.ActualHeight / 2));
        var colorState = (DemoState)flow.Nodes.First(n => n.Id == "color").Data!;
        var colorBefore = colorState.ColorHex;
        await Drag(bp, (bp.X, bp.Y));
        await Task.Delay(300);
        Check("picker: a preset changes the color of the cubes", colorState.ColorHex != colorBefore,
            $"ColorHex {colorBefore} -> {colorState.ColorHex}, couleur effective {colorState.EffectiveColor}");
        var frameBlue = Snapshot(field);
        colorState.ColorHex = DemoState.InitialColorHex;
        await Task.Delay(300);
        Check("picker: the cubes are redrawn", !frameBlue.SequenceEqual(Snapshot(field)));

        // 13. Shape: click on the "pyramid" radio -> the solids become pyramids.
        var shapeHost = Find<NodeHost>(flow).First(h => h.Node?.Id == "shape");
        var radios = Find<System.Windows.Controls.RadioButton>(shapeHost).ToList();
        var shapeState = (DemoState)flow.Nodes.First(n => n.Id == "shape").Data!;
        var cubeFrame = Snapshot(field);
        await Click(Center(radios[1]));
        await Task.Delay(400);
        Check("shape: the \"pyramid\" radio changes the shape", !shapeState.IsCube && !shapeState.EffectiveIsCube,
            $"IsCube={shapeState.IsCube}, checked radios={string.Join(",", radios.Select(r => r.IsChecked))}");
        var pyramidFrame = Snapshot(field);
        Check("shape: the rendering changes", !cubeFrame.SequenceEqual(pyramidFrame),
            $"colored pixels cube={Colored(cubeFrame)} pyramid={Colored(pyramidFrame)}");
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        var target = new System.Windows.Media.Imaging.RenderTargetBitmap((int)field.ActualWidth, (int)field.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        target.Render(field);
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(target));
        using (var fs = System.IO.File.Create(System.IO.Path.ChangeExtension(Environment.GetEnvironmentVariable("WPFLOW_SCREENSHOT")!, ".pyramid.png")))
            encoder.Save(fs);
        await Click(Center(radios[0]));
        await Task.Delay(300);
        Check("shape: the \"cube\" radio restores it", shapeState.IsCube);
        return;

        void Check(string name, bool ok, string detail = "") => log(SelfTestReport.Line(name, ok, detail));

        // Tolerated gap: the Windows cursor lands on whole pixels.
        static bool Near(double actual, double expected, double tolerance = 2) => Math.Abs(actual - expected) <= tolerance;

        void RestoreLinks()
        {
            foreach (var link in allLinks.Where(l => !vm.Links.Contains(l))) vm.Links.Add(link);
        }
    }

    private static int Colored(byte[] bgra)
    {
        var count = 0;
        for (var i = 0; i < bgra.Length; i += 4)
            if (bgra[i + 3] > 0) count++;
        return count;
    }
}
