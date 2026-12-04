using System.Diagnostics;
using BenchmarkDotNet.Running;

namespace Bench;

/// <summary>
///     BenchmarkDotNet arguments (<c>--filter *</c>…), or <c>memory &lt;library&gt; &lt;nodes&gt; [png]</c>: the memory that a
///     displayed graph retains, which BenchmarkDotNet does not measure.
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args is not ["memory", var library, var count, ..])
        {
            var summaries = BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args).ToList();
            return summaries.Count > 0 && summaries.All(s => !s.HasCriticalValidationErrors && s.Reports.All(r => r.Success)) ? 0 : 1;
        }

        var window = Host.Open();
        var before = Memory();
        Host.Show(window, library, int.Parse(count));
        // Virtualization also creates, in later batches, elements just outside the view: let them all come.
        window.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.SystemIdle);
        var after = Memory();
        Console.WriteLine($"{library} {count}: managed heap {(after.Heap - before.Heap) / 1048576.0:0.0} MB, " +
                          $"private bytes {(after.Private - before.Private) / 1048576.0:0.0} MB");
        if (args.Length > 3) Save(window, args[3]);
        window.Close();
        return 0;
    }

    private static (long Heap, long Private) Memory()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        using var process = Process.GetCurrentProcess();
        return (GC.GetTotalMemory(true), process.PrivateMemorySize64);
    }

    private static void Save(System.Windows.Window window, string path)
    {
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96,
            System.Windows.Media.PixelFormats.Pbgra32);
        bitmap.Render(window);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using var file = System.IO.File.Create(path);
        encoder.Save(file);
    }
}
