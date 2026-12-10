using System.Windows;

namespace LibreWidget;

public partial class App : Application
{
    private Mutex? _singleInstance;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        _singleInstance = new Mutex(initiallyOwned: true, "LibreWidget.SingleInstance", out bool first);
        if (!first)
        {
            Shutdown();
            return;
        }
        // "--demo low|normal|high" shows sample data without signing in.
        int demoAt = Array.IndexOf(e.Args, "--demo");
        string? demo = demoAt < 0 ? null : demoAt + 1 < e.Args.Length ? e.Args[demoAt + 1] : "normal";
        new MainWindow(demo).Show();
    }
}
