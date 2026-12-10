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
        // The widget window is not built yet; exit instead of running without any UI.
        Shutdown();
    }
}
