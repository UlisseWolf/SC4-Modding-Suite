using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Media.Imaging;
using csDBPF;
using SC4ModdingSuite.Models;
using RgbaImage = SixLabors.ImageSharp.Image<SixLabors.ImageSharp.PixelFormats.Rgba32>;

namespace SC4ModdingSuite.ViewModels;

/// <summary>
/// Finds and prepares the images shown in the UI editor's preview, following the order of
/// Ilive Reader's <c>BuildPreviewUI</c> (<c>ui_common.cpp</c>). A node's "image" property is a
/// <c>{group,instance}</c> reference to an image in the same package or, for the shared frames
/// and button skins, in the game's own files.
/// </summary>
public sealed class UiPreviewImages
{
    private const string ButtonElement = "IGZWinBtn";
    private const string StretchedEdges = "edge";

    // A button's image is a strip with one picture per state, side by side.
    private const int ButtonStates = 4;
    private const int RadioCheckStates = 8;

    private readonly Func<uint, uint, DBPFEntry?> _findInPackage;
    private readonly UiElementIndexService _sharedImages;

    // Neither cache keeps a miss. A missing image is very often transient: the background
    // index scan (UiElementIndexService) simply hasn't reached the file it lives in yet,
    // especially right after the app starts. Remembering the miss would mean the image never
    // appears; looking it up again at the next refresh is cheap.
    private readonly Dictionary<string, RgbaImage> _sources = new();

    // The finished image as well, because the pixel-by-pixel work below would otherwise be
    // repeated for every node at every refresh. The key holds every input that can change the
    // result: nodes sharing a source image can still differ in crop, state or size.
    private readonly Dictionary<string, Bitmap> _finished = new();

    /// <param name="findInPackage">The open package's image entry with this Group and Instance.</param>
    /// <param name="sharedImages">Where to look for images that aren't in the package.</param>
    public UiPreviewImages(Func<uint, uint, DBPFEntry?> findInPackage, UiElementIndexService sharedImages)
    {
        _findInPackage = findInPackage;
        _sharedImages = sharedImages;
    }

    /// <summary>Forgets everything: another entry is being shown.</summary>
    public void Clear()
    {
        foreach (var source in _sources.Values)
        {
            source.Dispose();
        }

        _sources.Clear();
        _finished.Clear();
    }

    /// <summary>
    /// The image for <paramref name="node"/> at the given size, or null if it has none or it
    /// can't be found or read: the preview then shows that box with its plain colour.
    /// </summary>
    public Bitmap? Resolve(UiLegacyNode node, PixelSize size)
    {
        var reference = node.GetProp("image");
        if (string.IsNullOrEmpty(reference))
        {
            return null;
        }

        var key = $"{reference}|{node.GetProp("blttype")}|{node.GetProp("iid")}|{node.GetProp("style")}|{node.GetProp("imagerect")}|{size.Width}x{size.Height}";
        if (_finished.TryGetValue(key, out var finished))
        {
            return finished;
        }

        if (Source(reference) is not { } source || Prepare(node, source, size) is not { } bitmap)
        {
            return null;
        }

        _finished[key] = bitmap;
        return bitmap;
    }

    private RgbaImage? Source(string reference)
    {
        if (_sources.TryGetValue(reference, out var cached))
        {
            return cached;
        }

        var source = Load(reference);
        if (source is not null)
        {
            _sources[reference] = source;
        }

        return source;
    }

