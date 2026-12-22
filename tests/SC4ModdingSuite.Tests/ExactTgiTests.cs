using System.Text.Json.Nodes;
using csDBPF;
using SC4ModdingSuite.Mcp.Tools;
using SC4ModdingSuite.Models;

namespace SC4ModdingSuite.Tests;

/// <summary>
/// Zero is a real value in a TGI (every UI entry has Type 0). csDBPF turns a zero Group or
/// Instance into a random one, and reads a zero as "any value" when it looks an entry up.
/// </summary>
public sealed class ExactTgiTests
{
    private const uint Group = 0x0A0B0C0D;
    private const uint Instance = 0x01020304;

    private static readonly TGI Ui = TgiFactory.Exact(EntryTypeIds.Ui, Group, Instance);
    private static readonly TGI Image = TgiFactory.Exact(EntryTypeIds.Image, Group, Instance);

    [Theory]
    [InlineData(0u, 5u, 6u)]
    [InlineData(1u, 0u, 6u)]
    [InlineData(1u, 5u, 0u)]
    [InlineData(0u, 0u, 0u)]
    [InlineData(1u, 2u, 3u)]
    public void Every_value_is_kept(uint type, uint group, uint instance)
    {
        var tgi = TgiFactory.Exact(type, group, instance);
        Assert.Equal((type, group, instance), (tgi.TypeID, tgi.GroupID, tgi.InstanceID));
    }

    [Fact]
    public void Saving_a_ui_entry_leaves_the_image_with_the_same_group_and_instance()
    {
        var service = TwoEntries();
        service.ReplaceEntryBytes(TestPackages.Entry(service.CurrentFile!, Ui), TestPackages.Data(3));
        TestPackages.AssertHolds(service.CurrentFile!, (Image, TestPackages.Data(1)), (Ui, TestPackages.Data(3)));
    }

    [Fact]
    public void Removing_a_ui_entry_leaves_the_image_with_the_same_group_and_instance()
    {
        var service = TwoEntries();
        service.RemoveEntry(TestPackages.Entry(service.CurrentFile!, Ui));
        TestPackages.AssertHolds(service.CurrentFile!, (Image, TestPackages.Data(1)));
    }

    [Fact]
    public void Adding_a_ui_entry_does_not_replace_the_image()
    {
        var service = TestPackages.NewPackage((Image, TestPackages.Data(1), false));
        service.AddNewEntry(Ui, TestPackages.Data(2), compress: false);
        TestPackages.AssertHolds(service.CurrentFile!, (Image, TestPackages.Data(1)), (Ui, TestPackages.Data(2)));
    }

    [Fact]
    public void Changing_the_group_to_zero_keeps_zero()
    {
        var service = TwoEntries();
        var changed = service.ChangeEntryTgi(TestPackages.Entry(service.CurrentFile!, Image), EntryTypeIds.Image, 0, Instance, false, false);
        Assert.Equal(0u, changed.TGI.GroupID);
        TestPackages.AssertHolds(service.CurrentFile!, (changed.TGI, TestPackages.Data(1)), (Ui, TestPackages.Data(2)));
    }

    [Fact]
    public void Replacing_an_entry_keeps_its_place()
    {
        var third = new TGI(EntryTypeIds.Lua, 7, 8);
        var service = TestPackages.NewPackage((Image, TestPackages.Data(1), false), (Ui, TestPackages.Data(2), false), (third, TestPackages.Data(3), false));
        service.ReplaceEntryBytes(TestPackages.Entry(service.CurrentFile!, Image), TestPackages.Data(4));
        Assert.True(service.CurrentFile!.ListOfEntries[0].TGI.IsExactly(Image));
        Assert.Equal(3, service.CurrentFile.ListOfTGIs.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void New_plain_bytes_give_an_uncompressed_entry(bool wasCompressed)
    {
        var service = TestPackages.NewPackage((Ui, TestPackages.Data(1), wasCompressed));
        var replaced = service.ReplaceEntryBytes(service.CurrentFile!.ListOfEntries[0], TestPackages.Data(2));
        Assert.False(replaced.IsCompressed);
    }

    [Fact]
    public void Mcp_writes_and_finds_a_zero_group()
    {
        using var folder = new TempFolder();
        var path = folder.File("a.dat");
        var tools = ToolRegistry.BuildDefault();
        var arguments = new JsonObject
        {
            ["outputPath"] = path,
            ["compressed"] = false,
            ["entries"] = new JsonArray(JsonNode.Parse("""{"tgi":"2026960B-00000000-01020304","text":"hello"}""")),
        };
        tools.HandleToolsCall(new JsonObject { ["name"] = "write_ltext", ["arguments"] = arguments });

        var read = new JsonObject { ["path"] = path, ["tgi"] = "2026960B-00000000-01020304" };
        var result = tools.HandleToolsCall(new JsonObject { ["name"] = "read_ltext", ["arguments"] = read });
        Assert.Contains("hello", result.ToJsonString());
    }

    private static DbpfService TwoEntries() =>
        TestPackages.NewPackage((Image, TestPackages.Data(1), false), (Ui, TestPackages.Data(2), false));

    [Fact]
    public void A_dialog_can_change_the_same_entries_twice()
    {
        var first = TgiFactory.Exact(EntryTypeIds.S3D, 1, 1);
        var second = TgiFactory.Exact(EntryTypeIds.S3D, 1, 2);
        var service = TestPackages.NewPackage((first, TestPackages.Data(1), false), (second, TestPackages.Data(2), false));
        var edit = new RepeatableEntryEdit(service, service.Entries);

        edit.ReplaceBytes(0, TestPackages.Data(3));
        edit.ReplaceBytes(0, TestPackages.Data(4));
        TestPackages.AssertHolds(service.CurrentFile!, (first, TestPackages.Data(4)), (second, TestPackages.Data(2)));
        Assert.Equal(TestPackages.Data(1), edit.Originals[0].ByteData);

        edit.ChangeGroup(0, 0);
        edit.ChangeGroup(0, 9);
        TestPackages.AssertHolds(service.CurrentFile!, (TgiFactory.Exact(EntryTypeIds.S3D, 9, 1), TestPackages.Data(4)), (second, TestPackages.Data(2)));
    }
}
