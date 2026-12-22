using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using csDBPF;
using SC4ModdingSuite.Models;

namespace SC4ModdingSuite.ViewModels;

/// <summary>
/// Opening and saving the package; exporting and importing entries.
/// </summary>
public sealed partial class MainWindowViewModel
{
    // ---------------------------------------------------------------
    // File operations (called from MainWindow code-behind after the
    // relevant Avalonia storage-provider dialog has produced a path).
    // ---------------------------------------------------------------

    public void OpenFile(string path)
    {
        try
        {
            _service.Open(path);
            ReloadEntries();
            WindowTitle = $"SC4 Modding Suite - {Path.GetFileName(path)}";
            StatusMessage = _service.IsCurrentFileProtected
                ? $"Opened: {path} ({Entries.Count} entries) — PROTECTED SC4 SYSTEM FILE: use \"Save As...\" to save changes."
                : $"Opened: {path} ({Entries.Count} entries)";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error opening file: {ex.Message}";
        }
        OnPropertyChanged(nameof(HasOpenFile));
        OnPropertyChanged(nameof(CanSaveInPlace));
    }

    public void CreateNewPackage()
    {
        _service.CreateNew();
        ReloadEntries();
        WindowTitle = "SC4 Modding Suite - (new file)";
        OnPropertyChanged(nameof(DocumentTitle));
        StatusMessage = "New empty DBPF package created.";
        OnPropertyChanged(nameof(HasOpenFile));
        OnPropertyChanged(nameof(CanSaveInPlace));
    }

    public void SaveInPlace()
    {
        try
        {
            _service.Save();
            StatusMessage = "File saved.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error while saving: {ex.Message}";
        }
    }

    public void SaveToPath(string path)
    {
        try
        {
            _service.SaveAs(path);
            WindowTitle = $"SC4 Modding Suite - {Path.GetFileName(path)}";
            OnPropertyChanged(nameof(DocumentTitle));
            StatusMessage = $"File saved to: {path}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error while saving: {ex.Message}";
        }
        OnPropertyChanged(nameof(CanSaveInPlace));
    }

    // ---------------------------------------------------------------
    // Import/export of individual entries (files inside the SC4 package)
    // ---------------------------------------------------------------

    /// <summary>Suggested filename for exporting the selected entry, e.g. for a save-file dialog.</summary>
    public string? SuggestedExportFileName =>
        SelectedEntry is null ? null
        : RadioStationPack.IsAudioType(SelectedEntry.Entry.TGI.TypeID)
          && RadioStationPack.ParseSongList(RadioSongListBytes()).TryGetValue(SelectedEntry.Entry.TGI.InstanceID, out var songName)
            ? songName
            : EntryExporter.FileNameFor(SelectedEntry.Entry);

    /// <summary>Exports the selected entry's raw bytes to <paramref name="filePath"/>.</summary>
    public void ExportSelectedEntry(string filePath)
    {
        if (SelectedEntry is null)
        {
            return;
        }

        try
        {
            EntryExporter.ExportEntryTo(SelectedEntry.Entry, filePath);
            StatusMessage = $"Entry exported to: {filePath}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error while exporting: {ex.Message}";
        }
    }

    /// <summary>Replaces the selected entry's raw bytes with the content of <paramref name="filePath"/>.</summary>
    public void ImportIntoSelectedEntry(string filePath)
    {
        if (SelectedEntry is null)
        {
            return;
        }

        try
        {
            var bytes = File.ReadAllBytes(filePath);
            var newVm = ReplaceSelectedEntryBytes(bytes);
            StatusMessage = $"Imported into {newVm.TypeHex}/{newVm.GroupHex}/{newVm.InstanceHex} from: {filePath} (remember to save).";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error while importing: {ex.Message}";
        }
    }

    /// <summary>Exports every entry currently in the package into <paramref name="folder"/>.</summary>
    public void ExportAllEntries(string folder)
    {
        try
        {
            var (succeeded, failed) = EntryExporter.ExportAll(_service.Entries, folder);
            StatusMessage = failed == 0
                ? $"{succeeded} entries exported to: {folder}"
                : $"{succeeded} entries exported, {failed} skipped (error), to: {folder}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error while exporting: {ex.Message}";
        }
    }

