using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace LibreWidget;

/// <summary>
/// The reading shown on the taskbar, next to the clock. It is a small window of its own laid over the taskbar, not
/// a part of the taskbar itself.
/// </summary>
public partial class TaskbarWindow : Window
{
    private const int Gap = 8;
    // Distance between the reading and the chart panel that opens above it.
    private const int ChartGap = 10;

    private readonly TaskbarChartWindow _chart = new();
    // The chart opens only when the mouse rests on the reading, not when it merely passes over it.
    private readonly DispatcherTimer _hover = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private bool _hideFromCapture;
    private ReadingView _view = ReadingView.From(null, DateTimeOffset.Now);
    private GlucoseSnapshot? _snapshot;
    private DateTimeOffset _now = DateTimeOffset.Now;

    public TaskbarWindow()
    {
        InitializeComponent();
        // Clicking the reading or the chart must not take the keyboard away from the app the user works in.
        SourceInitialized += (_, _) => Prepare(this);
        _chart.SourceInitialized += (_, _) => Prepare(_chart);
        _hover.Tick += (_, _) =>
        {
            _hover.Stop();
            ShowChart();
        };
        MouseEnter += (_, _) => _hover.Start();
        MouseLeave += (_, _) => HideChart();
        // The menu opens where the chart would be.
        PreviewMouseRightButtonDown += (_, _) => HideChart();
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible)
            {
                HideChart();
            }
        };
        Closed += (_, _) => _chart.Close();
    }

    internal void Update(ReadingView view, GlucoseSnapshot? snapshot, DateTimeOffset now)
    {
        _view = view;
        _snapshot = snapshot;
        _now = now;
        ValueText.Text = view.Value;
        ValueText.Foreground = view.Color;
        ArrowText.Text = view.Arrow;
        ArrowText.Foreground = view.Color;
        ArrowText.Visibility = view.Arrow.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (_chart.IsVisible)
        {
            _chart.Update(view, snapshot, now);
        }
        Reposition();
    }

    /// <summary>Keeps the reading and its chart out of screen sharing, or lets them be captured again.</summary>
    public void SetCaptureHidden(bool hidden)
    {
        _hideFromCapture = hidden;
        MainWindow.SetCaptureHidden(this, hidden);
        MainWindow.SetCaptureHidden(_chart, hidden);
    }

    private void Prepare(Window window)
    {
        IntPtr handle = new WindowInteropHelper(window).Handle;
        SetWindowLong(handle, GwlExStyle, GetWindowLong(handle, GwlExStyle) | WsExNoActivate | WsExToolWindow);
        MainWindow.SetCaptureHidden(window, _hideFromCapture);
    }

    private void ShowChart()
    {
        IntPtr own = new WindowInteropHelper(this).Handle;
        if (!IsMouseOver || !GetWindowRect(own, out NativeRect reading))
        {
            return;
        }
        _chart.Update(_view, _snapshot, _now);
        _chart.Show();
        _chart.UpdateLayout();

        IntPtr handle = new WindowInteropHelper(_chart).Handle;
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetWindowRect(handle, out NativeRect panel) || !GetMonitorInfo(MonitorFromWindow(own, MonitorDefaultToNearest), ref info))
        {
            return;
        }
        (int x, int y) = TaskbarPlacement.ChartPosition(
            Pixels(reading), panel.Right - panel.Left, panel.Bottom - panel.Top, Pixels(info.Monitor), ChartGap);
        SetWindowPos(handle, HwndTopmost, x, y, 0, 0, SwpNoSize | SwpNoActivate | SwpShowWindow);
    }

    private void HideChart()
    {
        _hover.Stop();
        _chart.Hide();
    }

    /// <summary>
    /// Puts the reading back in its place above the taskbar; called regularly because the notification area changes
    /// width and the taskbar otherwise comes to lie over the reading. Steps aside for a full-screen app.
    /// </summary>
    public void Reposition()
    {
        IntPtr handle = new WindowInteropHelper(this).Handle;
        IntPtr taskbar = FindWindow("Shell_TrayWnd", null);
        if (handle == IntPtr.Zero || taskbar == IntPtr.Zero || !GetWindowRect(taskbar, out NativeRect bar))
        {
            return;
        }

        if (FullScreenAppOn(MonitorFromWindow(taskbar, MonitorDefaultToNearest)))
        {
            ShowWindow(handle, SwHide);
            return;
        }

        // Windows lifts the taskbar above every ordinary window while Start or Search is open. A window the taskbar
        // owns goes up with it and stays in front of it; a merely topmost one gets covered.
        if (GetOwner(handle) != taskbar)
        {
            SetOwner(handle, taskbar);
        }

        UpdateLayout();
        if (!GetWindowRect(handle, out NativeRect own))
        {
            return;
        }
        IntPtr tray = FindWindowEx(taskbar, IntPtr.Zero, "TrayNotifyWnd", null);
        PixelRect? area = tray != IntPtr.Zero && GetWindowRect(tray, out NativeRect t) ? Pixels(t) : null;
        (int x, int y) = TaskbarPlacement.Position(Pixels(bar), area, own.Right - own.Left, own.Bottom - own.Top, Gap);
        SetWindowPos(handle, HwndTopmost, x, y, 0, 0, SwpNoSize | SwpNoActivate | SwpShowWindow);
    }

    private static bool FullScreenAppOn(IntPtr monitor)
    {
        IntPtr foreground = GetForegroundWindow();
        if (foreground == IntPtr.Zero || MonitorFromWindow(foreground, MonitorDefaultToNearest) != monitor)
        {
            return false;
        }
        // The desktop and the taskbar also span the screen but are not full-screen apps.
        var name = new StringBuilder(64);
        GetClassName(foreground, name, name.Capacity);
        if (name.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd" or "XamlExplorerHostIslandWindow")
        {
            return false;
        }
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        return GetWindowRect(foreground, out NativeRect rect) && GetMonitorInfo(monitor, ref info)
            && TaskbarPlacement.CoversScreen(Pixels(rect), Pixels(info.Monitor));
    }

    private static PixelRect Pixels(NativeRect rect) => new(rect.Left, rect.Top, rect.Right, rect.Bottom);

    private static IntPtr GetOwner(IntPtr window) =>
        IntPtr.Size == 8 ? GetWindowLongPtr(window, GwlOwner) : new IntPtr(GetWindowLong(window, GwlOwner));

    private static void SetOwner(IntPtr window, IntPtr owner)
    {
        if (IntPtr.Size == 8)
        {
            SetWindowLongPtr(window, GwlOwner, owner);
        }
        else
        {
            SetWindowLong(window, GwlOwner, owner.ToInt32());
        }
    }

    private const int GwlOwner = -8;
    private const int GwlExStyle = -20;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExNoActivate = 0x08000000;
    private const int SwHide = 0;
    private const uint MonitorDefaultToNearest = 2;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpShowWindow = 0x0040;
    private static readonly IntPtr HwndTopmost = new(-1);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeRect Monitor;
        public NativeRect Work;
        public uint Flags;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string className, string? title);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string className, string? title);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr window, StringBuilder name, int capacity);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr window, out NativeRect rect);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr window, int command);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr window, int index);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr window, int index, int value);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindowLongPtr(IntPtr window, int index);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr value);
}
