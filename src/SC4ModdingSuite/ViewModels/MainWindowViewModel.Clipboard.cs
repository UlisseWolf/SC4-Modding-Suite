using System;
using System.Collections.Generic;
using System.Linq;
using csDBPF;
using SC4ModdingSuite.Models;

namespace SC4ModdingSuite.ViewModels;

/// <summary>
/// Copy and paste of entries and TGIs. The clipboard itself belongs to the view; these methods
/// only build and read its text.
/// </summary>
public sealed partial class MainWindowViewModel
{
    // ---------------------------------------------------------------
    // Copy/paste (full entries and TGI-only) - lets entries be transferred between two
    // different package files opened in separate sessions of the app (via the system
    // clipboard), since this app edits one file at a time. Actual clipboard I/O happens in
    // MainWindow.axaml.cs (which has access to Avalonia's IClipboard); these methods only
    // deal in plain strings so the ViewModel stays clipboard-API-agnostic.
    // ---------------------------------------------------------------

    /// <summary>Builds the clipboard text for "Copy" (full entries) over the given selection.</summary>
    public string? BuildEntriesClipboardText(IReadOnlyCollection<EntryItemViewModel> selected) =>
        selected.Count == 0 ? null : EntryClipboard.SerializeEntries(selected.Select(s => s.Entry));

    /// <summary>Builds the clipboard text for "Copy TGI" over the given selection.</summary>
    public string? BuildTgiClipboardText(IReadOnlyCollection<EntryItemViewModel> selected) =>
        selected.Count == 0 ? null : EntryClipboard.SerializeTgiOnly(selected.Select(s => s.Entry.TGI));

    /// <summary>
    /// Pastes entries previously copied with "Copy" (possibly from a different package
    /// opened in another session) into the currently open package as new entries, keeping
    /// their original TGI and content. Entries whose concrete type can no longer be
    /// resolved/constructed are skipped and counted separately rather than aborting the
    /// whole paste. New entries go right after <paramref name="insertAfter"/> (the
    /// selected entry), keeping their copied order, or at the end when nothing is selected.
    /// A pasted TGI that already exists in this package replaces that entry where it is.
    /// </summary>
    /// <returns>The pasted entries, so the view can select them.</returns>
    public IReadOnlyList<EntryItemViewModel> PasteEntriesFromClipboardText(string? clipboardText, EntryItemViewModel? insertAfter = null)
    {
        var pasted = new List<EntryItemViewModel>();
        var payloads = EntryClipboard.TryDeserializeEntries(clipboardText);
        if (payloads is null)
        {
            StatusMessage = "Clipboard doesn't contain entries copied from SC4 Modding Suite.";
            return pasted;
        }

        if (!HasOpenFile)
        {
            StatusMessage = "Open or create a package before pasting entries into it.";
            return pasted;
        }

        var failed = 0;
        var anchor = insertAfter is not null && Entries.Contains(insertAfter) ? insertAfter : null;

        foreach (var payload in payloads)
        {
            try
            {
                if (PasteEntry(payload, ref anchor) is { } newVm)
                {
                    pasted.Add(newVm);
                }
                else
                {
                    failed++;
                }
            }
            catch
            {
                failed++;
            }
        }

        RefreshDisplayedEntries();
        StatusMessage = failed == 0
            ? $"Pasted {pasted.Count} entry(ies) (remember to save)."
            : $"Pasted {pasted.Count} entry(ies), {failed} skipped (remember to save).";
        return pasted;
    }

    /// <summary>
    /// Adds one pasted entry to the package and to the list. <paramref name="anchor"/> is the
    /// row it goes after; it moves on to the new row, so several entries keep their copied order.
    /// </summary>
    /// <returns>The new row, or null if the entry's type can't be created.</returns>
    private EntryItemViewModel? PasteEntry(ClipboardEntryPayload payload, ref EntryItemViewModel? anchor)
    {
        var tgi = TgiFactory.Exact(EntryClipboard.ParseHex(payload.TypeHex), EntryClipboard.ParseHex(payload.GroupHex), EntryClipboard.ParseHex(payload.InstanceHex));
        var bytes = Convert.FromBase64String(payload.DataBase64);
        var existing = Entries.FirstOrDefault(vm => vm.Entry.TGI.IsExactly(tgi));
        if (_service.AddEntryFromClipboard(payload.TypeName, tgi, bytes, anchor?.Entry) is not { } newEntry)
        {
            return null;
        }

        var newVm = new EntryItemViewModel(newEntry);
        if (existing is not null)
        {
            // Same TGI already in this package: the service replaced it in place, so swap the
            // row in place too instead of leaving a stale duplicate.
            Entries[Entries.IndexOf(existing)] = newVm;
            if (ReferenceEquals(anchor, existing))
            {
                anchor = newVm;
            }
        }
        else if (anchor is not null)
        {
            Entries.Insert(Entries.IndexOf(anchor) + 1, newVm);
            anchor = newVm;
        }
        else
        {
            Entries.Add(newVm);
        }

        return newVm;
    }

    /// <summary>
    /// Applies a TGI previously copied with "Copy TGI" to the currently selected entry -
    /// the paste target is always a single entry (a TGI must stay unique), unlike full
    /// entry paste which can add several at once.
    /// </summary>
    public void PasteTgiFromClipboardText(string? clipboardText)
    {
        if (SelectedEntry is null)
        {
            StatusMessage = "Select an entry first to paste a TGI onto it.";
            return;
        }

        var parsed = EntryClipboard.TryParseSingleTgi(clipboardText);
        if (parsed is null)
        {
            StatusMessage = "Clipboard doesn't contain a TGI copied from SC4 Modding Suite.";
            return;
        }

        NewTypeText = $"0x{parsed.Value.Type:X8}";
        NewGroupText = $"0x{parsed.Value.Group:X8}";
        NewInstanceText = $"0x{parsed.Value.Instance:X8}";
        RandomizeGroup = false;
        RandomizeInstance = false;
        ApplyTgiEdit(randomizeGroup: false, randomizeInstance: false);
    }

    /// <summary>
    /// "Select Clipboard List" - resolves a previously "Copy TGI"-ed list of TGIs back to
    /// the matching entries currently loaded in this document, for the View (which owns the
    /// actual ListBox selection) to re-select. Entries not found in this document are
    /// silently skipped and counted in <see cref="StatusMessage"/>.
    /// </summary>
    public IReadOnlyList<EntryItemViewModel> GetEntriesMatchingClipboardTgiList(string? clipboardText)
    {
        var requested = EntryClipboard.TryParseTgiList(clipboardText);
        if (requested.Count == 0)
        {
            StatusMessage = "Clipboard doesn't contain a TGI list copied from SC4 Modding Suite.";
            return Array.Empty<EntryItemViewModel>();
        }

        var matches = new List<EntryItemViewModel>();
        foreach (var (type, group, instance) in requested)
        {
            var match = Entries.FirstOrDefault(e =>
                e.Entry.TGI.TypeID == type && e.Entry.TGI.GroupID == group && e.Entry.TGI.InstanceID == instance);
            if (match is not null)
            {
                matches.Add(match);
            }
        }

        StatusMessage = matches.Count == requested.Count
            ? $"Selected {matches.Count} entr{(matches.Count == 1 ? "y" : "ies")} from the clipboard TGI list."
            : $"Selected {matches.Count} of {requested.Count} entr(y/ies) from the clipboard TGI list - the rest aren't in this file.";

        return matches;
    }
}
