using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using SC4ModdingSuite.Models;
using SC4ModdingSuite.Views;

namespace SC4ModdingSuite.ViewModels;

/// <summary>
/// S3D editor: the VERT/INDX/PRIM grids of the group being edited.
/// </summary>
public sealed partial class MainWindowViewModel
{
    private void InitializeS3DGeometryCommands()
    {
        AddS3DVertexCommand = new RelayCommand(_ => AddS3DVertexPoints(), _ => SelectedS3DModel is { } vm1 && S3DEditGroupIndex < vm1.VertexBlocks.Count);
        AddS3DIndexCommand = new RelayCommand(_ => AddS3DIndexTriangles(), _ => SelectedS3DModel is { } im1 && S3DEditGroupIndex < im1.IndexBlocks.Count);
        AddS3DPrimCommand = new RelayCommand(_ => AddS3DPrimRow(), _ => SelectedS3DModel is { } pm1 && S3DEditGroupIndex < pm1.PrimBlocks.Count);
        AddS3DGroupCommand = new RelayCommand(_ => AddS3DGroup(), _ => SelectedS3DModel is not null);
        DeleteS3DGroupCommand = new RelayCommand(_ => DeleteS3DGroup(), _ => SelectedS3DModel is { } dm1 && S3DEditGroupIndex < dm1.VertexBlocks.Count);
        FlipS3DXyCommand = new RelayCommand(_ => FlipS3D('x', 'y'), _ => SelectedS3DModel is not null);
        FlipS3DXzCommand = new RelayCommand(_ => FlipS3D('x', 'z'), _ => SelectedS3DModel is not null);
        FlipS3DYzCommand = new RelayCommand(_ => FlipS3D('y', 'z'), _ => SelectedS3DModel is not null);
        RemapS3DIndicesCommand = new RelayCommand(_ => RemapS3DIndices(), _ => SelectedS3DModel is { } rm1 && S3DEditGroupIndex < rm1.IndexBlocks.Count);
        PickS3DTriangleCommand = new RelayCommand(param => OnS3DTrianglePicked(param as (int Group, int A, int B, int C)?));
    }

    // ---------------------------------------------------------------
    // S3D Editor: VERT/INDX/PRIM grid editors (Tab3DMVert/Indx/Prim equivalents - see
    // Models/S3DEditOps.cs for the actual mutation logic and S3DEditRowViewModels.cs for
    // the row wrappers bound to the DataGrids in MainWindow.axaml). All editing operates
    // on one "editing group" at a time (S3DEditGroupIndex), independent of the per-group
    // visibility toggles/animation playback above - editing always shows the raw VERT/
    // INDX/PRIM block content regardless of which animation frame is currently playing.
    // ---------------------------------------------------------------

    private int _s3DEditGroupIndex;
    public int S3DEditGroupIndex
    {
        get => _s3DEditGroupIndex;
        set
        {
            var clamped = Math.Max(0, value);
            if (SetField(ref _s3DEditGroupIndex, clamped))
            {
                RefreshS3DEditRows();
                S3DUVSelectedIndex = -1;
            }
        }
    }

    /// <summary>Highest valid <see cref="S3DEditGroupIndex"/> for the current model - the largest of the three (usually equal) block counts, so switching there and adding is always possible even if the arrays are momentarily uneven.</summary>
    public int S3DEditGroupMaxIndex =>
        SelectedS3DModel is { } model
            ? Math.Max(0, Math.Max(model.VertexBlocks.Count, Math.Max(model.IndexBlocks.Count, model.PrimBlocks.Count)) - 1)
            : 0;

    private int _s3DAddCount = 1;

    /// <summary>"N" - how many points/triangle rows/primitive rows the next Add click appends. Doubles as the single-vs-multiple control from the feature request: leave at 1 for a single add, raise it to add several at once.</summary>
    public int S3DAddCount
    {
        get => _s3DAddCount;
        set => SetField(ref _s3DAddCount, Math.Max(1, value));
    }

