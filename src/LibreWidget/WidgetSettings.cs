using System.IO;
using System.Text.Json;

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
    /// <summary>Show only the reading on the taskbar; <see cref="Expanded"/> then says which card to return to.</summary>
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
        Scale = double.IsFinite(Scale) ? Math.Clamp(Scale, MinScale, MaxScale) : 1.0,
        Opacity = double.IsFinite(Opacity) ? Math.Clamp(Opacity, MinOpacity, 1.0) : 1.0,
        Left = Left is { } left && double.IsFinite(left) ? left : null,
        Top = Top is { } top && double.IsFinite(top) ? top : null,
    };
}
