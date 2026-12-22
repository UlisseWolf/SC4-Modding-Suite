using System;
using System.Collections.Generic;
using System.IO;
using csDBPF;

namespace SC4ModdingSuite.Models;

/// <summary>
/// Opens DBPF files for reading. Use this instead of csDBPF's <c>DBPFFile(string)</c>, which
/// has two defects:
///
/// <list type="bullet">
/// <item><description>It asks for read <b>and write</b> access. That fails - and the app showed
/// the file as an empty tab - whenever the file has the read-only attribute, or another
/// program (Reader, PIM-X, SC4 itself...) has it open allowing others to read
/// only.</description></item>
/// <item><description>It gives a <b>random</b> Group or Instance to every entry where that
/// number is zero (see <see cref="TgiFactory"/>), and the next save would write the random
/// number to disk. The real numbers are read here from the file's own index, and put
/// back.</description></item>
/// </list>
///
/// <para>
/// The file is opened read-only and shared with everyone (including programs that write or
/// delete it). csDBPF reads every entry into memory and closes the stream before returning,
/// so nothing stays locked; saving goes through <see cref="DbpfWriter"/>, which opens the
/// file itself.
/// </para>
/// </summary>
public static class DbpfFileReader
{
    private readonly record struct IndexRecord(uint Type, uint Group, uint Instance, uint Offset);

    public static DBPFFile Open(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var index = ReadIndex(stream);
        stream.Position = 0;

        var file = new DBPFFile(stream); // closes the stream; disposing it again is harmless
        RestoreZeroIds(file, index);
        return file;
    }

    /// <summary>
    /// The index table of a DBPF 1.0 file with index 7.0 (the layout <see cref="DbpfWriter"/>
    /// writes). Empty if the header doesn't describe one: csDBPF then reports the problem.
    /// </summary>
    private static List<IndexRecord> ReadIndex(Stream stream)
    {
        var records = new List<IndexRecord>();
        var header = new byte[DbpfWriter.HeaderSize];
        if (stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) < header.Length)
        {
            return records;
        }

        var count = LittleEndian.ToUInt32(header, DbpfWriter.IndexCountOffset);
        var position = LittleEndian.ToUInt32(header, DbpfWriter.IndexPositionOffset);
        var size = LittleEndian.ToUInt32(header, DbpfWriter.IndexSizeOffset);
        if (count == 0 || size != (ulong)count * DbpfWriter.IndexEntrySize || position + (ulong)size > (ulong)stream.Length)
        {
            return records;
        }

        var table = new byte[size];
        stream.Position = position;
        stream.ReadExactly(table);
        for (var at = 0; at < table.Length; at += DbpfWriter.IndexEntrySize)
        {
            records.Add(new IndexRecord(
                LittleEndian.ToUInt32(table, at),
                LittleEndian.ToUInt32(table, at + 4),
                LittleEndian.ToUInt32(table, at + 8),
                LittleEndian.ToUInt32(table, at + 12)));
        }

        return records;
    }

    /// <summary>
    /// csDBPF keeps the entries in index order, so record and entry are paired by position.
    /// Type, offset and every number that isn't zero must agree too: if they don't, the
    /// pairing is wrong and opening fails, rather than risk giving an entry another one's TGI.
    /// </summary>
    private static void RestoreZeroIds(DBPFFile file, List<IndexRecord> index)
    {
        if (!index.Exists(r => r.Group == 0 || r.Instance == 0))
        {
            return;
        }

        if (index.Count != file.ListOfEntries.Count)
        {
            throw new InvalidDataException("The package's index doesn't match its entries.");
        }

        for (var i = 0; i < index.Count; i++)
        {
            var record = index[i];
            if (record.Group != 0 && record.Instance != 0)
            {
                continue;
            }

            var entry = file.ListOfEntries[i];
            var tgi = entry.TGI;
            if (tgi.TypeID != record.Type
                || (record.Group != 0 && tgi.GroupID != record.Group)
                || (record.Instance != 0 && tgi.InstanceID != record.Instance))
            {
                throw new InvalidDataException("The package's index doesn't match its entries.");
            }

            var exact = TgiFactory.Exact(record.Type, record.Group, record.Instance);
            DbpfFileFixes.ReplaceEntry(file, entry, DbpfEntryFactory.CreateLike(entry, exact, entry.ByteData ?? Array.Empty<byte>()));
        }
    }
}
