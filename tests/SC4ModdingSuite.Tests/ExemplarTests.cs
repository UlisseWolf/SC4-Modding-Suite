using System.Text;
using csDBPF;
using SC4ModdingSuite.Models;

namespace SC4ModdingSuite.Tests;

public sealed class ExemplarTests
{
    private const uint OccupantSize = 0x27812810;

    private static readonly TGI Tgi = new(EntryTypeIds.Exemplar, 0x0A0B0C0D, 0x01020304);
    private static readonly TGI OtherTgi = new(EntryTypeIds.Exemplar, 0x0A0B0C0D, 0x01020305);

    [Theory]
    [InlineData("EQZT1###")]
    [InlineData("CQZT1###")]
    public void Text_parent_cohort_is_group_instance_type(string signature) =>
        Assert.Equal(TestExemplars.Parent, ExemplarBinaryParser.Parse(TestExemplars.Text(signature: signature)).ParentCohort);

    [Fact]
    public void Binary_exemplar_is_read_completely()
    {
        var data = TestExemplars.Binary(3,
            TestExemplars.SingleNumber(0x10, 2),
            TestExemplars.String(0x20, "Test name"),
            TestExemplars.NumberArray(0x88EDC900, 1, 0xFFFFFFFF, 3));

        var parsed = ExemplarBinaryParser.Parse(data);

        Assert.True(parsed.IsWellFormed, parsed.Error);
        Assert.Equal(TestExemplars.Parent, parsed.ParentCohort);
        Assert.Equal(new uint[] { 0x10, 0x20, 0x88EDC900 }, parsed.Properties.Select(p => p.Id));
        Assert.Equal(new object[] { 2u }, parsed.Properties[0].Values);
        Assert.Equal(new object[] { "Test name" }, parsed.Properties[1].Values);
        Assert.Equal(new object[] { 1u, 0xFFFFFFFFu, 3u }, parsed.Properties[2].Values);
    }

    [Fact]
    public void Cut_off_exemplar_is_an_error_not_a_crash()
    {
        var data = TestExemplars.Binary(2, TestExemplars.String(0x20, "Test name"), TestExemplars.NumberArray(0x88EDC900, 1, 2, 3));
        for (var length = 0; length < data.Length; length++)
        {
            Assert.False(ExemplarBinaryParser.Parse(data[..length]).IsWellFormed);
        }
    }

    [Fact]
    public void Editing_one_property_changes_only_that()
    {
        using var folder = new TempFolder();
        var path = folder.File("a.dat");
        TestPackages.NewPackage((Tgi, TestExemplars.Text(), false), (OtherTgi, TestExemplars.Text(), false)).SaveAs(path);

        var service = TestPackages.Open(path);
        var entry = (DBPFEntryEXMP)TestPackages.Entry(service.CurrentFile!, Tgi);
        var values = new object[] { 16f, 43.539001f, 20.351999f };
        service.AddOrUpdateProperty(entry, ExemplarBinaryParser.ToDbpfProperty(new ParsedExemplarProperty
        {
            Id = OccupantSize,
            DataType = DBPFProperty.PropertyDataType.FLOAT32,
            Values = values,
        }));
        service.SaveAs(path);

        var file = DbpfFileReader.Open(path);
        var saved = RawEntryBytes.GetDecompressed(TestPackages.Entry(file, Tgi))!;
        var parsed = ExemplarBinaryParser.Parse(saved);
        Assert.Equal("EQZB", Encoding.ASCII.GetString(saved, 0, 4));
        Assert.Equal(TestExemplars.Parent, parsed.ParentCohort);
        Assert.Equal(values, Assert.Single(parsed.Properties).Values);
        Assert.Equal(TestExemplars.Text(), RawEntryBytes.GetDecompressed(TestPackages.Entry(file, OtherTgi)));
    }

    public static IEnumerable<object[]> CompressionSamples() => new[]
    {
        new object[] { "text", TestExemplars.Text() },
        new object[] { "text cohort", TestExemplars.Text(signature: "CQZT1###") },
        new object[] { "empty", TestExemplars.Binary(0) },
        new object[] { "under 50 bytes", TestExemplars.Binary(1, TestExemplars.SingleNumber(0x10, 2)) },
        new object[] { "string and arrays", TestExemplars.Binary(41, Enumerable.Range(0, 40)
            .Select(i => TestExemplars.NumberArray(0x88EDC900u + (uint)i, 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, (uint)i))
            .Prepend(TestExemplars.String(0x20, "Test name")).ToArray()) },
        new object[] { "damaged", TestExemplars.Binary(3, TestPackages.Data(1)) },
        new object[] { "data after the last property", TestExemplars.Binary(1, TestExemplars.String(0x20, "Test name"), new byte[60]) },
        new object[] { "incompressible", TestExemplars.Binary(3, Enumerable.Range(0, 200).Select(x => (byte)(x * 7)).ToArray()) },
    };

    [Theory]
    [MemberData(nameof(CompressionSamples))]
    public void Changing_compression_never_changes_the_data(string sample, byte[] data)
    {
        using var folder = new TempFolder();
        var path = folder.File("a.dat");
        TestPackages.NewPackage((Tgi, data, false)).SaveAs(path);

        foreach (var compress in new[] { true, false })
        {
            var service = TestPackages.Open(path);
            Assert.Equal(0, service.SetAllEntriesCompression(compress).failed);
            service.SaveAs(path);

            var saved = TestPackages.Entry(DbpfFileReader.Open(path), Tgi);
            Assert.True(compress && QFS.Compress(data) is not null == saved.IsCompressed || !compress && !saved.IsCompressed, sample);
            Assert.Equal(data, RawEntryBytes.GetDecompressed(saved));
        }
    }
}
