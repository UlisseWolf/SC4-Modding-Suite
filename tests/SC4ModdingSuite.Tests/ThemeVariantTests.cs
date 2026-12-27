using Avalonia.Styling;
using SC4ModdingSuite.Models;

namespace SC4ModdingSuite.Tests;

/// <summary>
/// What a palette has no colour for, such as the arrows of a tree, is drawn by Avalonia's own
/// theme, which has a dark and a light version. The wrong one is white on white.
/// </summary>
[Collection(TestDataFolder.Shared)]
public sealed class ThemeVariantTests
{
    private static readonly string[] LightThemes = { "corporatewave", "ilive-classic", "windows95" };

    [Fact]
    public void Every_built_in_theme_gets_the_version_of_its_own_brightness()
    {
        var themes = new ThemeService().AvailableThemes().Select(t => t.Key).ToList();
        Assert.Equal(10, themes.Count);

        foreach (var key in themes)
        {
            var file = Path.Combine(AppDataFolder.Root, "Themes", key + ".toml");
            var expected = LightThemes.Contains(key) ? ThemeVariant.Light : ThemeVariant.Dark;
            Assert.Equal(expected, ThemeService.VariantFor(ThemeDefinitionParser.Parse(key, File.ReadAllText(file))));
        }
    }

    [Theory]
    [InlineData("#FFFFFF", "#000000", true)]
    [InlineData("#000000", "#FFFFFF", false)]
    // Neither is bright or dark by itself: what counts is which of the two is brighter.
    [InlineData("#707070", "#101010", true)]
    [InlineData("#707070", "#F0F0F0", false)]
    // The eye sees pure yellow as much brighter than pure blue.
    [InlineData("#FFFF00", "#0000FF", true)]
    // A colour that can't be read: as before this choice existed.
    [InlineData("white-ish", "#000000", false)]
    public void A_theme_is_light_when_its_background_is_brighter_than_its_text(string background, string text, bool isLight)
    {
        var theme = new ThemeDefinition { Key = "k", Name = "n", WindowBackground = background, WindowForeground = text };

        Assert.Equal(isLight ? ThemeVariant.Light : ThemeVariant.Dark, ThemeService.VariantFor(theme));
    }
}
