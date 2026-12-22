using System;
using RgbaImage = SixLabors.ImageSharp.Image<SixLabors.ImageSharp.PixelFormats.Rgba32>;

namespace SC4ModdingSuite.Models;

/// <summary>
/// The two image operations the game's UI relies on: cutting one state out of a button's
/// strip of states, and stretching a dialog's frame without blurring it.
/// </summary>
public static class UiImageSlicing
{
    /// <summary>Crops <paramref name="src"/> to the given (left,top,width,height) region,
    /// clamped defensively to whatever of the source is actually there (a malformed/
    /// out-of-range imagerect or button-state division shouldn't throw). Returns a NEW
    /// image - never mutates src - which the caller disposes.</summary>
    public static RgbaImage? Crop(RgbaImage src, int left, int top, int width, int height)
    {
        if (src.Width <= 0 || src.Height <= 0)
        {
            return null;
        }

        left = Math.Clamp(left, 0, src.Width - 1);
        top = Math.Clamp(top, 0, src.Height - 1);
        width = Math.Clamp(width, 1, src.Width - left);
        height = Math.Clamp(height, 1, src.Height - top);

        var dest = new RgbaImage(width, height);
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                dest[x, y] = src[left + x, top + y];
            }
        }

        return dest;
    }

    /// <summary>
    /// Port of Ilive Reader's <c>EdgeCxImage</c> (ui_common.cpp): 9-slice-scales
    /// <paramref name="src"/> to exactly <paramref name="destWidth"/>x<paramref name="destHeight"/>.
    /// The source is treated as a 3x3 grid of equal thirds - the 4 corner thirds are copied
    /// unstretched to the 4 corners of the result; the remaining middle third of each edge,
    /// and the very center third, are repeated (tiled) to fill however much space is left,
    /// rather than being stretched/blurred. This is what keeps a dialog's rounded corner/
    /// border artwork sharp at any dialog size.
    ///
    /// Always returns an image sized exactly destWidth x destHeight (never null except for
    /// a genuinely invalid destination size), since a shared chrome/background image is
    /// routinely reused at several different sizes across different dialogs, and a plain
    /// copy stands in for the 9-slice math only in the exact-match case.
    /// </summary>
    public static RgbaImage? StretchEdges(RgbaImage src, int destWidth, int destHeight)
    {
        if (destWidth <= 0 || destHeight <= 0)
        {
            return null;
        }

        var sw = src.Width;
        var sh = src.Height;
        if (sw == destWidth && sh == destHeight)
        {
            return src.Clone();
        }

        var thirdW = Math.Max(1, sw / 3);
        var thirdH = Math.Max(1, sh / 3);

        var dest = new RgbaImage(destWidth, destHeight);

        for (var y = 0; y < destHeight; y++)
        {
            var sourceY = SourcePosition(y, destHeight, sh, thirdH);
            for (var x = 0; x < destWidth; x++)
            {
                dest[x, y] = src[SourcePosition(x, destWidth, sw, thirdW), sourceY];
            }
        }

        return dest;
    }

    /// <summary>
    /// Along one side: the first and last third of the source are copied as they are, the
    /// middle one repeats in between. A destination smaller than one third has no room for
    /// either rule, so the result is kept inside the source.
    /// </summary>
    private static int SourcePosition(int position, int destLength, int sourceLength, int third)
    {
        var source = position < third ? position
            : position >= destLength - third ? sourceLength - (destLength - position)
            : third + (position - third) % third;
        return Math.Clamp(source, 0, sourceLength - 1);
    }
}
