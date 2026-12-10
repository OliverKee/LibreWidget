using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace LibreWidget;

public partial class MainWindow : Window
{
    private const double CompactWidth = 224;
    private const double ExpandedWidth = 320;
    private const double ScreenMargin = 16;
    // Space right of the chart for the range labels, and below it for the time labels.
    private const double ChartLabelWidth = 26;
    private const double ChartAxisHeight = 16;
    private static readonly TimeSpan ChartSpan = TimeSpan.FromHours(3);
    private static readonly TimeSpan PollEvery = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan RateLimitPause = TimeSpan.FromMinutes(5);
    private static readonly string SettingsPath = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LibreWidget", "settings.json");

    private static readonly Brush Green = Frozen("#4ADE80");
    private static readonly Brush Red = Frozen("#FB7185");
    private static readonly Brush Yellow = Frozen("#FBBF24");
    private static readonly Brush Grey = Frozen("#64748B");
    private static readonly Brush Muted = Frozen("#94A3B8");
    private static readonly Brush RangeFill = Frozen("#1F4ADE80");
    private static readonly Brush RangeLine = Frozen("#664ADE80");

    private readonly CredentialStore _store = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    // Set by "--demo low|normal|high": fixed sample data instead of LibreLinkUp, to look at the design.
    private readonly string? _demo;
    private LibreLinkUpClient _client = new();
    private string? _patientId;
    private GlucoseSnapshot? _snapshot;
    // Null until the first request finished.
    private bool? _online;
    private bool _polling;
    private DateTimeOffset _nextPoll = DateTimeOffset.MinValue;
    private bool _expanded;

    public MainWindow(string? demo = null)
    {
        InitializeComponent();
        _demo = demo;
        RestoreSettings();
        _timer.Tick += async (_, _) => await TickAsync();
        Loaded += (_, _) => KeepOnScreen();
        // Start once the widget is on screen, so the sign-in window opens above a visible widget.
        ContentRendered += async (_, _) =>
        {
            _timer.Start();
            await TickAsync();
        };
        Closing += (_, _) => SaveSettings();
    }

    private async Task TickAsync()
    {
        if (DateTimeOffset.Now >= _nextPoll)
        {
            await PollAsync();
        }
        Render();
    }

    private async Task PollAsync()
    {
        if (_polling)
        {
            return;
        }
        _polling = true;
        _nextPoll = DateTimeOffset.Now + PollEvery;
        try
        {
            if (_demo is not null)
            {
                _snapshot = DemoSnapshot(_demo);
                _online = true;
                return;
            }
            if (!await EnsureSessionAsync())
            {
                Close();
                return;
            }
            try
            {
                _snapshot = await _client.GetSnapshotAsync(_patientId!);
            }
            catch (LibreLinkUpException e) when (e.Error == LibreLinkUpError.Unauthorized)
            {
                // The session expired: sign in again with the saved password and retry once.
                if (!await EnsureSessionAsync())
                {
                    Close();
                    return;
                }
                _snapshot = await _client.GetSnapshotAsync(_patientId!);
            }
            _online = true;
        }
        catch (Exception e) when (e is LibreLinkUpException or HttpRequestException or TaskCanceledException)
        {
            // Keep showing the last reading; it turns grey on its own once it is too old.
            _online = false;
            if (e is LibreLinkUpException { Error: LibreLinkUpError.RateLimited })
            {
                _nextPoll = DateTimeOffset.Now + RateLimitPause;
            }
        }
        finally
        {
            _polling = false;
        }
    }

    /// <summary>Signs in with the saved password, or asks for one. False when the user gave up.</summary>
    private async Task<bool> EnsureSessionAsync()
    {
        if (_client.IsLoggedIn && _patientId is not null)
        {
            return true;
        }
        Credentials? saved = _store.Load();
        if (saved is null)
        {
            return AskToSignIn(email: null, message: null);
        }
        try
        {
            await _client.LoginAsync(saved.Email, saved.Password);
            IReadOnlyList<Connection> connections = await _client.GetConnectionsAsync();
            if (connections.Count == 0)
            {
                return AskToSignIn(saved.Email, LoginWindow.NoConnectionsMessage);
            }
            _patientId = connections[0].PatientId;
            return true;
        }
        catch (LibreLinkUpException e) when (e.Error is LibreLinkUpError.InvalidCredentials or LibreLinkUpError.ActionRequired)
        {
            return AskToSignIn(saved.Email, LoginWindow.Describe(e));
        }
    }

    private bool AskToSignIn(string? email, string? message)
    {
        var login = new LoginWindow(_client, _store, email, message) { Owner = this };
        if (login.ShowDialog() != true)
        {
            return false;
        }
        _patientId = login.PatientId;
        return true;
    }

