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

    [Theory]
    [InlineData("\u0002\0\0\u0010H\0i\0", "Hi", ".txt")]
    [InlineData("\0\0\0\u0010", "", ".txt")]
    [InlineData("H\r\n#\tA\r\n\t1\r\n", null, ".lev")]
    [InlineData("RIFF\u0004\0\0\0WAVE", null, ".wav")]
    [InlineData("XAJ\0\u0004\0\0\0abcd", null, ".bin")]
    [InlineData("", null, ".bin")]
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
}
