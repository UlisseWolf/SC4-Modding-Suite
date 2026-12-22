using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Avalonia.Threading;
using csDBPF;
using SC4ModdingSuite.Models;
using SC4ModdingSuite.Views;

namespace SC4ModdingSuite.ViewModels;

/// <summary>
/// S3D editor: the selected model, group visibility, animation playback, save, merge and 3DS
/// import/export. Its other tools are in the MainWindowViewModel.S3D*.cs files.
/// </summary>
public sealed partial class MainWindowViewModel
{
    private void InitializeS3DCommands()
    {
        ApplyS3DCommand = new RelayCommand(_ => SaveS3DModel(), _ => SelectedS3DModel is not null);
        MergeS3DCommand = new RelayCommand(_ => MergeS3DModel(), _ => SelectedS3DModel is not null && SelectedMergeCandidate is not null);
        PlayS3DCommand = new RelayCommand(_ => PlayS3DAnimation(), _ => SelectedS3DModel is not null && S3DFrameCount > 1 && !IsS3DPlaying);
        PauseS3DCommand = new RelayCommand(_ => PauseS3DAnimation(), _ => IsS3DPlaying);
        StopS3DCommand = new RelayCommand(_ => StopS3DAnimation(), _ => IsS3DPlaying || S3DCurrentFrame != 0);
    }

    // ---------------------------------------------------------------
    // S3D model preview (wireframe viewer)
    // ---------------------------------------------------------------

