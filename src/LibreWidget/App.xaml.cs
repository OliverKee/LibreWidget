using System.Windows;

namespace LibreWidget;

public partial class App : Application
{
    private Mutex? _singleInstance;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // "--demo low|normal|high" shows sample data without signing in, also next to the running widget.
        int demoAt = Array.IndexOf(e.Args, "--demo");
        string? demo = demoAt < 0 ? null : demoAt + 1 < e.Args.Length ? e.Args[demoAt + 1] : "normal";
        string instance = demo is null ? "LibreWidget.SingleInstance" : "LibreWidget.Demo.SingleInstance";
        _singleInstance = new Mutex(initiallyOwned: true, instance, out bool first);
        if (!first)
        {
            Shutdown();
            return;
        }
        new MainWindow(demo).Show();
    }
}
