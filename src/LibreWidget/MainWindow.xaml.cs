using System.Globalization;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;

namespace LibreWidget;

public partial class MainWindow : Window
{
    private const double CompactWidth = 224;
    private const double ExpandedWidth = 320;
    private const double CornerMargin = 16;
    // Title bars of maximized apps are up to 48 px tall (Teams, Office); the widget sits just below them.
    private const double TopCornerMargin = 56;
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValue = "LibreWidget";
    // Space right of the chart for the range labels, and below it for the time labels.
    private const double ChartLabelWidth = 26;
    private const double ChartAxisHeight = 16;
    private static readonly TimeSpan ChartSpan = TimeSpan.FromHours(3);
    private static readonly TimeSpan PollEvery = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan RateLimitPause = TimeSpan.FromMinutes(5);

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
    private readonly string _settingsPath;
    private WidgetSettings _settings;
    // True while the widget changes size on purpose, so the resize is not also treated as the card growing.
    // Starts true for the same reason: the first render sizes the card.
    private bool _resizing = true;
    private TaskbarWindow? _taskbar;
    private bool _started;

    public MainWindow(string? demo = null)
    {
        InitializeComponent();
        _demo = demo;
        // The demo keeps its own settings, so trying it out does not move the real widget.
        _settingsPath = demo is null ? WidgetSettings.DefaultPath : System.IO.Path.ChangeExtension(WidgetSettings.DefaultPath, ".demo.json");
        _settings = WidgetSettings.Load(_settingsPath);
        ApplySettings();
        _timer.Tick += async (_, _) => await TickAsync();
        SourceInitialized += (_, _) => SetCaptureHidden(this, _settings.HideFromCapture);
        Loaded += (_, _) =>
        {
            UpdateLayout();
            if (_settings.Left is null || _settings.Top is null)
            {
                SnapToCorner(ScreenCorner.BottomRight);
            }
            else if (!_settings.FreePlacement)
            {
                SnapToNearestCorner();
            }
            _resizing = false;
        };
        SizeChanged += OnSizeChanged;
        // Start once the widget is on screen, so the sign-in window opens above a visible widget.
        ContentRendered += (_, _) =>
        {
            if (_settings.TaskbarMode)
            {
                // The card was shown invisibly only to get a position; the reading lives on the taskbar.
                EnterTaskbar();
            }
            Start();
        };
        Closing += (_, _) =>
        {
            SaveSettings();
            _taskbar?.Close();
        };
    }

