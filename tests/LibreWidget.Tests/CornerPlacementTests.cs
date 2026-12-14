using Xunit;

namespace LibreWidget.Tests;

public class CornerPlacementTests
{
    private static readonly PixelRect Primary = new(0, 0, 2048, 1104);
    // A screen left of and below the primary one, as in a real three-monitor setup.
    private static readonly PixelRect Secondary = new(-1721, 1440, 79, 2517);

    private static PixelRect At(int left, int top, int width = 80, int height = 80) => new(left, top, left + width, top + height);

    [Theory]
    [InlineData(16, 16, ScreenCorner.TopLeft)]
    [InlineData(1900, 16, ScreenCorner.TopRight)]
    [InlineData(16, 1000, ScreenCorner.BottomLeft)]
    [InlineData(1900, 1000, ScreenCorner.BottomRight)]
    [InlineData(900, 400, ScreenCorner.TopLeft)]
    [InlineData(1000, 520, ScreenCorner.BottomRight)]
    public void Nearest_is_the_quarter_holding_the_window_centre(int left, int top, ScreenCorner expected)
    {
        Assert.Equal(expected, CornerPlacement.Nearest(At(left, top), Primary));
    }

    [Fact]
    public void Centre_on_the_middle_line_counts_as_right_and_bottom()
    {
        Assert.Equal(ScreenCorner.BottomRight, CornerPlacement.Nearest(At(984, 512), Primary));
    }

    [Theory]
    [InlineData(-1700, 1460, ScreenCorner.TopLeft)]
    [InlineData(-60, 1460, ScreenCorner.TopRight)]
    [InlineData(-1700, 2400, ScreenCorner.BottomLeft)]
    [InlineData(-60, 2400, ScreenCorner.BottomRight)]
    public void Nearest_works_on_a_screen_with_negative_coordinates(int left, int top, ScreenCorner expected)
    {
        Assert.Equal(expected, CornerPlacement.Nearest(At(left, top), Secondary));
    }

    [Fact]
    public void Large_card_and_small_gauge_in_one_corner_agree()
    {
        PixelRect card = At(16, 729, 300, 359);
        PixelRect gauge = At(16, 1008);
        Assert.Equal(ScreenCorner.BottomLeft, CornerPlacement.Nearest(card, Primary));
        Assert.Equal(ScreenCorner.BottomLeft, CornerPlacement.Nearest(gauge, Primary));
    }

    [Theory]
    [InlineData(ScreenCorner.TopLeft, 16, 56)]
    [InlineData(ScreenCorner.TopRight, 1732, 56)]
    [InlineData(ScreenCorner.BottomLeft, 16, 729)]
    [InlineData(ScreenCorner.BottomRight, 1732, 729)]
    public void Position_keeps_the_margins_and_only_top_corners_use_the_top_margin(ScreenCorner corner, int x, int y)
    {
        Assert.Equal((x, y), CornerPlacement.Position(corner, 300, 359, Primary, 16, 56));
    }

    [Fact]
    public void Position_uses_the_work_area_of_the_given_screen()
    {
        Assert.Equal((-1705, 1456), CornerPlacement.Position(ScreenCorner.TopLeft, 80, 80, Secondary, 16, 16));
        Assert.Equal((-17, 2421), CornerPlacement.Position(ScreenCorner.BottomRight, 80, 80, Secondary, 16, 56));
    }

    [Theory]
    [InlineData(ScreenCorner.TopLeft, 500, 300)]
    [InlineData(ScreenCorner.TopRight, 280, 300)]
    [InlineData(ScreenCorner.BottomLeft, 500, 21)]
    [InlineData(ScreenCorner.BottomRight, 280, 21)]
    public void Anchored_keeps_the_windows_own_corner_in_place(ScreenCorner corner, int x, int y)
    {
        Assert.Equal((x, y), CornerPlacement.Anchored(corner, At(500, 300), 300, 359));
    }

    [Fact]
    public void Anchored_resize_there_and_back_returns_to_the_start()
    {
        PixelRect gauge = At(-900, 2000);
        foreach (ScreenCorner corner in Enum.GetValues<ScreenCorner>())
        {
            (int x, int y) = CornerPlacement.Anchored(corner, gauge, 300, 359);
            Assert.Equal((gauge.Left, gauge.Top), CornerPlacement.Anchored(corner, At(x, y, 300, 359), 80, 80));
        }
    }

    [Theory]
    [InlineData(16, 16, true)]
    [InlineData(1900, 1000, true)]
    // Hanging over an edge by less than half is still a place the user may have chosen.
    [InlineData(-30, 500, true)]
    [InlineData(1000, 1060, true)]
    [InlineData(-50, 500, false)]
    [InlineData(1000, 1070, false)]
    // Left behind by a monitor that is no longer connected.
    [InlineData(-74, 1131, false)]
    [InlineData(3000, 200, false)]
    public void On_screen_means_the_window_centre_is_inside_the_work_area(int left, int top, bool expected)
    {
        Assert.Equal(expected, CornerPlacement.IsOnScreen(At(left, top), Primary));
    }

    [Fact]
    public void On_screen_works_on_a_screen_with_negative_coordinates()
    {
        Assert.True(CornerPlacement.IsOnScreen(At(-900, 2000), Secondary));
        Assert.False(CornerPlacement.IsOnScreen(At(-900, 2000), Primary));
    }

    [Fact]
    public void Placing_a_window_in_a_corner_makes_that_corner_the_nearest()
    {
        foreach (ScreenCorner corner in Enum.GetValues<ScreenCorner>())
        {
            (int x, int y) = CornerPlacement.Position(corner, 300, 359, Secondary, 16, 56);
            Assert.Equal(corner, CornerPlacement.Nearest(At(x, y, 300, 359), Secondary));
        }
    }
}
