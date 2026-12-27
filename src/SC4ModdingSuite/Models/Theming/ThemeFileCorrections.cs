using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace SC4ModdingSuite.Models;

/// <summary>
/// Puts corrected colours in the copies of the built-in themes that people already have.
/// <see cref="EmbeddedResourceSeeder"/> only adds missing keys to those files, so without this
/// a colour that could not be read would stay for everyone who had started the app before.
///
/// <para>
/// Only a colour that is still the old built-in one is replaced; every other byte of the file
/// stays as it is. It is done once per folder, which <see cref="DoneFile"/> remembers, so whoever
/// puts an old colour back keeps it.
/// </para>
/// </summary>
public static class ThemeFileCorrections
{
    /// <summary>An empty file in the themes folder. For later corrections, use another number.</summary>
    private const string DoneFile = ".corrected-1";

    private static readonly (string Theme, string Key, string Old, string New)[] Corrections =
    {
        ("bloomberg", "listboxitem_selected_background", "#332000", "#5C3A00"),
        ("colorblind-deuteranopia", "status_foreground", "#0072B2", "#56B4E9"),
        ("colorblind-tritanopia", "status_foreground", "#009E73", "#00A87A"),
        ("corporatewave", "selection_background", "#4F8C82", "#437A71"),
        ("corporatewave", "status_foreground", "#1F6E63", "#1A5C53"),
        ("windows95", "status_foreground", "#006600", "#005000"),
        ("windows95", "danger_foreground", "#AA0000", "#900000"),
    };

    /// <summary>
    /// Never throws for a file it can't read or write: it runs before the first window, and a
    /// theme with an old colour is better than no application. Such a file is tried again at the
    /// next start.
    /// </summary>
    public static void Apply(string themesFolder)
    {
        var donePath = Path.Combine(themesFolder, DoneFile);
        if (File.Exists(donePath))
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(themesFolder);
            var allDone = true;
            foreach (var theme in Corrections.GroupBy(c => c.Theme))
            {
                allDone &= TryCorrect(Path.Combine(themesFolder, theme.Key + ".toml"), theme);
            }

            if (allDone)
            {
                File.WriteAllBytes(donePath, Array.Empty<byte>());
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The folder itself can't be written: ThemeService reads the files as they are.
        }
    }

    /// <returns>False if the file has to be tried again.</returns>
    private static bool TryCorrect(string path, IGrouping<string, (string Theme, string Key, string Old, string New)> corrections)
    {
        // A read-only file was protected by someone on purpose.
        if (!File.Exists(path) || File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly))
        {
            return true;
        }

        var temporary = path + ".tmp";
        try
        {
            // Latin-1 gives every byte back as it was, whatever encoding the file was saved in.
            var text = Encoding.Latin1.GetString(File.ReadAllBytes(path));
            var corrected = corrections.Aggregate(text, (current, c) => Regex.Replace(
                current, $"(?m)^(\\s*{c.Key}\\s*=\\s*\"){c.Old}(?=\")", "${1}" + c.New, RegexOptions.IgnoreCase));
            if (corrected != text)
            {
                File.WriteAllBytes(temporary, Encoding.Latin1.GetBytes(corrected));
                File.Move(temporary, path, overwrite: true);
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            File.Delete(temporary);
            return false;
        }
    }
}
