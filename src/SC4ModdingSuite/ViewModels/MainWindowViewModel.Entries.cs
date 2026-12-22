using System;
using System.Collections.Generic;
using System.Linq;
using csDBPF;
using SC4ModdingSuite.Models;

namespace SC4ModdingSuite.ViewModels;

/// <summary>
/// The entry list: sorting, filtering by editor mode, TGI editing, removing and replacing entries.
/// </summary>
public sealed partial class MainWindowViewModel
{
    private void InitializeEntriesCommands()
    {
        RemoveSelectedCommand = new RelayCommand(_ => RemoveSelected(), _ => SelectedEntry is not null);
        ApplyTgiCommand = new RelayCommand(_ => ApplyTgiEdit(), _ => SelectedEntry is not null);
        RandomizeBothCommand = new RelayCommand(_ => RandomizeBoth(), _ => SelectedEntry is not null);
        SortEntriesCommand = new RelayCommand(param => SortEntriesBy((EntrySortColumn)param!));
    }

    // ---------------------------------------------------------------
    // Entries (TGI) list sorting - clickable column headers, same interaction as Ilive
    // Reader's own Workspace entry list (reader/WorkspaceList.cpp, CWorkspaceBarList):
    // clicking a header sorts by that field; clicking the same header again reverses
    // direction. Ilive Reader's own sortable columns are Type/Group/Instance plus file
    // size/offset/compression, which this app doesn't expose as columns; EntryType (the
    // classified label like "FSH_BASE_OVERLAY") is this app's own addition, since Ilive
    // Reader only shows an icon there.
    // ---------------------------------------------------------------

    private EntrySortColumn _entrySortColumn = EntrySortColumn.None;
    public EntrySortColumn EntrySortColumn
    {
        get => _entrySortColumn;
        private set => SetField(ref _entrySortColumn, value);
    }

    private bool _entrySortAscending = true;
    public bool EntrySortAscending
    {
        get => _entrySortAscending;
        private set => SetField(ref _entrySortAscending, value);
    }

    /// <summary>Bound by each of the four clickable "header" buttons above the entry list (TYPE/T/G/I).</summary>
    public RelayCommand SortEntriesCommand { get; private set; } = null!;

    public string EntrySortLabelType => "TYPE" + SortArrow(EntrySortColumn.Type);
    public string EntrySortLabelTypeId => "T" + SortArrow(EntrySortColumn.TypeId);
    public string EntrySortLabelGroupId => "G" + SortArrow(EntrySortColumn.GroupId);
    public string EntrySortLabelInstanceId => "I" + SortArrow(EntrySortColumn.InstanceId);

    private string SortArrow(EntrySortColumn column) =>
        EntrySortColumn != column ? string.Empty : EntrySortAscending ? " \u25B2" : " \u25BC";

    private void RaiseEntrySortLabelsChanged()
    {
        OnPropertyChanged(nameof(EntrySortLabelType));
        OnPropertyChanged(nameof(EntrySortLabelTypeId));
        OnPropertyChanged(nameof(EntrySortLabelGroupId));
        OnPropertyChanged(nameof(EntrySortLabelInstanceId));
    }

    private void SortEntriesBy(EntrySortColumn column)
    {
        if (EntrySortColumn == column)
        {
            EntrySortAscending = !EntrySortAscending;
        }
        else
        {
            EntrySortColumn = column;
            EntrySortAscending = true;
        }

        RaiseEntrySortLabelsChanged();
        RefreshDisplayedEntries();
    }

    private void ApplyEntrySort()
    {
        if (EntrySortColumn == EntrySortColumn.None || DisplayedEntries.Count < 2)
        {
            return;
        }

        Func<EntryItemViewModel, IComparable> keySelector = EntrySortColumn switch
        {
            EntrySortColumn.Type => vm => vm.EntryType,
            EntrySortColumn.TypeId => vm => vm.Entry.TGI.TypeID,
            EntrySortColumn.GroupId => vm => vm.Entry.TGI.GroupID,
            EntrySortColumn.InstanceId => vm => vm.Entry.TGI.InstanceID,
            _ => vm => vm.EntryType,
        };

        var sorted = EntrySortAscending
            ? DisplayedEntries.OrderBy(keySelector).ToList()
            : DisplayedEntries.OrderByDescending(keySelector).ToList();

        for (var i = 0; i < sorted.Count; i++)
        {
            var current = DisplayedEntries.IndexOf(sorted[i]);
            if (current != i)
            {
                DisplayedEntries.Move(current, i);
            }
        }
    }

