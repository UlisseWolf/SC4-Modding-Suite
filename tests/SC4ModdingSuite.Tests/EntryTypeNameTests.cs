using System.Text;
using System.Text.Json.Nodes;
using csDBPF;
using SC4ModdingSuite.Mcp.Tools;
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

    private const uint WavGroup = 0xAA4D1933;

    /// <summary>A Group csDBPF doesn't know as audio: BSC Essentials v2026a has 3 WAV here.</summary>
    private const uint OtherWavGroup = 0x0A4D1926;

    private const string Wav = "RIFF\u0004\0\0\0WAVE";
    private const string Lev = "H\r\n#\tA\r\n\t1\r\n";

    /// <summary>csDBPF names the Type that WAV, LTEXT, LEV and XA share by the Group alone.</summary>
    [Theory]
    [InlineData(OtherWavGroup, Wav, "WAV", "WAV")]
    [InlineData(OtherWavGroup, Lev, "LEV", "LEV")]
    [InlineData(WavGroup, "TAX", "LTEXT", "LTEXT")]
    // Where csDBPF is right, the list keeps showing its name.
    [InlineData(WavGroup, Wav, "WAV / WAV", "WAV")]
    [InlineData(OtherWavGroup, "TAX", "LTEXT / LTEXT", "LTEXT")]
    // XA audio is not decoded, so nothing is claimed about it.
    [InlineData(OtherWavGroup, "XAJ\0\u0004\0\0\0abcd", "LTEXT / LTEXT", "LTEXT")]
    public void An_entry_of_the_shared_type_is_named_after_its_data(uint group, string content, string inTheList, string elsewhere)
    {
        var entry = SavedEntry(TgiFactory.Exact(EntryTypeIds.LtextWavXaLev, group, 8), Encoding.Latin1.GetBytes(content));

        Assert.Equal(inTheList, new EntryItemViewModel(entry).EntryType);
        Assert.Equal(elsewhere, new DatCompareRowViewModel { EntryA = entry }.LeftType);
        Assert.Equal(elsewhere, new DatCompareRowViewModel { EntryB = entry }.RightType);
        Assert.Contains($"Entry type: {elsewhere}{Environment.NewLine}Entry detail: {elsewhere}{Environment.NewLine}", EntryDescriber.Describe(entry, null));
    }

    [Fact]
    public void A_damaged_entry_of_the_shared_type_can_still_be_listed()
    {
        var entry = SavedEntry(TgiFactory.Exact(EntryTypeIds.LtextWavXaLev, OtherWavGroup, 8), SharedTypeTests.Corrupt());

        Assert.Equal("LTEXT / LTEXT", new EntryItemViewModel(entry).EntryType);
    }

    [Fact]
    public void The_mcp_tools_name_a_wav_after_its_data_too()
    {
        using var folder = new TempFolder();
        var path = folder.File("a.dat");
        var tgi = TgiFactory.Exact(EntryTypeIds.LtextWavXaLev, OtherWavGroup, 8);
        TestPackages.NewPackage((tgi, Encoding.Latin1.GetBytes(Wav), false)).SaveAs(path);

        Assert.Contains("\"classifiedType\": \"WAV\"", CallTool("list_entries", path));
        Assert.Contains("\"WAV\": 1", CallTool("summarize_package", path));
    }

    private static string CallTool(string tool, string path)
    {
        var arguments = new JsonObject { ["path"] = path };
        var result = ToolRegistry.BuildDefault().HandleToolsCall(new JsonObject { ["name"] = tool, ["arguments"] = arguments });
        return result["content"]![0]!["text"]!.GetValue<string>();
    }

    private static DBPFEntry EntryOfType(uint type) =>
        SavedEntry(TgiFactory.Exact(type, 0xCA4D1943, 0x83D1D6CF), TestPackages.Data(1));

    private static DBPFEntry SavedEntry(TGI tgi, byte[] data)
    {
        using var folder = new TempFolder();
        var path = folder.File("a.dat");
        TestPackages.NewPackage((tgi, data, false)).SaveAs(path);
        return TestPackages.Entry(DbpfFileReader.Open(path), tgi);
    }
}
