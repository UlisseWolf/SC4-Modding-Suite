using System.Text.Json;
using csDBPF;
using SC4ModdingSuite.Models;

namespace SC4ModdingSuite.Tests;

/// <summary>
/// Reading one entry of a package without loading the others: the UI preview takes its shared
/// images from the game's own files, which are more than 100 MB each.
/// </summary>
[Collection(TestDataFolder.Shared)]
public sealed class SingleEntryReadTests
{
    private const int Megabyte = 1024 * 1024;

    private static readonly TGI Picture = TgiFactory.Exact(EntryTypeIds.Image, 5, 6);
    private static readonly TGI ZeroIds = TgiFactory.Exact(EntryTypeIds.Ui, 0, 0);
    private static readonly TGI Empty = TgiFactory.Exact(EntryTypeIds.S3D, 1, 2);
    private static readonly TGI Large = TgiFactory.Exact(EntryTypeIds.S3D, 3, 4);

    [Fact]
    public void One_entry_is_read_as_when_the_whole_package_is()
    {
        using var folder = new TempFolder();
        var path = folder.File("a.dat");
        TestPackages.NewPackage(
            (Picture, TestPackages.Data(1), true), (ZeroIds, TestPackages.Data(2), false), (Empty, Array.Empty<byte>(), false)).SaveAs(path);

        foreach (var expected in DbpfFileReader.Open(path).ListOfEntries)
        {
            var read = DbpfFileReader.ReadEntry(path, expected.TGI);

            Assert.NotNull(read);
            Assert.True(read!.TGI.IsExactly(expected.TGI));
            Assert.Equal(expected.IsCompressed, read.IsCompressed);
            Assert.Equal(expected.ByteData ?? Array.Empty<byte>(), read.ByteData ?? Array.Empty<byte>());
        }
    }

    [Fact]
    public void An_entry_that_is_not_there_is_null()
    {
        using var folder = new TempFolder();
        var path = folder.File("a.dat");
        TestPackages.NewPackage((Picture, TestPackages.Data(1), true)).SaveAs(path);

        // Zero is a number like any other here, not "any Group".
        Assert.Null(DbpfFileReader.ReadEntry(path, TgiFactory.Exact(EntryTypeIds.Image, 0, 6)));
    }

    [Fact]
    public void A_file_that_is_not_a_package_is_reported_with_its_name()
    {
        using var folder = new TempFolder();
        var path = folder.File("a.dat");
        File.WriteAllText(path, "not a package");

        Assert.Contains("a.dat", Assert.Throws<InvalidDataException>(() => DbpfFileReader.ReadEntry(path, Picture)).Message);
    }

    /// <summary>
    /// Every shared image loaded the whole package it is in: the first click on a UI layout took
    /// up to 27 seconds. Memory is measured because, unlike time, it is the same on every computer.
    /// </summary>
    [Fact]
    public void A_shared_image_does_not_load_the_rest_of_its_package()
    {
        using var folder = new TempFolder();
        var path = folder.File("game.dat");
        TestPackages.NewPackage((Large, new byte[20 * Megabyte], false), (Picture, Png(), false)).SaveAs(path);
        var index = IndexWithPictureIn(path);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var image = index.ResolveSharedImage(EntryTypeIds.Image, Picture.GroupID, Picture.InstanceID);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(4, image!.Width);
        Assert.True(allocated < 10 * Megabyte, $"{allocated} bytes were allocated for a picture of 4 x 4 pixels.");
    }

    private static byte[] Png()
    {
        using var picture = new SixLabors.ImageSharp.Image<SixLabors.ImageSharp.PixelFormats.Rgba32>(4, 4);
        using var png = new MemoryStream();
        picture.Save(png, new SixLabors.ImageSharp.Formats.Png.PngEncoder());
        return png.ToArray();
    }

    /// <summary>The service as it is after a scan, which itself needs a running window: it reads its own cache file.</summary>
    private static UiElementIndexService IndexWithPictureIn(string path)
    {
        var cachePath = Path.Combine(AppDataFolder.Root, "ui_element_index.json");
        var scannedFile = new
        {
            ReaderVersion = 2,
            ImageEntries = new[] { new { GroupId = Picture.GroupID, InstanceId = Picture.InstanceID } },
        };
        File.WriteAllText(cachePath, JsonSerializer.Serialize(new Dictionary<string, object> { [path] = scannedFile }));
        try
        {
            return new UiElementIndexService();
        }
        finally
        {
            File.Delete(cachePath);
        }
    }
}
