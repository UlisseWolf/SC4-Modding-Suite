using System.Text;
using csDBPF;
using SC4ModdingSuite.Models;

namespace SC4ModdingSuite.Tests;

/// <summary>
/// A temporary folder for one test, deleted afterwards. Tests build their own small packages
/// here: no SC4 file is ever needed or committed.
/// </summary>
public sealed class TempFolder : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("sc4suite-tests").FullName;

    public string File(string name) => System.IO.Path.Combine(Path, name);

    public void Dispose() => Directory.Delete(Path, recursive: true);
}

/// <summary>Builds and reads back the packages the tests use.</summary>
public static class TestPackages
{
    /// <summary>Compressible data, different for every seed and long enough for QFS (50 bytes or more).</summary>
    public static byte[] Data(int seed) => Enumerable.Range(0, 120).Select(x => (byte)(x % 9 + seed)).ToArray();

    public static DbpfService NewPackage(params (TGI Tgi, byte[] Data, bool Compress)[] entries)
    {
        var service = new DbpfService();
        service.CreateNew();
        foreach (var (tgi, data, compress) in entries)
        {
            service.AddNewEntry(tgi, data, compress);
        }

        return service;
    }

    public static DbpfService Open(string path)
    {
        var service = new DbpfService();
        service.Open(path);
        return service;
    }

    /// <summary>The package's own entries, without the Directory subfile the writer adds.</summary>
    public static List<DBPFEntry> Entries(DBPFFile file) =>
        file.ListOfEntries.Where(e => !e.TGI.IsExactly(DbpfWriter.DirectoryTgi)).ToList();

    public static DBPFEntry Entry(DBPFFile file, TGI tgi) =>
        Assert.Single(file.ListOfEntries, e => e.TGI.IsExactly(tgi));

    /// <summary>Fails unless the file holds exactly these entries, with exactly this uncompressed data.</summary>
    public static void AssertHolds(DBPFFile file, params (TGI Tgi, byte[] Data)[] expected)
    {
        Assert.Equal(expected.Length, Entries(file).Count);
        foreach (var (tgi, data) in expected)
        {
            Assert.Equal(data, RawEntryBytes.GetDecompressed(Entry(file, tgi)));
        }
    }
}

/// <summary>Exemplars written byte by byte, so a defect in the app's own encoder can't hide.</summary>
public static class TestExemplars
{
    public static readonly (uint Type, uint Group, uint Instance) Parent = (0x05342861, 0x11111111, 0x22222222);

    private const ushort Uint32Type = 0x300;
    private const ushort StringType = 0xC00;
    private const ushort Repeated = 0x80;

    /// <summary>A text exemplar with one property and <see cref="Parent"/>, written in the game's order: Group, Instance, Type.</summary>
    public static byte[] Text(string parent = "0x11111111,0x22222222,0x05342861", string signature = "EQZT1###") =>
        Encoding.Latin1.GetBytes(signature + "\r\nParentCohort=Key:{" + parent + "}\r\nPropCount=0x00000001\r\n"
            + "0x27812810:{\"Occupant Size\"}=Float32:3:{15.997,43.539001,20.351999}\r\n");

    public static byte[] Binary(uint propertyCount, params byte[][] properties) =>
        Encoding.ASCII.GetBytes("EQZB1###")
            .Concat(Numbers(Parent.Type, Parent.Group, Parent.Instance, propertyCount))
            .Concat(properties.SelectMany(p => p))
            .ToArray();

    public static byte[] SingleNumber(uint id, uint value) =>
        Header(id, Uint32Type, 0).Append((byte)0).Concat(Numbers(value)).ToArray();

    public static byte[] NumberArray(uint id, params uint[] values) =>
        Header(id, Uint32Type, Repeated).Append((byte)0).Concat(Numbers((uint)values.Length)).Concat(Numbers(values)).ToArray();

    public static byte[] String(uint id, string text) =>
        Header(id, StringType, Repeated).Append((byte)0).Concat(Numbers((uint)text.Length)).Concat(Encoding.ASCII.GetBytes(text)).ToArray();

    private static IEnumerable<byte> Header(uint id, ushort type, ushort flag) =>
        LittleEndian.GetBytes(id).Concat(LittleEndian.GetBytes(type)).Concat(LittleEndian.GetBytes(flag));

    private static byte[] Numbers(params uint[] values) => values.SelectMany(LittleEndian.GetBytes).ToArray();
}
