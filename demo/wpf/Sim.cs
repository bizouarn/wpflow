using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace demo;

/// <summary>
///     Tools shared by the self-tests: real Windows input (mouse, keyboard, wheel) and traversal of the visual tree.
///     The tests drive the real cursor: the window must be able to come to the foreground.
/// </summary>
internal static class Sim
{
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, uint dx, uint dy, uint data, nint extra);
    [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, nint extra);

    private const uint LeftDown = 0x0002, LeftUp = 0x0004, RightDown = 0x0008, RightUp = 0x0010, WheelFlag = 0x0800,
        MiddleDown = 0x0020, MiddleUp = 0x0040;
    private const uint KeyUp = 2;

    public const byte VkTab = 0x09, VkControl = 0x11, VkEscape = 0x1B, VkSpace = 0x20, VkLeft = 0x25, VkRight = 0x27,
        VkDelete = 0x2E, VkZ = 0x5A, VkShift = 0x10, VkC = 0x43, VkV = 0x56, VkA = 0x41, VkReturn = 0x0D, VkBack = 0x08,
        VkUp = 0x26, VkDown = 0x28, VkAlt = 0x12;

    public static Point Screen(UIElement e, Point local) => e.PointToScreen(local);

    public static Point Center(FrameworkElement e) => e.PointToScreen(new Point(e.ActualWidth / 2, e.ActualHeight / 2));

    /// <summary>Drags with the left button from <paramref name="from" /> to <paramref name="to" />; a click is a drag in place.</summary>
    /// <remarks>
    ///     The gesture is played off the interface thread, like a hand. An OLE drag and drop (<c>DragDrop.DoDragDrop</c>)
    ///     occupies this thread with its own loop: a gesture that waits to come back to it between two steps stays frozen until the
    ///     real mouse moves, since it is that thread which had to send the next movement.
    /// </remarks>
    public static Task Drag(Point from, (double X, double Y) to, int steps = 12, int delay = 25) =>
        Gesture(LeftDown, LeftUp, from, new Point(to.X, to.Y), steps, delay);

    /// <summary>The whole gesture: press at <paramref name="from" />, drag, release.</summary>
    private static Task Gesture(uint down, uint up, Point from, Point to, int steps, int delay) => Task.Run(() =>
    {
        PressAndMove(down, from, to, steps, delay);
        Thread.Sleep(80);
        mouse_event(up, 0, 0, 0, 0);
        Thread.Sleep(250);
    });

    private static void PressAndMove(uint down, Point from, Point to, int steps, int delay)
    {
        SetCursorPos((int)from.X, (int)from.Y);
        Thread.Sleep(120);
        mouse_event(down, 0, 0, 0, 0);
        Thread.Sleep(80);
        for (var i = 1; i <= steps; i++)
        {
            SetCursorPos((int)(from.X + (to.X - from.X) * i / steps), (int)(from.Y + (to.Y - from.Y) * i / steps));
            Thread.Sleep(delay);
        }
    }

    /// <summary>Like <see cref="Drag" />, but runs <paramref name="whileHeld" /> before releasing the button (to observe the state during the gesture).</summary>
    public static async Task DragHolding(Point from, (double X, double Y) to, Func<Task> whileHeld)
    {
        // Same reason as Drag: the movement is played off the interface thread; only the observation comes back to it.
        await Task.Run(() =>
        {
            PressAndMove(LeftDown, from, new Point(to.X, to.Y), 12, 25);
            Thread.Sleep(120);
        });
        await whileHeld();
        mouse_event(LeftUp, 0, 0, 0, 0);
        await Task.Delay(250);
    }

    public static Task Click(Point p) => Drag(p, (p.X, p.Y), steps: 1);

    /// <summary>Two close clicks (less than the Windows double-click delay).</summary>
    public static async Task DoubleClick(Point p)
    {
        SetCursorPos((int)p.X, (int)p.Y);
        await Task.Delay(150);
        for (var i = 0; i < 2; i++)
        {
            mouse_event(LeftDown, 0, 0, 0, 0);
            await Task.Delay(40);
            mouse_event(LeftUp, 0, 0, 0, 0);
            await Task.Delay(60);
        }

        await Task.Delay(400);
    }

    public static async Task RightClick(Point p)
    {
        SetCursorPos((int)p.X, (int)p.Y);
        await Task.Delay(150);
        mouse_event(RightDown, 0, 0, 0, 0);
        await Task.Delay(60);
        mouse_event(RightUp, 0, 0, 0, 0);
        await Task.Delay(300);
    }

    /// <summary>Button pressed at <paramref name="from" />, brought to <paramref name="to" />, released: right or middle button.</summary>
    public static Task DragWith(System.Windows.Input.MouseButton button, Point from, Point to, int steps = 12)
    {
        var (down, up) = button switch
        {
            System.Windows.Input.MouseButton.Right => (RightDown, RightUp),
            System.Windows.Input.MouseButton.Middle => (MiddleDown, MiddleUp),
            _ => (LeftDown, LeftUp)
        };
        return Gesture(down, up, from, to, from == to ? 0 : steps, 25); // in place: a simple click
    }

    public static void MoveTo(Point p) => SetCursorPos((int)p.X, (int)p.Y);

    public static void Wheel(int delta) => mouse_event(WheelFlag, 0, 0, unchecked((uint)delta), 0);

    public static void Key(byte vk, bool ctrl = false)
    {
        if (ctrl) keybd_event(VkControl, 0, 0, 0);
        keybd_event(vk, 0, 0, 0);
        keybd_event(vk, 0, KeyUp, 0);
        if (ctrl) keybd_event(VkControl, 0, KeyUp, 0);
    }

    public static void KeyDown(byte vk) => keybd_event(vk, 0, 0, 0);
    public static void KeyRelease(byte vk) => keybd_event(vk, 0, KeyUp, 0);

    public static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t) yield return t;
            foreach (var d in Find<T>(child)) yield return d;
        }
    }

    /// <summary>Writes the rendering of an element to a PNG file (screenshots of the demo and of its self-tests).</summary>
    public static void SavePng(FrameworkElement e, string path)
    {
        var bmp = new RenderTargetBitmap((int)e.ActualWidth, (int)e.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(e);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bmp));
        using var fs = System.IO.File.Create(path);
        encoder.Save(fs);
    }

    /// <summary>Pixels of a rendered element (to compare two images).</summary>
    public static byte[] Snapshot(FrameworkElement e)
    {
        var bmp = new RenderTargetBitmap(Math.Max(1, (int)e.ActualWidth), Math.Max(1, (int)e.ActualHeight), 96, 96,
            PixelFormats.Pbgra32);
        bmp.Render(e);
        var pixels = new byte[bmp.PixelWidth * bmp.PixelHeight * 4];
        bmp.CopyPixels(pixels, bmp.PixelWidth * 4, 0);
        return pixels;
    }
}
