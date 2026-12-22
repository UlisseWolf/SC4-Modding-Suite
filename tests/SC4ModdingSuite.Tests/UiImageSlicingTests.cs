using SC4ModdingSuite.Models;
using SixLabors.ImageSharp.PixelFormats;
using RgbaImage = SixLabors.ImageSharp.Image<SixLabors.ImageSharp.PixelFormats.Rgba32>;

namespace SC4ModdingSuite.Tests;

public sealed class UiImageSlicingTests
{
    [Fact]
    public void Crop_stays_inside_the_image()
    {
        using var source = Numbered(4, 2);
        using var cropped = UiImageSlicing.Crop(source, 2, 1, 99, 99)!;
        Assert.Equal((2, 1), (cropped.Width, cropped.Height));
        Assert.Equal(source[2, 1], cropped[0, 0]);
    }

    [Fact]
    public void Stretching_keeps_the_corners_and_repeats_the_middle()
    {
        using var source = Numbered(3, 3);
        using var stretched = UiImageSlicing.StretchEdges(source, 7, 5)!;
        Assert.Equal((7, 5), (stretched.Width, stretched.Height));
        Assert.Equal(source[0, 0], stretched[0, 0]);
        Assert.Equal(source[2, 2], stretched[6, 4]);
        Assert.Equal(source[1, 1], stretched[3, 2]);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 9)]
    public void A_very_small_box_is_no_problem(int width, int height)
    {
        using var source = Numbered(30, 30);
        using var stretched = UiImageSlicing.StretchEdges(source, width, height)!;
        Assert.Equal((width, height), (stretched.Width, stretched.Height));
    }

    /// <summary>An image where every pixel is different.</summary>
    private static RgbaImage Numbered(int width, int height)
    {
        var image = new RgbaImage(width, height);
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                image[x, y] = new Rgba32((byte)x, (byte)y, 0, 255);
            }
        }

        return image;
    }
}
