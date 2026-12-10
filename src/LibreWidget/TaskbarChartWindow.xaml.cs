using System.Windows;
using System.Windows.Media;

namespace LibreWidget;

/// <summary>The panel with the 12-hour chart that opens above the taskbar reading while the mouse is over it.</summary>
public partial class TaskbarChartWindow : Window
{
    private static readonly TimeSpan ChartSpan = TimeSpan.FromHours(12);

    private GlucoseSnapshot? _snapshot;
    // Set from the start: the chart is drawn as soon as the window gets a size, possibly before the first update.
    private DateTimeOffset _now = DateTimeOffset.Now;
    private Brush _color = Palette.Grey;

    public TaskbarChartWindow()
    {
        InitializeComponent();
    }

    internal void Update(ReadingView view, GlucoseSnapshot? snapshot, DateTimeOffset now)
    {
        _snapshot = snapshot;
        _now = now;
        _color = view.Color;

        ValueText.Text = view.Value;
        ValueText.Foreground = view.Color;
        ArrowText.Text = view.Arrow;
        ArrowText.Foreground = view.Color;
        DeltaText.Text = view.Delta;
        DeltaText.Foreground = view.Color;
        SubText.Text = view.Age.Length == 0 ? "mmol/l" : $"mmol/l · {view.Age} · {view.Status}";

        List<GlucoseReading> readings = GlucoseChart.Points(snapshot);
        readings.RemoveAll(r => r.Time < now - ChartSpan);
        SetValue(AverageText, GlucoseStats.Average(readings), state: null);
        SetValue(MinText, GlucoseStats.Min(readings), GlucoseState.InRange);
        SetValue(MaxText, GlucoseStats.Max(readings), GlucoseState.InRange);
        InRangeText.Text = Percent(GlucoseStats.SharePercent(readings, GlucoseState.InRange));
        BelowText.Text = Percent(GlucoseStats.SharePercent(readings, GlucoseState.Low));
        AboveText.Text = Percent(GlucoseStats.SharePercent(readings, GlucoseState.High));

        string footer = "Last 12 hours";
        if (snapshot?.SensorActivatedAt is { } activated && now >= activated)
        {
            footer += $" · Sensor: day {(int)(now - activated).TotalDays + 1}";
        }
        if (snapshot?.Current is { } current)
        {
            footer += $" · measured at {current.Time.ToLocalTime():H:mm}";
        }
        FooterText.Text = footer;

        Draw();
    }

    // Minimum and maximum take the colour of the state they fall in; the average stays neutral.
    private static void SetValue(System.Windows.Controls.TextBlock text, double? mmol, GlucoseState? state)
    {
        text.Text = mmol is { } value ? GlucoseFormat.Value(value) : "--";
        text.Foreground = mmol is { } known && state is not null ? Palette.For(GlucoseStats.Classify(known)) : Palette.Text;
    }

    private static string Percent(int? share) => share is { } value ? value + " %" : "--";

    private void Draw() => GlucoseChart.Draw(ChartCanvas, _snapshot, _now, ChartSpan, labelEveryHours: 3, _color, dots: true);

    private void OnChartSizeChanged(object sender, SizeChangedEventArgs e) => Draw();
}
