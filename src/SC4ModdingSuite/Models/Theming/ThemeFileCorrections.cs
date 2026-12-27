using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace SC4ModdingSuite.Models;

/// <summary>
/// Puts corrected colours in the copies of the built-in themes that people already have.
/// <see cref="EmbeddedResourceSeeder"/> only adds missing keys to those files, so without this
/// a colour that could not be read would stay for everyone who had started the app before.
///
/// <para>
/// Only a colour that is still the old built-in one is replaced; the rest of the file stays as
/// it is, comments included. It happens once: files that have <see cref="AddedKey"/> were
/// already corrected, and whoever puts an old colour back keeps it.
/// </para>
/// </summary>
public static class ThemeFileCorrections
{
    /// <summary>
    /// The key added to every built-in theme together with these corrections. For later
    /// corrections, add another key to the themes and compare with that one.
    /// </summary>
    private const string AddedKey = "listboxitem_selected_foreground";

    private static readonly (string Theme, string Key, string Old, string New)[] Corrections =
    {
        ("bloomberg", "listboxitem_selected_background", "#332000", "#5C3A00"),
        ("colorblind-deuteranopia", "status_foreground", "#0072B2", "#56B4E9"),
        ("corporatewave", "selection_background", "#4F8C82", "#437A71"),
        ("windows95", "status_foreground", "#006600", "#005000"),
        ("windows95", "danger_foreground", "#AA0000", "#900000"),
    };

    /// <summary>Call it before the missing keys are added, or no file will look old.</summary>
    public static void Apply(string themesFolder)
    {
        var corrected = new Dictionary<string, string>();
        foreach (var (theme, key, old, replacement) in Corrections)
        {
            var path = Path.Combine(themesFolder, theme + ".toml");
            if (!corrected.TryGetValue(path, out var text))
            {
                if (!File.Exists(path))
                {
                    continue;
                }

                text = File.ReadAllText(path);
                if (TomlParser.Parse(text).ContainsKey(AddedKey))
                {
                    continue;
                }
            }

            corrected[path] = Regex.Replace(
                text, $"(?m)^(\\s*{key}\\s*=\\s*\"){old}(?=\")", "${1}" + replacement, RegexOptions.IgnoreCase);
        }

        foreach (var (path, text) in corrected)
        {
            File.WriteAllText(path, text);
        }
    }
}
