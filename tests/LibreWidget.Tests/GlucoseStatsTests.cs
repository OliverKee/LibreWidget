using Xunit;

namespace LibreWidget.Tests;

public class GlucoseStatsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 13, 47, 0, TimeSpan.Zero);

    private static GlucoseReading At(int minutesAgo, double mmol) => new(Now.AddMinutes(-minutesAgo), mmol);

    [Theory]
    [InlineData(3.5, GlucoseState.Low)]
    [InlineData(3.9, GlucoseState.InRange)]
    [InlineData(6.8, GlucoseState.InRange)]
    [InlineData(10.0, GlucoseState.InRange)]
    [InlineData(10.1, GlucoseState.High)]
    [InlineData(14.2, GlucoseState.High)]
    public void Classify_treats_the_limits_as_in_range(double mmol, GlucoseState expected)
    {
        Assert.Equal(expected, GlucoseStats.Classify(mmol));
    }

    [Fact]
    public void Delta_compares_with_the_latest_earlier_reading()
    {
        GlucoseReading[] history = [At(35, 5.0), At(5, 6.6), At(20, 6.0)];

        Assert.Equal(0.2, GlucoseStats.Delta(At(0, 6.8), history));
    }

    [Fact]
    public void Delta_ignores_a_history_point_taken_at_the_same_time_as_the_current_reading()
    {
        GlucoseReading[] history = [At(15, 4.0), At(0, 3.5)];

        Assert.Equal(-0.5, GlucoseStats.Delta(At(0, 3.5), history));
    }

    [Fact]
    public void Delta_is_unknown_without_a_recent_earlier_reading()
    {
        Assert.Null(GlucoseStats.Delta(At(0, 6.8), []));
        Assert.Null(GlucoseStats.Delta(At(0, 6.8), [At(45, 6.0)]));
    }

    [Fact]
    public void Time_in_range_is_the_share_of_readings_inside_the_limits()
    {
        GlucoseReading[] readings = [At(60, 3.5), At(45, 5.0), At(30, 7.0), At(15, 9.9), At(10, 10.0), At(5, 12.0), At(0, 6.0)];

        Assert.Equal(71, GlucoseStats.TimeInRangePercent(readings));
    }

    [Fact]
    public void Shares_below_in_and_above_the_range_are_counted_separately()
    {
        GlucoseReading[] readings = [At(60, 3.5), At(45, 5.0), At(30, 7.0), At(15, 9.9), At(10, 10.0), At(5, 12.0), At(0, 17.8)];

        Assert.Equal(14, GlucoseStats.SharePercent(readings, GlucoseState.Low));
        Assert.Equal(57, GlucoseStats.SharePercent(readings, GlucoseState.InRange));
        Assert.Equal(29, GlucoseStats.SharePercent(readings, GlucoseState.High));
    }

    [Fact]
    public void Minimum_and_maximum_are_the_extreme_readings()
    {
        GlucoseReading[] readings = [At(30, 6.8), At(15, 3.9), At(0, 17.8)];

        Assert.Equal(3.9, GlucoseStats.Min(readings));
        Assert.Equal(17.8, GlucoseStats.Max(readings));
    }

    [Fact]
    public void Average_is_rounded_to_one_decimal()
    {
        Assert.Equal(7.2, GlucoseStats.Average([At(30, 6.8), At(15, 7.1), At(0, 7.6)]));
    }

    [Fact]
    public void Statistics_are_unknown_without_readings()
    {
        Assert.Null(GlucoseStats.TimeInRangePercent([]));
        Assert.Null(GlucoseStats.Average([]));
        Assert.Null(GlucoseStats.SharePercent([], GlucoseState.Low));
        Assert.Null(GlucoseStats.Min([]));
        Assert.Null(GlucoseStats.Max([]));
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(15, false)]
    [InlineData(16, true)]
    public void A_reading_goes_stale_after_fifteen_minutes(int minutesAgo, bool stale)
    {
        Assert.Equal(stale, GlucoseStats.IsStale(At(minutesAgo, 6.8), Now));
    }

    [Fact]
    public void A_missing_reading_is_stale()
    {
        Assert.True(GlucoseStats.IsStale(null, Now));
    }
}
