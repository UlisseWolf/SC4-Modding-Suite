using csDBPF;
using SC4ModdingSuite.Models;

namespace SC4ModdingSuite.Tests;

/// <summary>Exporting to a folder replaces files only when told to.</summary>
public sealed class ExportToFolderTests
{
    private static readonly TGI First = TgiFactory.Exact(EntryTypeIds.Lua, 1, 1);
    private static readonly TGI Second = TgiFactory.Exact(EntryTypeIds.Lua, 1, 2);

    private static List<DBPFEntry> TwoEntries() =>
        TestPackages.NewPackage((First, TestPackages.Data(1), false), (Second, TestPackages.Data(2), true)).Entries.ToList();

    [Theory]
    [InlineData("CA63E2A3-00000001-00000002.bin")]
    [InlineData("CA63E2A3-00000001-00000002.TGI")]
    public void Existing_files_stop_the_export_before_anything_is_written(string name)
    {
        using var folder = new TempFolder();
        File.WriteAllText(folder.File(name), "mine");

        Assert.Equal(new[] { folder.File(name) }, EntryExporter.ExistingFiles(TwoEntries(), folder.Path));
        Assert.Throws<IOException>(() => EntryExporter.ExportAll(TwoEntries(), folder.Path, overwrite: false));
        Assert.Equal("mine", File.ReadAllText(Assert.Single(Directory.GetFiles(folder.Path))));

        Assert.Equal((2, 0), EntryExporter.ExportAll(TwoEntries(), folder.Path, overwrite: true));
        Assert.Equal(4, Directory.GetFiles(folder.Path).Length);
        Assert.Equal(TestPackages.Data(2), File.ReadAllBytes(folder.File("CA63E2A3-00000001-00000002.bin")));
    }

    [Fact]
    public void Readable_export_asks_too()
    {
        using var folder = new TempFolder();
        Assert.Equal((2, 0), EntryExporter.ExportAllReadable(TwoEntries(), folder.Path, _ => "one", overwrite: false));
        Assert.Equal(2, EntryExporter.ExistingReadableFiles(TwoEntries(), folder.Path).Count);
        Assert.Empty(EntryExporter.ExistingFiles(TwoEntries(), folder.Path));
        Assert.Throws<IOException>(() => EntryExporter.ExportAllReadable(TwoEntries(), folder.Path, _ => "two", overwrite: false));
        foreach (var file in Directory.GetFiles(folder.Path))
        {
            Assert.Equal("one", File.ReadAllText(file));
        }
    }

    [Fact]
    public void Two_entries_with_the_same_tgi_do_not_replace_each_other()
    {
        using var folder = new TempFolder();
        var entries = TwoEntries().Take(1).Concat(TestPackages.NewPackage((First, TestPackages.Data(3), false)).Entries).ToList();
        Assert.Equal((1, 1), EntryExporter.ExportAll(entries, folder.Path, overwrite: false));
        Assert.Equal(TestPackages.Data(1), File.ReadAllBytes(folder.File("CA63E2A3-00000001-00000001.bin")));
    }
}
