using System.Text;
using System.Text.Json.Nodes;
using csDBPF;
using SC4ModdingSuite.Mcp.Tools;
using SC4ModdingSuite.Models;

namespace SC4ModdingSuite.Tests;

/// <summary>The MCP tool export_fsh_png never replaces a file unless it is told to.</summary>
public sealed class ExportFshPngTests
{
    private static readonly TGI Texture = TgiFactory.Exact(EntryTypeIds.Fsh, 1, 2);
    private static readonly byte[] PngSignature = { 0x89, (byte)'P', (byte)'N', (byte)'G' };

    /// <summary>An FSH with one 2x2 picture of 32 bits per pixel (code 0x7D).</summary>
    private static byte[] Fsh()
    {
        const int directoryEnd = 24;
        const int imageHeaderSize = 16;
        var pixels = Enumerable.Repeat(new byte[] { 10, 20, 30, 255 }, 4).SelectMany(p => p).ToArray();
        var size = directoryEnd + imageHeaderSize + pixels.Length;
        return Encoding.ASCII.GetBytes("SHPI")
            .Concat(LittleEndian.GetBytes((uint)size)).Concat(LittleEndian.GetBytes(1u))
            .Concat(Encoding.ASCII.GetBytes("G2640000")).Concat(LittleEndian.GetBytes((uint)directoryEnd))
            .Concat(new byte[] { 0x7D, 0, 0, 0, 2, 0, 2, 0, 0, 0, 0, 0, 0, 0, 0, 0 })
            .Concat(pixels).ToArray();
    }

    private static bool Export(string package, string output, bool? overwrite, out string answer)
    {
        var arguments = new JsonObject
        {
            ["path"] = package, ["type"] = $"{Texture.TypeID:X8}", ["group"] = "00000001", ["instance"] = "00000002", ["outputPath"] = output,
        };
        if (overwrite is not null)
        {
            arguments["overwrite"] = overwrite;
        }

        var result = ToolRegistry.BuildDefault().HandleToolsCall(new JsonObject { ["name"] = "export_fsh_png", ["arguments"] = arguments });
        answer = result.ToJsonString();
        return result["isError"]?.GetValue<bool>() != true;
    }

    [Fact]
    public void An_existing_file_is_replaced_only_with_overwrite()
    {
        using var folder = new TempFolder();
        var package = folder.File("a.dat");
        TestPackages.NewPackage((Texture, Fsh(), false)).SaveAs(package);
        var packageBytes = File.ReadAllBytes(package);
        var output = folder.File("picture.png");

        Assert.True(Export(package, output, overwrite: null, out var answer), answer);
        Assert.Equal(PngSignature, File.ReadAllBytes(output).Take(4));

        File.WriteAllText(output, "mine");
        foreach (var overwrite in new bool?[] { null, false })
        {
            Assert.False(Export(package, output, overwrite, out answer));
            Assert.Contains("already exists", answer);
            Assert.Equal("mine", File.ReadAllText(output));
        }

        Assert.True(Export(package, output, overwrite: true, out answer), answer);
        Assert.Equal(PngSignature, File.ReadAllBytes(output).Take(4));

        Assert.False(Export(package, package, overwrite: true, out _));
        Assert.Equal(packageBytes, File.ReadAllBytes(package));
    }
}
