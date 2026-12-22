using System.Collections.Generic;
using System.Linq;
using csDBPF;
using SC4ModdingSuite.Models;
using ImgSharpImage = SixLabors.ImageSharp.Image<SixLabors.ImageSharp.PixelFormats.Rgba32>;

namespace SC4ModdingSuite.ViewModels;

/// <summary>
/// S3D editor: the day and night textures the viewer draws, found in the open package.
/// </summary>
public sealed partial class MainWindowViewModel
{
    private SixLabors.ImageSharp.Image<SixLabors.ImageSharp.PixelFormats.Rgba32>? _s3DTexture;
    public SixLabors.ImageSharp.Image<SixLabors.ImageSharp.PixelFormats.Rgba32>? S3DTexture
    {
        get => _s3DTexture;
        private set => SetField(ref _s3DTexture, value);
    }

    /// <summary>
    /// Every material's own resolved texture (material index -&gt; decoded bitmap), day/night
    /// aware like <see cref="S3DTexture"/> - unlike that single "primary" texture (used by the
    /// UV/Material editors, which always work on one editing group at a time), this is what the
    /// 3D viewer's Solid render mode needs: multi-material models must sample each group's UVs
    /// against that group's own material texture (see <see cref="S3DModel.GetMaterialIndex"/>),
    /// not one texture applied to every group. A material with no resolvable texture is simply
    /// absent from the dictionary (falls back to the flat placeholder color in the viewer).
    /// </summary>
    private Dictionary<int, SixLabors.ImageSharp.Image<SixLabors.ImageSharp.PixelFormats.Rgba32>> _s3DMaterialTextures = new();
    public IReadOnlyDictionary<int, SixLabors.ImageSharp.Image<SixLabors.ImageSharp.PixelFormats.Rgba32>> S3DMaterialTextures
    {
        get => _s3DMaterialTextures;
        private set => SetField(ref _s3DMaterialTextures, (Dictionary<int, SixLabors.ImageSharp.Image<SixLabors.ImageSharp.PixelFormats.Rgba32>>)value);
    }

    /// <summary>
    /// Every material's own <b>dedicated</b> night-lighting texture (instance ID = day ID +
    /// <see cref="NightInstanceOffset"/>) - sparse: a material with no separate night FSH
    /// simply has no entry here, regardless of <see cref="IsS3DNight"/>. Unlike
    /// <see cref="S3DMaterialTextures"/> (which holds whichever *one* texture the Day/Night
    /// toggle currently selects, for the UV Editor and the simple flat texture fallback),
    /// this is resolved unconditionally so the viewer's Night render can genuinely blend
    /// both the day and the dedicated night texture together per the "Night Render = DayModel
    /// * NightColour * (1 - NightAlpha) + NightModel * NightAlpha" formula, instead of just
    /// swapping which single texture is shown.
    /// </summary>
    private Dictionary<int, SixLabors.ImageSharp.Image<SixLabors.ImageSharp.PixelFormats.Rgba32>> _s3DMaterialNightTextures = new();
    public IReadOnlyDictionary<int, SixLabors.ImageSharp.Image<SixLabors.ImageSharp.PixelFormats.Rgba32>> S3DMaterialNightTextures
    {
        get => _s3DMaterialNightTextures;
        private set => SetField(ref _s3DMaterialNightTextures, (Dictionary<int, SixLabors.ImageSharp.Image<SixLabors.ImageSharp.PixelFormats.Rgba32>>)value);
    }

    // Two independent "dot button" (RadioButton) toggle pairs for the S3D viewer.
    private bool _isS3DWireframe = true;
    public bool IsS3DWireframe
    {
        get => _isS3DWireframe;
        set
        {
            if (SetField(ref _isS3DWireframe, value) && value)
            {
                IsS3DSolid = false;
            }
        }
    }

    private bool _isS3DSolid;
    public bool IsS3DSolid
    {
        get => _isS3DSolid;
        set
        {
            if (SetField(ref _isS3DSolid, value) && value)
            {
                IsS3DWireframe = false;
            }
        }
    }

    private bool _isS3DDay = true;
    public bool IsS3DDay
    {
        get => _isS3DDay;
        set
        {
            if (SetField(ref _isS3DDay, value) && value)
            {
                IsS3DNight = false;
                RefreshS3DTexture();
            }
        }
    }

    private bool _isS3DNight;
    public bool IsS3DNight
    {
        get => _isS3DNight;
        set
        {
            if (SetField(ref _isS3DNight, value) && value)
            {
                IsS3DDay = false;
                RefreshS3DTexture();
            }
        }
    }

    /// <summary>Group ID of the currently previewed S3D model - needed to re-resolve its texture when Day/Night is toggled without reparsing the model.</summary>
    private uint _s3DModelGroupId;

    /// <summary>
    /// Night texture instance ID offset from the day one, per SC4 modding convention (also
    /// how Ilive Reader itself resolves night textures - see <c>GlViewS3D::InitTexture</c>,
    /// <c>reader/GlViewS3D.cpp</c>: <c>if (m_bNight) dwInstance += 0x8000;</c>, falling back
    /// to the day instance ID if no dedicated night texture exists).
    /// </summary>
    private const uint NightInstanceOffset = 0x8000;

    /// <summary>Re-resolves the S3D texture for the currently previewed model - called when the Day/Night toggle changes, without reparsing the model itself.</summary>
    private void RefreshS3DTexture()
    {
        if (SelectedS3DModel is not { } model)
        {
            return;
        }

        var textureStatus = ResolveS3DTexture(model, _s3DModelGroupId, IsS3DNight);
        var triCount = model.EnumerateTriangles().Count();
        S3DInfo =
            $"S3D v{model.MajorRevision}.{model.MinorRevision} — " +
            $"{model.VertexBlocks.Count} groups, {model.TotalVertexCount:N0} vertices, {triCount:N0} triangles, " +
            $"{model.MaterialCount} materials{(model.HasAnimation ? ", animated" : "")}. " +
            $"{textureStatus} Drag to rotate, scroll to zoom.";
    }

