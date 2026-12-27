using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Styling;

namespace SC4ModdingSuite.Models;

/// <summary>
/// Loads and applies theme color palettes defined as <c>%APPDATA%\SC4ModdingSuite\Themes\&lt;key&gt;.toml</c>
/// files (parsed by <see cref="ThemeDefinitionParser"/>) - the same parent folder as
/// <c>new_properties.xml</c> (see <see cref="PropertySourceService"/>), so every
/// user-editable data file the app uses lives in one predictable place. The built-in
/// defaults are embedded in the assembly and copied out here on first run
/// (<see cref="EmbeddedResourceSeeder"/>) without ever overwriting a file the person has
/// since edited. The selected theme is applied at runtime by writing
/// <c>SolidColorBrush</c> values into <see cref="Application.Resources"/> under
/// well-known "ThemeXxx" keys that <c>Styles/AppTheme.axaml</c> references via
/// <c>{DynamicResource}</c> - see that file's header comment for the full explanation of
/// how the two halves fit together.
///
/// Per request, the plain-FluentTheme "Predefinito"/"default" choice has been removed
/// from the selectable list entirely - the app always applies one of the real TOML
/// palettes (Bloomberg Terminal by default). If a theme key can't be resolved for any
/// reason (e.g. a leftover "default" value from an older settings file, or a theme file
/// that was deleted), <see cref="Apply"/> falls back to <see cref="FallbackThemeKey"/>
/// instead of silently leaving plain Fluent active.
/// </summary>
public sealed class ThemeService
{
    /// <summary>Theme applied when the requested key can't be resolved, instead of ever falling back to plain Fluent.</summary>
    public const string FallbackThemeKey = "bloomberg";

    /// <summary>What WCAG 2 (level AA) asks for text of normal size.</summary>
    private const double ReadableContrast = 4.5;

    /// <summary>
    /// The names FluentTheme and the DataGrid give to the background of a selected row, in every
    /// state. Left alone they use the accent colour chosen in Windows, so whether the text could
    /// be read depended on the computer. A Setter in <c>Styles/AppTheme.axaml</c> doesn't reach
    /// them: these colours are set inside the controls' templates.
    /// </summary>
    private static readonly string[] SelectedRowBackgrounds =
    {
        // ListBox
        "SystemControlHighlightListAccentLowBrush", "SystemControlHighlightListAccentMediumBrush", "SystemControlHighlightListAccentHighBrush",
        "ComboBoxItemBackgroundSelected", "ComboBoxItemBackgroundSelectedPointerOver", "ComboBoxItemBackgroundSelectedPressed",
        "TreeViewItemBackgroundSelected", "TreeViewItemBackgroundSelectedPointerOver", "TreeViewItemBackgroundSelectedPressed",
        // Without these the selected tab loses its colour under the mouse, but not its text's.
        "TabItemHeaderBackgroundSelectedPointerOver", "TabItemHeaderBackgroundSelectedPressed",
        "DataGridRowSelectedBackgroundBrush", "DataGridRowSelectedHoveredBackgroundBrush",
        "DataGridRowSelectedUnfocusedBackgroundBrush", "DataGridRowSelectedHoveredUnfocusedBackgroundBrush",
    };

    /// <summary>The title of the selected tab, where it is a plain text.</summary>
    private static readonly string[] SelectedTabTexts =
    {
        "TabItemHeaderForegroundSelectedPointerOver", "TabItemHeaderForegroundSelectedPressed",
    };

    /// <summary>The DataGrid draws its colours half transparent, which would make them another colour.</summary>
    private static readonly string[] SelectedRowOpacities =
    {
        "DataGridRowSelectedBackgroundOpacity", "DataGridRowSelectedHoveredBackgroundOpacity",
        "DataGridRowSelectedUnfocusedBackgroundOpacity", "DataGridRowSelectedHoveredUnfocusedBackgroundOpacity",
    };

    /// <summary>The label of a ticked check box, which FluentTheme would draw black or white.</summary>
    private static readonly string[] TickedLabels =
    {
        "CheckBoxForegroundChecked", "CheckBoxForegroundCheckedPointerOver", "CheckBoxForegroundCheckedPressed",
    };

    private readonly string _folder;
    private IStyle? _appliedStyle;

    public ThemeService()
    {
        _folder = Path.Combine(AppDataFolder.Root, "Themes");
        ThemeFileCorrections.Apply(_folder); // first: a new copy needs no correction
        EmbeddedResourceSeeder.SeedFolder(_folder, "Themes");
    }

    /// <summary>Every real theme (TOML palette) available - the plain-Fluent "default" choice is intentionally not listed.</summary>
    public List<ThemeChoice> AvailableThemes()
    {
        var list = new List<ThemeChoice>();

        foreach (var file in Directory.EnumerateFiles(_folder, "*.toml").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            var key = Path.GetFileNameWithoutExtension(file);
            var def = TryLoad(key);
            list.Add(new ThemeChoice { Key = key, Name = def?.Name ?? key });
        }

        return list;
    }

