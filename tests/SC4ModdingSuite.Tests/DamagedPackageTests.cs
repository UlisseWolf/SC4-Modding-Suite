using System.Text;
using csDBPF;
using SC4ModdingSuite.Models;

namespace SC4ModdingSuite.Tests;

/// <summary>
/// Packages written byte by byte, not with <see cref="DbpfWriter"/>, so a mistake shared by the
/// reader and the writer can't hide. csDBPF opens the damaged ones without any error.
/// </summary>
public sealed class DamagedPackageTests
{
    private const int HeaderSize = 96;
    private const int IndexRecordSize = 20;
    private const int IndexPositionOffset = 40;
    private const int IndexSizeOffset = 44;

    private static byte[] Package(params (TGI Tgi, byte[] Data)[] entries)
    {
        var header = new byte[HeaderSize];
        var indexPosition = HeaderSize + entries.Sum(e => e.Data.Length);
        Encoding.ASCII.GetBytes("DBPF").CopyTo(header, 0);
        Put(header, 4, 1); // version 1.0
        Put(header, 32, 7); // index version 7.0
        Put(header, 36, (uint)entries.Length);
        Put(header, IndexPositionOffset, (uint)indexPosition);
        Put(header, IndexSizeOffset, (uint)(entries.Length * IndexRecordSize));

        var index = new List<byte>();
        var offset = (uint)HeaderSize;
        foreach (var (tgi, data) in entries)
        {
            foreach (var number in new[] { tgi.TypeID, tgi.GroupID, tgi.InstanceID, offset, (uint)data.Length })
            {
                index.AddRange(LittleEndian.GetBytes(number));
            }

            offset += (uint)data.Length;
        }

        return header.Concat(entries.SelectMany(e => e.Data)).Concat(index).ToArray();
    }

    private static void Put(byte[] target, int offset, uint value) => LittleEndian.GetBytes(value).CopyTo(target, offset);

    private static readonly TGI Lua = TgiFactory.Exact(EntryTypeIds.Lua, 1, 0);
    private static readonly TGI Model = TgiFactory.Exact(EntryTypeIds.S3D, 1, 2);

    private static string Write(TempFolder folder, byte[] bytes)
    {
        var path = folder.File("a.dat");
        File.WriteAllBytes(path, bytes);
        return path;
    }

    [Fact]
    public void A_healthy_package_is_read_and_saved_whole()
    {
        using var folder = new TempFolder();
        var path = Write(folder, Package((Lua, TestPackages.Data(1)), (Model, TestPackages.Data(2))));
        var service = TestPackages.Open(path);
        TestPackages.AssertHolds(service.CurrentFile!, (Lua, TestPackages.Data(1)), (Model, TestPackages.Data(2)));
        service.Save();
        TestPackages.AssertHolds(DbpfFileReader.Open(path), (Lua, TestPackages.Data(1)), (Model, TestPackages.Data(2)));
    }

    [Fact]
    public void A_package_that_can_not_be_read_whole_is_not_opened()
    {
        using var folder = new TempFolder();
        var emptyExemplar = TgiFactory.Exact(EntryTypeIds.Exemplar, 1, 3);
        var bytes = Package((Model, TestPackages.Data(1)), (emptyExemplar, Array.Empty<byte>()), (TgiFactory.Exact(EntryTypeIds.S3D, 1, 4), TestPackages.Data(2)));
        var path = Write(folder, bytes);

        var error = Assert.Throws<InvalidDataException>(() => DbpfFileReader.Open(path));
        Assert.Contains("6534284A-00000001-00000003", error.Message);
        Assert.Equal(bytes, File.ReadAllBytes(path));
    }

    [Fact]
    public void A_file_that_is_not_a_package_is_not_opened_as_an_empty_one()
    {
        using var folder = new TempFolder();
        foreach (var bytes in new[] { Array.Empty<byte>(), Encoding.ASCII.GetBytes("short"), new byte[200] })
        {
            Assert.Throws<InvalidDataException>(() => DbpfFileReader.Open(Write(folder, bytes)));
        }
    }

    [Theory]
    [InlineData(12, 99999u)] // the entry's offset
    [InlineData(16, 99999u)] // its size
    [InlineData(12, uint.MaxValue)]
    public void Data_outside_the_file_is_reported_with_the_names_of_file_and_entry(int field, uint value)
    {
        using var folder = new TempFolder();
        var bytes = Package((Lua, TestPackages.Data(1)), (Model, TestPackages.Data(2)));
        Put(bytes, bytes.Length - IndexRecordSize + field, value);
        var error = Assert.Throws<InvalidDataException>(() => DbpfFileReader.Open(Write(folder, bytes)));
        Assert.Contains("a.dat", error.Message);
        Assert.Contains("5AD0E817-00000001-00000002", error.Message);
    }

    [Fact]
    public void An_index_outside_the_file_is_reported()
    {
        using var folder = new TempFolder();
        var bytes = Package((Model, TestPackages.Data(1)));
        Put(bytes, IndexPositionOffset, 99999);
        Assert.Throws<InvalidDataException>(() => DbpfFileReader.Open(Write(folder, bytes)));
    }

    [Fact]
    public void Zero_ids_are_kept_even_if_the_header_gives_a_wrong_index_size()
    {
        using var folder = new TempFolder();
        var bytes = Package((Lua, TestPackages.Data(1)));
        Put(bytes, IndexSizeOffset, 24);
        TestPackages.AssertHolds(DbpfFileReader.Open(Write(folder, bytes)), (Lua, TestPackages.Data(1)));
    }

    [Fact]
    public void An_empty_entry_stays_empty()
    {
        using var folder = new TempFolder();
        var path = Write(folder, Package((Lua, Array.Empty<byte>()), (Model, TestPackages.Data(1))));
        TestPackages.Open(path).Save();
        var saved = DbpfFileReader.Open(path);
        Assert.Empty(TestPackages.Entry(saved, Lua).ByteData);
        Assert.Equal(2, TestPackages.Entries(saved).Count);
    }
}
