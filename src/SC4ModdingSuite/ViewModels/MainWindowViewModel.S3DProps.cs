using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using SC4ModdingSuite.Models;

namespace SC4ModdingSuite.ViewModels;

/// <summary>
/// S3D editor: the PROP chunk.
/// </summary>
public sealed partial class MainWindowViewModel
{
    private void InitializeS3DPropsCommands()
    {
        AddS3DPropCommand = new RelayCommand(_ => AddS3DProp(), _ => SelectedS3DModel is not null);
    }

    // ---------------------------------------------------------------
    // S3D Editor: PROP Editor (Tab3DMProp equivalent) - a flat grid of the PROP chunk's
    // arbitrary key/value string pairs (mesh index/frame number/key/value, ported from
    // TAB3DPROP_COL0..4). Ilive Reader's own tab only edits existing rows in place; Add/
    // Delete are added here since they were explicitly requested and cost nothing extra -
    // same immediate-commit convention as every other S3D Editor grid.
    // ---------------------------------------------------------------

    public ObservableCollection<S3DPropRowViewModel> S3DPropRows { get; } = new();

    public RelayCommand AddS3DPropCommand { get; private set; } = null!;

    private void RefreshS3DPropRows()
    {
        S3DPropRows.Clear();
        if (SelectedS3DModel is { } model)
        {
            foreach (var block in model.Props)
            {
                S3DPropRows.Add(new S3DPropRowViewModel(block, OnS3DAnimEdited));
            }
        }
    }

    private void AddS3DProp()
    {
        if (SelectedS3DModel is not { } model)
        {
            return;
        }

        model.Props.Add(new S3DPropBlock());
        RefreshS3DPropRows();
        OnS3DAnimEdited();
        StatusMessage = "Added PROP entry - click APPLY/SAVE on the model to persist it.";
    }

    /// <summary>"DELETE" - removes the given PROP rows (multi-select, same convention as the Geometry Editor's own row deletes).</summary>
    public void DeleteS3DProps(IReadOnlyList<int> rowIndices)
    {
        if (SelectedS3DModel is not { } model || rowIndices.Count == 0)
        {
            return;
        }

        foreach (var i in rowIndices.OrderByDescending(x => x))
        {
            if (i >= 0 && i < model.Props.Count)
            {
                model.Props.RemoveAt(i);
            }
        }

        RefreshS3DPropRows();
        OnS3DAnimEdited();
        StatusMessage = $"Deleted {rowIndices.Count} PROP entry(ies) - click APPLY/SAVE on the model to persist it.";
    }
}
