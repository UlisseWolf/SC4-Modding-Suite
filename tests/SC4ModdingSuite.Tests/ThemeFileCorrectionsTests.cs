using System.Text;
using SC4ModdingSuite.Models;

namespace SC4ModdingSuite.Tests;

/// <summary>
/// Theme files are copied to the user's folder once and never overwritten, so a corrected
/// colour has to be put in the copies people already have, without touching what they changed.
/// </summary>
public sealed class ThemeFileCorrectionsTests
{
    // The user's note is saved as ANSI, as an old text editor does: E9 is not valid UTF-8.
    private const string OldWindows95 =
        "# ma couleur pr\u00E9f\u00E9r\u00E9e\r\nname = \"Windows 95\"\r\nstatus_foreground = \"#006600\" # green\r\ndanger_foreground = \"#AA0000\"";

    private static string Write(TempFolder folder, string text)
    {
        var path = folder.File("windows95.toml");
        File.WriteAllBytes(path, Encoding.Latin1.GetBytes(text));
        return path;
    }

    private static string AfterCorrecting(TempFolder folder, string path)
    {
        ThemeFileCorrections.Apply(folder.Path);
        return Encoding.Latin1.GetString(File.ReadAllBytes(path));
    }

    [Fact]
    public void Old_colours_nobody_changed_are_corrected_and_every_other_byte_is_kept()
    {
        using var folder = new TempFolder();
        var path = Write(folder, OldWindows95);

        Assert.Equal(OldWindows95.Replace("#006600", "#005000").Replace("#AA0000", "#900000"), AfterCorrecting(folder, path));
        Assert.Empty(Directory.GetFiles(folder.Path, "*.tmp"));
    }

    [Fact]
    public void Colours_changed_by_the_user_are_kept()
    {
        using var folder = new TempFolder();
        var path = Write(folder, OldWindows95.Replace("#006600", "#123456"));

        Assert.Equal(OldWindows95.Replace("#006600", "#123456").Replace("#AA0000", "#900000"), AfterCorrecting(folder, path));
    }

    [Fact]
    public void An_old_colour_chosen_again_after_the_correction_is_kept()
    {
        using var folder = new TempFolder();
        var path = Write(folder, OldWindows95);
        ThemeFileCorrections.Apply(folder.Path);
        Write(folder, OldWindows95);

        Assert.Equal(OldWindows95, AfterCorrecting(folder, path));
    }

    [Fact]
    public void A_file_with_nothing_to_correct_is_not_written()
    {
        using var folder = new TempFolder();
        var path = Write(folder, "status_foreground = \"#123456\"");
        var longAgo = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(path, longAgo);

        ThemeFileCorrections.Apply(folder.Path);

        Assert.Equal(longAgo, File.GetLastWriteTimeUtc(path));
    }

    /// <summary>This runs before the first window: an exception here means the application does not start.</summary>
    [Fact]
    public void A_file_that_can_not_be_read_stops_nothing_and_is_tried_again_at_the_next_start()
    {
        using var folder = new TempFolder();
        var path = Write(folder, OldWindows95);
        var other = folder.File("corporatewave.toml");
        File.WriteAllText(other, "selection_background = \"#4F8C82\"");
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            ThemeFileCorrections.Apply(folder.Path);
            Assert.Contains("#437A71", File.ReadAllText(other));
        }

        Assert.Contains("#005000", AfterCorrecting(folder, path));
    }

    [Fact]
    public void A_read_only_file_is_left_alone()
    {
        using var folder = new TempFolder();
        var path = Write(folder, OldWindows95);
        File.SetAttributes(path, FileAttributes.ReadOnly);
        try
        {
            Assert.Equal(OldWindows95, AfterCorrecting(folder, path));
        }
        finally
        {
            File.SetAttributes(path, FileAttributes.Normal);
        }
    }
}
