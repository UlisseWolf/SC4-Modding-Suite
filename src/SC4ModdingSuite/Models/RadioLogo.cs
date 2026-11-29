using System;
using System.IO;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace SC4ModdingSuite.Models;

/// <summary>
/// Brings a station logo to the size SC4Radio-Station expects: a square PNG of
/// <see cref="Size"/> × <see cref="Size"/> pixels. The DLL fits the logo into a 96 × 96 frame;
/// 256 × 256 keeps it sharp after that scaling while keeping the pack small.
/// A non-square image is scaled to fit and centred on a transparent square (the dialog
/// blends transparency over its own background colour), so nothing is cropped or stretched.
/// </summary>
public static class RadioLogo
{
    public const int Size = 256;

    public sealed record Result(byte[] Bytes, bool Resized, int OriginalWidth, int OriginalHeight);

    /// <summary>Returns the logo unchanged when it is already a 256 × 256 PNG, otherwise a resized 256 × 256 PNG.</summary>
    public static Result Normalize(byte[] imageBytes)
    {
        using var image = Image.Load<Rgba32>(imageBytes);
        var width = image.Width;
        var height = image.Height;

        if (width == Size && height == Size && RadioStationPack.ImageExtension(imageBytes) == ".png")
        {
            return new Result(imageBytes, false, width, height);
        }

        // Only the first frame of an animated GIF is kept: the logo is a still image.
        while (image.Frames.Count > 1)
        {
            image.Frames.RemoveFrame(image.Frames.Count - 1);
        }

        image.Mutate(x => x.Resize(new ResizeOptions
        {
            Size = new SixLabors.ImageSharp.Size(Size, Size),
            Mode = ResizeMode.Pad,
            PadColor = Color.Transparent,
            Sampler = KnownResamplers.Lanczos3,
        }));

        image.Metadata.ExifProfile = null;
        image.Metadata.XmpProfile = null;

        using var output = new MemoryStream();
        image.SaveAsPng(output);
        return new Result(output.ToArray(), true, width, height);
    }
}