    private S3DModel? _selectedS3DModel;
    public S3DModel? SelectedS3DModel
    {
        get => _selectedS3DModel;
        private set
        {
            if (SetField(ref _selectedS3DModel, value))
            {
                ApplyS3DCommand.RaiseCanExecuteChanged();
                MergeS3DCommand.RaiseCanExecuteChanged();
                AddS3DTextureFromPackageCommand.RaiseCanExecuteChanged();
                AddS3DAnimMeshCommand.RaiseCanExecuteChanged();
                AddS3DPropCommand.RaiseCanExecuteChanged();
                AddS3DRegPointCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool HasS3DPreview => SelectedS3DModel is not null;

    private string _s3DInfo = string.Empty;
    public string S3DInfo
    {
        get => _s3DInfo;
        private set => SetField(ref _s3DInfo, value);
    }

    // ---------------------------------------------------------------
    // S3D Editor: per-group visibility toggles + animation playback. Both are gated to
    // "S3D Editor mode only" in MainWindow.axaml (IsEnabled="{Binding IsS3DEditorMode}"),
    // same as APPLY/SAVE, MERGE, IMPORT/EXPORT 3DS.
    // ---------------------------------------------------------------

    public ObservableCollection<S3DGroupToggleViewModel> S3DGroupToggles { get; } = new();

    private HashSet<int> _s3DHiddenGroupIndices = new();
    public IReadOnlySet<int> S3DHiddenGroupIndices => _s3DHiddenGroupIndices;

    private void OnS3DGroupToggleChanged()
    {
        _s3DHiddenGroupIndices = S3DGroupToggles.Where(g => !g.IsVisible).Select(g => g.Index).ToHashSet();
        OnPropertyChanged(nameof(S3DHiddenGroupIndices));
    }

    /// <summary>Rebuilds the group toggle list from the current model - one row per animation mesh (or raw group, for non-animated models), matching the grouping <see cref="S3DModel.EnumerateTriangles"/> iterates over. Called whenever the group count could have changed (load, merge, 3DS import).</summary>
    private void RefreshS3DGroupToggles()
    {
        S3DGroupToggles.Clear();
        _s3DHiddenGroupIndices = new HashSet<int>();

        if (SelectedS3DModel is { } model)
        {
            if (model.Animation.Meshes.Count > 0)
            {
                for (var i = 0; i < model.Animation.Meshes.Count; i++)
                {
                    var name = model.Animation.Meshes[i].Name;
                    S3DGroupToggles.Add(new S3DGroupToggleViewModel(i, string.IsNullOrWhiteSpace(name) ? $"Group {i}" : name, OnS3DGroupToggleChanged));
                }
            }
            else
            {
                var groupCount = Math.Min(model.IndexBlocks.Count, model.PrimBlocks.Count);
                for (var i = 0; i < groupCount; i++)
                {
                    S3DGroupToggles.Add(new S3DGroupToggleViewModel(i, $"Group {i}", OnS3DGroupToggleChanged));
                }
            }
        }

        OnPropertyChanged(nameof(S3DHiddenGroupIndices));
        StopS3DAnimation();
        OnPropertyChanged(nameof(S3DFrameCount));
        PlayS3DCommand?.RaiseCanExecuteChanged();
    }

    /// <summary>Highest per-mesh frame count in the current model's animation - 1 for a non-animated (or unselected) model, in which case Play/Pause/Stop have nothing to do.</summary>
    public int S3DFrameCount =>
        SelectedS3DModel is { } model && model.Animation.Meshes.Count > 0
            ? model.Animation.Meshes.Max(m => m.Frames.Count)
            : 1;

    private int _s3DCurrentFrame;
    public int S3DCurrentFrame
    {
        get => _s3DCurrentFrame;
        private set => SetField(ref _s3DCurrentFrame, value);
    }

    private bool _isS3DPlaying;
    public bool IsS3DPlaying
    {
        get => _isS3DPlaying;
        private set
        {
            if (SetField(ref _isS3DPlaying, value))
            {
                PlayS3DCommand.RaiseCanExecuteChanged();
                PauseS3DCommand.RaiseCanExecuteChanged();
                StopS3DCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public RelayCommand PlayS3DCommand { get; private set; } = null!;
    public RelayCommand PauseS3DCommand { get; private set; } = null!;
    public RelayCommand StopS3DCommand { get; private set; } = null!;

    private DispatcherTimer? _s3DPlaybackTimer;

    /// <summary>"PLAY" - advances S3DCurrentFrame on a timer at the model's own FrameRate (Ilive Reader's ANIM chunk field; falls back to a sane 10 fps default for the rare model with FrameRate == 0).</summary>
    private void PlayS3DAnimation()
    {
        if (SelectedS3DModel is not { } model || S3DFrameCount <= 1)
        {
            return;
        }

        var fps = model.Animation.FrameRate > 0 ? model.Animation.FrameRate : 10;
        _s3DPlaybackTimer ??= new DispatcherTimer();
        _s3DPlaybackTimer.Interval = TimeSpan.FromSeconds(1.0 / fps);
        _s3DPlaybackTimer.Tick -= OnS3DPlaybackTick;
        _s3DPlaybackTimer.Tick += OnS3DPlaybackTick;
        _s3DPlaybackTimer.Start();
        IsS3DPlaying = true;
    }

    private void OnS3DPlaybackTick(object? sender, EventArgs e)
    {
        var frameCount = S3DFrameCount;
        S3DCurrentFrame = frameCount <= 1 ? 0 : (S3DCurrentFrame + 1) % frameCount;
    }

    private void PauseS3DAnimation()
    {
        _s3DPlaybackTimer?.Stop();
        IsS3DPlaying = false;
    }

    private void StopS3DAnimation()
    {
        _s3DPlaybackTimer?.Stop();
        IsS3DPlaying = false;
        S3DCurrentFrame = 0;
    }

    /// <summary>
    /// Populates <see cref="SelectedS3DModel"/> when the selected entry's Type ID matches
    /// S3D (0x5AD0E817 - csDBPF has no structured decoder for this format, so the raw bytes
    /// are decompressed manually and parsed with <see cref="S3DParser"/>, a port of Ilive
    /// Reader's own s3d module). If the model references a texture
    /// (<see cref="S3DModel.PrimaryTextureId"/>), also resolves and decodes it from the
    /// currently open package for the "Solid" render mode - by SC4 modding convention, a
    /// model's texture is an FSH entry sharing the model's own Group ID, with an Instance
    /// ID matching the material's texture reference.
    /// </summary>
    private void LoadS3DPreview()
    {
        if (SelectedEntry is null || SelectedEntry.Entry.TGI.TypeID != EntryTypeIds.S3D)
        {
            return;
        }

        try
        {
            var bytes = RawEntryBytes.GetDecompressed(SelectedEntry.Entry);
            var model = bytes is null ? null : S3DParser.Parse(bytes);

            if (model is null)
            {
                S3DInfo = "(could not parse the S3D model)";
                return;
            }

            SelectedS3DModel = model;
            var triCount = model.EnumerateTriangles().Count();

            _s3DModelGroupId = SelectedEntry.Entry.TGI.GroupID;
            var textureStatus = ResolveS3DTexture(model, _s3DModelGroupId, IsS3DNight);

            S3DInfo =
                $"S3D v{model.MajorRevision}.{model.MinorRevision} — " +
                $"{model.VertexBlocks.Count} groups, {model.TotalVertexCount:N0} vertices, {triCount:N0} triangles, " +
                $"{model.MaterialCount} materials{(model.HasAnimation ? ", animated" : "")}. " +
                $"{textureStatus} Drag to rotate, scroll to zoom.";

            RefreshS3DMergeCandidates();
            RefreshS3DGroupToggles();
            S3DEditGroupIndex = 0;
            RefreshS3DEditRows();
            RefreshS3DMaterialRows();
            RefreshS3DPackageFshEntries();
            RefreshS3DAnimMeshes();
            RefreshS3DPropRows();
            RefreshS3DRegPoints();
        }
        catch (Exception ex)
        {
            S3DInfo = $"(Error reading S3D model: {ex.Message})";
        }

        OnPropertyChanged(nameof(HasS3DPreview));
        OnPropertyChanged(nameof(ShowTextDetails));
    }

    // ---------------------------------------------------------------
    // S3D Editor: Apply/Save (write the edited model back to its entry), Merge (combine with
    // another S3D entry already in the open package), Import/Export 3DS (Models/Autodesk3ds.cs).
    // All of these mutate SelectedS3DModel in place and then call RefreshS3DTexture() (info
    // line + texture) and ForceS3DViewerRefresh() (the viewer control doesn't otherwise
    // notice an in-place mutation of the same model object it's already bound to).
    // ---------------------------------------------------------------

    public ObservableCollection<EntryItemViewModel> S3DMergeCandidates { get; } = new();

    private EntryItemViewModel? _selectedMergeCandidate;
    public EntryItemViewModel? SelectedMergeCandidate
    {
        get => _selectedMergeCandidate;
        set
        {
            if (SetField(ref _selectedMergeCandidate, value))
            {
                MergeS3DCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public RelayCommand ApplyS3DCommand { get; private set; } = null!;
    public RelayCommand MergeS3DCommand { get; private set; } = null!;

    /// <summary>Other S3D-type entries in the currently open package, excluding the one being previewed - candidates for "MERGE".</summary>
    private void RefreshS3DMergeCandidates()
    {
        S3DMergeCandidates.Clear();
        foreach (var vm in Entries)
        {
            if (vm != SelectedEntry && vm.Entry.TGI.TypeID == EntryTypeIds.S3D)
            {
                S3DMergeCandidates.Add(vm);
            }
        }

        SelectedMergeCandidate = null;
    }

    /// <summary>"APPLY/SAVE" - encodes the (possibly merged/imported) in-memory model and writes it back into the selected entry, same "replace bytes, keep TGI, fix up compression" mechanics as <see cref="SaveLuaScriptToSelectedEntry"/>.</summary>
    private void SaveS3DModel()
    {
        if (SelectedEntry is null || SelectedS3DModel is null)
        {
            return;
        }

        try
        {
            var bytes = S3DWriter.Encode(SelectedS3DModel);
            var newVm = ReplaceSelectedEntryBytes(bytes);
            StatusMessage = $"S3D model saved into {newVm.TypeHex}/{newVm.GroupHex}/{newVm.InstanceHex} (remember to save the package).";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error while saving S3D model: {ex.Message}";
        }
    }

    /// <summary>"MERGE" - appends <see cref="SelectedMergeCandidate"/>'s groups into the in-memory model (see <see cref="S3DWriter.Merge"/>). Not written to the entry until "APPLY/SAVE".</summary>
    private void MergeS3DModel()
    {
        if (SelectedS3DModel is null || SelectedMergeCandidate is null)
        {
            return;
        }

        try
        {
            var sourceBytes = RawEntryBytes.GetDecompressed(SelectedMergeCandidate.Entry);
            var sourceModel = sourceBytes is null ? null : S3DParser.Parse(sourceBytes);
            if (sourceModel is null)
            {
                StatusMessage = "Could not parse the model to merge.";
                return;
            }

            S3DWriter.Merge(SelectedS3DModel, sourceModel);
            RefreshS3DTexture();
            RefreshS3DGroupToggles();
            RefreshS3DEditRows();
            RefreshS3DMaterialRows();
            RefreshS3DAnimMeshes();
            ForceS3DViewerRefresh();
            StatusMessage = $"Merged {SelectedMergeCandidate.TypeHex}/{SelectedMergeCandidate.GroupHex}/{SelectedMergeCandidate.InstanceHex} in - click APPLY/SAVE to write it to the entry.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error while merging: {ex.Message}";
        }
    }

    /// <summary>"IMPORT 3DS..." - replaces the in-memory model's geometry from a .3ds file (see <see cref="Autodesk3ds.ApplyToModel"/>). Not written to the entry until "APPLY/SAVE".</summary>
    public void ImportS3DFrom3ds(string path)
    {
        if (SelectedS3DModel is null)
        {
            return;
        }

        try
        {
            var meshes = Autodesk3ds.Import(path);
            Autodesk3ds.ApplyToModel(meshes, SelectedS3DModel);
            RefreshS3DTexture();
            RefreshS3DGroupToggles();
            RefreshS3DEditRows();
            ForceS3DViewerRefresh();
            StatusMessage = $"Imported {meshes.Count} mesh group(s) from: {path} - click APPLY/SAVE to write it to the entry.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error while importing 3DS: {ex.Message}";
        }
    }

    /// <summary>"EXPORT 3DS..." - writes the currently previewed model's geometry out to a .3ds file (see <see cref="Autodesk3ds.Export"/>).</summary>
    public void ExportS3DTo3ds(string path)
    {
        if (SelectedS3DModel is null)
        {
            return;
        }

        try
        {
            Autodesk3ds.Export(SelectedS3DModel, path);
            StatusMessage = $"Exported the S3D model to: {path}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error while exporting 3DS: {ex.Message}";
        }
    }

    /// <summary>"EXPORT 3DS (GROUP)..." - writes only the current editing group (S3DEditGroupIndex, shared with the Geometry/UV editors) out to a .3ds file, instead of the whole model (see <see cref="Autodesk3ds.ExportGroup"/>) - Ilive Reader's own separate group-only export command.</summary>
    public void ExportS3DGroupTo3ds(string path)
    {
        if (SelectedS3DModel is null)
        {
            return;
        }

        try
        {
            Autodesk3ds.ExportGroup(SelectedS3DModel, S3DEditGroupIndex, path);
            StatusMessage = $"Exported group {S3DEditGroupIndex} to: {path}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error while exporting group to 3DS: {ex.Message}";
        }
    }

    /// <summary>
    /// S3DViewerControl's Model property only re-renders when it's actually assigned a
    /// different reference (an in-place mutation of the same S3DModel - Merge, 3DS import -
    /// wouldn't otherwise be noticed) - a null/reassign bounce is the simplest way to force
    /// that without adding change notification to S3DModel itself.
    /// </summary>
    private void ForceS3DViewerRefresh()
    {
        var model = SelectedS3DModel;
        SelectedS3DModel = null;
        SelectedS3DModel = model;
    }
}