    private void Render()
    {
        DateTimeOffset now = DateTimeOffset.Now;
        GlucoseReading? reading = _snapshot?.Current;
        bool stale = GlucoseStats.IsStale(reading, now);
        Brush color = reading is null || stale ? Grey : StateBrush(GlucoseStats.Classify(reading.Mmol));

        ConnectionDot.Fill = _online switch { true => Green, false => Red, null => Grey };
        ConnectionDot.ToolTip = _online == false ? "Bez spojenia s LibreLinkUp" : null;

        ValueText.Text = reading is null ? "--" : GlucoseFormat.Value(reading.Mmol);
        ValueText.Foreground = color;
        ArrowText.Text = reading is null || stale ? "" : GlucoseFormat.Arrow(reading.Trend);
        ArrowText.Foreground = color;
        DeltaText.Text = reading is null || stale ? "" : GlucoseFormat.Delta(GlucoseStats.Delta(reading, _snapshot!.History));
        DeltaText.Foreground = color;
        StatusText.Text = reading is null ? "NO DATA"
            : stale ? "NO RECENT DATA"
            : GlucoseFormat.Status(GlucoseStats.Classify(reading.Mmol));
        StatusText.Foreground = color;
        AgeText.Text = reading is null ? "" : GlucoseFormat.Age(now - reading.Time);

        if (_expanded)
        {
            RenderExpanded(now, color);
        }
    }

    private void RenderExpanded(DateTimeOffset now, Brush color)
    {
        IReadOnlyList<GlucoseReading> history = _snapshot?.History ?? [];
        TimeInRangeText.Text = GlucoseStats.TimeInRangePercent(history) is { } percent ? percent + " %" : "--";
        AverageText.Text = GlucoseStats.Average(history) is { } average ? GlucoseFormat.Value(average) : "--";

        int? daysLeft = GlucoseFormat.SensorDaysLeft(_snapshot?.SensorActivatedAt, now);
        SensorPanel.Visibility = daysLeft is null ? Visibility.Collapsed : Visibility.Visible;
        if (daysLeft is { } days)
        {
            SensorText.Text = days == 1 ? "Zostáva 1 deň" : days is >= 2 and <= 4 ? $"Zostávajú {days} dni" : $"Zostáva {days} dní";
            int used = GlucoseFormat.SensorLifetimeDays - days;
            SensorUsedColumn.Width = new GridLength(used, GridUnitType.Star);
            SensorLeftColumn.Width = new GridLength(days, GridUnitType.Star);
        }

        DrawChart(now, color);
    }

    private void DrawChart(DateTimeOffset now, Brush color)
    {
        ChartCanvas.Children.Clear();
        double width = ChartCanvas.ActualWidth - ChartLabelWidth;
        double height = ChartCanvas.ActualHeight - ChartAxisHeight;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        DateTimeOffset start = now - ChartSpan;
        var points = new List<GlucoseReading>(_snapshot?.History ?? []);
        if (_snapshot?.Current is { } current && (points.Count == 0 || current.Time > points[^1].Time))
        {
            points.Add(current);
        }
        // Keep one point from before the window so the line starts at the left edge.
        int firstInside = points.FindIndex(p => p.Time >= start);
        points.RemoveRange(0, firstInside < 0 ? points.Count : Math.Max(0, firstInside - 1));

        // Always show the whole target range, and stretch for readings outside it.
        double low = Math.Min(3.0, points.Count == 0 ? 3.0 : points.Min(p => p.Mmol) - 0.5);
        double high = Math.Max(11.0, points.Count == 0 ? 11.0 : points.Max(p => p.Mmol) + 0.5);
        double X(DateTimeOffset time) => Math.Clamp((time - start) / ChartSpan, 0, 1) * width;
        double Y(double mmol) => (1 - (mmol - low) / (high - low)) * height;

        double rangeTop = Y(GlucoseStats.DefaultHigh);
        double rangeBottom = Y(GlucoseStats.DefaultLow);
        var band = new Rectangle { Width = width, Height = rangeBottom - rangeTop, Fill = RangeFill };
        Canvas.SetTop(band, rangeTop);
        ChartCanvas.Children.Add(band);
        foreach ((double y, double limit) in new[] { (rangeTop, GlucoseStats.DefaultHigh), (rangeBottom, GlucoseStats.DefaultLow) })
        {
            ChartCanvas.Children.Add(new Line
            {
                X1 = 0, X2 = width, Y1 = y, Y2 = y, Stroke = RangeLine, StrokeThickness = 1, StrokeDashArray = [4, 3],
            });
            AddLabel(limit.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture), width + 6, y - 7, alignRight: false);
        }

