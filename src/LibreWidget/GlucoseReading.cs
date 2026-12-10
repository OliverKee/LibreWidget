namespace LibreWidget;

/// <summary>Trend arrow as LibreLinkUp reports it (the numbers are the API values).</summary>
public enum Trend
{
    Unknown = 0,
    FallingFast = 1,
    Falling = 2,
    Stable = 3,
    Rising = 4,
    RisingFast = 5,
}

public enum GlucoseState
{
    Low,
    InRange,
    High,
}

/// <summary>One glucose measurement in mmol/l.</summary>
public sealed record GlucoseReading(DateTimeOffset Time, double Mmol, Trend Trend = Trend.Unknown);

/// <summary>Everything one poll returns: the live reading, the graph points and the sensor start.</summary>
public sealed record GlucoseSnapshot(
    GlucoseReading? Current,
    IReadOnlyList<GlucoseReading> History,
    DateTimeOffset? SensorActivatedAt);

/// <summary>A person whose sensor is shared with the signed-in LibreLinkUp account.</summary>
public sealed record Connection(string PatientId, string Name);
