using SC4ModdingSuite.Models;

namespace SC4ModdingSuite.Tests;

/// <summary>
/// Theme files are copied to the user's folder once and never overwritten, so a corrected
/// colour has to be put in the copies people already have, without touching what they changed.
/// </summary>
[Collection(TestDataFolder.Shared)]
public sealed class ThemeFileCorrectionsTests : IDisposable
{
    private const string OldWindows95 =
        "# my note\r\nname = \"Windows 95\"\r\nstatus_foreground = \"#006600\" # green\r\ndanger_foreground = \"#AA0000\"\r\n";

    private readonly string _file = Path.Combine(AppDataFolder.Root, "Themes", "windows95.toml");

    // The next test gets the built-in file again.
    public void Dispose() => File.Delete(_file);

    private string AfterStart(string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
        File.WriteAllText(_file, text);
        _ = new ThemeService();
        return File.ReadAllText(_file);
    }

    [Fact]
    public void Old_colours_nobody_changed_are_corrected_and_the_rest_of_the_file_is_kept()
    {
        var text = AfterStart(OldWindows95);

        Assert.StartsWith(OldWindows95.Replace("#006600", "#005000").Replace("#AA0000", "#900000"), text);
    }

    [Fact]
    public void Colours_changed_by_the_user_are_kept()
    {
        var text = AfterStart(OldWindows95.Replace("#006600", "#123456"));

        Assert.Contains("status_foreground = \"#123456\"", text);
        Assert.Contains("danger_foreground = \"#900000\"", text);
    }

    [Fact]
    public void An_old_colour_chosen_again_after_the_correction_is_kept()
    {
        var corrected = AfterStart(OldWindows95);

        var text = AfterStart(corrected.Replace("#005000", "#006600"));

        Assert.Contains("status_foreground = \"#006600\"", text);
    }

    [Fact]
    public void A_new_copy_already_has_the_corrected_colours()
    {
        File.Delete(_file);
        _ = new ThemeService();

        var theme = ThemeDefinitionParser.Parse("windows95", File.ReadAllText(_file));
        Assert.Equal(("#005000", "#900000", "#FFFFFF"), (theme.StatusForeground, theme.DangerForeground, theme.ListBoxItemSelectedForeground!));
    }
}
