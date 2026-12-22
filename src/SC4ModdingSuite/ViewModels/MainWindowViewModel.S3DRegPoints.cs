using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using SC4ModdingSuite.Models;

namespace SC4ModdingSuite.ViewModels;

/// <summary>
/// S3D editor: registration points (REGP).
/// </summary>
public sealed partial class MainWindowViewModel
{
    private void InitializeS3DRegPointsCommands()
    {
        AddS3DRegPointCommand = new RelayCommand(_ => AddS3DRegPoint(), _ => SelectedS3DModel is not null);
        DeleteS3DRegPointCommand = new RelayCommand(_ => DeleteS3DRegPoint(), _ => SelectedS3DRegPoint is not null);
        AddS3DRegPointTransformCommand = new RelayCommand(_ => AddS3DRegPointTransform(), _ => SelectedS3DRegPoint is not null);
    }

    // ---------------------------------------------------------------
    // S3D Editor: REGP Editor. Neither Ilive Reader nor SC4ModdingSuite had a working editor
    // for this chunk before now - Ilive's own Tab3DMRegp.cpp exists but was never wired into
    // Form3DM::Display()'s tab list, so it's dead code that has never actually run; there is
    // no original UI behavior to port here. This is a fresh editor over the already-correct
    // S3DRegPointBlock/S3DRegPointTransform read/write support (S3DParser/S3DWriter), same
    // "master list -> selection -> detail list" shape as the Animation Editor (a reg point is
    // structurally the same thing as an animation mesh: a name plus one entry per frame).
    // ---------------------------------------------------------------

    public ObservableCollection<S3DRegPointRowViewModel> S3DRegPoints { get; } = new();

    private S3DRegPointRowViewModel? _selectedS3DRegPoint;
    public S3DRegPointRowViewModel? SelectedS3DRegPoint
    {
        get => _selectedS3DRegPoint;
        set
        {
            if (SetField(ref _selectedS3DRegPoint, value))
            {
                RefreshS3DRegPointTransforms();
                DeleteS3DRegPointCommand.RaiseCanExecuteChanged();
                AddS3DRegPointTransformCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>Transforms of <see cref="SelectedS3DRegPoint"/> only - empty when nothing is selected.</summary>
    public ObservableCollection<S3DRegPointTransformRowViewModel> S3DRegPointTransforms { get; } = new();

    public RelayCommand AddS3DRegPointCommand { get; private set; } = null!;
    public RelayCommand DeleteS3DRegPointCommand { get; private set; } = null!;
    public RelayCommand AddS3DRegPointTransformCommand { get; private set; } = null!;

    private void RefreshS3DRegPoints()
    {
        var previouslySelected = SelectedS3DRegPoint?.Block;
        S3DRegPoints.Clear();

        if (SelectedS3DModel is { } model)
        {
            foreach (var block in model.RegPoints)
            {
                S3DRegPoints.Add(new S3DRegPointRowViewModel(block, OnS3DRegPointEdited));
            }
        }

        SelectedS3DRegPoint = previouslySelected is null ? null : S3DRegPoints.FirstOrDefault(r => r.Block == previouslySelected);
    }

    private void RefreshS3DRegPointTransforms()
    {
        S3DRegPointTransforms.Clear();
        if (SelectedS3DRegPoint is { } row)
        {
            for (var i = 0; i < row.Block.Transforms.Count; i++)
            {
                S3DRegPointTransforms.Add(new S3DRegPointTransformRowViewModel(row.Block, i, OnS3DRegPointEdited));
            }
        }
    }

    private void OnS3DRegPointEdited() => ForceS3DViewerRefresh();

    private void AddS3DRegPoint()
    {
        if (SelectedS3DModel is not { } model)
        {
            return;
        }

        var block = new S3DRegPointBlock { Name = $"regp{model.RegPoints.Count}" };
        block.Transforms.Add(new S3DRegPointTransform { Orientation = new float[4] { 0, 0, 0, 1 } });
        model.RegPoints.Add(block);

        RefreshS3DRegPoints();
        OnS3DRegPointEdited();
        StatusMessage = "Added registration point - click APPLY/SAVE on the model to persist it.";
    }

    private void DeleteS3DRegPoint()
    {
        if (SelectedS3DModel is null || SelectedS3DRegPoint is not { } row)
        {
            return;
        }

        SelectedS3DModel.RegPoints.Remove(row.Block);

        RefreshS3DRegPoints();
        OnS3DRegPointEdited();
        StatusMessage = "Deleted registration point - click APPLY/SAVE on the model to persist it.";
    }

    private void AddS3DRegPointTransform()
    {
        if (SelectedS3DRegPoint is not { } row)
        {
            return;
        }

        row.Block.Transforms.Add(new S3DRegPointTransform { Orientation = new float[4] { 0, 0, 0, 1 } });

        RefreshS3DRegPoints();
        OnS3DRegPointEdited();
        StatusMessage = "Added transform - click APPLY/SAVE on the model to persist it.";
    }

    /// <summary>"DELETE" - removes the given transform rows from the selected reg point (multi-select, same convention as every other S3D Editor grid).</summary>
    public void DeleteS3DRegPointTransforms(IReadOnlyList<int> frameIndices)
    {
        if (SelectedS3DRegPoint is not { } row || frameIndices.Count == 0)
        {
            return;
        }

        foreach (var i in frameIndices.OrderByDescending(x => x))
        {
            if (i >= 0 && i < row.Block.Transforms.Count)
            {
                row.Block.Transforms.RemoveAt(i);
            }
        }

        RefreshS3DRegPoints();
        OnS3DRegPointEdited();
        StatusMessage = $"Deleted {frameIndices.Count} transform(s) - click APPLY/SAVE on the model to persist it.";
    }
}
