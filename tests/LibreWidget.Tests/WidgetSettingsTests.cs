using Xunit;

namespace LibreWidget.Tests;

public sealed class WidgetSettingsTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "LibreWidgetTests-" + Guid.NewGuid().ToString("N"));
    private string FilePath => Path.Combine(_folder, "nested", "settings.json");

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private WidgetSettings LoadText(string json)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, json);
        return WidgetSettings.Load(FilePath);
    }

    [Fact]
    public void Without_a_file_the_defaults_apply()
    {
        WidgetSettings settings = WidgetSettings.Load(FilePath);

        Assert.Null(settings.Left);
        Assert.Null(settings.Top);
        Assert.False(settings.Expanded);
        Assert.Equal(1.0, settings.Scale);
        Assert.Equal(1.0, settings.Opacity);
        Assert.False(settings.FreePlacement);
        Assert.True(settings.HideFromCapture);
        Assert.False(settings.ShowOnTaskbar);
        Assert.False(settings.CardHidden);
    }

    [Fact]
    public void The_taskbar_reading_and_the_card_can_be_on_together()
    {
        WidgetSettings settings = LoadText("""{"ShowOnTaskbar":true,"Expanded":true}""");

        Assert.True(settings.ShowOnTaskbar);
        Assert.False(settings.CardHidden);
        Assert.True(settings.Expanded);
    }

    [Fact]
    public void The_old_taskbar_mode_becomes_the_taskbar_reading_without_the_card()
    {
        WidgetSettings settings = LoadText("""{"Left":120,"Top":340,"TaskbarMode":true}""");

        Assert.True(settings.ShowOnTaskbar);
        Assert.True(settings.CardHidden);
        Assert.False(settings.TaskbarMode);
    }

    [Fact]
    public void The_old_taskbar_mode_is_not_written_back()
    {
        LoadText("""{"TaskbarMode":true}""").Save(FilePath);

        Assert.DoesNotContain("TaskbarMode", File.ReadAllText(FilePath));
    }

    [Fact]
    public void A_hidden_card_without_the_taskbar_reading_comes_back()
    {
        Assert.False(LoadText("""{"CardHidden":true}""").CardHidden);
    }

    [Fact]
    public void Saved_settings_are_read_back()
    {
        var settings = new WidgetSettings
        {
            Left = -1700, Top = 1460.5, Expanded = true, Scale = 1.25, Opacity = 0.7, FreePlacement = true, HideFromCapture = false,
            ShowOnTaskbar = true, CardHidden = true,
        };

        settings.Save(FilePath);

        Assert.Equal(settings, WidgetSettings.Load(FilePath));
    }

    [Fact]
    public void A_file_from_the_first_version_keeps_its_position_and_gets_the_new_defaults()
    {
        WidgetSettings settings = LoadText("""{"Left":120,"Top":340,"Expanded":true}""");

        Assert.Equal(120, settings.Left);
        Assert.Equal(340, settings.Top);
        Assert.True(settings.Expanded);
        Assert.Equal(1.0, settings.Scale);
        Assert.True(settings.HideFromCapture);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("")]
    public void A_damaged_file_loads_as_the_defaults(string content)
    {
        Assert.Equal(new WidgetSettings(), LoadText(content));
    }

    [Theory]
    [InlineData(0.0, 0.5)]
    [InlineData(0.8, 0.8)]
    [InlineData(9.0, 2.0)]
    public void Scale_is_kept_within_a_usable_size(double saved, double expected)
    {
        Assert.Equal(expected, LoadText($"{{\"Scale\":{saved.ToString(System.Globalization.CultureInfo.InvariantCulture)}}}").Scale);
    }

    [Theory]
    [InlineData(0.0, 0.3)]
    [InlineData(0.55, 0.55)]
    [InlineData(3.0, 1.0)]
    public void Opacity_never_makes_the_widget_invisible(double saved, double expected)
    {
        Assert.Equal(expected, LoadText($"{{\"Opacity\":{saved.ToString(System.Globalization.CultureInfo.InvariantCulture)}}}").Opacity);
    }
}
