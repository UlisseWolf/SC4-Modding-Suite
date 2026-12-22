using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace SC4ModdingSuite.Views;

/// <summary>Small dialog that asks before something is deleted or replaced.</summary>
public static class ConfirmDialog
{
    /// <param name="action">The text of the button that goes ahead, for example "DELETE".</param>
    /// <returns>False if the person cancelled or closed the window.</returns>
    public static async Task<bool> AskAsync(Window owner, string title, string message, string action)
    {
        var result = false;
        var dialog = new Window
        {
            Title = title,
            SizeToContent = SizeToContent.WidthAndHeight,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };

        var yes = new Button { Content = action, Margin = new Thickness(0, 0, 8, 0), IsDefault = true };
        yes.Classes.Add("danger");
        var no = new Button { Content = "CANCEL", IsCancel = true };
        yes.Click += (_, _) => { result = true; dialog.Close(); };
        no.Click += (_, _) => dialog.Close();

        dialog.Content = new StackPanel
        {
            Margin = new Thickness(16),
            MaxWidth = 420,
            Children =
            {
                new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Children = { yes, no },
                },
            },
        };

        await dialog.ShowDialog(owner);
        return result;
    }

    /// <summary>Asks before an export replaces files; with none to replace, goes ahead without asking.</summary>
    public static async Task<bool> AskToReplaceAsync(Window owner, int existingFiles) =>
        existingFiles == 0 || await AskAsync(
            owner,
            "Replace files",
            $"{existingFiles} file(s) in this folder have the same name as the exported ones. Replace them?",
            "REPLACE");
}
