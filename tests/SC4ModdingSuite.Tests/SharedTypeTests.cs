using System.Text;
using csDBPF;
using SC4ModdingSuite.Models;

namespace SC4ModdingSuite.Tests;

/// <summary>
/// LTEXT, WAV, LEV and XA share a Type ID, and csDBPF gives them all the class
/// <see cref="DBPFEntryLTEXT"/> when it opens a file.
/// </summary>
public sealed class SharedTypeTests
{
    private static readonly TGI Tgi = TgiFactory.Exact(EntryTypeIds.LtextWavXaLev, 7, 8);

    /// <summary>Marked as compressed, but cut off: decompressing it fails.</summary>
    public static byte[] Corrupt() => csDBPF.QFS.Compress(TestPackages.Data(1))![..20];

    [Fact]
    public void An_entry_that_can_not_be_decompressed_is_not_an_ltext_and_does_not_throw()
    {
        using var folder = new TempFolder();
        var path = folder.File("a.dat");
        TestPackages.NewPackage((Tgi, Corrupt(), false)).SaveAs(path);
        var entry = TestPackages.Entry(DbpfFileReader.Open(path), Tgi);

        Assert.ThrowsAny<Exception>(() => RawEntryBytes.GetDecompressed(entry));
        Assert.False(EntryTypeClassifier.IsLtext(entry));
        Assert.Equal(".bin", EntryExporter.ExtensionFor(entry));
    }

    [Theory]
    [InlineData("\u0002\0\0\u0010H\0i\0", "Hi", ".txt")]
    [InlineData("\0\0\0\u0010", "", ".txt")]
    [InlineData("H\r\n#\tA\r\n\t1\r\n", null, ".lev")]
    [InlineData("RIFF\u0004\0\0\0WAVE", null, ".wav")]
    [InlineData("XAJ\0\u0004\0\0\0abcd", null, ".bin")]
    [InlineData("", null, ".bin")]
    // Texts without the character count and the 0x1000 marker, as many plugins have them.
    [InlineData("TAX", "TAX", ".txt")]
    [InlineData("20", "20", ".txt")]
    [InlineData("5", "5", ".txt")]
    [InlineData("10\r\n", "10\r\n", ".txt")]
    [InlineData("#city#", "#city#", ".txt")]
    [InlineData("Total:\r\n#m@100#", "Total:\r\n#m@100#", ".txt")]
    [InlineData("version 2 of #city#", "version 2 of #city#", ".txt")]
    [InlineData("\u00EF\u00BB\u00BFSaab340", "Saab340", ".txt")]
    [InlineData("Caf\u00C3\u00A9", "Caf\u00E9", ".txt")]
    // The two LEV layouts of Sound.dat: one of its 71 tables uses spaces instead of tabs.
    [InlineData("version 7\r\n#\tvol\tpri\r\n\t830\t0\r\n", null, ".lev")]
    [InlineData("version 7\r\n#       vol     pri\r\n        937     0\r\n", null, ".lev")]
    [InlineData("#\tvol\r\n\t830\r\n", null, ".lev")]
    [InlineData("version 2:\r\n#city#", "version 2:\r\n#city#", ".txt")]
    // A table, but not one the LEV editor can read: not a text either.
    [InlineData("H\r\n#\tCaf\u00C3\u00A9\r\n\t1\r\n", null, ".bin")]
    // Not understood, so never shown as a text: Maxis' 32-bit length, and bytes that aren't UTF-8.
    [InlineData("\u0005\0\0\0Don't", null, ".bin")]
    [InlineData("Caf\u00E9", null, ".bin")]
    public void Entries_from_disk_are_told_apart_by_their_bytes(string content, string? text, string extension)
    {
        using var folder = new TempFolder();
        var path = folder.File("a.dat");
        var data = Encoding.Latin1.GetBytes(content);
        TestPackages.NewPackage((Tgi, data, false)).SaveAs(path);
        var entry = TestPackages.Entry(DbpfFileReader.Open(path), Tgi);

        Assert.True(entry is DBPFEntryLTEXT);
        Assert.Equal(text, EntryTypeClassifier.ReadLtext(entry));
        Assert.Equal(extension, EntryExporter.ExtensionFor(entry));

        var exported = folder.File("exported");
        EntryExporter.ExportEntryTo(entry, exported);
        Assert.Equal(text is null ? data : Encoding.UTF8.GetBytes(text), File.ReadAllBytes(exported));
    }

    /// <summary>csDBPF's own Decode() throws for a text under 4 bytes.</summary>
    [Theory]
    [InlineData("5")]
    [InlineData("TAX")]
    [InlineData("#city#")]
    public void A_text_without_a_header_is_described(string text)
    {
        var service = TestPackages.NewPackage((Tgi, Encoding.ASCII.GetBytes(text), false));
        using var folder = new TempFolder();
        var path = folder.File("a.dat");
        service.SaveAs(path);

        var description = EntryDescriber.Describe(TestPackages.Entry(DbpfFileReader.Open(path), Tgi), null);
        Assert.Contains("--- LTEXT ---", description);
        Assert.Contains(text, description);
    }

    [Fact]
    public void A_text_in_the_wav_group_that_was_not_edited_keeps_its_bytes()
    {
        var tgi = TgiFactory.Exact(EntryTypeIds.LtextWavXaLev, 0xAA4D1933, 8);
        var data = Encoding.ASCII.GetBytes("Hello");
        using var folder = new TempFolder();
        var path = folder.File("a.dat");
        TestPackages.NewPackage((tgi, data, false)).SaveAs(path);

        var service = TestPackages.Open(path);
        service.UpsertLtextEntry(tgi, "Hello");
        service.Save();
        TestPackages.AssertHolds(DbpfFileReader.Open(path), (tgi, data));
    }

    [Fact]
    public void Writing_the_text_an_entry_already_has_leaves_its_bytes_alone()
    {
        var data = Encoding.ASCII.GetBytes("TAX");
        using var folder = new TempFolder();
        var path = folder.File("a.dat");
        TestPackages.NewPackage((Tgi, data, false)).SaveAs(path);

        var service = TestPackages.Open(path);
        service.UpsertLtextEntry(Tgi, "TAX");
        Assert.Empty(service.RecordedEntries);
        service.Save();
        TestPackages.AssertHolds(DbpfFileReader.Open(path), (Tgi, data));

        service.UpsertLtextEntry(Tgi, "IR");
        Assert.Single(service.RecordedEntries);
        service.Save();
        TestPackages.AssertHolds(DbpfFileReader.Open(path), (Tgi, new byte[] { 2, 0, 0, 0x10, (byte)'I', 0, (byte)'R', 0 }));
    }
}
