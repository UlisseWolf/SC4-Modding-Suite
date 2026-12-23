using csDBPF;
using SC4ModdingSuite.Models;

namespace SC4ModdingSuite.Tests;

/// <summary>Opening and saving a package changes nothing in it.</summary>
public sealed class PackageRoundTripTests
{
    /// <summary>Entries with a zero in every position, compressed or not, among ordinary ones.</summary>
    private static readonly (TGI Tgi, byte[] Data, bool Compress)[] Mixed =
    {
        (TgiFactory.Exact(EntryTypeIds.Exemplar, 7, 8), TestExemplars.Text(), true),
        (TgiFactory.Exact(EntryTypeIds.LtextWavXaLev, 0, 5), TestPackages.Data(1), false),
        (TgiFactory.Exact(EntryTypeIds.LtextWavXaLev, 1, 5), TestPackages.Data(2), true),
        (TgiFactory.Exact(EntryTypeIds.Exemplar, 7, 0), TestExemplars.Text(), true),
        (TgiFactory.Exact(EntryTypeIds.Ui, 0, 5), TestPackages.Data(3), true),
        (TgiFactory.Exact(EntryTypeIds.Ui, 1, 5), TestPackages.Data(4), false),
        (TgiFactory.Exact(EntryTypeIds.Lua, 0, 0), TestPackages.Data(5), false),
        (TgiFactory.Exact(RadioStationPack.TypeSongList, RadioStationPack.Group, 0), TestPackages.Data(6), false),
    };

    [Fact]
    public void Every_tgi_and_every_byte_survives()
    {
        using var folder = new TempFolder();
        var path = folder.File("a.dat");
        TestPackages.NewPackage(Mixed).SaveAs(path);

        for (var time = 0; time < 2; time++)
        {
            var service = TestPackages.Open(path);
            TestPackages.AssertHolds(service.CurrentFile!, Mixed.Select(e => (e.Tgi, e.Data)).ToArray());
            Assert.Equal(Mixed.Select(e => e.Compress), TestPackages.Entries(service.CurrentFile!).Select(e => e.IsCompressed));
            service.SaveAs(path);
        }
    }

    [Fact]
    public void The_order_of_the_entries_is_kept()
    {
        using var folder = new TempFolder();
        var path = folder.File("a.dat");
        TestPackages.NewPackage(Mixed).SaveAs(path);
        var read = TestPackages.Entries(DbpfFileReader.Open(path));
        Assert.True(read.Zip(Mixed).All(pair => pair.First.TGI.IsExactly(pair.Second.Tgi)));
    }

    [Fact]
    public void An_empty_package_can_be_opened()
    {
        using var folder = new TempFolder();
        var path = folder.File("a.dat");
        TestPackages.NewPackage().SaveAs(path);
        Assert.Empty(DbpfFileReader.Open(path).ListOfEntries);
    }

    [Fact]
    public void The_file_can_be_open_in_another_program()
    {
        using var folder = new TempFolder();
        var path = folder.File("a.dat");
        TestPackages.NewPackage(Mixed).SaveAs(path);
        using var other = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        Assert.Equal(Mixed.Length, TestPackages.Entries(DbpfFileReader.Open(path)).Count);
    }
}