    private void RefreshDisplayedEntries()
    {
        DisplayedEntries.Clear();

        foreach (var vm in Entries)
        {
            if (MatchesCurrentEditorMode(vm))
            {
                DisplayedEntries.Add(vm);
            }
        }

        ApplyEntrySort();
    }

    private bool MatchesCurrentEditorMode(EntryItemViewModel vm)
    {
        if (IsSc4EditorMode)
        {
            return true;
        }

        var tgi = vm.Entry.TGI;

        if (IsS3DEditorMode)
        {
            return tgi.TypeID == EntryTypeIds.S3D;
        }

        if (IsRadioEditorMode)
        {
            return RadioStationPack.IsPackType(tgi.TypeID);
        }

        if (IsLuaEditorMode)
        {
            return tgi.TypeID == EntryTypeIds.Lua;
        }

        if (IsUiEditorMode)
        {
            return tgi.TypeID == 0;
        }

        if (IsT21EditorMode)
        {
            return vm.Entry is DBPFEntryEXMP && tgi.GroupID == T21Constants.T21GroupId;
        }

        return true;
    }

    // --- Single-entry TGI edit fields - now surfaced from the TGI EDITOR... dialog
    // (TgiEditorDialog) rather than an always-visible inline panel; still live here since
    // they're what OnSelectedEntryChanged auto-populates from SelectedEntry. ---

    private string _newTypeText = "0x00000000";
    public string NewTypeText
    {
        get => _newTypeText;
        set => SetField(ref _newTypeText, value);
    }

    private string _newGroupText = "0x00000000";
    public string NewGroupText
    {
        get => _newGroupText;
        set => SetField(ref _newGroupText, value);
    }

    private string _newInstanceText = "0x00000000";
    public string NewInstanceText
    {
        get => _newInstanceText;
        set => SetField(ref _newInstanceText, value);
    }

    private bool _randomizeGroup;
    public bool RandomizeGroup
    {
        get => _randomizeGroup;
        set => SetField(ref _randomizeGroup, value);
    }

    private bool _randomizeInstance;
    public bool RandomizeInstance
    {
        get => _randomizeInstance;
        set => SetField(ref _randomizeInstance, value);
    }

    public RelayCommand RemoveSelectedCommand { get; private set; } = null!;
    public RelayCommand ApplyTgiCommand { get; private set; } = null!;
    public RelayCommand RandomizeBothCommand { get; private set; } = null!;

    /// <summary>
    /// Gives the selected entry new contents (its TGI stays the same), puts the new entry in
    /// its row and selects it. Every editor's "save into the entry" ends here; only the
    /// in-memory package changes, the main toolbar's Save/Save As writes it to disk.
    /// </summary>
    private EntryItemViewModel ReplaceSelectedEntryBytes(byte[] bytes)
    {
        var oldVm = SelectedEntry ?? throw new InvalidOperationException("No entry is selected.");
        var index = Entries.IndexOf(oldVm);
        var newVm = new EntryItemViewModel(_service.ReplaceEntryBytes(oldVm.Entry, bytes));
        if (index >= 0)
        {
            Entries[index] = newVm;
        }
        else
        {
            Entries.Add(newVm);
        }

        RefreshDisplayedEntries();
        SelectedEntry = newVm;
        return newVm;
    }

    // ---------------------------------------------------------------
    // Entry list / details / editing
    // ---------------------------------------------------------------

