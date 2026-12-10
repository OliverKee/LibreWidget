using Xunit;

namespace LibreWidget.Tests;

public class GlucoseFormatTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 13, 47, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(6.8, "6.8")]
    [InlineData(14.2, "14.2")]
    [InlineData(10, "10.0")]
    public void Value_always_has_one_decimal_with_a_point(double mmol, string expected)
    {
        Assert.Equal(expected, GlucoseFormat.Value(mmol));
    }

    [Theory]
    [InlineData(Trend.FallingFast, "↓")]
    [InlineData(Trend.Falling, "↘")]
    [InlineData(Trend.Stable, "→")]
    [InlineData(Trend.Rising, "↗")]
    [InlineData(Trend.RisingFast, "↑")]
    [InlineData(Trend.Unknown, "")]
    public void Arrow_follows_the_trend(Trend trend, string expected)
    {
        Assert.Equal(expected, GlucoseFormat.Arrow(trend));
    }

    [Theory]
    [InlineData(0.2, "+0.2")]
    [InlineData(-0.5, "−0.5")]
    [InlineData(0.0, "0.0")]
    [InlineData(null, "")]
    public void Delta_is_signed(double? delta, string expected)
    {
        Assert.Equal(expected, GlucoseFormat.Delta(delta));
    }

    [Theory]
    [InlineData(GlucoseState.Low, "LOW GLUCOSE")]
    [InlineData(GlucoseState.InRange, "IN RANGE")]
    [InlineData(GlucoseState.High, "HIGH GLUCOSE")]
    public void Status_names_the_state(GlucoseState state, string expected)
    {
        Assert.Equal(expected, GlucoseFormat.Status(state));
    }

    [Theory]
    [InlineData(-5, "Pred 0 s")]
    [InlineData(42, "Pred 42 s")]
    [InlineData(59, "Pred 59 s")]
    [InlineData(60, "Pred 1 min")]
    [InlineData(3599, "Pred 59 min")]
    [InlineData(7300, "Pred 2 h")]
    public void Age_uses_the_largest_whole_unit(int seconds, string expected)
    {
        Assert.Equal(expected, GlucoseFormat.Age(TimeSpan.FromSeconds(seconds)));
    }

    [Theory]
    [InlineData(0, 14)]
    [InlineData(6, 8)]
    [InlineData(13.5, 1)]
    [InlineData(14, 0)]
    [InlineData(20, 0)]
    public void Sensor_days_left_count_a_started_day(double daysWorn, int expected)
    {
        Assert.Equal(expected, GlucoseFormat.SensorDaysLeft(Now.AddDays(-daysWorn), Now));
    }

    [Fact]
    public void Sensor_days_left_are_unknown_without_a_start()
    {
        Assert.Null(GlucoseFormat.SensorDaysLeft(null, Now));
    }
}