    /// <summary>
    /// Three steps, each on the result of the one before: a button's normal state, the node's
    /// own "imagerect", the stretched frame. <paramref name="source"/> stays in the cache and
    /// is never changed or disposed here; the images made along the way are.
    /// </summary>
    private static Bitmap? Prepare(UiLegacyNode node, RgbaImage source, PixelSize size)
    {
        var made = new List<RgbaImage>();
        var current = source;

        void Use(RgbaImage? next)
        {
            if (next is not null)
            {
                made.Add(next);
                current = next;
            }
        }

        try
        {
            if (node.GetProp("iid") == ButtonElement)
            {
                Use(NormalButtonState(current, node.GetProp("style")?.Contains("radiocheck") ?? false));
            }

            // "(left,top,right,bottom)", same convention as "area".
            var (left, top, right, bottom) = UiValueFormat.ParseRect(node.GetProp("imagerect"));
            if (right > left && bottom > top)
            {
                Use(UiImageSlicing.Crop(current, left, top, right - left, bottom - top));
            }

            if (node.GetProp("blttype") == StretchedEdges && size.Width > 0 && size.Height > 0)
            {
                Use(UiImageSlicing.StretchEdges(current, size.Width, size.Height));
            }

            return ImageConversion.ToAvaloniaBitmap(current);
        }
        catch
        {
            // Unusual pixel data, a pathological size...: one image must not take down the
            // whole preview.
            return null;
        }
        finally
        {
            foreach (var image in made)
            {
                image.Dispose();
            }
        }
    }

    /// <summary>
    /// The first of 8 states for a radio/check button, the second of 4 for the others. Ilive
    /// Reader's <c>Crop</c> takes the right edge; the one here takes a width.
    /// </summary>
    private static RgbaImage? NormalButtonState(RgbaImage strip, bool isRadioCheck) => isRadioCheck
        ? UiImageSlicing.Crop(strip, 0, 0, strip.Width / RadioCheckStates, strip.Height)
        : UiImageSlicing.Crop(strip, strip.Width / ButtonStates, 0, strip.Width / ButtonStates, strip.Height);

    private RgbaImage? Load(string reference)
    {
        try
        {
            var parts = reference.Trim('{', '}').Split(',');
            if (parts.Length != 2)
            {
                return null;
            }

            var group = EntryClipboard.ParseHex(parts[0]);
            var instance = EntryClipboard.ParseHex(parts[1]);
            if (_findInPackage(group, instance) is { } entry)
            {
                return Decode(entry);
            }

            // A copy, because the index is one shared, app-wide service that keeps its images:
            // Clear() disposing the original would break it for every other tab.
            return _sharedImages.ResolveSharedImage(EntryTypeIds.Image, group, instance)?.Clone();
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Never call DBPFEntryPNG.Decode() directly on a possibly-compressed entry: unlike
    /// DBPFEntryUI/DBPFEntryLTEXT/DBPFEntryFSH/DBPFEntryEXMP, its Decode() calls
    /// <c>Image.Load(ByteData)</c> directly with no IsCompressed check/QFS.Decompress call
    /// first (Entries/DBPFEntryPNG.cs) - a gap in that library. Most base-game/shared UI
    /// chrome images are QFS-compressed, so ImageSharp's format-sniffing would occasionally
    /// parse compressed bytes "successfully" into a non-null Image with garbage
    /// width/height. ByteData's setter is <c>protected</c> (DBPFEntry.cs), so there's no way
    /// to hand a fixed-up entry back into csDBPF's own Decode() - decoding directly via
    /// ImageSharp after this app's own RawEntryBytes.GetDecompressed sidesteps the gap, and
    /// doubles as the BMP/JPEG-under-the-same-shared-TypeID fallback in one step, since
    /// Image.Load auto-detects the real format instead of assuming PNG specifically.
    /// </summary>
    private static RgbaImage? Decode(DBPFEntry entry)
    {
        try
        {
            var bytes = RawEntryBytes.GetDecompressed(entry);
            if (bytes is null || bytes.Length == 0)
            {
                return null;
            }

            using var image = SixLabors.ImageSharp.Image.Load(bytes);
            // .CloneAs<Rgba32>() guarantees a concrete Image<Rgba32> regardless of the
            // decoded image's own exact pixel format (indexed/greyscale/etc PNGs all decode
            // to something other than Rgba32 directly) - required anyway since
            // UiImageSlicing's per-pixel indexer needs a known concrete pixel type to
            // compile against.
            return image.CloneAs<SixLabors.ImageSharp.PixelFormats.Rgba32>();
        }
        catch
        {
            return null;
        }
    }
}
