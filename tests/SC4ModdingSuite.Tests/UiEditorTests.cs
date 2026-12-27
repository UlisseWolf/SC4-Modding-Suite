using System.Text;
using csDBPF;
using SC4ModdingSuite.Models;
using SC4ModdingSuite.ViewModels;
using SC4ModdingSuite.Views;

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

    /// <summary>
    /// The preview's coordinates were written into the file: this picture jumped from (5,6) to
    /// (28,32), and the dialog from (500,400) to (4,5).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Moving_a_box_adds_only_the_distance_to_the_file(bool isKeyboard)
    {
        const string text =
            "<LEGACY iid=IGZWinGen area=(500,400,800,600) >\r\n<CHILDREN>\r\n"
            + "   <LEGACY iid=IGZWinGen area=(20,30,280,180) >\r\n   <CHILDREN>\r\n"
            + "      <LEGACY iid=IGZWinBMP area=(5,6,50,60) image={1,2} >\r\n   </CHILDREN>\r\n</CHILDREN>\r\n";
        using var folder = new TempFolder();
        var viewModel = OpenEditor(folder, text);
        var dialog = viewModel.UiRootNodes[0].Node;
        var picture = viewModel.UiRootNodes[0].Children[0].Children[0].Node;
        Assert.Equal((25, 36, 45, 54), BoxOf(viewModel, picture));

        viewModel.MoveUiNodeCommand.Execute(new UiPreviewControl.MoveRequest(picture, 3, -4, isKeyboard));
        Assert.Equal((28, 32, 45, 54), BoxOf(viewModel, picture));
        viewModel.MoveUiNodeCommand.Execute(new UiPreviewControl.MoveRequest(dialog, 4, 5, isKeyboard));

        viewModel.SaveUiEditorCommand.Execute(null);
        viewModel.SaveInPlace();
        var saved = TestPackages.Entry(DbpfFileReader.Open(folder.File("a.dat")), Ui);
        var expected = UiLegacyParser.Encode(UiLegacyParser.Parse(text))
            .Replace("(5,6,50,60)", "(8,2,53,56)").Replace("(500,400,800,600)", "(504,405,804,605)");
        Assert.Equal(expected, Encoding.UTF8.GetString(RawEntryBytes.GetDecompressed(saved)!));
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

    private static string TextOf(MainWindowViewModel viewModel)
    {
        viewModel.SaveUiEditorCommand.Execute(null);
        return Encoding.UTF8.GetString(RawEntryBytes.GetDecompressed(viewModel.SelectedEntry!.Entry)!);
    }

    [Fact]
    public void Undoing_every_edit_leaves_the_layout_as_it_was()
    {
        using var folder = new TempFolder();
        var viewModel = OpenEditor(folder);
        Assert.False(viewModel.UndoUiCommand.CanExecute(null) || viewModel.RedoUiCommand.CanExecute(null));
        var picture = Picture(viewModel);

        viewModel.SelectUiNodeCommand.Execute(picture);
        Property(viewModel, "area").RectLeft = 100;
        viewModel.AddUiPropertyCommand.Execute(null);
        viewModel.MoveUiNode(Label(viewModel), 7, 8);
        viewModel.ResizeUiNode(Label(viewModel), UiBoxEdges.Right, 9, 0);
        viewModel.AddUiChildNodeCommand.Execute(null);
        viewModel.SelectUiNodeCommand.Execute(Label(viewModel));
        viewModel.RemoveUiNodeCommand.Execute(null);
        viewModel.RefreshUiElementsGrid();
        viewModel.UiElementsGrid[0].Id = "0x10";
        viewModel.RefreshUiPreviewCommand.Execute(null);

        var steps = 0;
        while (viewModel.UndoUiCommand.CanExecute(null))
        {
            viewModel.UndoUiCommand.Execute(null);
            steps++;
        }

        Assert.Equal(7, steps);
        Assert.Equal((18, 46, 249, 24), BoxOf(viewModel, picture));
        Assert.Equal(3, viewModel.UiPreviewBoxes.Count);
        Assert.Equal(UiLegacyParser.Encode(UiLegacyParser.Parse(UiText)), TextOf(viewModel));
    }

    [Fact]
    public void Every_drag_is_a_step_and_arrow_keys_pressed_together_are_one()
    {
        using var folder = new TempFolder();
        var viewModel = OpenEditor(folder);
        var label = Label(viewModel);
        viewModel.SelectUiNodeCommand.Execute(label);

        viewModel.ResizeUiNode(label, UiBoxEdges.Right, 5, 0);
        viewModel.ResizeUiNode(label, UiBoxEdges.Right, 5, 0);
        viewModel.MoveUiNode(label, 15, 10);
        viewModel.MoveUiNode(label, 10, 0);
        for (var key = 0; key < 3; key++)
        {
            viewModel.MoveUiNode(label, 1, 0, isKeyboard: true);
        }

        Assert.Equal((33, 90, 55, 20), BoxOf(viewModel, label));

        foreach (var expected in new[] { (30, 90, 55, 20), (20, 90, 55, 20), (5, 80, 55, 20), (5, 80, 50, 20), (5, 80, 45, 20) })
        {
            viewModel.UndoUiCommand.Execute(null);
            Assert.Equal(expected, BoxOf(viewModel, label));
        }

        Assert.False(viewModel.UndoUiCommand.CanExecute(null));
    }

    [Fact]
    public void Undo_refreshes_every_text_of_a_tree_row()
    {
        using var folder = new TempFolder();
        var viewModel = OpenEditor(folder);
        viewModel.SelectUiNodeCommand.Execute(Label(viewModel));
        Property(viewModel, "iid").Value = "IGZWinBtn";
        var told = new List<string?>();
        viewModel.SelectedUiNode!.PropertyChanged += (_, e) => told.Add(e.PropertyName);

        viewModel.UndoUiCommand.Execute(null);

        Assert.Contains(nameof(UiLegacyNodeViewModel.Name), told);
        Assert.Contains(nameof(UiLegacyNodeViewModel.Iid), told);
    }

    [Fact]
    public void Undo_and_redo_keep_the_selection_and_show_the_values()
    {
        using var folder = new TempFolder();
        var viewModel = OpenEditor(folder);
        var tree = viewModel.UiRootNodes[0];
        viewModel.SelectUiNodeCommand.Execute(Label(viewModel));
        var selected = viewModel.SelectedUiNode;
        tree.Children[0].IsDisplayed = false;
        Property(viewModel, "caption").Value = "\"Bye\"";

        viewModel.UndoUiCommand.Execute(null);
        Assert.Same(selected, viewModel.SelectedUiNode);
        Assert.Same(tree, viewModel.UiRootNodes[0]);
        Assert.False(tree.Children[0].IsDisplayed);
        Assert.Equal("\"Hi\"", Property(viewModel, "caption").Value);
        Assert.Equal("Hi", selected!.Name);

        viewModel.RedoUiCommand.Execute(null);
        Assert.Equal("\"Bye\"", Property(viewModel, "caption").Value);
        Assert.False(viewModel.RedoUiCommand.CanExecute(null));
    }

    [Fact]
    public void Undo_removes_an_added_element_from_the_tree_and_redo_brings_it_back()
    {
        using var folder = new TempFolder();
        var viewModel = OpenEditor(folder);
        viewModel.SelectUiNodeCommand.Execute(Label(viewModel));
        viewModel.AddUiChildNodeCommand.Execute(null);
        var added = viewModel.SelectedUiNode!.Node;

        viewModel.UndoUiCommand.Execute(null);
        Assert.Empty(viewModel.UiRootNodes[0].Children[1].Children);
        Assert.Null(viewModel.SelectedUiNode);
        Assert.Empty(viewModel.UiProperties);

        viewModel.RedoUiCommand.Execute(null);
        Assert.Same(added, Assert.Single(viewModel.UiRootNodes[0].Children[1].Children).Node);
    }

    [Fact]
    public void The_undo_buttons_follow_the_history()
    {
        using var folder = new TempFolder();
        var viewModel = OpenEditor(folder);
        var (undo, redo) = (false, false);
        viewModel.UndoUiCommand.CanExecuteChanged += (_, _) => undo = viewModel.UndoUiCommand.CanExecute(null);
        viewModel.RedoUiCommand.CanExecuteChanged += (_, _) => redo = viewModel.RedoUiCommand.CanExecute(null);

        viewModel.MoveUiNode(Label(viewModel), 7, 8);
        Assert.True(undo && !redo);
        viewModel.UndoUiCommand.Execute(null);
        Assert.True(!undo && redo);
        viewModel.RedoUiCommand.Execute(null);
        Assert.True(undo && !redo);

        // Saving reads the layout again from the entry: there is nothing left to undo.
        viewModel.SaveUiEditorCommand.Execute(null);
        Assert.False(undo || redo);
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
