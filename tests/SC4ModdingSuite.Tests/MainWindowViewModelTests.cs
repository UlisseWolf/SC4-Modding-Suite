using System.Numerics;
using System.Text;
using csDBPF;
using SC4ModdingSuite.Models;
using SC4ModdingSuite.ViewModels;

namespace SC4ModdingSuite.Tests;

/// <summary>
/// Drives the real main view model, and the dialogs that work on it, without opening a window.
/// Its services use the temporary folder of <see cref="TestDataFolder"/>.
/// </summary>
[Collection(TestDataFolder.Shared)]
public sealed class MainWindowViewModelTests
{
    private static readonly TGI T21 = TgiFactory.Exact(EntryTypeIds.Exemplar, T21Constants.T21GroupId, 5);
    private static readonly TGI Ui = TgiFactory.Exact(EntryTypeIds.Ui, 7, 8);
    private static readonly TGI Lot = TgiFactory.Exact(EntryTypeIds.LotData, 7, 8);
    private static readonly TGI LotWithMoreData = TgiFactory.Exact(EntryTypeIds.LotData, 7, 9);
    private static readonly TGI Lev = TgiFactory.Exact(EntryTypeIds.LtextWavXaLev, 7, 8);
    private static readonly TGI Image = TgiFactory.Exact(EntryTypeIds.Image, 7, 8);

    private static readonly byte[] LotData =
        LdCodec.Encode(new LdCodec.LdData(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, "Lot", new[] { "a.dat" }));

    private const string UiText =
        "<LEGACY clsid=GZWinGen iid=IGZWinGen area=(10,10,110,60) fillcolor=(1,2,3)>\r\n<CHILDREN>\r\n"
        + "<LEGACY clsid=GZWinText iid=IGZWinText caption=\"Hi\" area=(5,5,50,20)>\r\n</CHILDREN>\r\n";

    private static MainWindowViewModel NewViewModel() => new(
        new PropertyDefinitionsRegistry(), new PropertySourceService(), new AppOptionsService(), new AppOptions(),
        new ThemeService(), new LocalizationService(), new UiElementIndexService(),
        _ => throw new InvalidOperationException("No other document is expected in these tests."));

    private static MainWindowViewModel Open(TempFolder folder, params (TGI Tgi, byte[] Data, bool Compress)[] entries)
    {
        var path = folder.File("a.dat");
        TestPackages.NewPackage(entries).SaveAs(path);
        var viewModel = NewViewModel();
        viewModel.OpenFile(path);
        return viewModel;
    }

    /// <summary>A button as the screen shows it: it only looks at its command again when told to.</summary>
    private sealed class Button
    {
        public Button(RelayCommand command)
        {
            IsEnabled = command.CanExecute(null);
            command.CanExecuteChanged += (_, _) => IsEnabled = command.CanExecute(null);
        }

        public bool IsEnabled { get; private set; }
    }

    [Fact]
    public void Editor_buttons_follow_the_selection_and_saving_leaves_other_entries_alone()
    {
        using var folder = new TempFolder();
        var viewModel = Open(folder,
            (T21, TestExemplars.Binary(1, TestExemplars.SingleNumber(0x10, 0x21)), false),
            (Ui, Encoding.UTF8.GetBytes(UiText), true),
            (Image, TestPackages.Data(1), false),
            (Lot, LotData, false));
        var saveT21 = new Button(viewModel.SaveT21Command);
        var changeIid = new Button(viewModel.ChangeT21IidCommand);
        var saveUi = new Button(viewModel.SaveUiEditorCommand);
        Assert.False(saveT21.IsEnabled || changeIid.IsEnabled || saveUi.IsEnabled);

        viewModel.SelectEntryByTgi(T21);
        Assert.True(saveT21.IsEnabled && changeIid.IsEnabled);

        viewModel.SelectEntryByTgi(Ui);
        Assert.True(saveUi.IsEnabled);
        Assert.False(saveT21.IsEnabled);
        viewModel.SaveUiEditorCommand.Execute(null);

        viewModel.SaveInPlace();
        var saved = DbpfFileReader.Open(folder.File("a.dat"));
        Assert.Equal(4, TestPackages.Entries(saved).Count);
        Assert.Equal(TestPackages.Data(1), RawEntryBytes.GetDecompressed(TestPackages.Entry(saved, Image)));
        Assert.Equal(LotData, RawEntryBytes.GetDecompressed(TestPackages.Entry(saved, Lot)));
    }

