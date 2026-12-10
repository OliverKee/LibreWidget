using Xunit;

namespace LibreWidget.Tests;

public class TaskbarPlacementTests
{
    // A real Windows 11 layout: 2048 px wide screen, taskbar 60 px tall at the bottom.
    private static readonly PixelRect Screen = new(0, 0, 2048, 1152);
    private static readonly PixelRect Bottom = new(0, 1092, 2048, 1152);
    private static readonly PixelRect BottomArea = new(1622, 1092, 2048, 1152);

    [Fact]
    public void On_a_bottom_taskbar_the_reading_sits_before_the_notification_area_centred_vertically()
    {
        Assert.Equal((1622 - 80 - 8, 1092 + 15), TaskbarPlacement.Position(Bottom, BottomArea, 80, 30, 8));
    }

    [Fact]
    public void Without_a_notification_area_the_reading_goes_to_the_end_of_the_taskbar()
    {
        Assert.Equal((2048 - 80 - 8, 1107), TaskbarPlacement.Position(Bottom, null, 80, 30, 8));
        Assert.Equal((2048 - 80 - 8, 1107), TaskbarPlacement.Position(Bottom, new PixelRect(0, 1092, 0, 1092), 80, 30, 8));
    }

    [Fact]
    public void On_a_side_taskbar_the_reading_sits_above_the_notification_area_centred_horizontally()
    {
        var left = new PixelRect(0, 0, 100, 1152);
        var area = new PixelRect(0, 900, 100, 1152);

        Assert.Equal((10, 900 - 30 - 8), TaskbarPlacement.Position(left, area, 80, 30, 8));
    }

    [Fact]
    public void A_taskbar_on_a_screen_with_negative_coordinates_works_the_same()
    {
        var taskbar = new PixelRect(-1800, 2457, 0, 2517);
        var area = new PixelRect(-400, 2457, 0, 2517);

        Assert.Equal((-488, 2472), TaskbarPlacement.Position(taskbar, area, 80, 30, 8));
    }

    [Fact]
    public void The_chart_opens_above_the_reading_centred_on_it()
    {
        var reading = new PixelRect(1000, 1104, 1066, 1139);

        Assert.Equal((1033 - 275, 1104 - 400 - 10), TaskbarPlacement.ChartPosition(reading, 550, 400, Screen, 10));
    }

    [Fact]
    public void The_chart_stays_on_the_screen_when_the_reading_is_near_its_edge()
    {
        var nearRight = new PixelRect(1960, 1104, 2026, 1139);
        var nearLeft = new PixelRect(4, 1104, 70, 1139);

        Assert.Equal(2048 - 550 - 10, TaskbarPlacement.ChartPosition(nearRight, 550, 400, Screen, 10).X);
        Assert.Equal(10, TaskbarPlacement.ChartPosition(nearLeft, 550, 400, Screen, 10).X);
    }

    [Fact]
    public void The_chart_opens_below_a_reading_on_a_taskbar_at_the_top()
    {
        var reading = new PixelRect(1000, 12, 1066, 47);

        Assert.Equal(47 + 10, TaskbarPlacement.ChartPosition(reading, 550, 400, Screen, 10).Y);
    }

    [Theory]
    [InlineData(0, 0, 2048, 1152, true)]
    [InlineData(-8, -8, 2056, 1160, true)]
    [InlineData(0, 0, 2048, 1092, false)]
    [InlineData(200, 100, 1200, 800, false)]
    public void Only_a_window_that_reaches_every_edge_covers_the_screen(int left, int top, int right, int bottom, bool covers)
    {
        Assert.Equal(covers, TaskbarPlacement.CoversScreen(new PixelRect(left, top, right, bottom), Screen));
    }
}