    /// <summary>
    /// Re-reads every entry from <see cref="Service"/> into <see cref="Entries"/>/
    /// <see cref="DisplayedEntries"/>. Public (not just used internally after Open/New) so
    /// tools that mutate <see cref="Service"/>.CurrentFile directly - e.g. the Merge dialog's
    /// "merge into this open document" mode - can refresh the list afterwards without going
    /// through OpenFile/CreateNewPackage.
    /// </summary>
    public void ReloadEntries()
    {
        Entries.Clear();
        foreach (var entry in _service.Entries)
        {
            Entries.Add(new EntryItemViewModel(entry));
        }
        RefreshDisplayedEntries();
        SelectedEntry = null;
        Details = "Select an entry from the list to see its details.";
        UpdateIsRadioPack();
    }

    private void RemoveSelected()
    {
        if (SelectedEntry is not null)
        {
            RemoveEntries(new[] { SelectedEntry });
        }
    }

    /// <summary>
    /// Deletes every given entry from the open package (entry list DELETE button, Delete
    /// key and right-click menu, plus the TGI Editor's DELETE ENTRY). Afterwards the row
    /// that took the first deleted row's place is selected, so repeated deletes walk down
    /// the list the way they do in a file manager.
    /// </summary>
    /// <returns>The entry now selected, or null if the list is empty.</returns>
    public EntryItemViewModel? RemoveEntries(IReadOnlyCollection<EntryItemViewModel> toRemove)
    {
        if (toRemove.Count == 0 || !HasOpenFile)
        {
            return SelectedEntry;
        }

        var firstDisplayIndex = toRemove
            .Select(vm => DisplayedEntries.IndexOf(vm))
            .Where(i => i >= 0)
            .DefaultIfEmpty(0)
            .Min();

        foreach (var vm in toRemove.ToList())
        {
            _service.RemoveEntry(vm.Entry);
            Entries.Remove(vm);
        }

        RefreshDisplayedEntries();
        SelectedEntry = DisplayedEntries.Count == 0
            ? null
            : DisplayedEntries[Math.Min(firstDisplayIndex, DisplayedEntries.Count - 1)];
        StatusMessage = $"Deleted {toRemove.Count} entr{(toRemove.Count == 1 ? "y" : "ies")} (remember to save to make the change permanent).";
        return SelectedEntry;
    }

    private void ApplyTgiEdit() => ApplyTgiEdit(RandomizeGroup, RandomizeInstance);

    private void RandomizeBoth() => ApplyTgiEdit(randomizeGroup: true, randomizeInstance: true);

    private void ApplyTgiEdit(bool randomizeGroup, bool randomizeInstance)
    {
        if (SelectedEntry is null)
        {
            return;
        }

        try
        {
            // Type ID is always taken literally from the text box: it is never randomized,
            // only Group/Instance support the "Casuale" checkbox.
            uint type = EntryClipboard.ParseHex(NewTypeText);
            uint group = randomizeGroup ? 0u : EntryClipboard.ParseHex(NewGroupText);
            uint instance = randomizeInstance ? 0u : EntryClipboard.ParseHex(NewInstanceText);

            var oldVm = SelectedEntry;
            var index = Entries.IndexOf(oldVm);

            // ChangeEntryTgi swaps in a brand-new DBPFEntry instance (TGI is read-only in
            // csDBPF), so the old EntryItemViewModel/entry reference is no longer part of
            // the package; replace it in the list instead of trying to refresh it in place.
            var newEntry = _service.ChangeEntryTgi(
                oldVm.Entry,
                type,
                group,
                instance,
                randomizeGroup,
                randomizeInstance);

            var newVm = new EntryItemViewModel(newEntry);
            if (index >= 0)
            {
                Entries[index] = newVm;
            }
            else
            {
                Entries.Add(newVm);
            }

            RefreshDisplayedEntries();
            SelectedEntry = newVm;
            RandomizeGroup = false;
            RandomizeInstance = false;

            StatusMessage =
                $"TGI updated -> T:{newVm.TypeHex} G:{newVm.GroupHex} I:{newVm.InstanceHex} (remember to save).";
        }
        catch (FormatException)
        {
            StatusMessage = "Invalid Type/Group/Instance: use a hex value, e.g. 0x1A2B3C4D.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error editing TGI: {ex.Message}";
        }
    }
}
