using System.Text;
using csDBPF;
using SC4ModdingSuite.Models;
using SC4ModdingSuite.ViewModels;

namespace SC4ModdingSuite.Tests;

/// <summary>
/// Drives the UI editor of the real main view model, without opening a window.
/// Its services use the temporary folder of <see cref="TestDataFolder"/>.
/// </summary>
[Collection(TestDataFolder.Shared)]
public sealed class UiEditorTests
{
    private static readonly TGI Ui = TgiFactory.Exact(EntryTypeIds.Ui, 7, 8);

    private const string UiText =
        "<LEGACY clsid=GZWinGen iid=IGZWinGen area=(0,0,300,200) fillcolor=(1,2,3)>\r\n<CHILDREN>\r\n"
        + "<LEGACY clsid=GZWinBMP iid=IGZWinBMP area=(18,46,267,70) winflag_visible=yes>\r\n"
        + "<LEGACY clsid=GZWinText iid=IGZWinText caption=\"Hi\" area=(5,80,50,100)>\r\n</CHILDREN>\r\n";

    private static MainWindowViewModel OpenEditor(TempFolder folder, string text = UiText)
    {
        var path = folder.File("a.dat");
        TestPackages.NewPackage((Ui, Encoding.UTF8.GetBytes(text), true)).SaveAs(path);
        var viewModel = new MainWindowViewModel(
            new PropertyDefinitionsRegistry(), new PropertySourceService(), new AppOptionsService(), new AppOptions(),
            new ThemeService(), new LocalizationService(), new UiElementIndexService(),
            _ => throw new InvalidOperationException("No other document is expected in these tests."));
        viewModel.OpenFile(path);
        viewModel.SelectEntryByTgi(Ui);
        return viewModel;
    }

    private static UiLegacyNode Picture(MainWindowViewModel viewModel) => viewModel.UiRootNodes[0].Children[0].Node;

    private static UiLegacyNode Label(MainWindowViewModel viewModel) => viewModel.UiRootNodes[0].Children[1].Node;

    private static UiLegacyProp Property(MainWindowViewModel viewModel, string key) =>
        Assert.Single(viewModel.UiProperties, p => p.Key == key);

    /// <summary>Left, top, width and height of the node's box in the preview.</summary>
    private static (int, int, int, int) BoxOf(MainWindowViewModel viewModel, UiLegacyNode node)
    {
        var area = Assert.Single(viewModel.UiPreviewBoxes, b => b.Node == node).Area;
        return (area.X, area.Y, area.Width, area.Height);
    }

    /// <summary>
    /// The preview showed the value before the last key: 14 when 145 was typed.
    /// </summary>
    [Fact]
    public void The_preview_follows_every_key_typed_in_a_property()
    {
        using var folder = new TempFolder();
        var viewModel = OpenEditor(folder);
        var picture = Picture(viewModel);
        viewModel.SelectUiNodeCommand.Execute(picture);
        var area = Property(viewModel, "area");

        foreach (var typed in new[] { 1, 14, 145 })
        {
            area.RectLeft = typed;
            Assert.Equal((typed, 46, 249, 24), BoxOf(viewModel, picture));
        }

        foreach (var typed in new[] { 2, 22 })
        {
            area.RectHeight = typed;
            Assert.Equal((145, 46, 249, typed), BoxOf(viewModel, picture));
        }
    }

    [Fact]
    public void The_preview_follows_text_and_renamed_properties_too()
    {
        using var folder = new TempFolder();
        var viewModel = OpenEditor(folder);
        var label = Label(viewModel);
        viewModel.SelectUiNodeCommand.Execute(label);

        Property(viewModel, "caption").Value = "\"Bye\"";
        Assert.Equal("Bye", Assert.Single(viewModel.UiPreviewBoxes, b => b.Node == label).Caption);

        Property(viewModel, "caption").Key = "tip";
        Assert.Empty(Assert.Single(viewModel.UiPreviewBoxes, b => b.Node == label).Caption);
    }

    /// <summary>
    /// A child's area is relative to its parent, and a dialog's to the game's screen, while the
    /// preview starts at the dialog's corner: only the distance dragged may reach the file.
    /// </summary>
    [Fact]
    public void Dragging_an_edge_changes_only_that_edge_in_the_file()
    {
        const string text =
            "<LEGACY iid=IGZWinGen area=(500,400,800,600) >\r\n<CHILDREN>\r\n"
            + "   <LEGACY iid=IGZWinGen area=(20,30,280,180) >\r\n   <CHILDREN>\r\n"
            + "      <LEGACY iid=IGZWinBMP area=(5,6,50,60) image={1,2} >\r\n   </CHILDREN>\r\n</CHILDREN>\r\n";
        using var folder = new TempFolder();
        var viewModel = OpenEditor(folder, text);
        var dialog = viewModel.UiRootNodes[0].Node;
        var picture = viewModel.UiRootNodes[0].Children[0].Children[0].Node;

        viewModel.ResizeUiNode(picture, UiBoxEdges.Right | UiBoxEdges.Bottom, 10, -4);
        Assert.Equal((25, 36, 55, 50), BoxOf(viewModel, picture));
        viewModel.ResizeUiNode(dialog, UiBoxEdges.Left, -7, 99);

        viewModel.SaveUiEditorCommand.Execute(null);
        viewModel.SaveInPlace();
        var saved = TestPackages.Entry(DbpfFileReader.Open(folder.File("a.dat")), Ui);
        var savedText = Encoding.UTF8.GetString(RawEntryBytes.GetDecompressed(saved)!);
        var expected = UiLegacyParser.Encode(UiLegacyParser.Parse(text))
            .Replace("(5,6,50,60)", "(5,6,60,56)").Replace("(500,400,800,600)", "(493,400,800,600)");
        Assert.Equal(expected, savedText);
    }

    [Fact]
    public void Dragging_an_edge_updates_the_fields_of_the_selected_node()
    {
        using var folder = new TempFolder();
        var viewModel = OpenEditor(folder);
        viewModel.SelectUiNodeCommand.Execute(Picture(viewModel));

        viewModel.ResizeUiNode(Picture(viewModel), UiBoxEdges.Left, 8, 0);

        Assert.Equal(26, Property(viewModel, "area").RectLeft);
        Assert.Equal(241, Property(viewModel, "area").RectWidth);
    }

    [Fact]
    public void Only_the_properties_on_screen_are_followed()
    {
        using var folder = new TempFolder();
        var viewModel = OpenEditor(folder);
        viewModel.SelectUiNodeCommand.Execute(Picture(viewModel));
        var picturesArea = Property(viewModel, "area");
        viewModel.AddUiPropertyCommand.Execute(null);
        var added = Property(viewModel, "prop");
        viewModel.SelectUiNodeCommand.Execute(Label(viewModel));

        var refreshes = 0;
        viewModel.UiPreviewBoxes.CollectionChanged += (_, _) => refreshes++;
        picturesArea.RectLeft = 1;
        added.Value = "other";
        Assert.Equal(0, refreshes);

        Property(viewModel, "area").RectLeft = 1;
        Assert.True(refreshes > 0);
    }
}
