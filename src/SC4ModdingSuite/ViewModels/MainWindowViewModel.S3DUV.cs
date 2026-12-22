using System;
using System.Linq;
using System.Numerics;
using SC4ModdingSuite.Models;
using SC4ModdingSuite.Views;

namespace SC4ModdingSuite.ViewModels;

/// <summary>
/// S3D editor: UV coordinates of the group being edited.
/// </summary>
public sealed partial class MainWindowViewModel
{
    private void InitializeS3DUVCommands()
    {
        S3DUVZoomInCommand = new RelayCommand(_ => S3DUVZoom = Math.Min(S3DUVZoom * 1.25, 8.0));
        S3DUVZoomOutCommand = new RelayCommand(_ => S3DUVZoom = Math.Max(S3DUVZoom / 1.25, 0.1));
        S3DUVPointChangedCommand = new RelayCommand(_ => OnS3DUVPointChanged());
    }

    // ---------------------------------------------------------------
    // S3D Editor: UV Editor (Tab3DMUV equivalent) - a 2D view of the current "editing
    // group"'s (S3DEditGroupIndex, shared with the Vertices/Indices/Primitives grids above)
    // UV coordinates over its resolved texture (S3DTexture, the same one already resolved
    // for the "Solid" 3D preview - see ResolveS3DTexture), with drag-to-move points and
    // zoom in/out. See Views/S3DUVEditorControl.cs for the actual drawing/drag logic.
    // ---------------------------------------------------------------

    /// <summary>The VERT block the UV Editor draws/edits - same group as the Geometry Editor's grids, kept in sync via RefreshS3DEditRows (see its notify calls at the end).</summary>
    public S3DVertexBlock? S3DUVVertexBlock =>
        SelectedS3DModel is { } model && S3DEditGroupIndex < model.VertexBlocks.Count ? model.VertexBlocks[S3DEditGroupIndex] : null;

    /// <summary>The INDX block the UV Editor draws triangle edges from - same group as <see cref="S3DUVVertexBlock"/>.</summary>
    public S3DIndexBlock? S3DUVIndexBlock =>
        SelectedS3DModel is { } model && S3DEditGroupIndex < model.IndexBlocks.Count ? model.IndexBlocks[S3DEditGroupIndex] : null;

    private double _s3DUVZoom = 1.0;
    public double S3DUVZoom
    {
        get => _s3DUVZoom;
        set => SetField(ref _s3DUVZoom, Math.Clamp(value, 0.1, 8.0));
    }

    public RelayCommand S3DUVZoomInCommand { get; private set; } = null!;
    public RelayCommand S3DUVZoomOutCommand { get; private set; } = null!;

    /// <summary>Bound to S3DUVEditorControl.ChangedCommand - fired after a drag-move finishes changing a point's U/V.</summary>
    public RelayCommand S3DUVPointChangedCommand { get; private set; } = null!;

    private int _s3DUVSelectedIndex = -1;
    public int S3DUVSelectedIndex
    {
        get => _s3DUVSelectedIndex;
        set
        {
            if (SetField(ref _s3DUVSelectedIndex, value))
            {
                OnPropertyChanged(nameof(HasS3DUVSelection));
                OnPropertyChanged(nameof(S3DUVSelectedU));
                OnPropertyChanged(nameof(S3DUVSelectedV));
            }
        }
    }

    public bool HasS3DUVSelection => S3DUVVertexBlock is { } block && S3DUVSelectedIndex >= 0 && S3DUVSelectedIndex < block.Uvs.Count;

    /// <summary>Numeric U edit for the selected point (Ilive's ED_u) - alternative to dragging, for exact values.</summary>
    public double S3DUVSelectedU
    {
        get => HasS3DUVSelection ? S3DUVVertexBlock!.Uvs[S3DUVSelectedIndex].X : 0;
        set
        {
            if (HasS3DUVSelection)
            {
                var block = S3DUVVertexBlock!;
                var uv = block.Uvs[S3DUVSelectedIndex];
                block.Uvs[S3DUVSelectedIndex] = new Vector2((float)value, uv.Y);
                OnPropertyChanged();
                OnS3DUVPointChanged();
            }
        }
    }

    public double S3DUVSelectedV
    {
        get => HasS3DUVSelection ? S3DUVVertexBlock!.Uvs[S3DUVSelectedIndex].Y : 0;
        set
        {
            if (HasS3DUVSelection)
            {
                var block = S3DUVVertexBlock!;
                var uv = block.Uvs[S3DUVSelectedIndex];
                block.Uvs[S3DUVSelectedIndex] = new Vector2(uv.X, (float)value);
                OnPropertyChanged();
                OnS3DUVPointChanged();
            }
        }
    }

    private void OnS3DUVPointChanged()
    {
        OnPropertyChanged(nameof(S3DUVSelectedU));
        OnPropertyChanged(nameof(S3DUVSelectedV));
        ForceS3DViewerRefresh();
        StatusMessage = "UV coordinate changed - click APPLY/SAVE on the model to persist it.";
    }
}
