namespace LibreWidget;

/// <summary>Where the taskbar reading sits, in screen pixels as Win32 reports them.</summary>
public static class TaskbarPlacement
{
    /// <summary>
    /// Top-left position of a reading of the given size: just before the notification area (the clock and the icons
    /// next to it) and centred across the taskbar. Without a known notification area it goes to the end of the taskbar.
    /// </summary>
    public static (int X, int Y) Position(PixelRect taskbar, PixelRect? notificationArea, int width, int height, int gap)
    {
        PixelRect? area = notificationArea is { Width: > 0, Height: > 0 } ? notificationArea : null;
        if (taskbar.Width >= taskbar.Height)
        {
            int right = area?.Left ?? taskbar.Right;
            return (right - width - gap, taskbar.Top + (taskbar.Height - height) / 2);
        }
        // A taskbar on the left or right edge: the notification area is at its bottom.
        int bottom = area?.Top ?? taskbar.Bottom;
        return (taskbar.Left + (taskbar.Width - width) / 2, bottom - height - gap);
    }

    /// <summary>
    /// Top-left position of the chart panel: centred on the reading and above it, or below it when there is no
    /// room above (a taskbar at the top). It never leaves the screen sideways.
    /// </summary>
    public static (int X, int Y) ChartPosition(PixelRect reading, int width, int height, PixelRect screen, int gap)
    {
        int x = reading.Left + (reading.Width - width) / 2;
        x = Math.Max(screen.Left + gap, Math.Min(x, screen.Right - width - gap));
        int above = reading.Top - height - gap;
        return (x, above >= screen.Top ? above : reading.Bottom + gap);
    }

    /// <summary>True when a window fills the whole screen, as a full-screen video or game does.</summary>
    public static bool CoversScreen(PixelRect window, PixelRect screen) =>
        window.Left <= screen.Left && window.Top <= screen.Top && window.Right >= screen.Right && window.Bottom >= screen.Bottom;
}
