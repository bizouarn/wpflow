using System.Windows;
using System.Windows.Threading;

namespace Bench;

/// <summary>A window placed off every screen and never activated: nothing shows, no real input is used.</summary>
internal static class Host
{
    public static Window Open()
    {
        if (Application.Current == null) _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var window = new Window
        {
            Width = 1600, Height = 900, WindowStyle = WindowStyle.None, ShowActivated = false, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth + 200, Top = 0
        };
        window.Show();
        Idle();
        return window;
    }

    // Runs the dispatcher until data binding, render (layout included) and loaded work have drained.
    public static void Idle() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);

    public static IGraph Show(Window window, string library, int nodes)
    {
        IGraph graph = library switch
        {
            "wpflow" => new WpflowGraph(false),
            "wpflow-virt" => new WpflowGraph(true),
            "wpflow-mvvm" => new WpflowMvvmGraph(),
            "nodify" => new NodifyGraph(),
            "wpflow-minimap" => new WpflowGraph(false, minimap: true),
            "nodify-minimap" => new NodifyGraph(minimap: true),
            _ => throw new ArgumentException(library)
        };
        window.Content = graph.View;
        graph.Load(nodes);
        var until = DateTime.UtcNow.AddMinutes(3);
        do
        {
            Idle();
            if (DateTime.UtcNow > until) throw new TimeoutException("graph never ready");
        } while (!graph.Ready);

        Idle();
        return graph;
    }
}