    /// <summary>
    /// Batch-exports the given entries' decoded (decompressed) bytes into <paramref name="folder"/>
    /// (Ilive Reader's "Save decoded file", ID_MENU_SAVEDECODEDFILE / <c>ExtractSelectedFiles(TRUE)</c>,
    /// but multi-select instead of one file-save-dialog per entry) - same underlying export
    /// (<see cref="EntryExporter.ExportAll"/>, with the matching ".TGI" companion file) as
    /// <see cref="ExportAllEntries"/>, just scoped to a chosen set of entries instead of the
    /// whole package.
    /// </summary>
    public void ExportSelectedEntriesDecoded(IReadOnlyCollection<DBPFEntry> entries, string folder)
    {
        if (entries.Count == 0)
        {
            return;
        }

        try
        {
            var (succeeded, failed) = EntryExporter.ExportAll(entries, folder);
            StatusMessage = failed == 0
                ? $"{succeeded} decoded entr(y/ies) exported to: {folder}"
                : $"{succeeded} decoded entr(y/ies) exported, {failed} skipped (error), to: {folder}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error while exporting: {ex.Message}";
        }
    }

    /// <summary>
    /// "EXPORT READABLE (TXT)...": writes each selected entry's content as human-readable
    /// text - one .txt file per entry, same TTTTTTTT-GGGGGGGG-IIIIIIII naming as every other
    /// export in this app - instead of raw bytes. For Exemplar/Cohort entries, this decodes
    /// every property to its name (via <see cref="PropertyRegistry"/>) and formatted
    /// value/array - the same text <see cref="EntryDescriber.Describe"/> builds for the
    /// Details panel, just written to a file. LTEXT/UI/FSH and everything else
    /// EntryDescriber knows how to summarize come along the same way; entries with no
    /// structured reader still get TGI/type/size rather than a blank file.
    /// </summary>
    public void ExportSelectedEntriesReadable(IReadOnlyCollection<DBPFEntry> entries, string folder)
    {
        if (entries.Count == 0)
        {
            return;
        }

        try
        {
            var succeeded = 0;
            var failed = 0;

            foreach (var entry in entries)
            {
                try
                {
                    var text = EntryDescriber.Describe(entry, PropertyRegistry);
                    var fileName = EntryExporter.BaseFileName(entry) + ".readable.txt";
                    File.WriteAllText(Path.Combine(folder, fileName), text);
                    succeeded++;
                }
                catch
                {
                    failed++;
                }
            }

            StatusMessage = failed == 0
                ? $"{succeeded} entr(y/ies) exported as readable text to: {folder}"
                : $"{succeeded} entr(y/ies) exported as readable text ({failed} skipped due to an error), to: {folder}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error while exporting readable text: {ex.Message}";
        }
    }

    /// <summary>
    /// Ilive Reader's "Save header as text" (ID_MENU_SAVEHEADER_TXT) wrote each selected
    /// entry's raw 20-byte on-disk index record as a hex byte dump to its own auto-named
    /// .hdr file. csDBPF doesn't expose that raw on-disk index record, so this writes the
    /// same information in a readable form instead - one line per entry (Type/Group/
    /// Instance/size in hex) into a single chosen file, covering every currently selected
    /// entry in one go rather than one file-save-dialog per entry.
    /// </summary>
    public void SaveSelectedEntryHeaders(IReadOnlyCollection<DBPFEntry> entries, string filePath)
    {
        if (entries.Count == 0)
        {
            return;
        }

        try
        {
            var sb = new StringBuilder();
            foreach (var entry in entries)
            {
                var tgi = entry.TGI;
                var size = entry.ByteData?.Length ?? 0;
                sb.AppendLine($"Type=0x{tgi.TypeID:X8} Group=0x{tgi.GroupID:X8} Instance=0x{tgi.InstanceID:X8} Size=0x{size:X8}");
            }

            File.WriteAllText(filePath, sb.ToString());
            StatusMessage = $"{entries.Count} entry header(s) saved to: {filePath}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error while saving headers: {ex.Message}";
        }
    }
}
