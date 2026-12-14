namespace LibreWidget;

public enum ScreenCorner
{
    TopLeft,
    TopRight,
    BottomLeft,
    BottomRight,
}

/// <summary>A rectangle in screen pixels, edges as Win32 reports them.</summary>
public readonly record struct PixelRect(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;
    public int Height => Bottom - Top;
}

/// <summary>Which corner of its screen the widget belongs to, and where it sits in that corner.</summary>
public static class CornerPlacement
{
    /// <summary>The corner of <paramref name="work"/> whose quarter holds the centre of <paramref name="window"/>.</summary>
    public static ScreenCorner Nearest(PixelRect window, PixelRect work)
    {
        // Doubled coordinates keep the halves exact; a centre on the middle line counts as right or bottom.
        bool right = window.Left + window.Right >= work.Left + work.Right;
        bool bottom = window.Top + window.Bottom >= work.Top + work.Bottom;
        return (right, bottom) switch
        {
            (false, false) => ScreenCorner.TopLeft,
            (true, false) => ScreenCorner.TopRight,
            (false, true) => ScreenCorner.BottomLeft,
            _ => ScreenCorner.BottomRight,
        };
    }

    /// <summary>
    /// Whether the centre of <paramref name="window"/> lies inside <paramref name="work"/>. A window that fails this
    /// is mostly or wholly out of sight, as after the monitor it was on has been disconnected.
    /// </summary>
    public static bool IsOnScreen(PixelRect window, PixelRect work)
    {
        // Doubled coordinates, as in Nearest.
        int x = window.Left + window.Right;
        int y = window.Top + window.Bottom;
        return x >= 2 * work.Left && x <= 2 * work.Right && y >= 2 * work.Top && y <= 2 * work.Bottom;
    }

    public static bool IsBottom(ScreenCorner corner) => corner is ScreenCorner.BottomLeft or ScreenCorner.BottomRight;

    /// <summary>
    /// Top-left position of a window of the given size placed <paramref name="margin"/> pixels inside the corner. The
    /// top corners use <paramref name="topMargin"/> from the top edge instead, to stay clear of the title bar of a
    /// maximized app.
    /// </summary>
    public static (int X, int Y) Position(ScreenCorner corner, int width, int height, PixelRect work, int margin, int topMargin)
    {
        int x = corner is ScreenCorner.TopLeft or ScreenCorner.BottomLeft ? work.Left + margin : work.Right - width - margin;
        int y = IsBottom(corner) ? work.Bottom - height - margin : work.Top + topMargin;
        return (x, y);
    }

    /// <summary>
    /// Top-left position of a window resized to the given size so that its own <paramref name="corner"/> stays where
    /// it was in <paramref name="before"/>.
    /// </summary>
    public static (int X, int Y) Anchored(ScreenCorner corner, PixelRect before, int width, int height)
    {
        int x = corner is ScreenCorner.TopLeft or ScreenCorner.BottomLeft ? before.Left : before.Right - width;
        int y = IsBottom(corner) ? before.Bottom - height : before.Top;
        return (x, y);
    }
}
