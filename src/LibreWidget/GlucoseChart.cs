using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace LibreWidget;

/// <summary>Colours shared by the card, the taskbar reading and the charts.</summary>
internal static class Palette
{
    public static readonly Brush Green = Frozen("#4ADE80");
    public static readonly Brush Red = Frozen("#FB7185");
    public static readonly Brush Yellow = Frozen("#FBBF24");
    public static readonly Brush Grey = Frozen("#64748B");
    public static readonly Brush Muted = Frozen("#94A3B8");
    public static readonly Brush Text = Frozen("#F8FAFC");
    public static readonly Brush Card = Frozen("#1E293B");
    public static readonly Brush ChartLine = Frozen("#CBD5E1");
    public static readonly Brush RangeFill = Frozen("#1F4ADE80");
    public static readonly Brush RangeLine = Frozen("#664ADE80");

    public static Brush For(GlucoseState state) => state switch
    {
        GlucoseState.Low => Red,
        GlucoseState.High => Yellow,
        _ => Green,
    };

    private static Brush Frozen(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }
}

/// <summary>The current reading as every view shows it: the texts and the colour of its state.</summary>
internal sealed record ReadingView(string Value, string Arrow, string Delta, string Status, string Age, Brush Color)
{
    public static ReadingView From(GlucoseSnapshot? snapshot, DateTimeOffset now)
    {
        if (snapshot?.Current is not { } reading)
        {
            return new ReadingView("--", "", "", "NO DATA", "", Palette.Grey);
        }
        string age = GlucoseFormat.Age(now - reading.Time);
        if (GlucoseStats.IsStale(reading, now))
        {
            // An old value stays visible but loses everything that describes "right now".
            return new ReadingView(GlucoseFormat.Value(reading.Mmol), "", "", "NO RECENT DATA", age, Palette.Grey);
        }
        GlucoseState state = GlucoseStats.Classify(reading.Mmol);
        return new ReadingView(
            GlucoseFormat.Value(reading.Mmol),
            GlucoseFormat.Arrow(reading.Trend),
            GlucoseFormat.Delta(GlucoseStats.Delta(reading, snapshot.History)),
            GlucoseFormat.Status(state),
            age,
            Palette.For(state));
    }
}

internal static class GlucoseChart
{
    // Space right of the plot for the range labels, and below it for the time labels.
    private const double LabelWidth = 26;
    private const double AxisHeight = 16;

    /// <summary>The graph points with the live reading at the end, oldest first.</summary>
    public static List<GlucoseReading> Points(GlucoseSnapshot? snapshot)
    {
        var points = new List<GlucoseReading>(snapshot?.History ?? []);
        if (snapshot?.Current is { } current && (points.Count == 0 || current.Time > points[^1].Time))
        {
            points.Add(current);
        }
        return points;
    }

    /// <summary>
    /// Draws the last <paramref name="span"/> of readings into the canvas, with the target range as a band.
    /// With <paramref name="dots"/> every reading is a dot in the colour of its own state on a neutral line;
    /// without, the line alone carries <paramref name="lineColor"/>.
    /// </summary>
    public static void Draw(
        Canvas canvas, GlucoseSnapshot? snapshot, DateTimeOffset now, TimeSpan span, int labelEveryHours, Brush lineColor, bool dots)
    {
        canvas.Children.Clear();
        double width = canvas.ActualWidth - LabelWidth;
        double height = canvas.ActualHeight - AxisHeight;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        DateTimeOffset start = now - span;
        List<GlucoseReading> points = Points(snapshot);
        // Keep one point from before the window so the line starts at the left edge.
        int firstInside = points.FindIndex(p => p.Time >= start);
        points.RemoveRange(0, firstInside < 0 ? points.Count : Math.Max(0, firstInside - 1));

        // Always show the whole target range, and stretch for readings outside it.
        double low = Math.Min(3.0, points.Count == 0 ? 3.0 : points.Min(p => p.Mmol) - 0.5);
        double high = Math.Max(11.0, points.Count == 0 ? 11.0 : points.Max(p => p.Mmol) + 0.5);
        double X(DateTimeOffset time) => Math.Clamp((time - start) / span, 0, 1) * width;
        double Y(double mmol) => (1 - (mmol - low) / (high - low)) * height;

        double rangeTop = Y(GlucoseStats.DefaultHigh);
        double rangeBottom = Y(GlucoseStats.DefaultLow);
        var band = new Rectangle { Width = width, Height = rangeBottom - rangeTop, Fill = Palette.RangeFill };
        Canvas.SetTop(band, rangeTop);
        canvas.Children.Add(band);
        foreach ((double y, double limit) in new[] { (rangeTop, GlucoseStats.DefaultHigh), (rangeBottom, GlucoseStats.DefaultLow) })
        {
            canvas.Children.Add(new Line
            {
                X1 = 0, X2 = width, Y1 = y, Y2 = y, Stroke = Palette.RangeLine, StrokeThickness = 1, StrokeDashArray = [4, 3],
            });
            AddLabel(canvas, limit.ToString("0.#", CultureInfo.InvariantCulture), width + 6, y - 7, alignRight: false);
        }

        // A label at the chosen full hours, and "Teraz" at the right edge.
        var hour = new DateTimeOffset(start.Year, start.Month, start.Day, start.Hour, 0, 0, start.Offset).AddHours(1);
        for (; hour < now; hour = hour.AddHours(1))
        {
            if (hour.Hour % labelEveryHours == 0 && X(hour) < width - 60)
            {
                AddLabel(canvas, hour.ToString("H:mm"), X(hour), height + 3, alignRight: false);
            }
        }
        AddLabel(canvas, "Teraz", width, height + 3, alignRight: true);

        if (points.Count == 0)
        {
            return;
        }
        var line = new Polyline
        {
            Stroke = dots ? Palette.ChartLine : lineColor, StrokeThickness = dots ? 1.2 : 2, StrokeLineJoin = PenLineJoin.Round,
        };
        foreach (GlucoseReading point in points)
        {
            line.Points.Add(new Point(X(point.Time), Y(point.Mmol)));
        }
        canvas.Children.Add(line);

        if (dots)
        {
            for (int i = 0; i < points.Count - 1; i++)
            {
                AddDot(canvas, line.Points[i], 5, Palette.For(GlucoseStats.Classify(points[i].Mmol)), ring: null);
            }
            // The latest reading stands out as a ring around its dot.
            AddDot(canvas, line.Points[^1], 11, Palette.Card, ring: lineColor);
            AddDot(canvas, line.Points[^1], 5, lineColor, ring: null);
        }
        else
        {
            AddDot(canvas, line.Points[^1], 7, lineColor, ring: null);
        }
    }

    private static void AddDot(Canvas canvas, Point centre, double size, Brush fill, Brush? ring)
    {
        var dot = new Ellipse { Width = size, Height = size, Fill = fill, Stroke = ring, StrokeThickness = ring is null ? 0 : 1.5 };
        Canvas.SetLeft(dot, centre.X - size / 2);
        Canvas.SetTop(dot, centre.Y - size / 2);
        canvas.Children.Add(dot);
    }

    private static void AddLabel(Canvas canvas, string text, double x, double y, bool alignRight)
    {
        var label = new TextBlock { Text = text, FontSize = 9, Foreground = Palette.Muted };
        if (alignRight)
        {
            label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            x -= label.DesiredSize.Width;
        }
        Canvas.SetLeft(label, x);
        Canvas.SetTop(label, y);
        canvas.Children.Add(label);
    }
}
