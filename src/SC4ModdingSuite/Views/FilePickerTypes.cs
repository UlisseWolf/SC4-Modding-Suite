using Avalonia.Platform.Storage;

namespace SC4ModdingSuite.Views;

/// <summary>File types offered by more than one open/save window.</summary>
internal static class FilePickerTypes
{
    /// <summary>Every kind of package the app opens.</summary>
    public static readonly FilePickerFileType Packages = new("SC4 packages (DBPF)")
    {
        Patterns = new[] { "*.dat", "*.sc4lot", "*.sc4desc", "*.sc4model", "*.sc4radio" },
    };

    /// <summary>The same without radio packs, for commands that write ordinary plugins.</summary>
    public static readonly FilePickerFileType Plugins = new("SC4 plugins (DBPF)")
    {
        Patterns = new[] { "*.dat", "*.sc4lot", "*.sc4desc", "*.sc4model" },
    };
}
