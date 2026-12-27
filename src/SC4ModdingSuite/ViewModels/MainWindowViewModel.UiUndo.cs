using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using SC4ModdingSuite.Models;

namespace SC4ModdingSuite.ViewModels;

/// <summary>
/// UI editor: UNDO and REDO. The history itself is <see cref="UiEditHistory"/>; it belongs to
/// the layout being edited, and starts again when another one is read from its entry.
/// </summary>
public sealed partial class MainWindowViewModel
{
    private UiEditHistory? _uiHistory;

    public RelayCommand UndoUiCommand { get; private set; } = null!;
    public RelayCommand RedoUiCommand { get; private set; } = null!;

    private void InitializeUiUndoCommands()
    {
        UndoUiCommand = new RelayCommand(_ => StepUiHistory(history => history.Undo()), _ => _uiHistory is { CanUndo: true });
        RedoUiCommand = new RelayCommand(_ => StepUiHistory(history => history.Redo()), _ => _uiHistory is { CanRedo: true });
    }

    private void StartUiHistory()
    {
        _uiHistory = _uiRoot is null ? null : new UiEditHistory(_uiRoot);
        RaiseUiUndoCanExecuteChanged();
    }

    /// <summary>Called after every edit; does nothing if the layout is still the same.</summary>
    private void RecordUiEdit(UiLegacyProp? property = null)
    {
        _uiHistory?.Record(property, Environment.TickCount64);
        RaiseUiUndoCanExecuteChanged();
    }

    private void StepUiHistory(Func<UiEditHistory, bool> step)
    {
        // Emptied first, so the properties are not followed while they are being put back: each
        // of them would be recorded as a new edit of a half-restored layout.
        UiProperties.Clear();
        if (_uiHistory is null || _uiRoot is null || !step(_uiHistory))
        {
            RefreshUiProperties();
            return;
        }

        SyncUiTree(UiRootNodes, _uiRoot.Children);
        SelectedUiNode = SelectedUiNode is { } selected ? FindUiNodeViewModel(selected.Node) : null;
        RefreshUiProperties();
        RefreshUiPreview();
    }

    /// <summary>
    /// Makes the rows of the tree follow the elements again. Rows that stay are kept, because
    /// each one knows whether it is selected, expanded and shown in the preview. Edits only add
    /// and remove elements, so those that stay are always in the same order.
    /// </summary>
    private void SyncUiTree(ObservableCollection<UiLegacyNodeViewModel> rows, IReadOnlyList<UiLegacyNode> nodes)
    {
        foreach (var gone in rows.Where(row => !nodes.Contains(row.Node)).ToList())
        {
            rows.Remove(gone);
        }

        for (var i = 0; i < nodes.Count; i++)
        {
            if (i == rows.Count || rows[i].Node != nodes[i])
            {
                rows.Insert(i, new UiLegacyNodeViewModel(nodes[i], RefreshUiPreview));
                continue;
            }

            rows[i].RefreshLabels();
            SyncUiTree(rows[i].Children, nodes[i].Children);
        }
    }

    private void RaiseUiUndoCanExecuteChanged()
    {
        UndoUiCommand.RaiseCanExecuteChanged();
        RedoUiCommand.RaiseCanExecuteChanged();
    }
}
