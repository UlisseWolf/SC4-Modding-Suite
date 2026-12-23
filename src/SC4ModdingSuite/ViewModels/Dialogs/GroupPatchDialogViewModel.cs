using System;
using System.Collections.Generic;
using System.Linq;
using csDBPF;
using SC4ModdingSuite.Models;

namespace SC4ModdingSuite.ViewModels;

/// <summary>
/// Backs the "Group Patch" dialog (Ilive Reader's DlgGroupPatch): applies one new Group ID
/// to every entry currently selected in the main list.
///
/// <para>
/// Scoped down from the original: Ilive Reader's version auto-discovered a lot's whole
/// "family" by walking Cohort parent-chain links (<c>DBPFEntryEXMP.ParentCohort</c> - see
/// <see cref="ExemplarEncodeWorkaround"/>) and a handful of hardcoded Exemplar property IDs
/// (User Visible Name 0x8A416A99, Description Key 0xCA416AB5, Default Plop Sound
/// 0xC9B93A56, Item Icon Key 0x8A2602B8, Query Exemplar GUID 0x2A499F85, Lot Resource Key
/// 0x2A57C516) to pull in every related sub-exemplar automatically. That auto-discovery
/// isn't reproduced here; the entry list's own Ctrl/Shift multi-select covers picking a
/// family manually instead.
/// </para>
/// </summary>
public sealed class GroupPatchDialogViewModel : ViewModelBase
{
    private readonly MainWindowViewModel _document;
    private readonly RepeatableEntryEdit _edit;

    public GroupPatchDialogViewModel(MainWindowViewModel document, IReadOnlyList<DBPFEntry> targetEntries)
    {
        _document = document;
        // The Directory has a fixed TGI and is written again at every save.
        _edit = new RepeatableEntryEdit(document.Service, targetEntries.Where(e => !e.TGI.IsExactly(DbpfWriter.DirectoryTgi)));

        // Only the group the entries already share is worth suggesting. Zero is a real group,
        // not "none", so it isn't offered as a default.
        var groups = _edit.Originals.Select(e => e.TGI.GroupID).Distinct().ToList();
        _newGroupHex = groups.Count == 1 ? $"0x{groups[0]:X8}" : string.Empty;
        ApplyCommand = new RelayCommand(_ => Apply(), _ => TargetCount > 0);
    }

    public int TargetCount => _edit.Originals.Count;

    private string _newGroupHex;
    public string NewGroupHex
    {
        get => _newGroupHex;
        set => SetField(ref _newGroupHex, value);
    }

    private string _statusMessage = string.Empty;
    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetField(ref _statusMessage, value);
    }

    public RelayCommand ApplyCommand { get; }

    private void Apply()
    {
        if (TargetCount == 0)
        {
            StatusMessage = "Select at least one entry in the main list first.";
            return;
        }

        if (string.IsNullOrWhiteSpace(NewGroupHex))
        {
            StatusMessage = "Type the new Group ID first.";
            return;
        }

        try
        {
            var newGroup = EntryClipboard.ParseHex(NewGroupHex);
            if (FirstClash(newGroup) is { } clash)
            {
                StatusMessage = $"Nothing was changed: more than one entry would become {clash.TypeID:X8}-{clash.GroupID:X8}-{clash.InstanceID:X8}.";
                return;
            }

            for (var i = 0; i < TargetCount; i++)
            {
                _edit.ChangeGroup(i, newGroup);
            }

            _document.ReloadEntries();
            StatusMessage = $"Patched Group ID on {TargetCount} entr{(TargetCount == 1 ? "y" : "ies")}.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error while patching: {ex.Message}";
        }
    }

    /// <summary>
    /// The first TGI that two entries would share after the change, or null: for example the
    /// languages of one LTEXT, which differ only by group.
    /// </summary>
    private TGI? FirstClash(uint newGroup)
    {
        var changing = _edit.Current.ToHashSet();
        var taken = _document.Service.Entries.Where(e => !changing.Contains(e))
            .Select(e => (e.TGI.TypeID, e.TGI.GroupID, e.TGI.InstanceID)).ToHashSet();
        foreach (var entry in _edit.Current)
        {
            if (!taken.Add((entry.TGI.TypeID, newGroup, entry.TGI.InstanceID)))
            {
                return TgiFactory.Exact(entry.TGI.TypeID, newGroup, entry.TGI.InstanceID);
            }
        }

        return null;
    }
}