        // A label at each full hour, and "Teraz" at the right edge.
        var hour = new DateTimeOffset(start.Year, start.Month, start.Day, start.Hour, 0, 0, start.Offset).AddHours(1);
        for (; hour < now - TimeSpan.FromMinutes(25); hour = hour.AddHours(1))
        {
            AddLabel(hour.ToString("H:mm"), X(hour), height + 3, alignRight: false);
        }
        AddLabel("Teraz", width, height + 3, alignRight: true);

        if (points.Count == 0)
        {
            return;
        }
        var line = new Polyline { Stroke = color, StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round };
        foreach (GlucoseReading point in points)
        {
            line.Points.Add(new Point(X(point.Time), Y(point.Mmol)));
        }
        ChartCanvas.Children.Add(line);

        Point last = line.Points[^1];
        var dot = new Ellipse { Width = 7, Height = 7, Fill = color };
        Canvas.SetLeft(dot, last.X - 3.5);
        Canvas.SetTop(dot, last.Y - 3.5);
        ChartCanvas.Children.Add(dot);
    }

    private void AddLabel(string text, double x, double y, bool alignRight)
    {
        var label = new TextBlock { Text = text, FontSize = 9, Foreground = Muted };
        if (alignRight)
        {
            label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            x -= label.DesiredSize.Width;
        }
        Canvas.SetLeft(label, x);
        Canvas.SetTop(label, y);
        ChartCanvas.Children.Add(label);
    }

    private void OnChartSizeChanged(object sender, SizeChangedEventArgs e) => Render();

    private static Brush StateBrush(GlucoseState state) => state switch
    {
        GlucoseState.Low => Red,
        GlucoseState.High => Yellow,
        _ => Green,
    };

    private void SetExpanded(bool expanded)
    {
        _expanded = expanded;
        ExpandedItem.IsChecked = expanded;
        ExpandedPanel.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        Width = expanded ? ExpandedWidth : CompactWidth;
        if (IsLoaded)
        {
            UpdateLayout();
            KeepOnScreen();
            Render();
        }
    }

    /// <summary>Pulls the window back inside the work area after it grew or was restored off screen.</summary>
    private void KeepOnScreen()
    {
        Rect work = SystemParameters.WorkArea;
        Left = Math.Max(work.Left + ScreenMargin, Math.Min(Left, work.Right - ActualWidth - ScreenMargin));
        Top = Math.Max(work.Top + ScreenMargin, Math.Min(Top, work.Bottom - ActualHeight - ScreenMargin));
    }

    private void OnDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 1 && e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void OnDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
        {
            SetExpanded(!_expanded);
        }
    }

    private void OnExpandedToggle(object sender, RoutedEventArgs e) => SetExpanded(ExpandedItem.IsChecked);

    private async void OnSignOut(object sender, RoutedEventArgs e)
    {
        _store.Clear();
        _client = new LibreLinkUpClient();
        _patientId = null;
        _snapshot = null;
        _online = null;
        Render();
        await PollAsync();
        Render();
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private sealed record WindowSettings(double Left, double Top, bool Expanded = false);

    private void RestoreSettings()
    {
        WindowSettings? saved = null;
        try
        {
            saved = JsonSerializer.Deserialize<WindowSettings>(File.ReadAllText(SettingsPath));
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            // First run or a damaged file: start in the default place.
        }

        if (saved is null)
        {
            Rect work = SystemParameters.WorkArea;
            Left = work.Right - CompactWidth - ScreenMargin;
            Top = work.Bottom;
        }
        else
        {
            Left = saved.Left;
            Top = saved.Top;
        }
        SetExpanded(saved?.Expanded ?? false);
    }

    private void SaveSettings()
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(SettingsPath)!);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(new WindowSettings(Left, Top, _expanded)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The position is a convenience; losing it must not stop the widget from closing.
        }
    }

    private static GlucoseSnapshot DemoSnapshot(string kind)
    {
        (double value, double drift, Trend trend) = kind switch
        {
            "low" => (3.5, -6.0, Trend.FallingFast),
            "high" => (14.2, 9.6, Trend.RisingFast),
            _ => (6.8, 2.4, Trend.Stable),
        };
        DateTimeOffset now = DateTimeOffset.Now;
        var history = new List<GlucoseReading>();
        for (int i = 48; i >= 1; i--)
        {
            // Three hours of drift towards the current value, with a wave that fades out at the end.
            double mmol = value - drift * Math.Min(i, 12) / 12.0 + 0.6 * Math.Min(1, i / 8.0) * Math.Sin(i * 0.9);
            history.Add(new GlucoseReading(now.AddMinutes(-15 * i).AddSeconds(-42), Math.Round(Math.Clamp(mmol, 2.5, 20), 1)));
        }
        return new GlucoseSnapshot(new GlucoseReading(now.AddSeconds(-42), value, trend), history, now.AddDays(-6));
    }

    private static Brush Frozen(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }
}
