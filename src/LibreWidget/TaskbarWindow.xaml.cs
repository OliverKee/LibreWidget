using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace LibreWidget;

/// <summary>
/// The reading shown on the taskbar, next to the clock. It is a small window of its own laid over the taskbar, not
/// a part of the taskbar itself.
/// </summary>
public partial class TaskbarWindow : Window
{
    private const int Gap = 8;

    public TaskbarWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) =>
        {
            // Clicking the reading must not take the keyboard away from the app the user works in.
            IntPtr handle = new WindowInteropHelper(this).Handle;
            SetWindowLong(handle, GwlExStyle, GetWindowLong(handle, GwlExStyle) | WsExNoActivate | WsExToolWindow);
        };
    }

    public void Update(string value, string arrow, Brush color, string? toolTip)
    {
        ValueText.Text = value;
        ValueText.Foreground = color;
        ArrowText.Text = arrow;
        ArrowText.Foreground = color;
        ArrowText.Visibility = arrow.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        ToolTip = toolTip;
        Reposition();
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
}
