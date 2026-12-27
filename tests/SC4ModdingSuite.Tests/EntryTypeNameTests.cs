using csDBPF;
using SC4ModdingSuite.Models;
using SC4ModdingSuite.ViewModels;

namespace SC4ModdingSuite.Tests;

/// <summary>
/// The type name shown for an entry. csDBPF answers "BLANK / BLANKTGI" for many types this
/// app knows, such as the TRK that comes with every WAV: the name must then come from
/// <see cref="KnownFormats"/>.
/// </summary>
public sealed class EntryTypeNameTests
{
    [Theory]
    [InlineData(EntryTypeIds.Track, "TRK - Track Definition")]
    [InlineData(EntryTypeIds.TrackSecondary, "TRK - Track Definition (secondary)")]
    [InlineData(EntryTypeIds.TrackLogic, "TLO - Track Logic Object")]
    [InlineData(EntryTypeIds.Hitlist, "HLS - Hitlist Playlist")]
    [InlineData(EntryTypeIds.Lua, "LUA - Lua Script")]
    [InlineData(EntryTypeIds.NetworkRules, "RUL - Network Rules")]
    // A UI layout outside the only group csDBPF knows.
    [InlineData(EntryTypeIds.Ui, "UI")]
    // Types csDBPF does name keep its name, and a type nobody knows stays blank.
    [InlineData(EntryTypeIds.S3D, "S3D / S3D")]
    [InlineData(EntryTypeIds.Sc4Path, "PATH / SC4PATH")]
    [InlineData(0x12345678u, "BLANK / BLANKTGI")]
    // Radio packs keep their own shorter names.
    [InlineData(RadioStationPack.TypeSong, "SC4Radio Song (MP3)")]
    public void The_entry_list_names_every_known_type(uint type, string expected)
    {
        var entry = EntryOfType(type);

        Assert.Equal(expected, new EntryItemViewModel(entry).EntryType);
    }

    [Fact]
    public void The_other_views_name_a_trk_too()
    {
        var entry = EntryOfType(EntryTypeIds.TrackSecondary);
        var row = new DatCompareRowViewModel { EntryA = entry, EntryB = entry };

        Assert.Equal("TRK - Track Definition (secondary)", row.LeftType);
        Assert.Equal("TRK - Track Definition (secondary)", row.RightType);
        Assert.DoesNotContain("BLANK", EntryDescriber.Describe(entry, null));
    }

    private static DBPFEntry EntryOfType(uint type)
    {
        using var folder = new TempFolder();
        var path = folder.File("a.dat");
        var tgi = TgiFactory.Exact(type, 0xCA4D1943, 0x83D1D6CF);
        TestPackages.NewPackage((tgi, TestPackages.Data(1), false)).SaveAs(path);
        return TestPackages.Entry(DbpfFileReader.Open(path), tgi);
    }
}
