using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using csDBPF;
using SC4ModdingSuite.Models;

namespace SC4ModdingSuite.ViewModels;

/// <summary>
/// S3D editor: materials and the FSH textures they refer to.
/// </summary>
public sealed partial class MainWindowViewModel
{
    private void InitializeS3DMaterialsCommands()
    {
        ChangeS3DMaterialTgiCommand = new RelayCommand(_ => ChangeS3DMaterialTgi(), _ => SelectedS3DMaterialRow is not null);
        AddS3DTextureFromPackageCommand = new RelayCommand(_ => AddS3DMaterialTextureFromPackage(), _ => SelectedS3DModel is not null && SelectedFshEntryForMaterial is not null);
    }

    // ---------------------------------------------------------------
    // S3D Editor: Material Editor (Dlg3DMMat equivalent). One grid row per texture
    // reference across every material (Group column = material index, matching Ilive
    // Reader's own flattening - see S3DMaterialRowViewModel). Render state edits commit
    // immediately into the in-memory model, same "APPLY/SAVE persists it" deferred
    // pattern as the Geometry Editor; Replace/Add Texture instead write straight into the
    // package's FSH entry (or add a new one) since those are separate DBPF entries, not
    // part of the S3D entry's own bytes - mirrors Ilive's OnMenuReplaceTexture/
    // OnMenuAddTextureExtFile, which call pSave->UpdateInput/AddFile directly rather than
    // going through the S3D block save path.
    // ---------------------------------------------------------------

    private const uint GrpFshGroupId = 0x1ABE787D;

    public ObservableCollection<S3DMaterialRowViewModel> S3DMaterialRows { get; } = new();

