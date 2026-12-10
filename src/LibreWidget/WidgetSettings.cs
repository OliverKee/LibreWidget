using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LibreWidget;

/// <summary>What the widget remembers between runs. The sign-in is kept elsewhere, encrypted.</summary>
public sealed record WidgetSettings
{
    public static readonly string DefaultPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LibreWidget", "settings.json");

    /// <summary>Sizes and opacities offered in the menu.</summary>
    public static readonly double[] Scales = [0.8, 1.0, 1.25, 1.5];
    public static readonly double[] Opacities = [1.0, 0.85, 0.7, 0.55];

    private const double MinScale = 0.5;
    private const double MaxScale = 2.0;
    private const double MinOpacity = 0.3;

    /// <summary>Null on the first run: the widget then goes to the bottom-right corner.</summary>
    public double? Left { get; init; }
    public double? Top { get; init; }
    public bool Expanded { get; init; }
    /// <summary>Show the reading on the taskbar, with or without the card.</summary>
    public bool ShowOnTaskbar { get; init; }
    /// <summary>No card on screen, only the taskbar reading; <see cref="Expanded"/> says which card comes back.</summary>
    public bool CardHidden { get; init; }
    /// <summary>Setting of earlier versions, where the taskbar reading replaced the card. Only read, never written.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool TaskbarMode { get; init; }
    public double Scale { get; init; } = 1.0;
    public double Opacity { get; init; } = 1.0;
    /// <summary>Off: the widget snaps to the nearest screen corner. On: it stays where it is dropped.</summary>
    public bool FreePlacement { get; init; }
    /// <summary>Keeps the widget out of screen sharing, recordings and screenshots.</summary>
    public bool HideFromCapture { get; init; } = true;

    /// <summary>The saved settings, or the defaults when there are none or the file is damaged.</summary>
    public static WidgetSettings Load(string path)
    {
        try
        {
            return (JsonSerializer.Deserialize<WidgetSettings>(File.ReadAllText(path)) ?? new WidgetSettings()).Normalized();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            return new WidgetSettings();
        }
    }

    /// <summary>Saves the settings; a failure is ignored because they are only a convenience.</summary>
    public void Save(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(this));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    // A hand-edited file must not make the widget invisible or huge.
    private WidgetSettings Normalized() => this with
    {
        TaskbarMode = false,
        ShowOnTaskbar = ShowOnTaskbar || TaskbarMode,
        // Something must stay on screen: the card may hide only behind the taskbar reading.
        CardHidden = TaskbarMode || (CardHidden && ShowOnTaskbar),
        Scale = double.IsFinite(Scale) ? Math.Clamp(Scale, MinScale, MaxScale) : 1.0,
        Opacity = double.IsFinite(Opacity) ? Math.Clamp(Opacity, MinOpacity, 1.0) : 1.0,
        Left = Left is { } left && double.IsFinite(left) ? left : null,
        Top = Top is { } top && double.IsFinite(top) ? top : null,
    };
}