    private async void Start()
    {
        if (_started)
        {
            return;
        }
        _started = true;
        _timer.Start();
        await TickAsync();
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
        var login = new LoginWindow(_client, _store, email, message, _settings.HideFromCapture);
        if (IsVisible)
        {
            login.Owner = this;
        }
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

        if (_settings.TaskbarMode)
        {
            string? toolTip = reading is null ? null : $"{StatusText.Text} · {DeltaText.Text} mmol/l · {AgeText.Text}";
            _taskbar?.Update(ValueText.Text, ArrowText.Text, color, toolTip);
        }
        else if (_settings.Expanded)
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
            AddLabel(limit.ToString("0.#", CultureInfo.InvariantCulture), width + 6, y - 7, alignRight: false);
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

    /// <summary>Applies the loaded settings to a window that is not shown yet.</summary>
    private void ApplySettings()
    {
        foreach (double scale in WidgetSettings.Scales)
        {
            ScaleMenu.Items.Add(ChoiceItem(scale, (_, _) => Resize(() => SetScale(scale))));
        }
        foreach (double opacity in WidgetSettings.Opacities)
        {
            OpacityMenu.Items.Add(ChoiceItem(opacity, (_, _) => SetOpacity(opacity)));
        }
        SetExpanded(_settings.Expanded);
        SetScale(_settings.Scale);
        SetOpacity(_settings.Opacity);
        if (_settings.TaskbarMode)
        {
            // Started on the taskbar: the card must not flash on screen before it is hidden.
            Opacity = 0;
        }
        FreeItem.IsChecked = _settings.FreePlacement;
        HideItem.IsChecked = _settings.HideFromCapture;
        AutostartItem.IsChecked = IsAutostartOn();

        // Rough spot for the first run; the exact corner is set once the window has a size.
        Rect work = SystemParameters.WorkArea;
        Left = _settings.Left ?? work.Right - Width - CornerMargin;
        Top = _settings.Top ?? work.Bottom - 200;
    }

    private static MenuItem ChoiceItem(double value, RoutedEventHandler onClick)
    {
        var item = new MenuItem { Header = Math.Round(value * 100) + " %", IsCheckable = true, Tag = value };
        item.Click += onClick;
        return item;
    }

    private static void CheckChoice(MenuItem menu, double value)
    {
        foreach (MenuItem item in menu.Items)
        {
            item.IsChecked = Math.Abs((double)item.Tag - value) < 0.001;
        }
    }

    private void SetExpanded(bool expanded)
    {
        _settings = _settings with { Expanded = expanded };
        CheckMode();
        ExpandedPanel.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        Width = (expanded ? ExpandedWidth : CompactWidth) * _settings.Scale;
    }

    private void CheckMode()
    {
        CompactItem.IsChecked = !_settings.TaskbarMode && !_settings.Expanded;
        ExpandedItem.IsChecked = !_settings.TaskbarMode && _settings.Expanded;
        TaskbarItem.IsChecked = _settings.TaskbarMode;
    }

    /// <summary>Hides the card and shows only the reading on the taskbar.</summary>
    private void EnterTaskbar()
    {
        _settings = _settings with { TaskbarMode = true };
        CheckMode();
        if (_taskbar is null)
        {
            _taskbar = new TaskbarWindow { ContextMenu = ContextMenu };
            _taskbar.SourceInitialized += (_, _) => SetCaptureHidden(_taskbar, _settings.HideFromCapture);
            _taskbar.MouseDoubleClick += (_, e) =>
            {
                if (e.ChangedButton == MouseButton.Left)
                {
                    ShowCard(_settings.Expanded);
                }
            };
        }
        _taskbar.Show();
        Hide();
        Render();
        SaveSettings();
    }

    /// <summary>Shows the compact or the expanded card, coming back from the taskbar if needed.</summary>
    private void ShowCard(bool expanded)
    {
        if (_settings.TaskbarMode)
        {
            _settings = _settings with { TaskbarMode = false };
            _taskbar?.Hide();
            Opacity = _settings.Opacity;
            Show();
        }
        Resize(() => SetExpanded(expanded));
    }

    private void SetScale(double scale)
    {
        _settings = _settings with { Scale = scale };
        CardScale.ScaleX = scale;
        CardScale.ScaleY = scale;
        Width = (_settings.Expanded ? ExpandedWidth : CompactWidth) * scale;
        CheckChoice(ScaleMenu, scale);
    }

    private void SetOpacity(double opacity)
    {
        _settings = _settings with { Opacity = opacity };
        Opacity = opacity;
        if (_taskbar is not null)
        {
            _taskbar.Opacity = opacity;
        }
        CheckChoice(OpacityMenu, opacity);
        SaveSettings();
    }

    /// <summary>
    /// Changes the size of the widget. The window then goes into the corner of its screen that it is nearest to or,
    /// with free placement, keeps its own corner on that side where it was.
    /// </summary>
    private void Resize(Action change)
    {
        // Taken before the resize: the window keeps its top-left corner while it changes size.
        ScreenCorner corner = TryGetScreenRects(out _, out PixelRect before, out PixelRect screen)
            ? CornerPlacement.Nearest(before, screen)
            : ScreenCorner.BottomRight;
        bool wasResizing = _resizing;
        _resizing = true;
        change();
        if (IsLoaded)
        {
            UpdateLayout();
            if (_settings.FreePlacement)
            {
                KeepCorner(corner, before);
            }
            else
            {
                SnapToCorner(corner);
            }
            Render();
        }
        _resizing = wasResizing;
        SaveSettings();
    }

    /// <summary>Moves the resized window so that its given corner is back where it was before the resize.</summary>
    private void KeepCorner(ScreenCorner corner, PixelRect before)
    {
        if (!TryGetScreenRects(out IntPtr handle, out PixelRect window, out _))
        {
            return;
        }
        (int x, int y) = CornerPlacement.Anchored(corner, before, window.Width, window.Height);
        SetWindowPos(handle, IntPtr.Zero, x, y, 0, 0, SwpNoSize | SwpNoZOrder | SwpNoActivate);
    }

    /// <summary>Moves the window into the given corner of the work area of its screen.</summary>
    private void SnapToCorner(ScreenCorner corner)
    {
        if (!TryGetScreenRects(out IntPtr handle, out PixelRect window, out PixelRect work))
        {
            return;
        }
        // Win32 pixels throughout: WPF's own units differ between screens with different scaling.
        double scale = window.Width / Width;
        (int x, int y) = CornerPlacement.Position(
            corner, window.Width, window.Height, work, (int)Math.Round(CornerMargin * scale), (int)Math.Round(TopCornerMargin * scale));
        SetWindowPos(handle, IntPtr.Zero, x, y, 0, 0, SwpNoSize | SwpNoZOrder | SwpNoActivate);
    }

    private void SnapToNearestCorner()
    {
        if (TryGetScreenRects(out _, out PixelRect window, out PixelRect work))
        {
            SnapToCorner(CornerPlacement.Nearest(window, work));
        }
    }

    // The card changes height when the sensor row comes and goes. Near a bottom corner it grows upwards, so a card
    // sitting in that corner stays on screen.
    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        // The window has already grown downwards, so its top is still where it was.
        if (IsLoaded && !_resizing && e.HeightChanged
            && TryGetScreenRects(out _, out PixelRect window, out PixelRect work)
            && CornerPlacement.IsBottom(CornerPlacement.Nearest(window, work)))
        {
            Top += e.PreviousSize.Height - e.NewSize.Height;
        }
    }