    public ObservableCollection<S3DVertexRowViewModel> S3DVertexRows { get; } = new();
    public ObservableCollection<S3DIndexRowViewModel> S3DIndexRows { get; } = new();
    public ObservableCollection<S3DPrimRowViewModel> S3DPrimRows { get; } = new();

    private S3DIndexRowViewModel? _selectedS3DIndexRow;

    /// <summary>Bound to the Indices DataGrid's SelectedItem - the grid->viewer half of the bidirectional selection link (see also <see cref="OnS3DTrianglePicked"/> for the viewer->grid half).</summary>
    public S3DIndexRowViewModel? SelectedS3DIndexRow
    {
        get => _selectedS3DIndexRow;
        set
        {
            if (SetField(ref _selectedS3DIndexRow, value))
            {
                S3DHighlightTriangle = value is null ? null : (S3DEditGroupIndex, value.T1, value.T2, value.T3);
            }
        }
    }

    private (int Group, int A, int B, int C)? _s3DHighlightTriangle;

    /// <summary>Bound (one-way, VM->view) to S3DViewerControl.HighlightTriangle - draws a highlighted outline over the selected/picked triangle.</summary>
    public (int Group, int A, int B, int C)? S3DHighlightTriangle
    {
        get => _s3DHighlightTriangle;
        private set => SetField(ref _s3DHighlightTriangle, value);
    }

    public RelayCommand AddS3DVertexCommand { get; private set; } = null!;
    public RelayCommand AddS3DIndexCommand { get; private set; } = null!;
    public RelayCommand AddS3DPrimCommand { get; private set; } = null!;
    public RelayCommand AddS3DGroupCommand { get; private set; } = null!;
    public RelayCommand DeleteS3DGroupCommand { get; private set; } = null!;
    public RelayCommand FlipS3DXyCommand { get; private set; } = null!;
    public RelayCommand FlipS3DXzCommand { get; private set; } = null!;
    public RelayCommand FlipS3DYzCommand { get; private set; } = null!;
    public RelayCommand RemapS3DIndicesCommand { get; private set; } = null!;

    /// <summary>Invoked by S3DViewerControl.PickCommand on a plain click (see S3DViewerControl.OnPointerReleased) - the viewer->grid half of the selection link.</summary>
    public RelayCommand PickS3DTriangleCommand { get; private set; } = null!;

    /// <summary>Rebuilds the three grids' row collections from the current model's editing group - called on load/merge/3DS-import (group content/count can change) and whenever <see cref="S3DEditGroupIndex"/> changes. A single-cell edit inside a row (e.g. typing a new X) does NOT call this - it only repaints the viewer (see the row ViewModels' onChanged callback), so the grids don't lose their scroll position/selection on every keystroke.</summary>
    private void RefreshS3DEditRows()
    {
        S3DVertexRows.Clear();
        S3DIndexRows.Clear();
        S3DPrimRows.Clear();
        SelectedS3DIndexRow = null;

        if (SelectedS3DModel is { } model)
        {
            var g = S3DEditGroupIndex;

            if (g < model.VertexBlocks.Count)
            {
                var block = model.VertexBlocks[g];
                for (var i = 0; i < block.Positions.Count; i++)
                {
                    S3DVertexRows.Add(new S3DVertexRowViewModel(block, i, OnS3DGeometryEdited));
                }
            }

            if (g < model.IndexBlocks.Count)
            {
                var block = model.IndexBlocks[g];
                var triCount = block.Indices.Count / 3;
                for (var i = 0; i < triCount; i++)
                {
                    S3DIndexRows.Add(new S3DIndexRowViewModel(block, i, OnS3DGeometryEdited));
                }
            }

            if (g < model.PrimBlocks.Count)
            {
                var block = model.PrimBlocks[g];
                for (var i = 0; i < block.Primitives.Count; i++)
                {
                    S3DPrimRows.Add(new S3DPrimRowViewModel(block, i, OnS3DGeometryEdited));
                }
            }
        }

        OnPropertyChanged(nameof(S3DEditGroupMaxIndex));

        // UV Editor operates on the same "editing group" as the Vertices/Indices grids
        // above - re-notify its bound block references here too, one place instead of at
        // every RefreshS3DEditRows() call site (load/merge/3DS-import/group index change).
        OnPropertyChanged(nameof(S3DUVVertexBlock));
        OnPropertyChanged(nameof(S3DUVIndexBlock));

        foreach (var command in new[]
                 {
                     AddS3DVertexCommand, AddS3DIndexCommand, AddS3DPrimCommand, AddS3DGroupCommand, DeleteS3DGroupCommand,
                     FlipS3DXyCommand, FlipS3DXzCommand, FlipS3DYzCommand, RemapS3DIndicesCommand,
                 })
        {
            command.RaiseCanExecuteChanged();
        }
    }

