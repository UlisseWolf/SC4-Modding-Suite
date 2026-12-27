using Avalonia.Media;
using SC4ModdingSuite.Models;

namespace SC4ModdingSuite.Tests;

/// <summary>Every text a palette draws must be readable on its background, in every built-in theme.</summary>
[Collection(TestDataFolder.Shared)]
public sealed class ThemeContrastTests
{
    /// <summary>What WCAG 2 (level AA) asks for text of normal size.</summary>
    private const double Readable = 4.5;

    /// <summary>A selected row whose colour is nearly the list's own can't be found.</summary>
    private const double Noticeable = 1.5;

    private static List<ThemeDefinition> BuiltInThemes()
    {
        var folder = Path.Combine(AppDataFolder.Root, "Themes");
        return new ThemeService().AvailableThemes()
            .Select(t => ThemeDefinitionParser.Parse(t.Key, File.ReadAllText(Path.Combine(folder, t.Key + ".toml"))))
            .ToList();
    }

    private static double Contrast(string one, string other) => ThemeService.Contrast(Color.Parse(one), Color.Parse(other));

    [Fact]
    public void Every_text_of_the_built_in_themes_is_readable()
    {
        var themes = BuiltInThemes();
        Assert.Equal(10, themes.Count);

        var unreadable = new List<string>();
        foreach (var t in themes)
        {
            var pairs = new (string What, string Text, string Background)[]
            {
                ("text on window", t.WindowForeground, t.WindowBackground),
                ("text on list", t.WindowForeground, t.ListBoxBackground),
                ("text on combo box", t.WindowForeground, t.TextboxBackground),
                ("button", t.ButtonForeground, t.ButtonBackground),
                ("text box", t.TextboxForeground, t.TextboxBackground),
                ("selected text", t.SelectionForeground, t.SelectionBackground),
                ("selected row", ThemeService.SelectedRowText(t), t.ListBoxItemSelectedBackground),
                ("header", t.HeaderForeground, t.HeaderBackground),
                ("tab under the mouse", t.HeaderForeground, t.WindowBackground),
                ("status on window", t.StatusForeground, t.WindowBackground),
                ("status on list", t.StatusForeground, t.ListBoxBackground),
                ("danger on window", t.DangerForeground, t.WindowBackground),
                ("danger button", t.DangerForeground, t.ButtonBackground),
            };
            unreadable.AddRange(pairs.Where(p => Contrast(p.Text, p.Background) < Readable)
                .Select(p => $"{t.Key}, {p.What}: {Contrast(p.Text, p.Background):F1}"));
            if (Contrast(t.ListBoxItemSelectedBackground, t.ListBoxBackground) < Noticeable)
            {
                unreadable.Add($"{t.Key}, selected row can't be told from the others");
            }
        }

        Assert.Empty(unreadable);
    }

    /// <summary>What the corrections themselves do is in <see cref="ThemeFileCorrectionsTests"/>.</summary>
    [Fact]
    public void Starting_the_application_corrects_the_copies_people_already_have()
    {
        var root = AppDataFolder.Root;
        using var folder = new TempFolder();
        AppDataFolder.Root = folder.Path;
        try
        {
            var path = Path.Combine(Directory.CreateDirectory(folder.File("Themes")).FullName, "windows95.toml");
            File.WriteAllText(path, "status_foreground = \"#006600\"\n");

            _ = new ThemeService();

            Assert.Equal("#005000", ThemeDefinitionParser.Parse("windows95", File.ReadAllText(path)).StatusForeground);
        }
        finally
        {
            AppDataFolder.Root = root;
        }
    }

    [Theory]
    // The palette's own text, when it can be read there...
    [InlineData(null, "#000000", "#B4CDEF", "#000000")]
    // ...or else whichever of black and white can: a personal theme may not have the new key.
    [InlineData(null, "#000000", "#000080", "#FFFFFF")]
    [InlineData(null, "#FFFFFF", "#FFFF99", "#000000")]
    // A colour chosen in the theme is always used.
    [InlineData("#808080", "#000000", "#000080", "#808080")]
    // One that can't be read is as good as none.
    [InlineData("navy-ish", "#000000", "#000080", "#FFFFFF")]
    public void The_text_of_a_selected_row_can_be_read_in_any_theme(string? chosen, string text, string selected, string expected)
    {
        var theme = new ThemeDefinition
        {
            Key = "k", Name = "n", WindowForeground = text, ListBoxItemSelectedBackground = selected, ListBoxItemSelectedForeground = chosen,
        };

        Assert.Equal(Color.Parse(expected), Color.Parse(ThemeService.SelectedRowText(theme)));
    }

    [Fact]
    public void Contrast_is_the_one_wcag_defines()
    {
        Assert.Equal(21, Contrast("#000000", "#FFFFFF"), 1);
        Assert.Equal(21, Contrast("#FFFFFF", "#000000"), 1);
        Assert.Equal(1, Contrast("#336699", "#336699"), 1);
        Assert.Equal(4.5, Contrast("#767676", "#FFFFFF"), 1);
    }
}
