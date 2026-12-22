using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using SC4ModdingSuite.Models;

namespace SC4ModdingSuite.ViewModels;

/// <summary>
/// S3D editor: animation meshes and frames.
/// </summary>
public sealed partial class MainWindowViewModel
{
    private void InitializeS3DAnimationCommands()
    {
        AddS3DAnimMeshCommand = new RelayCommand(_ => AddS3DAnimMesh(), _ => SelectedS3DModel is not null);
        DeleteS3DAnimMeshCommand = new RelayCommand(_ => DeleteS3DAnimMesh(), _ => SelectedS3DAnimMesh is not null);
        AddS3DAnimFrameCommand = new RelayCommand(_ => AddS3DAnimFrame(), _ => SelectedS3DAnimMesh is not null);
    }

    // ---------------------------------------------------------------
    // S3D Editor: Animation Editor (Tab3DMAnim equivalent). FrameRate/AnimMode/Displacement
    // edit the model's single Animation header directly; the mesh list below edits
    // Animation.Meshes (name/flags) and, per selected mesh, its per-frame VERT/INDX/PRIM/
    // MATS block mapping (Tab3DMAnim's tree grid, flattened here into a mesh list plus a
    // linked frame list for whichever mesh is selected - same "master list -> selection ->
    // detail list" shape as the Material Editor's material/texture split). Everything
    // commits immediately into SelectedS3DModel, same deferred "APPLY/SAVE persists it"
    // convention as the Geometry/Material editors.
    // ---------------------------------------------------------------

    public int S3DAnimFrameRate
    {
        get => SelectedS3DModel?.Animation.FrameRate ?? 0;
        set
        {
            if (SelectedS3DModel is { } model)
            {
                model.Animation.FrameRate = (ushort)Math.Clamp(value, 0, ushort.MaxValue);
                OnPropertyChanged();
            }
        }
    }

    /// <summary>Setting this pads/truncates every mesh's frame list to match, exactly like Ilive Reader's Tab3DMAnim::OnKillfocusframe.</summary>
    public int S3DAnimFrameCount
    {
        get => SelectedS3DModel?.Animation.FrameCount ?? 0;
        set
        {
            if (SelectedS3DModel is not { } model)
            {
                return;
            }

            var count = Math.Clamp(value, 0, ushort.MaxValue);
            foreach (var mesh in model.Animation.Meshes)
            {
                while (mesh.Frames.Count < count) mesh.Frames.Add(new S3DAnimFrame());
                while (mesh.Frames.Count > count) mesh.Frames.RemoveAt(mesh.Frames.Count - 1);
            }

            model.Animation.FrameCount = (ushort)count;
            OnPropertyChanged();
            RefreshS3DAnimMeshes();
            RefreshS3DGroupToggles();
            OnS3DAnimEdited();
        }
    }

    public double S3DAnimDisplacement
    {
        get => SelectedS3DModel?.Animation.Displacement ?? 0;
        set
        {
            if (SelectedS3DModel is { } model)
            {
                model.Animation.Displacement = (float)value;
                OnPropertyChanged();
            }
        }
    }

    public S3DMaterialOption S3DAnimModeOption
    {
        get => S3DAnimModeOptions.Values.FirstOrDefault(o => o.Value == (SelectedS3DModel?.Animation.AnimMode ?? 1)) ?? S3DAnimModeOptions.Values[0];
        set
        {
            if (SelectedS3DModel is { } model)
            {
                model.Animation.AnimMode = value.Value;
                OnPropertyChanged();
            }
        }
    }

    public ObservableCollection<S3DAnimMeshRowViewModel> S3DAnimMeshes { get; } = new();

