using System.IO;
using System.Windows;

namespace demo;

/// <summary>
///     Log of a self-test and exit code of the process: 0 only if at least one line is written and none of them
///     starts with <c>FAIL</c>, <c>ERROR</c> or <c>WATCHDOG</c>. An exceeded timeout kills the process (code 2), even if the
///     interface thread is blocked. The log is written as it goes, so it can be read after an abrupt stop.
/// </summary>
internal sealed class SelfTestReport
{
    private readonly string _path;
    private readonly Lock _gate = new();
    private int _lines;
    private bool _failed;

    private SelfTestReport(string path)
    {
        _path = path;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, "");
    }

    private void Log(string line)
    {
        lock (_gate)
        {
            _lines++;
            _failed |= line.StartsWith("FAIL") || line.StartsWith("ERROR") || line.StartsWith("WATCHDOG");
            File.AppendAllText(_path, line + Environment.NewLine);
        }
    }

    /// <summary>Runs the scenario, then <paramref name="after" /> (screenshot) and closes the application with the exit code.</summary>
    public static async Task Run(Window window, string logPath, TimeSpan timeout, Func<Action<string>, Task> scenario, Action? after = null)
    {
        var report = new SelfTestReport(logPath);
        // The real mouse must only reach the tested window.
        window.Topmost = true;
        window.Activate();
        using var watchdog = new Timer(_ =>
        {
            report.Log($"WATCHDOG: timeout of {timeout.TotalSeconds:0} s exceeded, forced stop");
            Environment.Exit(2);
        }, null, timeout, Timeout.InfiniteTimeSpan);

        try
        {
            await scenario(report.Log);
            after?.Invoke();
        }
        catch (Exception ex)
        {
            report.Log("ERROR " + ex);
        }

        var code = report._failed || report._lines == 0 ? 1 : 0;
        Environment.ExitCode = code;
        Application.Current.Shutdown(code);
    }

    /// <summary>The line of a check.</summary>
    public static string Line(string name, bool ok, string detail = "") =>
        $"{(ok ? "OK    " : "FAIL  ")} {name}{(detail.Length > 0 ? " — " + detail : "")}";
}
