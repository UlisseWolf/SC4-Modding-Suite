using System;
using SC4ModdingSuite.Models;

namespace SC4ModdingSuite.ViewModels;

/// <summary>
/// S3D Batch Tools: flip, move, scale, rotate, retexture and transparency on many models.
/// </summary>
public sealed partial class MainWindowViewModel
{
    // ---------------------------------------------------------------
    // S3D Batch Tools dialog - Flip/Mirror/Invert, Move, Scale, Rotate, Replace Texture,
    // Set Transparency. Each one mutates the in-memory SelectedS3DModel (same
    // "not written to the entry until APPLY/SAVE" contract as Merge/Import 3DS above), then
    // refreshes the same views Merge does.
    // ---------------------------------------------------------------

    private void AfterS3DBatchEdit()
    {
        RefreshS3DTexture();
        RefreshS3DGroupToggles();
        RefreshS3DEditRows();
        RefreshS3DMaterialRows();
        ForceS3DViewerRefresh();
    }

    public void ApplyS3DFlipMirrorInvert(S3DEditOps.FlipMode mode)
    {
        if (SelectedS3DModel is null)
        {
            return;
        }

        try
        {
            S3DEditOps.FlipMirrorInvert(SelectedS3DModel, mode);
            AfterS3DBatchEdit();
            StatusMessage = $"{mode} applied - click APPLY/SAVE to write it to the entry.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error while flipping/mirroring: {ex.Message}";
        }
    }

    public void ApplyS3DMove(float dx, float dy, float dz)
    {
        if (SelectedS3DModel is null)
        {
            return;
        }

        try
        {
            S3DEditOps.Move(SelectedS3DModel, dx, dy, dz);
            AfterS3DBatchEdit();
            StatusMessage = $"Moved by ({dx:0.###}, {dy:0.###}, {dz:0.###}) m - click APPLY/SAVE to write it to the entry.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error while moving: {ex.Message}";
        }
    }

    public void ApplyS3DScale(float factor)
    {
        if (SelectedS3DModel is null)
        {
            return;
        }

        if (factor <= 0)
        {
            StatusMessage = "Scale factor must be greater than zero.";
            return;
        }

        try
        {
            S3DEditOps.Scale(SelectedS3DModel, factor);
            AfterS3DBatchEdit();
            StatusMessage = $"Scaled by {factor:0.######} - click APPLY/SAVE to write it to the entry.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error while scaling: {ex.Message}";
        }
    }

    public void ApplyS3DRotate(double degrees, bool clockwise)
    {
        if (SelectedS3DModel is null)
        {
            return;
        }

        try
        {
            S3DEditOps.Rotate(SelectedS3DModel, degrees, clockwise);
            AfterS3DBatchEdit();
            StatusMessage = $"Rotated {degrees:0.###}° {(clockwise ? "clockwise" : "counter-clockwise")} - click APPLY/SAVE to write it to the entry.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error while rotating: {ex.Message}";
        }
    }

    public void ApplyS3DReplaceTexture(string findMask, string replaceMask)
    {
        if (SelectedS3DModel is null)
        {
            return;
        }

        try
        {
            var changed = S3DEditOps.ReplaceTexture(SelectedS3DModel, findMask, replaceMask);
            AfterS3DBatchEdit();
            StatusMessage = changed > 0
                ? $"Replaced {changed} texture reference(s) - click APPLY/SAVE to write it to the entry."
                : "No texture references matched the Find mask.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error while replacing texture: {ex.Message}";
        }
    }

    public void ApplyS3DSetTransparency(byte depthFunc, bool enable)
    {
        if (SelectedS3DModel is null)
        {
            return;
        }

        try
        {
            S3DEditOps.SetTransparency(SelectedS3DModel, depthFunc, enable);
            AfterS3DBatchEdit();
            StatusMessage = enable
                ? $"Transparency (Depth Func {depthFunc}) set on {SelectedS3DModel.MaterialCount} material(s) - click APPLY/SAVE to write it to the entry."
                : $"Transparency cleared on {SelectedS3DModel.MaterialCount} material(s) - click APPLY/SAVE to write it to the entry.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error while setting transparency: {ex.Message}";
        }
    }
}
