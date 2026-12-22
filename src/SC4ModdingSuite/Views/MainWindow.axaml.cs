using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using SC4ModdingSuite.Models;
using SC4ModdingSuite.ViewModels;

namespace SC4ModdingSuite.Views;

/// <summary>
/// MDI shell window: Navigator tree + one tab per open document (see
/// ViewModels/MainWindowShellViewModel and Views/DbpfWorkspaceView, the former single-
/// window MainWindow content). Also hosts the multi-file tools that don't belong to any
/// one tab - Compare, Merge, Directory sync - opened here the same way every dialog in
/// this app is opened, from code-behind against the active tab (<see cref="MainWindowShellViewModel.SelectedDocument"/>).
/// </summary>
public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();

        // Tunnel = seen before any focused control (text boxes, grids, the Lua editor...)
        // gets a chance to swallow the key.
        AddHandler(KeyDownEvent, OnShortcutKeyDown, RoutingStrategies.Tunnel);
    }

    /// <summary>
    /// Global shortcuts (tester request): Ctrl+O open, Ctrl+S save, Ctrl+Shift+S and
    /// Ctrl+Alt+S save as. Each one only does something when its toolbar button is enabled.
    /// Ctrl+Alt+S is skipped inside text fields: on Windows Ctrl+Alt is how AltGr arrives,
    /// and AltGr+S types a character on several keyboard layouts (e.g. "ś" on Polish).
    /// </summary>
    private void OnShortcutKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.S && e.Key != Key.O)
        {
            return;
        }

        // macOS users expect Cmd (Meta) where Windows/Linux use Ctrl.
        var cmd = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        var mods = e.KeyModifiers;
        var document = ViewModel.SelectedDocument;
        var inTextField = e.Source is TextBox
            || (e.Source as Avalonia.Visual)?.FindAncestorOfType<TextBox>() is not null;

        if (e.Key == Key.O && mods == cmd)
        {
            e.Handled = true;
            OnOpenClick(this, new RoutedEventArgs());
        }
        else if (e.Key == Key.S && mods == cmd)
        {
            e.Handled = true;
            if (document?.CanSaveInPlace == true)
            {
                OnSaveClick(this, new RoutedEventArgs());
            }
        }
        else if (e.Key == Key.S
                 && (mods == (cmd | KeyModifiers.Shift)
                     || (mods == (cmd | KeyModifiers.Alt) && !inTextField)))
        {
            e.Handled = true;
            if (document?.HasOpenFile == true)
            {
                OnSaveAsClick(this, new RoutedEventArgs());
            }
        }
    }

    private MainWindowShellViewModel ViewModel => (MainWindowShellViewModel)DataContext!;

    private void OnNewClick(object? sender, RoutedEventArgs e) => ViewModel.NewDocument();

    private async void OnOpenClick(object? sender, RoutedEventArgs e)
    {
        var options = new FilePickerOpenOptions
        {
            Title = "Open SC4 (DBPF) file(s)",
            AllowMultiple = true, // MDI: opening several at once puts each into its own tab
            FileTypeFilter = new List<FilePickerFileType> { FilePickerTypes.Packages, FilePickerFileTypes.All },
        };

        // Last folder a file was opened from, else Plugins / SC4 install / Documents.
        var startFolder = ViewModel.GetOpenDialogStartFolder();
        if (startFolder is not null)
        {
            try
            {
                options.SuggestedStartLocation = await StorageProvider.TryGetFolderFromPathAsync(startFolder);
            }
            catch
            {
                // Folder may no longer exist; just fall back to the picker's own default.
            }
        }

        var files = await StorageProvider.OpenFilePickerAsync(options);
        foreach (var file in files)
        {
            var path = file.TryGetLocalPath();
            if (path is not null)
            {
                var problem = ViewModel.RememberOpenFolder(path);
                var document = ViewModel.OpenDocument(path);
                if (problem is not null)
                {
                    document.ReportProblem($"The folder could not be remembered for next time: {problem}");
                }
            }
        }
    }

    private void OnCloseTabClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: MainWindowViewModel doc })
        {
            ViewModel.CloseDocument(doc);
        }
    }

    /// <summary>Double-clicking a package file in the Navigator opens it into a new tab.</summary>
    private void OnNavigatorDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (sender is TreeView { SelectedItem: NavigatorNodeViewModel { IsSc4Package: true, Path: { } path } })
        {
            ViewModel.OpenDocument(path);
        }
    }

    private async void OnCompareClick(object? sender, RoutedEventArgs e)
    {
        var dialog = new DatCompareDialog(new DatCompareDialogViewModel());
        await dialog.ShowDialog(this);
    }

    private async void OnMergeClick(object? sender, RoutedEventArgs e)
    {
        var dialog = new MergeDialog(new MergeDialogViewModel(ViewModel.SelectedDocument));
        await dialog.ShowDialog(this);
    }

    /// <summary>
    /// "NEW FROM FOLDER..." (Radio Station editor): packs an SC4Radio-Station station
    /// folder into one .sc4radio file (same layout as the DLL's own make_station_dat.py)
    /// and opens it in a new tab, in the Radio Station editor.
    /// </summary>
    public async Task CreateRadioPackFromFolderAsync()
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Choose the radio station folder (MP3 files, optional DJ/Jingle/Commercials subfolders and logo)",
            AllowMultiple = false,
        });

        var folder = folders.FirstOrDefault()?.TryGetLocalPath();
        if (folder is null)
        {
            return;
        }

        var station = new DirectoryInfo(folder).Name;
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save the station pack as (install it in its own folder of Plugins\\160-radio-stations\\" + station + "\\)",
            SuggestedFileName = station + RadioStationPack.Extension,
            DefaultExtension = RadioStationPack.Extension,
            FileTypeChoices = new List<FilePickerFileType> { new("SC4Radio station pack") { Patterns = new[] { "*.sc4radio" } } },
        });

        var path = file?.TryGetLocalPath();
        if (path is null)
        {
            return;
        }

        try
        {
            var result = await Task.Run(() => RadioStationPack.CreateFromFolder(folder, path, bytes => RadioLogo.Normalize(bytes).Bytes));
            var document = ViewModel.OpenDocument(result.Path);
            document.IsRadioEditorMode = true;
            var counts = string.Join(", ", result.Counts.Select(c => $"{c.Value} {c.Key}"));
            document.SetStatusMessage($"Station pack created: {counts}{(result.Logo is null ? ", no logo" : ", logo " + result.Logo)}, {result.Size / 1048576.0:0.0} MB."
                                      + (result.Warnings.Count > 0 ? " " + string.Join(" ", result.Warnings) : string.Empty));
        }
        catch (Exception ex)
        {
            ViewModel.SelectedDocument?.SetStatusMessage($"Could not create the station pack: {ex.Message}");
        }
    }

    private async void OnDirectorySyncClick(object? sender, RoutedEventArgs e)
    {
        var document = ViewModel.SelectedDocument;
        if (document is null || !document.HasOpenFile)
        {
            return;
        }

        var dialog = new DirectoryDialog(new DirectoryDialogViewModel(document));
        await dialog.ShowDialog(this);
    }

    // ---------------------------------------------------------------
    // Save/Save As/Export/Import/Options - act on SelectedDocument (the active tab), same as
    // "New"/"Open" above. Used to be duplicated per-tab in Views/DbpfWorkspaceView's own
    // toolbar; consolidated up here so every file-operation button lives in one single place
    // regardless of which tab is active.
    // ---------------------------------------------------------------

    private void OnSaveClick(object? sender, RoutedEventArgs e) => ViewModel.SelectedDocument?.SaveInPlace();

    private async void OnSaveAsClick(object? sender, RoutedEventArgs e)
    {
        var document = ViewModel.SelectedDocument;
        if (document is null)
        {
            return;
        }

        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save SC4 (DBPF) file as",
            SuggestedFileName = document.Service.CurrentPath is { } currentPath ? Path.GetFileName(currentPath)
                : document.IsRadioPack ? "New Station" + RadioStationPack.Extension : "new_package.dat",
            FileTypeChoices = new List<FilePickerFileType> { FilePickerTypes.Packages, FilePickerFileTypes.All },
        });

        var path = file?.TryGetLocalPath();
        if (path is null)
        {
            return;
        }

        document.SaveToPath(path);
    }

    private async void OnExportSelectedClick(object? sender, RoutedEventArgs e)
    {
        var document = ViewModel.SelectedDocument;
        if (document?.SelectedEntry is null)
        {
            return;
        }

        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export entry as...",
            SuggestedFileName = document.SuggestedExportFileName,
        });

        var path = file?.TryGetLocalPath();
        if (path is null)
        {
            return;
        }

        document.ExportSelectedEntry(path);
    }

    private async void OnImportIntoSelectedClick(object? sender, RoutedEventArgs e)
    {
        var document = ViewModel.SelectedDocument;
        if (document?.SelectedEntry is null)
        {
            return;
        }

        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import file into selected entry",
            AllowMultiple = false,
        });

        var path = files.FirstOrDefault()?.TryGetLocalPath();
        if (path is null)
        {
            return;
        }

        document.ImportIntoSelectedEntry(path);
    }

    private async void OnExportAllClick(object? sender, RoutedEventArgs e)
    {
        var document = ViewModel.SelectedDocument;
        if (document is null)
        {
            return;
        }

        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Choose the folder to export all entries to",
            AllowMultiple = false,
        });

        var path = folders.FirstOrDefault()?.TryGetLocalPath();
        if (path is null)
        {
            return;
        }

        if (await ConfirmDialog.AskToReplaceAsync(this, EntryExporter.ExistingFiles(document.Service.Entries, path).Count))
        {
            document.ExportAllEntries(path, overwrite: true);
        }
    }

    private async void OnOpenOptionsClick(object? sender, RoutedEventArgs e)
    {
        var document = ViewModel.SelectedDocument;
        if (document is null)
        {
            return;
        }

        var dialogVm = new OptionsDialogViewModel(
            document.AppOptionsService,
            document.AppOptions,
            document.ThemeService,
            document.LocalizationService);

        var dialog = new OptionsDialog(
            dialogVm,
            document.PropertySourceService,
            registry => document.SetPropertyRegistry(registry),
            document.UiElementIndex,
            document.AppOptions.Sc4InstallFolder,
            document.AppOptions.PluginsFolder);

        await dialog.ShowDialog(this);

        // Options may have just changed the Plugins and/or SC4 installation folder paths -
        // rescan the Navigator so the new/corrected paths show up without needing a restart.
        ViewModel.RefreshNavigatorRoots();

        // Same for the automatic UI Elements index (see App.axaml.cs/UiElementIndexService) -
        // otherwise it would stay empty (or stale) until the app is restarted if this is the
        // first time either folder gets set. Its own on-disk cache means files that haven't
        // actually changed since the last scan are skipped, not fully reparsed.
        _ = document.UiElementIndex.RefreshAsync(new[] { document.AppOptions.Sc4InstallFolder, document.AppOptions.PluginsFolder });
    }

    private async void OnOpenMcpServerClick(object? sender, RoutedEventArgs e)
    {
        var document = ViewModel.SelectedDocument;
        if (document is null)
        {
            return;
        }

        var dialogVm = new McpServerDialogViewModel(document.AppOptions, document.AppOptionsService);
        var dialog = new McpServerDialog(dialogVm);
        await dialog.ShowDialog(this);
    }
}