    /// <summary>
    /// Looks up and decodes the FSH texture referenced by the model's primary material, if
    /// any, storing the result in <see cref="S3DTexture"/> - and, alongside it, resolves every
    /// other material's own texture into <see cref="S3DMaterialTextures"/> (see that
    /// property's remarks for why both are needed). When <paramref name="night"/> is
    /// true, looks for the dedicated night-lighting texture first (instance ID = day ID +
    /// <see cref="NightInstanceOffset"/> - many SC4 building/prop models ship a separate,
    /// pre-lit FSH for night), falling back to the day texture if no night-specific one
    /// exists. Returns a short status phrase for the info line (about the primary texture only).
    /// </summary>
    private string ResolveS3DTexture(S3DModel model, uint modelGroupId, bool night)
    {
        DisposeS3DTexture();

        for (var materialIndex = 0; materialIndex < model.Materials.Count; materialIndex++)
        {
            var textureId = model.Materials[materialIndex].Textures.Select(t => t.TextureId).FirstOrDefault(id => id != 0);
            if (textureId == 0)
            {
                continue;
            }

            if (TryDecodeS3DTexture(textureId, modelGroupId, night, out var materialImage, out _))
            {
                _s3DMaterialTextures[materialIndex] = materialImage!.CloneAs<SixLabors.ImageSharp.PixelFormats.Rgba32>();
            }

            // Resolved unconditionally (not gated on `night`) so the viewer always has both
            // halves of the day/night blend formula ready the moment Night mode is toggled
            // on, without needing a full re-resolve. Sparse by design: a material with no
            // dedicated night FSH at textureId + NightInstanceOffset simply gets no entry.
            if (FindFshEntry(textureId + NightInstanceOffset, modelGroupId) is { } nightFshEntry)
            {
                try
                {
                    nightFshEntry.Decode();
                    if ((nightFshEntry as DBPFEntryFSH)?.Image is { } nightImage)
                    {
                        _s3DMaterialNightTextures[materialIndex] = nightImage.CloneAs<SixLabors.ImageSharp.PixelFormats.Rgba32>();
                    }
                }
                catch
                {
                    // No dedicated night texture usable for this material - the viewer falls
                    // back to the day-only tinted render for it, same as before this feature.
                }
            }
        }

        OnPropertyChanged(nameof(S3DMaterialTextures));
        OnPropertyChanged(nameof(S3DMaterialNightTextures));

        if (model.PrimaryTextureId is not { } dayTextureId)
        {
            return "No texture reference in the model.";
        }

        if (!TryDecodeS3DTexture(dayTextureId, modelGroupId, night, out var image, out var usedNightTexture))
        {
            return image is null && usedNightTexture is null
                ? "Referenced texture not found in this package."
                : "Could not decode the referenced texture.";
        }

        S3DTexture = image!.CloneAs<SixLabors.ImageSharp.PixelFormats.Rgba32>();
        return night
            ? (usedNightTexture == true ? "Night texture found." : "No dedicated night texture - showing day texture.")
            : "Texture found.";
    }

    /// <summary>
    /// Shared day/night FSH lookup+decode for one texture instance ID - the common core of
    /// resolving the primary texture (<see cref="S3DTexture"/>) and every per-material
    /// texture (<see cref="S3DMaterialTextures"/>) alike. Returns false if nothing could be
    /// decoded; <paramref name="usedNightTexture"/> is null when no FSH entry was found at
    /// all (day or night), so callers can tell "not found" apart from "found but undecodable".
    /// </summary>
    private bool TryDecodeS3DTexture(uint dayTextureId, uint modelGroupId, bool night, out ImgSharpImage? image, out bool? usedNightTexture)
    {
        image = null;
        usedNightTexture = null;

        var fshEntry = night ? FindFshEntry(dayTextureId + NightInstanceOffset, modelGroupId) : null;
        if (fshEntry is not null)
        {
            usedNightTexture = true;
        }
        else
        {
            fshEntry = FindFshEntry(dayTextureId, modelGroupId);
            if (fshEntry is not null)
            {
                usedNightTexture = false;
            }
        }

        if (fshEntry is null)
        {
            return false;
        }

        try
        {
            fshEntry.Decode();
            image = (fshEntry as DBPFEntryFSH)?.Image;
            return image is not null;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Finds an FSH entry by instance ID, preferring the model's own Group ID but falling back to any group that has a matching instance (some texture families live in a shared group).</summary>
    private DBPFEntry? FindFshEntry(uint instanceId, uint preferredGroupId)
    {
        DBPFEntry? fallback = null;
        foreach (var entry in _service.Entries)
        {
            if (entry.TGI.TypeID != EntryTypeIds.Fsh || entry.TGI.InstanceID != instanceId)
            {
                continue;
            }

            if (entry.TGI.GroupID == preferredGroupId)
            {
                return entry;
            }

            fallback ??= entry;
        }

        return fallback;
    }

    private void DisposeS3DTexture()
    {
        S3DTexture?.Dispose();
        S3DTexture = null;

        foreach (var image in _s3DMaterialTextures.Values)
        {
            image.Dispose();
        }

        _s3DMaterialTextures.Clear();
        OnPropertyChanged(nameof(S3DMaterialTextures));

        foreach (var image in _s3DMaterialNightTextures.Values)
        {
            image.Dispose();
        }

        _s3DMaterialNightTextures.Clear();
        OnPropertyChanged(nameof(S3DMaterialNightTextures));
    }
}
