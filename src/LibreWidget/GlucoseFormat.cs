using System.Globalization;

namespace LibreWidget;

/// <summary>Texts the widget shows for a reading.</summary>
public static class GlucoseFormat
{
    public const int SensorLifetimeDays = 14;

    public static string Value(double mmol) => mmol.ToString("0.0", CultureInfo.InvariantCulture);

    public static string Arrow(Trend trend) => trend switch
    {
        Trend.FallingFast => "↓",
        Trend.Falling => "↘",
        Trend.Stable => "→",
        Trend.Rising => "↗",
        Trend.RisingFast => "↑",
        _ => "",
    };

    /// <summary>Signed change such as "+0.2" or "−0.5"; empty when unknown.</summary>
    public static string Delta(double? delta) => delta switch
    {
        null => "",
        < 0 => "−" + Value(-delta.Value),
        > 0 => "+" + Value(delta.Value),
        _ => Value(0),
    };

    public static string Status(GlucoseState state) => state switch
    {
        GlucoseState.Low => "LOW GLUCOSE",
        GlucoseState.High => "HIGH GLUCOSE",
        _ => "IN RANGE",
    };

    /// <summary>How long ago a reading was taken, e.g. "Pred 42 s".</summary>
    public static string Age(TimeSpan age)
    {
        if (age < TimeSpan.Zero)
        {
            age = TimeSpan.Zero;
        }
        return age.TotalSeconds < 60 ? $"Pred {(int)age.TotalSeconds} s"
            : age.TotalMinutes < 60 ? $"Pred {(int)age.TotalMinutes} min"
            : $"Pred {(int)age.TotalHours} h";
    }

    /// <summary>Whole days the sensor still has, counting a started day; null when its start is unknown.</summary>
    public static int? SensorDaysLeft(DateTimeOffset? activatedAt, DateTimeOffset now)
    {
        if (activatedAt is not { } start)
        {
            return null;
        }
        double left = (start.AddDays(SensorLifetimeDays) - now).TotalDays;
        return Math.Clamp((int)Math.Ceiling(left), 0, SensorLifetimeDays);
    }
}