    /// <summary>
    /// Applies the given theme. If <paramref name="themeKey"/> is the legacy "default"
    /// value or otherwise can't be resolved to a real theme file, applies
    /// <see cref="FallbackThemeKey"/> instead - plain FluentTheme with no palette is never
    /// left active.
    /// </summary>
    public void Apply(string themeKey)
    {
        var app = Application.Current;
        if (app is null)
        {
            return;
        }

        if (_appliedStyle is not null)
        {
            app.Styles.Remove(_appliedStyle);
            _appliedStyle = null;
        }

        var def = TryLoad(themeKey);
        if (def is null && themeKey != FallbackThemeKey)
        {
            def = TryLoad(FallbackThemeKey);
        }

        if (def is null)
        {
            return;
        }

        app.RequestedThemeVariant = VariantFor(def);
        SetBrush(app, "ThemeWindowBackground", def.WindowBackground);
        SetBrush(app, "ThemeWindowForeground", def.WindowForeground);
        SetBrush(app, "ThemeBorder", def.Border);
        SetBrush(app, "ThemeButtonBackground", def.ButtonBackground);
        SetBrush(app, "ThemeButtonForeground", def.ButtonForeground);
        SetBrush(app, "ThemeButtonBorder", def.ButtonBorder);
        SetBrush(app, "ThemeTextboxBackground", def.TextboxBackground);
        SetBrush(app, "ThemeTextboxForeground", def.TextboxForeground);
        SetBrush(app, "ThemeSelectionBackground", def.SelectionBackground);
        SetBrush(app, "ThemeSelectionForeground", def.SelectionForeground);
        SetBrush(app, "ThemeListBoxBackground", def.ListBoxBackground);
        SetBrush(app, "ThemeListBoxItemSelectedBackground", def.ListBoxItemSelectedBackground);
        SetBrush(app, "ThemeListBoxItemSelectedForeground", SelectedRowText(def));
        SetBrush(app, "ThemeStatusForeground", def.StatusForeground);
        SetBrush(app, "ThemeDangerForeground", def.DangerForeground);
        SetBrush(app, "ThemeHeaderBackground", def.HeaderBackground);
        SetBrush(app, "ThemeHeaderForeground", def.HeaderForeground);
        SetBrush(app, "ThemeAlternatingRowBackground", def.AlternatingRowBackground);
        SetBrush(app, "ThemeGridLines", def.GridLines);
        foreach (var name in SelectedRowBackgrounds)
        {
            SetBrush(app, name, def.ListBoxItemSelectedBackground);
        }

        foreach (var name in SelectedTabTexts)
        {
            SetBrush(app, name, SelectedRowText(def));
        }

        foreach (var name in SelectedRowOpacities)
        {
            app.Resources[name] = 1.0;
        }

        foreach (var name in TickedLabels)
        {
            SetBrush(app, name, def.WindowForeground);
        }

        var style = new StyleInclude(new Uri("avares://SC4ModdingSuite/"))
        {
            Source = new Uri("avares://SC4ModdingSuite/Styles/AppTheme.axaml"),
        };

        app.Styles.Add(style);
        _appliedStyle = style;
    }

    /// <summary>
    /// The version of FluentTheme that suits a palette. The palette covers what
    /// <c>Styles/AppTheme.axaml</c> sets; everything else (tree arrows, disabled buttons,
    /// scroll bars...) keeps FluentTheme's own colours, which in the dark version are white
    /// and can't be seen on a light background.
    /// </summary>
    public static ThemeVariant VariantFor(ThemeDefinition theme) =>
        Color.TryParse(theme.WindowBackground, out var background)
        && Color.TryParse(theme.WindowForeground, out var text)
        && Luminance(background) > Luminance(text)
            ? ThemeVariant.Light
            : ThemeVariant.Dark;

    /// <summary>
    /// The text colour of a selected row: the theme's own, or its normal text if that can be read
    /// there, or else black or white. So a personal theme is readable without choosing one.
    /// </summary>
    public static string SelectedRowText(ThemeDefinition theme)
    {
        if (theme.ListBoxItemSelectedForeground is { } chosen && Color.TryParse(chosen, out _))
        {
            return chosen;
        }

        if (!Color.TryParse(theme.ListBoxItemSelectedBackground, out var row)
            || (Color.TryParse(theme.WindowForeground, out var text) && Contrast(text, row) >= ReadableContrast))
        {
            return theme.WindowForeground;
        }

        return Contrast(Colors.White, row) > Contrast(Colors.Black, row) ? "#FFFFFF" : "#000000";
    }

    /// <summary>From 1 (the same colour) to 21 (black and white), as WCAG 2 defines it.</summary>
    public static double Contrast(Color one, Color other)
    {
        const double glare = 0.05;
        var (a, b) = (Luminance(one), Luminance(other));
        return (Math.Max(a, b) + glare) / (Math.Min(a, b) + glare);
    }

    /// <summary>How bright the eye sees a colour, from 0 to 1 (WCAG 2, "relative luminance").</summary>
    private static double Luminance(Color color)
    {
        static double Linear(byte channel)
        {
            var value = channel / 255.0;
            return value <= 0.03928 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);
    }

    private ThemeDefinition? TryLoad(string key)
    {
        var path = Path.Combine(_folder, $"{key}.toml");
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            return ThemeDefinitionParser.Parse(key, File.ReadAllText(path));
        }
        catch
        {
            return null;
        }
    }

    private static void SetBrush(Application app, string resourceKey, string hex)
    {
        try
        {
            app.Resources[resourceKey] = new SolidColorBrush(Color.Parse(hex));
        }
        catch
        {
            // Invalid hex in a hand-edited theme file - leave whatever was there before
            // rather than crashing the theme switch over one bad color.
        }
    }
}