    private bool TryGetScreenRects(out IntPtr handle, out PixelRect window, out PixelRect work)
    {
        window = default;
        work = default;
        handle = new WindowInteropHelper(this).Handle;
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (handle == IntPtr.Zero || !GetWindowRect(handle, out NativeRect rect)
            || !GetMonitorInfo(MonitorFromWindow(handle, MonitorDefaultToNearest), ref info))
        {
            return false;
        }
        window = new PixelRect(rect.Left, rect.Top, rect.Right, rect.Bottom);
        work = new PixelRect(info.Work.Left, info.Work.Top, info.Work.Right, info.Work.Bottom);
        return true;
    }

    /// <summary>Keeps a window out of screen sharing, recordings and screenshots, or lets it be captured again.</summary>
    internal static void SetCaptureHidden(Window window, bool hidden)
    {
        IntPtr handle = new WindowInteropHelper(window).Handle;
        if (handle != IntPtr.Zero)
        {
            SetWindowDisplayAffinity(handle, hidden ? WdaExcludeFromCapture : WdaNone);
        }
    }

    private void OnDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 1 && e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
            if (!_settings.FreePlacement)
            {
                SnapToNearestCorner();
            }
            SaveSettings();
        }
    }

    private void OnDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
        {
            ShowCard(!_settings.Expanded);
        }
    }

    private void OnCompactMode(object sender, RoutedEventArgs e) => ShowCard(expanded: false);

    private void OnExpandedMode(object sender, RoutedEventArgs e) => ShowCard(expanded: true);

    private void OnTaskbarMode(object sender, RoutedEventArgs e) => EnterTaskbar();

    private void OnFreeToggle(object sender, RoutedEventArgs e)
    {
        _settings = _settings with { FreePlacement = FreeItem.IsChecked };
        if (!_settings.FreePlacement)
        {
            SnapToNearestCorner();
        }
        SaveSettings();
    }

    private void OnHideToggle(object sender, RoutedEventArgs e)
    {
        _settings = _settings with { HideFromCapture = HideItem.IsChecked };
        SetCaptureHidden(this, _settings.HideFromCapture);
        if (_taskbar is not null)
        {
            SetCaptureHidden(_taskbar, _settings.HideFromCapture);
        }
        SaveSettings();
    }

    private void OnAutostartToggle(object sender, RoutedEventArgs e)
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
        if (key is null)
        {
            return;
        }
        if (AutostartItem.IsChecked && Environment.ProcessPath is { } exe)
        {
            key.SetValue(RunValue, $"\"{exe}\"");
        }
        else
        {
            key.DeleteValue(RunValue, throwOnMissingValue: false);
        }
        AutostartItem.IsChecked = IsAutostartOn();
    }

    private static bool IsAutostartOn()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(RunValue) is not null;
    }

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

    private void SaveSettings()
    {
        // Before the window is shown its position is not final yet.
        if (IsLoaded)
        {
            _settings = _settings with { Left = Left, Top = Top };
            _settings.Save(_settingsPath);
        }
    }

    private const uint MonitorDefaultToNearest = 2;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint WdaNone = 0x00;
    private const uint WdaExcludeFromCapture = 0x11;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeRect Monitor;
        public NativeRect Work;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr window, out NativeRect rect);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    private static extern bool SetWindowDisplayAffinity(IntPtr window, uint affinity);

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