    private void OnS3DGeometryEdited() => ForceS3DViewerRefresh();

    private void AddS3DVertexPoints()
    {
        if (SelectedS3DModel is not { } model || S3DEditGroupIndex >= model.VertexBlocks.Count)
        {
            return;
        }

        S3DEditOps.AddVertexPoints(model.VertexBlocks[S3DEditGroupIndex], S3DAddCount);
        RefreshS3DEditRows();
        ForceS3DViewerRefresh();
        StatusMessage = $"Added {S3DAddCount} point(s) to group {S3DEditGroupIndex}.";
    }

    /// <summary>"Delete point (single or multiple)" - called from MainWindow.axaml.cs with the Vertices grid's currently selected row indices.</summary>
    public void DeleteS3DVertexPoints(IReadOnlyList<int> indices)
    {
        if (SelectedS3DModel is not { } model || S3DEditGroupIndex >= model.VertexBlocks.Count || indices.Count == 0)
        {
            return;
        }

        S3DEditOps.RemoveVertexPoints(model.VertexBlocks[S3DEditGroupIndex], indices);
        RefreshS3DEditRows();
        ForceS3DViewerRefresh();
        StatusMessage = $"Deleted {indices.Count} point(s) from group {S3DEditGroupIndex}.";
    }

    private void AddS3DIndexTriangles()
    {
        if (SelectedS3DModel is not { } model || S3DEditGroupIndex >= model.IndexBlocks.Count)
        {
            return;
        }

        S3DEditOps.AddIndexTriangles(model.IndexBlocks[S3DEditGroupIndex], S3DAddCount);
        RefreshS3DEditRows();
        ForceS3DViewerRefresh();
        StatusMessage = $"Added {S3DAddCount} triangle row(s) to group {S3DEditGroupIndex}.";
    }

    public void DeleteS3DIndexTriangles(IReadOnlyList<int> rowIndices)
    {
        if (SelectedS3DModel is not { } model || S3DEditGroupIndex >= model.IndexBlocks.Count || rowIndices.Count == 0)
        {
            return;
        }

        S3DEditOps.RemoveIndexTriangles(model.IndexBlocks[S3DEditGroupIndex], rowIndices);
        RefreshS3DEditRows();
        ForceS3DViewerRefresh();
        StatusMessage = $"Deleted {rowIndices.Count} triangle row(s) from group {S3DEditGroupIndex}.";
    }

    private void AddS3DPrimRow()
    {
        if (SelectedS3DModel is not { } model || S3DEditGroupIndex >= model.PrimBlocks.Count)
        {
            return;
        }

        for (var i = 0; i < S3DAddCount; i++)
        {
            S3DEditOps.AddPrimRow(model.PrimBlocks[S3DEditGroupIndex]);
        }

        RefreshS3DEditRows();
        ForceS3DViewerRefresh();
        StatusMessage = $"Added {S3DAddCount} primitive row(s) to group {S3DEditGroupIndex}.";
    }

    public void DeleteS3DPrimRows(IReadOnlyList<int> rowIndices)
    {
        if (SelectedS3DModel is not { } model || S3DEditGroupIndex >= model.PrimBlocks.Count || rowIndices.Count == 0)
        {
            return;
        }

        S3DEditOps.RemovePrimRows(model.PrimBlocks[S3DEditGroupIndex], rowIndices);
        RefreshS3DEditRows();
        ForceS3DViewerRefresh();
        StatusMessage = $"Deleted {rowIndices.Count} primitive row(s) from group {S3DEditGroupIndex}.";
    }