    private S3DAnimMeshRowViewModel? _selectedS3DAnimMesh;
    public S3DAnimMeshRowViewModel? SelectedS3DAnimMesh
    {
        get => _selectedS3DAnimMesh;
        set
        {
            if (SetField(ref _selectedS3DAnimMesh, value))
            {
                RefreshS3DAnimFrameRows();
                DeleteS3DAnimMeshCommand.RaiseCanExecuteChanged();
                AddS3DAnimFrameCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>Frames of <see cref="SelectedS3DAnimMesh"/> only - empty when nothing is selected.</summary>
    public ObservableCollection<S3DAnimFrameRowViewModel> S3DAnimFrames { get; } = new();

    public RelayCommand AddS3DAnimMeshCommand { get; private set; } = null!;
    public RelayCommand DeleteS3DAnimMeshCommand { get; private set; } = null!;
    public RelayCommand AddS3DAnimFrameCommand { get; private set; } = null!;

    /// <summary>Rebuilds <see cref="S3DAnimMeshes"/> (and the header fields' display) from the current model - called on load and after any structural change (merge, add/delete mesh or frame).</summary>
    private void RefreshS3DAnimMeshes()
    {
        var previouslySelected = SelectedS3DAnimMesh?.Mesh;
        S3DAnimMeshes.Clear();

        if (SelectedS3DModel is { } model)
        {
            for (var i = 0; i < model.Animation.Meshes.Count; i++)
            {
                S3DAnimMeshes.Add(new S3DAnimMeshRowViewModel(model.Animation.Meshes[i], i, OnS3DAnimEdited));
            }
        }

        SelectedS3DAnimMesh = previouslySelected is null ? null : S3DAnimMeshes.FirstOrDefault(r => r.Mesh == previouslySelected);

        OnPropertyChanged(nameof(S3DAnimFrameRate));
        OnPropertyChanged(nameof(S3DAnimFrameCount));
        OnPropertyChanged(nameof(S3DAnimDisplacement));
        OnPropertyChanged(nameof(S3DAnimModeOption));
    }

    private void RefreshS3DAnimFrameRows()
    {
        S3DAnimFrames.Clear();
        if (SelectedS3DAnimMesh is { } row)
        {
            for (var i = 0; i < row.Mesh.Frames.Count; i++)
            {
                S3DAnimFrames.Add(new S3DAnimFrameRowViewModel(row.Mesh, i, OnS3DAnimEdited));
            }
        }
    }

    private void OnS3DAnimEdited() => ForceS3DViewerRefresh();

    /// <summary>"ADD GROUP" - a new mesh with a single frame (matching Ilive's OnMenuAddGroup exactly - it does not pad to the header's FrameCount).</summary>
    private void AddS3DAnimMesh()
    {
        if (SelectedS3DModel is not { } model)
        {
            return;
        }

        var mesh = new S3DAnimMesh { Name = $"mesh{model.Animation.Meshes.Count}" };
        mesh.Frames.Add(new S3DAnimFrame());
        model.Animation.Meshes.Add(mesh);

        RefreshS3DAnimMeshes();
        RefreshS3DGroupToggles();
        OnS3DAnimEdited();
        StatusMessage = "Added animation mesh group - click APPLY/SAVE on the model to persist it.";
    }

    /// <summary>"DEL GROUP" - removes the selected mesh entirely (Ilive's OnMenuDelGroup).</summary>
    private void DeleteS3DAnimMesh()
    {
        if (SelectedS3DModel is null || SelectedS3DAnimMesh is not { } row)
        {
            return;
        }

        SelectedS3DModel.Animation.Meshes.Remove(row.Mesh);

        RefreshS3DAnimMeshes();
        RefreshS3DGroupToggles();
        OnS3DAnimEdited();
        StatusMessage = "Deleted animation mesh group - click APPLY/SAVE on the model to persist it.";
    }

    /// <summary>"ADD ANIM" - appends one zero-initialized frame to the selected mesh (Ilive's AddAnim).</summary>
    private void AddS3DAnimFrame()
    {
        if (SelectedS3DAnimMesh is not { } row)
        {
            return;
        }

        row.Mesh.Frames.Add(new S3DAnimFrame());

        RefreshS3DAnimMeshes();
        OnS3DAnimEdited();
        StatusMessage = "Added animation frame - click APPLY/SAVE on the model to persist it.";
    }

    /// <summary>"DELETE ANIM" - removes the given frame rows from the selected mesh (Ilive's DeleteAnim, extended to multi-select like the Geometry Editor's own row deletes).</summary>
    public void DeleteS3DAnimFrames(IReadOnlyList<int> frameIndices)
    {
        if (SelectedS3DAnimMesh is not { } row || frameIndices.Count == 0)
        {
            return;
        }

        foreach (var i in frameIndices.OrderByDescending(x => x))
        {
            if (i >= 0 && i < row.Mesh.Frames.Count)
            {
                row.Mesh.Frames.RemoveAt(i);
            }
        }

        RefreshS3DAnimMeshes();
        OnS3DAnimEdited();
        StatusMessage = $"Deleted {frameIndices.Count} animation frame(s) - click APPLY/SAVE on the model to persist it.";
    }
}
