using SC4ModdingSuite.Models;
using SC4ModdingSuite.ViewModels;

namespace SC4ModdingSuite.Tests;

/// <summary>csDBPF's GetSize() answers 0 for every uncompressed entry read from a file.</summary>
public sealed class StoredEntrySizeTests
{
    [Theory]
    [InlineData(EntryTypeIds.TrackSecondary, false)]
    [InlineData(EntryTypeIds.TrackSecondary, true)]
    [InlineData(EntryTypeIds.LtextWavXaLev, false)]
    [InlineData(EntryTypeIds.S3D, true)]
    public void Every_view_shows_the_size_the_entry_has_in_the_file(uint type, bool compress)
    {
        var data = TestPackages.Data(1);
        var stored = compress ? csDBPF.QFS.Compress(data)!.Length : data.Length;
        var tgi = TgiFactory.Exact(type, 0xAA4D1933, 8);
        using var folder = new TempFolder();
        var path = folder.File("a.dat");
        TestPackages.NewPackage((tgi, data, compress)).SaveAs(path);
        var entry = TestPackages.Entry(DbpfFileReader.Open(path), tgi);

        Assert.Equal(compress, entry.IsCompressed);
        Assert.Equal((long)stored, new EntryItemViewModel(entry).SizeBytes);
        Assert.Contains($"Size: {stored} bytes", EntryDescriber.Describe(entry, null));
        var compared = new DatCompareRowViewModel { EntryA = entry, EntryB = entry };
        Assert.Equal($"{stored} B", compared.LeftSize);
        Assert.Equal($"{stored} B", compared.RightSize);
        Assert.StartsWith($"{stored} B (", new DirectoryRowViewModel { Tgi = tgi, ActualEntry = entry }.ActualSizeText);
    }
}