    [Fact]
    public void A_grid_that_would_lose_data_is_locked_and_says_so()
    {
        using var folder = new TempFolder();
        var viewModel = Open(folder,
            (Lot, LotData, false),
            (LotWithMoreData, LotData.Concat(new byte[5]).ToArray(), false),
            (Lev, Encoding.Latin1.GetBytes("H\r\n#\tA\tB\r\n\t1\r\n\t2\t3\r\n"), false));
        var save = new Button(viewModel.SaveStructuredFormatCommand);

        viewModel.SelectEntryByTgi(Lot);
        Assert.True(save.IsEnabled);
        Assert.Contains("(editable)", viewModel.StructuredFormatLabel);

        foreach (var locked in new[] { LotWithMoreData, Lev })
        {
            viewModel.SelectEntryByTgi(locked);
            Assert.False(save.IsEnabled);
            Assert.Contains("read-only", viewModel.StructuredFormatLabel);
            Assert.DoesNotContain("(editable)", viewModel.StructuredFormatLabel);
            Assert.NotEmpty(viewModel.StructuredFormatRows);
            Assert.All(viewModel.StructuredFormatRows, row => Assert.True(row.IsReadOnly));
        }
    }

    [Fact]
    public void A_lev_from_disk_is_edited_as_a_table_and_never_as_a_text()
    {
        const string table = "H\r\n#\tA\tB\r\n\t1\t2\r\n";
        var text = TgiFactory.Exact(EntryTypeIds.LtextWavXaLev, 9, 8);
        using var folder = new TempFolder();
        var viewModel = Open(folder, (Lev, Encoding.Latin1.GetBytes(table), false), (text, LtextWithHello, true));
        var saveText = new Button(viewModel.SaveLtextFileCommand);

        viewModel.SelectEntryByTgi(text);
        Assert.True(saveText.IsEnabled && viewModel.ShowLtextEditor);
        Assert.Equal("Hello", viewModel.LtextEditText);

        viewModel.SelectEntryByTgi(Lev);
        Assert.False(saveText.IsEnabled || viewModel.IsLtextEntrySelected || viewModel.ShowLtextEditor);
        Assert.True(viewModel.SaveStructuredFormatCommand.CanExecute(null));
        viewModel.SaveLtextForLanguageCommand.Execute(null);
        Assert.Equal(table, Encoding.Latin1.GetString(RawEntryBytes.GetDecompressed(TestPackages.Entry(viewModel.Service.CurrentFile!, Lev))!));

        viewModel.SelectEntryByTgi(Lev);
        viewModel.StructuredFormatRows.Last().Value = "5";
        viewModel.SaveStructuredFormatCommand.Execute(null);
        viewModel.SaveInPlace();
        var saved = TestPackages.Entry(DbpfFileReader.Open(folder.File("a.dat")), Lev);
        Assert.Equal(table.Replace("2", "5"), Encoding.Latin1.GetString(RawEntryBytes.GetDecompressed(saved)!));
    }

    [Fact]
    public void Saving_the_translations_changes_only_the_edited_text_of_those_without_a_header()
    {
        var tax = TgiFactory.Exact(EntryTypeIds.LtextWavXaLev, 9, 1);
        var city = TgiFactory.Exact(EntryTypeIds.LtextWavXaLev, 9, 2);
        var cityData = Encoding.ASCII.GetBytes("#city#");
        using var folder = new TempFolder();
        var viewModel = Open(folder, (tax, Encoding.ASCII.GetBytes("TAX"), false), (city, cityData, false));

        viewModel.SelectEntryByTgi(city);
        Assert.True(viewModel.SaveLtextFileCommand.CanExecute(null) && viewModel.ShowLtextEditor);
        Assert.Equal("#city#", viewModel.LtextEditText);
        Assert.False(viewModel.SaveStructuredFormatCommand.CanExecute(null));

        var rows = viewModel.BuildLtextTranslationRows();
        Assert.Equal(new[] { "TAX", "#city#" }, rows.Select(row => Assert.Single(row.Cells).Text));
        rows[0].Cells[0].Text = "IR";
        viewModel.SaveLtextTranslationGrid(rows);

        var saved = DbpfFileReader.Open(folder.File("a.dat"));
        Assert.Equal("IR", EntryTypeClassifier.ReadLtext(TestPackages.Entry(saved, tax)));
        Assert.Equal(cityData, RawEntryBytes.GetDecompressed(TestPackages.Entry(saved, city)));
    }

    /// <summary>Character count, the 0x1000 marker, UTF-16 text; padded, so it can be compressed.</summary>
    private static readonly byte[] LtextWithHello =
        new byte[] { 5, 0, 0, 0x10 }.Concat(Encoding.Unicode.GetBytes("Hello")).Concat(new byte[100]).ToArray();

