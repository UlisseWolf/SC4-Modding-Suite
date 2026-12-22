using System;
using System.Collections.ObjectModel;
using System.Linq;
using csDBPF;
using SC4ModdingSuite.Models;

namespace SC4ModdingSuite.ViewModels;

/// <summary>
/// Image preview for PNG/BMP/JPEG, FSH and station logos, with zoom.
/// </summary>
public sealed partial class MainWindowViewModel
{
    private void InitializeImagesCommands()
    {
        ZoomInCommand = new RelayCommand(_ => ZoomFactor = Math.Min(ZoomFactor * 1.25, 8.0));
        ZoomOutCommand = new RelayCommand(_ => ZoomFactor = Math.Max(ZoomFactor / 1.25, 0.1));
        ZoomResetCommand = new RelayCommand(_ => ZoomFactor = 1.0);
    }

    // ---------------------------------------------------------------
    // Image preview (PNG / FSH entries)
    // ---------------------------------------------------------------

    public ObservableCollection<ImageItemViewModel> PreviewImages { get; } = new();

    public bool HasImagePreview => PreviewImages.Count > 0;

    private ImageItemViewModel? _selectedPreviewImage;
    public ImageItemViewModel? SelectedPreviewImage
    {
        get => _selectedPreviewImage;
        set => SetField(ref _selectedPreviewImage, value);
    }

    private double _zoomFactor = 1.0;
    public double ZoomFactor
    {
        get => _zoomFactor;
        private set => SetField(ref _zoomFactor, value);
    }

    public RelayCommand ZoomInCommand { get; private set; } = null!;
    public RelayCommand ZoomOutCommand { get; private set; } = null!;
    public RelayCommand ZoomResetCommand { get; private set; } = null!;

    /// <summary>
    /// Populates <see cref="PreviewImages"/> when the selected entry is a PNG or FSH image,
    /// using csDBPF's own decoders (<c>DBPFEntryPNG.PNGImage</c> /
    /// <c>DBPFEntryFSH.Entries[].Image</c> - csDBPF already fully implements FSH decoding,
    /// including DXT1/DXT3 and every uncompressed bit depth, so no decoding logic needs to
    /// be ported from Ilive Reader here). A multi-image FSH file (several named sub-images
    /// packed into one entry, e.g. a building's texture set) yields one <see cref="ImageItemViewModel"/>
    /// per sub-image, mirroring the sub-image selector in Ilive Reader's own image viewer.
    /// </summary>
    private void LoadImagePreview()
    {
        if (SelectedEntry is null)
        {
            return;
        }

        try
        {
            switch (SelectedEntry.Entry)
            {
                case DBPFEntryPNG png:
                    // Never png.Decode(): it hands ByteData to ImageSharp without checking
                    // IsCompressed first (Entries/DBPFEntryPNG.cs), unlike every other
                    // structured entry type in csDBPF. For a compressed entry (routine for
                    // base-game assets) that doesn't reliably throw, so it can silently
                    // produce a garbage-sized image. TryDecodeAnyFormat gets decompressed
                    // bytes, and also recognizes the BMP/JPEG images sharing this Type ID.
                    AddPreviewImage("Image", ImageConversion.TryDecodeAnyFormat(RawEntryBytes.GetDecompressed(png)));
                    break;

                case var logo when logo.TGI.TypeID == RadioStationPack.TypeLogo:
                    // SC4Radio-Station pack logo: PNG/JPEG/BMP/GIF bytes as they are.
                    AddPreviewImage("Station logo", ImageConversion.TryDecodeAnyFormat(RawEntryBytes.GetDecompressed(logo)));
                    break;

                case DBPFEntryFSH fsh:
                    AddFshPreviewImages(fsh);
                    break;
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error decoding image: {ex.Message}";
        }

        SelectedPreviewImage = PreviewImages.Count > 0 ? PreviewImages[0] : null;
        OnPropertyChanged(nameof(HasImagePreview));
        OnPropertyChanged(nameof(ShowTextDetails));
    }

    private void AddPreviewImage(string label, Avalonia.Media.Imaging.Bitmap? bitmap)
    {
        if (bitmap is not null)
        {
            PreviewImages.Add(new ImageItemViewModel { Label = label, Bitmap = bitmap });
        }
    }

    /// <summary>One image per sub-image of the FSH file, or its main image if it lists none.</summary>
    private void AddFshPreviewImages(DBPFEntryFSH fsh)
    {
        fsh.Decode();
        if (fsh.Entries is not null)
        {
            foreach (var fshEntry in fsh.Entries)
            {
                AddPreviewImage($"{fshEntry.Name} ({fshEntry.Width}x{fshEntry.Height})", ImageConversion.ToAvaloniaBitmap(fshEntry.Image));
            }
        }

        if (PreviewImages.Count == 0)
        {
            AddPreviewImage("FSH", ImageConversion.ToAvaloniaBitmap(fsh.Image));
        }
    }
}
