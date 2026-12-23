using System.Text.Json.Nodes;
using csDBPF;
using SC4ModdingSuite.Mcp.Tools;
using SC4ModdingSuite.Models;

namespace SC4ModdingSuite.Tests;

/// <summary>No save route may replace SC4's own data files.</summary>
public sealed class ProtectedFilesTests : IDisposable
{
    private static readonly byte[] Original = { 1, 2, 3, 4 };
    private static readonly TGI Tgi = new(0x12345678, 0x0A0B0C0D, 0x01020304);

    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Theory]
    [InlineData("SimCity_1.dat")]
    [InlineData("SimCity_5.dat")]
    [InlineData("simcity_3.DAT")]
    [InlineData("SimCityLocale.dat")]
    public void Save_as_does_not_replace_them(string name)
    {
        var path = Existing(name);
        Assert.Throws<InvalidOperationException>(() => Package().SaveAs(path));
        AssertUntouched(path);
    }

    [Fact]
    public void Rhd_to_lhd_export_does_not_replace_them()
    {
        var path = Existing("SimCity_1.dat");
        Assert.Throws<InvalidOperationException>(() => Package().ExportRhdToLhd(path));
        AssertUntouched(path);
    }

    [Fact]
    public void Radio_pack_writer_does_not_replace_them()
    {
        var path = Existing("SimCity_1.dat");
        Assert.Throws<InvalidOperationException>(() => RadioStationPack.WritePack(path, new List<(uint, uint, byte[])>()));
        AssertUntouched(path);
    }

    [Theory]
    [InlineData("write_raw_entries", """{"tgi":"12345678-0A0B0C0D-01020304","base64Bytes":"AQID"}""")]
    [InlineData("write_ltext", """{"tgi":"2026960B-0A0B0C0D-01020304","text":"x"}""")]
    [InlineData("write_exemplars", """{"tgi":"6534284A-0A0B0C0D-01020304","properties":[]}""")]
    public void Mcp_write_tools_report_an_error(string tool, string entry)
    {
        var path = Existing("SimCity_1.dat");
        var arguments = new JsonObject
        {
            ["outputPath"] = path,
            ["overwrite"] = true,
            ["compressed"] = false,
            ["entries"] = new JsonArray(JsonNode.Parse(entry)),
        };

        var result = ToolRegistry.BuildDefault().HandleToolsCall(new JsonObject { ["name"] = tool, ["arguments"] = arguments });

        AssertUntouched(path);
        Assert.Contains("protected", result.ToJsonString());
    }

    [Fact]
    public void A_new_file_may_have_a_protected_name()
    {
        var path = _folder.File("SimCity_1.dat");
        Package().SaveAs(path);
        Assert.True(File.Exists(path));
    }

    [Fact]
    public void An_ordinary_file_can_be_replaced()
    {
        var path = Existing("mod.dat");
        Package().SaveAs(path);
        TestPackages.AssertHolds(DbpfFileReader.Open(path), (Tgi, new byte[] { 9, 8, 7 }));
    }

    private static DbpfService Package() => TestPackages.NewPackage((Tgi, new byte[] { 9, 8, 7 }, false));

    private string Existing(string name)
    {
        var path = _folder.File(name);
        File.WriteAllBytes(path, Original);
        return path;
    }

    private static void AssertUntouched(string path)
    {
        Assert.Equal(Original, File.ReadAllBytes(path));
        Assert.False(File.Exists(path + ".tmp"));
    }
}