    [Fact]
    public void An_entry_that_can_not_be_decompressed_can_be_selected()
    {
        using var folder = new TempFolder();
        var text = TgiFactory.Exact(EntryTypeIds.LtextWavXaLev, 9, 8);
        var viewModel = Open(folder, (text, LtextWithHello, false), (Lev, SharedTypeTests.Corrupt(), false));
        viewModel.SelectEntryByTgi(text);
        viewModel.SelectEntryByTgi(Lev);
        Assert.False(viewModel.IsLtextEntrySelected || viewModel.ShowLtextEditor);
        Assert.Empty(viewModel.LtextEditText);
        Assert.Contains("ERROR", viewModel.SimplePreviewLabel);

        // Work on every text stops and names the entry, instead of leaving it out.
        const string name = "2026960B-00000007-00000008";
        viewModel.SaveLtextForLanguageCommand.Execute(null);
        Assert.Contains(name, viewModel.StatusMessage);
        Assert.False(viewModel.CanOpenLtextTranslationGrid());
        viewModel.ExportLtextPoedit(folder.File("a.po"));
        Assert.StartsWith("Error", viewModel.StatusMessage);
        Assert.False(File.Exists(folder.File("a.po")));
    }

    [Fact]
    public void Reorient_leaves_the_directory_alone()
    {
        using var folder = new TempFolder();
        var viewModel = Open(folder, (View(0), ModelAt(0), true), (View(1), ModelAt(1), true));
        Assert.Equal(3, viewModel.Service.Entries.Count);
        var dialog = new S3DReorientDialogViewModel(viewModel, viewModel.Service.Entries);
        dialog.ReorientCommand.Execute(null);
        Assert.StartsWith("Reassigned content across 2", dialog.StatusMessage);
        Assert.Equal(1, XOf(viewModel, View(0)));
        Assert.Equal(0, XOf(viewModel, View(1)));
    }

    [Fact]
    public void Group_patch_leaves_the_directory_alone()
    {
        using var folder = new TempFolder();
        var viewModel = Open(folder, (TgiFactory.Exact(EntryTypeIds.Lua, 1, 1), TestPackages.Data(1), true));
        Assert.Equal(2, viewModel.Service.Entries.Count);
        var dialog = new GroupPatchDialogViewModel(viewModel, viewModel.Service.Entries) { NewGroupHex = "9" };
        dialog.ApplyCommand.Execute(null);
        Assert.StartsWith("Patched Group ID on 1 entry", dialog.StatusMessage);
        TestPackages.AssertHolds(viewModel.Service.CurrentFile!, (TgiFactory.Exact(EntryTypeIds.Lua, 9, 1), TestPackages.Data(1)));
    }

    [Fact]
    public void Options_that_can_not_be_saved_are_reported()
    {
        // A folder with the name of the options file makes writing it fail on every system.
        var blocked = Path.Combine(AppDataFolder.Root, "options.json");
        Directory.CreateDirectory(blocked);
        try
        {
            Assert.NotNull(new McpServerDialogViewModel(new AppOptions(), new AppOptionsService()).SavePort());

            var viewModel = NewViewModel();
            viewModel.ShowReadablePropertyValues = !viewModel.ShowReadablePropertyValues;
            Assert.Contains("could not be saved", viewModel.StatusMessage);
        }
        finally
        {
            Directory.Delete(blocked);
        }
    }

    private static TGI View(uint slot) => TgiFactory.Exact(EntryTypeIds.S3D, 7, slot << 4);

    private static byte[] ModelAt(float x)
    {
        var model = new S3DModel { MajorRevision = 1, MinorRevision = 5 };
        var vertices = new S3DVertexBlock { Format = 0x80004001 }; // position + UV
        vertices.Positions.Add(new Vector3(x, 1, 0));
        vertices.Uvs.Add(Vector2.Zero);
        model.VertexBlocks.Add(vertices);
        return S3DWriter.Encode(model);
    }

    private static float XOf(MainWindowViewModel viewModel, TGI tgi) =>
        S3DParser.Parse(RawEntryBytes.GetDecompressed(TestPackages.Entry(viewModel.Service.CurrentFile!, tgi))!)!
            .VertexBlocks[0].Positions[0].X;

