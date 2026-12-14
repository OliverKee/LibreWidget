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
    private const double CompactWidth = 160;
    private const double ExpandedWidth = 320;
    private const double CornerMargin = 16;
    // Title bars of maximized apps are up to 48 px tall (Teams, Office); the widget sits just below them.
    private const double TopCornerMargin = 56;
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValue = "LibreWidget";
    private static readonly TimeSpan ChartSpan = TimeSpan.FromHours(3);
    private static readonly TimeSpan PollEvery = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan RateLimitPause = TimeSpan.FromMinutes(5);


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
            else
            {
                BringBackOnScreen();
            }
            _resizing = false;
        };
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        SizeChanged += OnSizeChanged;
        // Start once the widget is on screen, so the sign-in window opens above a visible widget.
        ContentRendered += (_, _) =>
        {
            if (_settings.ShowOnTaskbar)
            {
                SetTaskbar(true);
            }
            if (_settings.CardHidden)
            {
                // The card was shown invisibly only to get a position; the reading lives on the taskbar.
                Hide();
            }
            Start();
        };
        Closing += (_, _) =>
        {
            // A static event: it would keep the window alive otherwise.
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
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
        ReadingView view = ReadingView.From(_snapshot, now);

        Brush dot = _online switch { true => Palette.Green, false => Palette.Red, null => Palette.Grey };
        string? dotTip = _online == false ? "No connection to LibreLinkUp" : null;
        foreach (Ellipse ellipse in new[] { ConnectionDot, CompactDot })
        {
            ellipse.Fill = dot;
            ellipse.ToolTip = dotTip;
        }

        SetText(view.Value, view.Color, ValueText, CompactValueText);
        SetText(view.Arrow, view.Color, ArrowText, CompactArrowText);
        SetText(view.Delta, view.Color, DeltaText, CompactDeltaText);
        SetText(view.Status, view.Color, StatusText, CompactStatusText);
        AgeText.Text = view.Age;

        if (_settings.ShowOnTaskbar)
        {
            _taskbar?.Update(view, _snapshot, now);
        }
        if (_settings.Expanded && !_settings.CardHidden)
        {
            RenderExpanded(now, view.Color);
        }
    }

    private static void SetText(string text, Brush color, params TextBlock[] targets)
    {
        foreach (TextBlock target in targets)
        {
            target.Text = text;
            target.Foreground = color;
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
            SensorText.Text = days == 1 ? "1 day left" : $"{days} days left";
            int used = GlucoseFormat.SensorLifetimeDays - days;
            SensorUsedColumn.Width = new GridLength(used, GridUnitType.Star);
            SensorLeftColumn.Width = new GridLength(days, GridUnitType.Star);
        }

        GlucoseChart.Draw(ChartCanvas, _snapshot, now, ChartSpan, labelEveryHours: 1, color, dots: false);
    }

    private void OnChartSizeChanged(object sender, SizeChangedEventArgs e) => Render();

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
        if (_settings.CardHidden)
        {
            // Started without the card: it must not flash on screen before it is hidden.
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
        ExpandedTop.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        CompactTop.Visibility = expanded ? Visibility.Collapsed : Visibility.Visible;
        Width = (expanded ? ExpandedWidth : CompactWidth) * _settings.Scale;
    }

    private void CheckMode()
    {
        CompactItem.IsChecked = !_settings.CardHidden && !_settings.Expanded;
        ExpandedItem.IsChecked = !_settings.CardHidden && _settings.Expanded;
        HiddenItem.IsChecked = _settings.CardHidden;
        TaskbarItem.IsChecked = _settings.ShowOnTaskbar;
    }

    /// <summary>Shows or hides the reading on the taskbar, independently of the card.</summary>
    private void SetTaskbar(bool shown)
    {
        _settings = _settings with { ShowOnTaskbar = shown };
        if (shown)
        {
            if (_taskbar is null)
            {
                _taskbar = new TaskbarWindow { ContextMenu = ContextMenu, Opacity = _settings.Opacity };
                _taskbar.SetCaptureHidden(_settings.HideFromCapture);
                _taskbar.MouseDoubleClick += (_, e) =>
                {
                    if (e.ChangedButton == MouseButton.Left)
                    {
                        // Brings a hidden card back; otherwise switches it like a double-click on the card does.
                        ShowCard(_settings.CardHidden ? _settings.Expanded : !_settings.Expanded);
                    }
                };
            }
            _taskbar.Show();
        }
        else
        {
            _taskbar?.Hide();
            if (_settings.CardHidden)
            {
                // Something must stay on screen.
                ShowCard(_settings.Expanded);
                return;
            }
        }
        CheckMode();
        Render();
        SaveSettings();
    }

    /// <summary>Takes the card off the screen and leaves only the reading on the taskbar.</summary>
    private void HideCard()
    {
        _settings = _settings with { CardHidden = true };
        Hide();
        // Also turns the taskbar reading on when it was off, so that something stays on screen.
        SetTaskbar(true);
    }

    /// <summary>Shows the compact or the expanded card, bringing it back if it was hidden.</summary>
    private void ShowCard(bool expanded)
    {
        if (_settings.CardHidden)
        {
            _settings = _settings with { CardHidden = false };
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

    /// <summary>
    /// Puts a card that is out of sight into the nearest corner of the nearest screen. Free placement keeps the card
    /// where it was dropped, which may be on a monitor that is gone or beyond a resolution that got smaller.
    /// </summary>
    private void BringBackOnScreen()
    {
        if (TryGetScreenRects(out _, out PixelRect window, out PixelRect work) && !CornerPlacement.IsOnScreen(window, work))
        {
            SnapToCorner(CornerPlacement.Nearest(window, work));
            SaveSettings();
        }
    }

    // May arrive on another thread, and before Windows has finished moving the windows around.
    private void OnDisplaySettingsChanged(object? sender, EventArgs e) =>
        Dispatcher.BeginInvoke(BringBackOnScreen, DispatcherPriority.ApplicationIdle);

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

    private void OnHiddenMode(object sender, RoutedEventArgs e) => HideCard();

    private void OnTaskbarToggle(object sender, RoutedEventArgs e) => SetTaskbar(TaskbarItem.IsChecked);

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
        _taskbar?.SetCaptureHidden(_settings.HideFromCapture);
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
        // The current value, how many quarter hours it took to get there from an ordinary day, and the arrow.
        (double value, int ramp, Trend trend) = kind switch
        {
            "low" => (3.5, 10, Trend.FallingFast),
            "high" => (14.2, 12, Trend.RisingFast),
            _ => (6.8, 4, Trend.Stable),
        };
        DateTimeOffset now = DateTimeOffset.Now;
        var history = new List<GlucoseReading>();
        for (int i = 48; i >= 1; i--)
        {
            // An ordinary day inside the range, blending into the current value over the last readings.
            double ordinary = 6.2 + 1.1 * Math.Sin(i * 0.45) + 0.5 * Math.Sin(i * 0.17 + 1);
            double mmol = value + (ordinary - value) * Math.Min(1.0, (double)i / ramp);
            history.Add(new GlucoseReading(now.AddMinutes(-15 * i).AddSeconds(-42), Math.Round(mmol, 1)));
        }
        return new GlucoseSnapshot(new GlucoseReading(now.AddSeconds(-42), value, trend), history, now.AddDays(-6));
    }
}
