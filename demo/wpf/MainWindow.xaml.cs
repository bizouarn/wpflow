using System.Windows;

namespace demo;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();

        // All the behavior is in HomeViewModel; the view only opens the examples window that it requests.
        ((HomeViewModel)DataContext).ExamplesRequested += () => new ExamplesWindow { Owner = this }.Show();

        // Visual check tool: WPFLOW_SCREENSHOT=path.png captures the window then quits.
        if (Environment.GetEnvironmentVariable("WPFLOW_SCREENSHOT") is { Length: > 0 } path)
        {
            var selfTest = Environment.GetEnvironmentVariable("WPFLOW_SELFTEST") == "1";
            ContentRendered += async (_, _) =>
            {
                await Task.Delay(2000);
                if (int.TryParse(Environment.GetEnvironmentVariable("WPFLOW_PERF"), out var perfCount))
                {
                    await SelfTestReport.Run(this, System.IO.Path.ChangeExtension(path, ".perf.log"), TimeSpan.FromSeconds(180),
                        log => PerfTest.Run(Flow, perfCount, log), () => Capture(path));
                }
                else if (selfTest)
                {
                    await SelfTestReport.Run(this, System.IO.Path.ChangeExtension(path, ".log"), TimeSpan.FromSeconds(120),
                        async log =>
                        {
                            await SelfTest.Run(Flow, log);
                            await Task.Delay(500);
                        }, () => Capture(path));
                }
                else
                {
                    Capture(path);
                    Application.Current.Shutdown();
                }
            };
        }
    }

    private void Capture(string path) => Sim.SavePng((FrameworkElement)Content, path);
}
