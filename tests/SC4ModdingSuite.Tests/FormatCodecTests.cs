using System.Globalization;
using System.Numerics;
using System.Text;
using csDBPF;
using SC4ModdingSuite.Models;

namespace SC4ModdingSuite.Tests;

/// <summary>Reading a format and writing it back without changes gives the same bytes.</summary>
public sealed class FormatCodecTests
{
    [Fact]
    public void Mco_round_trip()
    {
        var data = Enumerable.Range(1, 12).SelectMany(n => LittleEndian.GetBytes((uint)n)).ToArray();
        Assert.True(McoCodec.TryDecode(data, out var decoded));
        Assert.Equal(data, McoCodec.Encode(decoded));
    }

    [Fact]
    public void Lot_data_round_trip()
    {
        var lot = new LdCodec.LdData(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, "My lot", new[] { "a.dat", "b.dat" });
        var data = LdCodec.Encode(lot);
        Assert.True(LdCodec.TryDecode(data, out var decoded));
        Assert.Equal("My lot", decoded.LotName);
        Assert.Equal(new[] { "a.dat", "b.dat" }, decoded.Plugins);
        Assert.Equal(data, LdCodec.Encode(decoded));
    }

    [Fact]
    public void Lev_round_trip_with_two_sections()
    {
        var data = Encoding.Latin1.GetBytes("Header\r\n#\tName\tValue\r\n\ta\t1\r\n\tb\t2\r\n#\tOther\r\n\tc\r\n");
        Assert.True(LevCodec.TryDecode(data, out var decoded));
        Assert.Equal("Header", decoded.Header);
        Assert.Equal(2, decoded.Sections.Count);
        Assert.Equal(new[] { "a", "b" }, decoded.Sections[0].Columns[0].Values);
        Assert.Equal(data, LevCodec.Encode(decoded));
        Assert.True(LosslessSave.IsPossible(data, decoded));
    }

    [Theory]
    [InlineData("H\r\n#\tA\tB\r\n\t1\r\n\t2\t3\r\n")] // a short row: 3 would move up a row
    [InlineData("H\r\n#\tA\r\n\t1\r\n\t2")] // no final line break: 2 would be lost
    [InlineData("H\r\n#\tA\r\n\t1\r\n\r\n#\tB\r\n\t2\r\n")] // a blank line would become a row
    public void A_lev_that_would_change_can_not_be_saved(string text)
    {
        var data = Encoding.Latin1.GetBytes(text);
        Assert.True(LevCodec.TryDecode(data, out var decoded));
        Assert.False(LosslessSave.IsPossible(data, decoded));
    }

    [Fact]
    public void Trailing_data_makes_mco_and_lot_data_read_only()
    {
        var menu = Enumerable.Range(1, 12).SelectMany(n => LittleEndian.GetBytes((uint)n)).ToArray();
        var lot = LdCodec.Encode(new LdCodec.LdData(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, "My lot", new[] { "a.dat" }));
        foreach (var (extra, expected) in new[] { (Array.Empty<byte>(), true), (new byte[] { 1, 2, 3 }, false) })
        {
            var longMenu = menu.Concat(extra).ToArray();
            var longLot = lot.Concat(extra).ToArray();
            Assert.True(McoCodec.TryDecode(longMenu, out var decodedMenu));
            Assert.True(LdCodec.TryDecode(longLot, out var decodedLot));
            Assert.Equal(expected, LosslessSave.IsPossible(longMenu, decodedMenu));
            Assert.Equal(expected, LosslessSave.IsPossible(longLot, decodedLot));
        }
    }

    [Theory]
    [InlineData(0u, 2)] // triangles
    [InlineData(1u, 4)] // strip
    [InlineData(2u, 4)] // fan
    [InlineData(6u, 2)] // one whole quad, two triangles
    public void S3d_round_trip_and_triangles(uint primitiveType, int expectedTriangles)
    {
        var model = new S3DModel { MajorRevision = 1, MinorRevision = 5 };
        var vertices = new S3DVertexBlock { Format = 0x80004001 }; // position + UV
        for (var i = 0; i < 6; i++)
        {
            vertices.Positions.Add(new Vector3(i, i * 2, 0.5f));
            vertices.Uvs.Add(new Vector2(0.25f, i));
        }

        var indices = new S3DIndexBlock();
        indices.Indices.AddRange(new ushort[] { 0, 1, 2, 3, 4, 5 });
        var primitives = new S3DPrimBlock();
        primitives.Primitives.Add(new S3DPrimitive { Type = primitiveType, First = 0, Count = 6 });
        model.VertexBlocks.Add(vertices);
        model.IndexBlocks.Add(indices);
        model.PrimBlocks.Add(primitives);

        var data = S3DWriter.Encode(model);
        var decoded = S3DParser.Parse(data)!;
        Assert.Equal(vertices.Positions, decoded.VertexBlocks[0].Positions);
        Assert.Equal(vertices.Uvs, decoded.VertexBlocks[0].Uvs);
        Assert.Equal(expectedTriangles, decoded.EnumerateTriangles(0, null).Count());
        Assert.Equal(data, S3DWriter.Encode(decoded));
    }

    [Fact]
    public void Plugin_xml_has_decimal_points_and_escaped_text_on_an_italian_pc()
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("it-IT");
        try
        {
            var exemplar = new DBPFEntryEXMP(new TGI(EntryTypeIds.Exemplar, 1, 2));
            exemplar.AddOrUpdateProperty(new DBPFPropertyFloat(new[] { 15.997f, 43.5f, 20.25f }, DBPF.Encoding.Binary) { ID = 0x27812810 });
            exemplar.AddOrUpdateProperty(new DBPFPropertyString("Fish & \"Chips\"", DBPF.Encoding.Binary) { ID = 0x20 });

            ExemplarEncodeWorkaround.Encode(exemplar, compress: false);

            var xml = System.Xml.Linq.XDocument.Parse(PluginDescriptionXml.Generate(exemplar, null));

            var dimensions = Assert.Single(xml.Descendants("DIMENSIONS"));
            Assert.Equal("15.997", dimensions.Attribute("Width")!.Value);
            Assert.Equal("20.250", dimensions.Attribute("Depth")!.Value);
            Assert.Contains("Fish & \"Chips\"", xml.Descendants("PROPERTY").Select(p => p.Attribute("Value")!.Value));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }
}
