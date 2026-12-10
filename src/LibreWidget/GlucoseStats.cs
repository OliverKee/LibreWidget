namespace LibreWidget;

public static class GlucoseStats
{
    public const double DefaultLow = 3.9;
    public const double DefaultHigh = 10.0;

    /// <summary>A reading older than this is shown as out of date.</summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(15);

    // Graph points arrive every 15 minutes; a longer gap means the change is not comparable.
    private static readonly TimeSpan MaxDeltaGap = TimeSpan.FromMinutes(20);

    public static GlucoseState Classify(double mmol, double low = DefaultLow, double high = DefaultHigh) =>
        mmol < low ? GlucoseState.Low
        : mmol > high ? GlucoseState.High
        : GlucoseState.InRange;

    /// <summary>Change against the latest earlier reading, or null when there is none close enough.</summary>
    public static double? Delta(GlucoseReading current, IEnumerable<GlucoseReading> history)
    {
        GlucoseReading? previous = history.Where(r => r.Time < current.Time).MaxBy(r => r.Time);
        if (previous is null || current.Time - previous.Time > MaxDeltaGap)
        {
            return null;
        }
        return Math.Round(current.Mmol - previous.Mmol, 1);
    }

    /// <summary>Share of readings inside the range, in whole percent; null without readings.</summary>
    public static int? TimeInRangePercent(
        IReadOnlyCollection<GlucoseReading> readings, double low = DefaultLow, double high = DefaultHigh)
    {
        if (readings.Count == 0)
        {
            return null;
        }
        int inRange = readings.Count(r => Classify(r.Mmol, low, high) == GlucoseState.InRange);
        return (int)Math.Round(100.0 * inRange / readings.Count);
    }

    public static double? Average(IReadOnlyCollection<GlucoseReading> readings) =>
        readings.Count == 0 ? null : Math.Round(readings.Average(r => r.Mmol), 1);

    public static bool IsStale(GlucoseReading? reading, DateTimeOffset now) =>
        reading is null || now - reading.Time > StaleAfter;
}