    private S3DMaterialRowViewModel? _selectedS3DMaterialRow;
    public S3DMaterialRowViewModel? SelectedS3DMaterialRow
    {
        get => _selectedS3DMaterialRow;
        set
        {
            if (SetField(ref _selectedS3DMaterialRow, value))
            {
                RefreshS3DMaterialTexturePreview();
                ChangeS3DMaterialTgiCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>Every FSH entry in the currently open package - source list for "Add Texture (from package)".</summary>
    public ObservableCollection<EntryItemViewModel> S3DPackageFshEntries { get; } = new();

    private EntryItemViewModel? _selectedFshEntryForMaterial;
    public EntryItemViewModel? SelectedFshEntryForMaterial
    {
        get => _selectedFshEntryForMaterial;
        set
        {
            if (SetField(ref _selectedFshEntryForMaterial, value))
            {
                AddS3DTextureFromPackageCommand.RaiseCanExecuteChanged();
            }
        }
    }

    private string _s3DMaterialNewInstanceText = string.Empty;

    /// <summary>New instance ID text for "Change TGI"/"Add Texture" - hex, ignored (a random ID is generated instead) when <see cref="RandomizeS3DMaterialInstance"/> is checked. Mirrors the main "EDIT TGI" panel's own Random-checkbox convention.</summary>
    public string S3DMaterialNewInstanceText
    {
        get => _s3DMaterialNewInstanceText;
        set => SetField(ref _s3DMaterialNewInstanceText, value);
    }

    private bool _randomizeS3DMaterialInstance = true;
    public bool RandomizeS3DMaterialInstance
    {
        get => _randomizeS3DMaterialInstance;
        set => SetField(ref _randomizeS3DMaterialInstance, value);
    }

    private string _s3DNewTextureName = string.Empty;

    /// <summary>New texture name for "Change TGI"/"Add Texture" (purely descriptive - csDBPF/S3D don't require it, Ilive Reader stores it alongside the texture ID for the grid's "Material name" column).</summary>
    public string S3DNewTextureName
    {
        get => _s3DNewTextureName;
        set => SetField(ref _s3DNewTextureName, value);
    }

    public RelayCommand ChangeS3DMaterialTgiCommand { get; private set; } = null!;
    public RelayCommand AddS3DTextureFromPackageCommand { get; private set; } = null!;

    private Avalonia.Media.Imaging.Bitmap? _s3DMaterialTexturePreview;
    public Avalonia.Media.Imaging.Bitmap? S3DMaterialTexturePreview
    {
        get => _s3DMaterialTexturePreview;
        private set => SetField(ref _s3DMaterialTexturePreview, value);
    }

    private string _s3DMaterialTgiInfo = "(no texture selected)";
    public string S3DMaterialTgiInfo
    {
        get => _s3DMaterialTgiInfo;
        private set => SetField(ref _s3DMaterialTgiInfo, value);
    }

    /// <summary>Rebuilds <see cref="S3DMaterialRows"/> from the current model - one row per texture reference across every material. Called on load, and after any operation that can add/remove materials or textures (merge, Add Texture, Change TGI).</summary>
    private void RefreshS3DMaterialRows()
    {
        var previouslySelected = SelectedS3DMaterialRow?.Texture;
        S3DMaterialRows.Clear();

        if (SelectedS3DModel is { } model)
        {
            for (var m = 0; m < model.Materials.Count; m++)
            {
                var material = model.Materials[m];
                foreach (var texture in material.Textures)
                {
                    S3DMaterialRows.Add(new S3DMaterialRowViewModel(material, m, texture, OnS3DMaterialEdited));
                }
            }
        }

        SelectedS3DMaterialRow = previouslySelected is null
            ? null
            : S3DMaterialRows.FirstOrDefault(r => r.Texture == previouslySelected);
    }

    /// <summary>Refreshes <see cref="S3DPackageFshEntries"/> from the currently open package - called on load and whenever a texture is added, since that changes the FSH entry list too.</summary>
    private void RefreshS3DPackageFshEntries()
    {
        S3DPackageFshEntries.Clear();
        foreach (var vm in Entries)
        {
            if (vm.Entry.TGI.TypeID == EntryTypeIds.Fsh)
            {
                S3DPackageFshEntries.Add(vm);
            }
        }
    }

    private void OnS3DMaterialEdited() => ForceS3DViewerRefresh();

    /// <summary>
    /// Finds the FSH entry a material texture reference resolves to, mirroring Ilive
    /// Reader's own 3-tier search exactly (Dlg3DMMat::OnSelchangeFsh:
    /// <c>SearchFastInstance(id, ENT_FSH, GRP_FSH)</c>, then the model's own group, then any
    /// group) - SC4's shared texture group (GRP_FSH, 0x1ABE787D) is checked first since
    /// that's where most building/prop textures actually live, the model's own Group ID
    /// second for the (rarer) case of a texture bundled alongside its model instead.
    /// </summary>
    private DBPFEntry? FindMaterialFshEntry(uint instanceId, uint modelGroupId)
    {
        DBPFEntry? ownGroup = null;
        DBPFEntry? any = null;

        foreach (var entry in _service.Entries)
        {
            if (entry.TGI.TypeID != EntryTypeIds.Fsh || entry.TGI.InstanceID != instanceId)
            {
                continue;
            }

            if (entry.TGI.GroupID == GrpFshGroupId)
            {
                return entry;
            }

            if (entry.TGI.GroupID == modelGroupId)
            {
                ownGroup ??= entry;
            }

            any ??= entry;
        }

        return ownGroup ?? any;
    }

    /// <summary>Resolves and decodes the selected row's texture (live FSH preview + TGI info line), same lookup Ilive Reader's grid selection handler does.</summary>
    private void RefreshS3DMaterialTexturePreview()
    {
        S3DMaterialTexturePreview?.Dispose();
        S3DMaterialTexturePreview = null;

        if (SelectedS3DMaterialRow is not { } row)
        {
            S3DMaterialTgiInfo = "(no texture selected)";
            return;
        }

        var fshEntry = FindMaterialFshEntry(row.Texture.TextureId, _s3DModelGroupId);
        if (fshEntry is null)
        {
            S3DMaterialTgiInfo = $"Instance {row.TextureIdHex} - not found in this package.";
            return;
        }

        S3DMaterialTgiInfo = $"Type: 0x{fshEntry.TGI.TypeID:X8}   Group: 0x{fshEntry.TGI.GroupID:X8}   Instance: 0x{fshEntry.TGI.InstanceID:X8}";

        try
        {
            fshEntry.Decode();
            var image = (fshEntry as DBPFEntryFSH)?.Image;
            S3DMaterialTexturePreview = ImageConversion.ToAvaloniaBitmap(image);
        }
        catch
        {
            // Preview is best-effort - the TGI info line above already told the user the
            // entry was found even if it can't be decoded/displayed.
        }
    }

    /// <summary>"CHANGE TGI" - repoints the selected row's texture reference at a different FSH instance ID (Ilive Reader's OnChangeTGI, minus its own nested "change instance" dialog - the instance/name fields live inline in the Material Editor instead). In-memory only, like every other Material Editor edit - APPLY/SAVE persists it.</summary>
    private void ChangeS3DMaterialTgi()
    {
        if (SelectedS3DMaterialRow is not { } row)
        {
            return;
        }

        try
        {
            var newId = RandomizeS3DMaterialInstance ? TgiGenerator.GenerateRandomId() : EntryClipboard.ParseHex(S3DMaterialNewInstanceText);
            row.Texture.TextureId = newId;
            if (!string.IsNullOrWhiteSpace(S3DNewTextureName))
            {
                row.Texture.Name = S3DNewTextureName;
            }

            RefreshS3DMaterialRows();
            OnS3DMaterialEdited();
            StatusMessage = $"Material texture reference changed to 0x{newId:X8} - click APPLY/SAVE on the model to persist it.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error changing the texture reference: {ex.Message}";
        }
    }

    /// <summary>Target material for "Add Texture": the currently selected row's material, or a brand-new (or the model's first) material if none is selected - matches Ilive's OnMenuAddTexture, which happily adds a texture even with no grid selection.</summary>
    private S3DMaterial? GetOrCreateTargetMaterial()
    {
        if (SelectedS3DMaterialRow is { } row)
        {
            return row.Material;
        }

        if (SelectedS3DModel is not { } model)
        {
            return null;
        }

        if (model.Materials.Count == 0)
        {
            model.Materials.Add(new S3DMaterial());
        }

        return model.Materials[0];
    }

    /// <summary>"ADD FROM PACKAGE" - references an FSH entry already in the open package as a new texture on the target material, no file import needed.</summary>
    private void AddS3DMaterialTextureFromPackage()
    {
        if (SelectedFshEntryForMaterial is not { } fshVm)
        {
            return;
        }

        var material = GetOrCreateTargetMaterial();
        if (material is null)
        {
            return;
        }

        material.Textures.Add(new S3DMaterialTexture
        {
            TextureId = fshVm.Entry.TGI.InstanceID,
            Name = string.IsNullOrWhiteSpace(S3DNewTextureName) ? fshVm.InstanceHex : S3DNewTextureName,
        });

        RefreshS3DMaterialRows();
        OnS3DMaterialEdited();
        StatusMessage = $"Added texture reference to {fshVm.InstanceHex} - click APPLY/SAVE on the model to persist it.";
    }

    /// <summary>"ADD FROM FILE..." - imports an external .fsh file as a brand-new package entry (in SC4's shared texture group, GRP_FSH, matching Ilive Reader's own OnMenuAddTextureExtFile) and references it as a new texture on the target material.</summary>
    public void AddS3DMaterialTextureFromFile(string filePath)
    {
        var material = GetOrCreateTargetMaterial();
        if (material is null)
        {
            return;
        }

        try
        {
            var bytes = File.ReadAllBytes(filePath);
            var instanceId = RandomizeS3DMaterialInstance || string.IsNullOrWhiteSpace(S3DMaterialNewInstanceText)
                ? TgiGenerator.GenerateRandomId()
                : EntryClipboard.ParseHex(S3DMaterialNewInstanceText);

            var tgi = TgiFactory.Exact(EntryTypeIds.Fsh, GrpFshGroupId, instanceId);
            var newEntry = _service.AddEntryFromClipboard(typeof(DBPFEntryFSH).AssemblyQualifiedName!, tgi, bytes);
            if (newEntry is null)
            {
                StatusMessage = "Could not create the new FSH entry.";
                return;
            }

            Entries.Add(new EntryItemViewModel(newEntry));
            RefreshDisplayedEntries();
            RefreshS3DPackageFshEntries();

            material.Textures.Add(new S3DMaterialTexture
            {
                TextureId = instanceId,
                Name = string.IsNullOrWhiteSpace(S3DNewTextureName) ? Path.GetFileNameWithoutExtension(filePath) : S3DNewTextureName,
            });

            RefreshS3DMaterialRows();
            OnS3DMaterialEdited();
            StatusMessage = $"Added {filePath} as a new texture (0x{instanceId:X8}) - click APPLY/SAVE on the model to persist it.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error adding texture from file: {ex.Message}";
        }
    }

    /// <summary>"REPLACE TEXTURE..." - overwrites the selected row's resolved FSH package entry with a new file's bytes (TGI unchanged), Ilive Reader's OnMenuReplaceTexture. Applied straight to the package, not deferred to APPLY/SAVE, since it edits a different entry than the one the Material Editor's "model" belongs to.</summary>
    public void ReplaceS3DMaterialTexture(string filePath)
    {
        if (SelectedS3DMaterialRow is not { } row)
        {
            return;
        }

        var fshEntry = FindMaterialFshEntry(row.Texture.TextureId, _s3DModelGroupId);
        if (fshEntry is null)
        {
            StatusMessage = $"Texture {row.TextureIdHex} is not in this package - use Add Texture instead.";
            return;
        }

        try
        {
            var bytes = File.ReadAllBytes(filePath);
            var index = Entries.ToList().FindIndex(e => e.Entry == fshEntry);
            var newEntry = _service.ReplaceEntryBytes(fshEntry, bytes);

            var newVm = new EntryItemViewModel(newEntry);
            if (index >= 0)
            {
                Entries[index] = newVm;
            }
            else
            {
                Entries.Add(newVm);
            }

            RefreshDisplayedEntries();
            RefreshS3DPackageFshEntries();
            RefreshS3DMaterialTexturePreview();
            StatusMessage = $"Replaced texture {row.TextureIdHex} from: {filePath}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error replacing texture: {ex.Message}";
        }
    }
}
