using csDBPF;
using SC4ModdingSuite.Models;
using SC4ModdingSuite.ViewModels;

namespace SC4ModdingSuite.Tests;

public sealed class MergeDialogTests : IDisposable
{
    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    /// <summary>
    /// What an Avalonia button shows: it asks once, and again only when the command raises
    /// <c>CanExecuteChanged</c>.
    /// </summary>
    private sealed class ButtonState
    {
        public ButtonState(RelayCommand command)
        {
            IsEnabled = command.CanExecute(null);
            command.CanExecuteChanged += (_, _) => IsEnabled = command.CanExecute(null);
        }

        public bool IsEnabled { get; private set; }
    }

    [Fact]
    public void Merge_button_follows_the_file_list()
    {
        var dialog = new MergeDialogViewModel(null);
        var button = new ButtonState(dialog.MergeCommand);
        Assert.False(button.IsEnabled);

        dialog.AddSourceFiles(new[] { "a" });
        Assert.True(button.IsEnabled);

        dialog.SelectedSourceFile = "a";
        dialog.RemoveSelectedCommand.Execute(null);
        Assert.False(button.IsEnabled);
    }

    [Fact]
    public void Remove_button_follows_the_selection()
    {
        var dialog = new MergeDialogViewModel(null);
        var button = new ButtonState(dialog.RemoveSelectedCommand);
        dialog.AddSourceFiles(new[] { "a", "b" });
        Assert.False(button.IsEnabled);

        dialog.SelectedSourceFile = "a";
        Assert.True(button.IsEnabled);

        dialog.SelectedSourceFile = null;
        Assert.False(button.IsEnabled);
    }

    [Theory]
    [InlineData("merged.dat")]
    [InlineData("backup.dat")] // one of the source files
    public void Later_files_win_and_nothing_is_lost(string output)
    {
        var sources = new[]
        {
            Pack("a.SC4Desc", (1, 10, false)),
            Pack("b.SC4Desc", (2, 20, true)),
            Pack("backup.dat", (3, 30, false), (1, 40, true)),
        };
        var dialog = new MergeDialogViewModel(null) { OutputPath = _folder.File(output) };
        dialog.AddSourceFiles(sources);
        dialog.MergeCommand.Execute(null);

        Assert.StartsWith("Merged 3", dialog.StatusMessage);
        TestPackages.AssertHolds(DbpfFileReader.Open(_folder.File(output)),
            (Tgi(1), TestPackages.Data(40)), (Tgi(2), TestPackages.Data(20)), (Tgi(3), TestPackages.Data(30)));
    }

    private static TGI Tgi(uint instance) => new(EntryTypeIds.Exemplar, 0x9B9D22A8, instance);

    private string Pack(string name, params (uint Instance, int Seed, bool Compress)[] entries)
    {
        var path = _folder.File(name);
        TestPackages.NewPackage(entries.Select(e => (Tgi(e.Instance), TestPackages.Data(e.Seed), e.Compress)).ToArray()).SaveAs(path);
        return path;
    }
}
