using System.Windows;

namespace demo;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // WPFLOW_EXAMPLES=... opens the examples window directly (self-test included).
        Window window = Environment.GetEnvironmentVariable("WPFLOW_EXAMPLES") is { Length: > 0 }
            ? new ExamplesWindow()
            : new MainWindow();
        window.Show();
    }
}