    private void AddS3DGroup()
    {
        if (SelectedS3DModel is not { } model)
        {
            return;
        }

        S3DEditOps.AddGroup(model);
        S3DEditGroupIndex = model.VertexBlocks.Count - 1;
        RefreshS3DGroupToggles();
        RefreshS3DEditRows();
        ForceS3DViewerRefresh();
        StatusMessage = "Added a new empty group.";
    }

    private void DeleteS3DGroup()
    {
        if (SelectedS3DModel is not { } model)
        {
            return;
        }

        var g = S3DEditGroupIndex;
        if (g < 0 || g >= model.VertexBlocks.Count)
        {
            return;
        }

        var hadAnimation = model.Animation.Meshes.Count > 0;
        S3DEditOps.RemoveGroup(model, g);
        S3DEditGroupIndex = Math.Max(0, g - 1);
        RefreshS3DGroupToggles();
        RefreshS3DEditRows();
        ForceS3DViewerRefresh();
        StatusMessage = hadAnimation
            ? $"Deleted group {g}. Note: this model has animation data - frame block references were not renumbered, check the ANIM chunk before saving."
            : $"Deleted group {g}.";
    }

    private void FlipS3D(char axisA, char axisB)
    {
        if (SelectedS3DModel is not { } model)
        {
            return;
        }

        S3DEditOps.FlipAxes(model, axisA, axisB);
        RefreshS3DEditRows();
        ForceS3DViewerRefresh();
        StatusMessage = $"Flipped {char.ToUpperInvariant(axisA)}{char.ToUpperInvariant(axisB)} across every group.";
    }

    private void RemapS3DIndices()
    {
        if (SelectedS3DModel is not { } model || S3DEditGroupIndex >= model.IndexBlocks.Count || S3DEditGroupIndex >= model.VertexBlocks.Count)
        {
            return;
        }

        var vertexCount = model.VertexBlocks[S3DEditGroupIndex].Positions.Count;
        var fixedCount = S3DEditOps.RemapIndices(model.IndexBlocks[S3DEditGroupIndex], vertexCount);
        RefreshS3DEditRows();
        ForceS3DViewerRefresh();
        StatusMessage = fixedCount > 0
            ? $"Remapped {fixedCount} out-of-range index/indices in group {S3DEditGroupIndex} to the valid [0, {vertexCount}) range."
            : $"All indices in group {S3DEditGroupIndex} already reference valid vertices - nothing to remap.";
    }

    /// <summary>Viewer->grid half of the selection link: a plain click in the S3DViewerControl picked this triangle (or missed everything, if null). See MainWindow.axaml's S3DViewerControl.PickCommand binding.</summary>
    private void OnS3DTrianglePicked((int Group, int A, int B, int C)? picked)
    {
        if (picked is not { } p)
        {
            SelectedS3DIndexRow = null;
            S3DHighlightTriangle = null;
            return;
        }

        if (p.Group != S3DEditGroupIndex)
        {
            S3DEditGroupIndex = p.Group;
        }

        var match = S3DIndexRows.FirstOrDefault(r =>
        {
            var set = new HashSet<int> { r.T1, r.T2, r.T3 };
            return set.Count == 3 && set.Contains(p.A) && set.Contains(p.B) && set.Contains(p.C);
        });

        if (match is not null)
        {
            SelectedS3DIndexRow = match;
        }
        else
        {
            SelectedS3DIndexRow = null;
            S3DHighlightTriangle = (p.Group, p.A, p.B, p.C);
            StatusMessage = "Picked triangle is part of a strip/fan primitive, so no single Indices grid row matches it exactly (same limitation Ilive Reader's own index grid has for non-triangle-list primitives) - highlighted in the viewer only.";
        }
    }
}