    [Fact]
    public void Convert_can_be_pressed_again_with_another_offset()
    {
        using var folder = new TempFolder();
        var viewModel = Open(folder, (View(0), ModelAt(10), false), (View(2), ModelAt(10), true));
        var dialog = new S3DRhdLhdDialogViewModel(viewModel, viewModel.Service.Entries.Where(e => e.TGI.TypeID == EntryTypeIds.S3D).ToList());

        foreach (var offset in new[] { 1, 4 })
        {
            dialog.OffsetXText = offset.ToString();
            dialog.ConvertCommand.Execute(null);
            Assert.StartsWith("Converted 2 view(s); 0 failed", dialog.StatusMessage);
            Assert.Equal(10 + offset, XOf(viewModel, View(0)));
            Assert.Equal(10 - offset, XOf(viewModel, View(2)));
        }
    }

    [Fact]
    public void Reorient_can_be_pressed_again_with_other_steps()
    {
        using var folder = new TempFolder();
        var viewModel = Open(folder, (View(0), ModelAt(0), false), (View(1), ModelAt(1), false), (View(2), ModelAt(2), false));
        var dialog = new S3DReorientDialogViewModel(viewModel, viewModel.Service.Entries);

        foreach (var (steps, expected) in new[] { (1, new float[] { 2, 0, 1 }), (2, new float[] { 1, 2, 0 }), (3, new float[] { 0, 1, 2 }) })
        {
            dialog.Steps = steps;
            dialog.ReorientCommand.Execute(null);
            Assert.StartsWith("Reassigned", dialog.StatusMessage);
            Assert.Equal(expected, new[] { XOf(viewModel, View(0)), XOf(viewModel, View(1)), XOf(viewModel, View(2)) });
        }
    }

    [Fact]
    public void Group_patch_suggests_no_group_and_refuses_identical_tgis()
    {
        using var folder = new TempFolder();
        var first = TgiFactory.Exact(EntryTypeIds.Lua, 1, 1);
        var translation = TgiFactory.Exact(EntryTypeIds.Lua, 2, 1);
        var other = TgiFactory.Exact(EntryTypeIds.Lua, 2, 2);
        var viewModel = Open(folder, (first, TestPackages.Data(1), false), (translation, TestPackages.Data(2), false), (other, TestPackages.Data(3), false));

        var both = new GroupPatchDialogViewModel(viewModel, viewModel.Service.Entries.Take(2).ToList());
        Assert.Empty(both.NewGroupHex);
        both.ApplyCommand.Execute(null);
        both.NewGroupHex = "0x00000009";
        both.ApplyCommand.Execute(null);
        Assert.StartsWith("Nothing was changed", both.StatusMessage);
        TestPackages.AssertHolds(viewModel.Service.CurrentFile!,
            (first, TestPackages.Data(1)), (translation, TestPackages.Data(2)), (other, TestPackages.Data(3)));

        var one = new GroupPatchDialogViewModel(viewModel, viewModel.Service.Entries.Skip(2).ToList());
        Assert.Equal("0x00000002", one.NewGroupHex);
        foreach (var group in new uint[] { 0, 9 })
        {
            one.NewGroupHex = $"0x{group:X8}";
            one.ApplyCommand.Execute(null);
            TestPackages.Entry(viewModel.Service.CurrentFile!, TgiFactory.Exact(EntryTypeIds.Lua, group, 2));
        }

        Assert.Equal(3, TestPackages.Entries(viewModel.Service.CurrentFile!).Count);
    }

    [Theory]
    [InlineData("", false)] // written by a version that made zero IDs random
    [InlineData("\"ReaderVersion\":1,", false)] // written by a version that gave uncompressed entries size 0
    [InlineData("\"ReaderVersion\":2,", true)]
    public void An_old_index_cache_is_not_used(string version, bool isUsed)
    {
        using var folder = new TempFolder();
        using var picture = new SixLabors.ImageSharp.Image<SixLabors.ImageSharp.PixelFormats.Rgba32>(4, 4);
        using var png = new MemoryStream();
        picture.Save(png, new SixLabors.ImageSharp.Formats.Png.PngEncoder());
        var path = folder.File("a.dat");
        TestPackages.NewPackage((Image, png.ToArray(), false)).SaveAs(path);

        var cache = Path.Combine(AppDataFolder.Root, "ui_element_index.json");
        File.WriteAllText(cache, $"{{{System.Text.Json.JsonSerializer.Serialize(path)}:{{{version}\"ImageEntries\":[{{\"GroupId\":7,\"InstanceId\":8}}]}}}}");
        try
        {
            Assert.Equal(isUsed, new UiElementIndexService().ResolveSharedImage(EntryTypeIds.Image, 7, 8) is not null);
        }
        finally
        {
            File.Delete(cache);
        }
    }
}
