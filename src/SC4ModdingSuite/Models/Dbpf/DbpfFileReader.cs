using System;
using System.Collections.Generic;
using System.IO;
using csDBPF;

namespace SC4ModdingSuite.Models;

/// <summary>
/// Opens DBPF files for reading. Use this instead of csDBPF's <c>DBPFFile(string)</c>, which
/// has three defects:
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
/// <item><description>It hides every error. A file that isn't a DBPF package looks like an
/// empty one, and if one entry can't be read (an exemplar of zero bytes, for example) that
/// entry and all those after it are left out: saving would then delete them. Here the
/// entries are compared with the index, and a file that can't be read whole isn't
/// opened.</description></item>
/// </list>
///
/// <para>
/// The file is opened read-only and shared with everyone (including programs that write or
/// delete it). csDBPF reads every entry into memory and closes the stream before returning,
/// so nothing stays locked; saving goes through <see cref="DbpfWriter"/>, which opens the
/// file itself.
/// </para>
///
/// <para>
/// Confidence of the index layout: <b>verified</b>. It is the one <see cref="DbpfWriter"/> follows,
/// and entries read through it alone are the same as csDBPF's in SimCity_1 to 5, SimCityLocale, EP1
/// and 9 community packages.
/// </para>
/// </summary>
public static class DbpfFileReader
{
    private static ReadOnlySpan<byte> Signature => "DBPF"u8;

    private readonly record struct IndexRecord(uint Type, uint Group, uint Instance, uint Offset, uint Size)
    {
        public bool Is(TGI tgi) => Type == tgi.TypeID && Group == tgi.GroupID && Instance == tgi.InstanceID;

        public override string ToString() => $"{Type:X8}-{Group:X8}-{Instance:X8}";
    }

    /// <exception cref="InvalidDataException">The file isn't a package that can be read whole. The message names it.</exception>
    public static DBPFFile Open(string path)
    {
        try
        {
            return Read(path);
        }
        catch (InvalidDataException ex)
        {
            throw new InvalidDataException($"{Path.GetFileName(path)}: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// One entry, or null if the package has none with exactly this TGI. Only the index and the
    /// entry's own bytes are read, so it is quick on the game's files too. The entry is for
    /// reading its bytes: it has none of csDBPF's decoders.
    /// </summary>
    /// <exception cref="InvalidDataException">The file isn't a package, or its index is damaged. The message names it.</exception>
    public static DBPFEntry? ReadEntry(string path, TGI tgi)
    {
        try
        {
            using var stream = OpenShared(path);
            foreach (var record in ReadIndex(stream))
            {
                if (record.Is(tgi))
                {
                    var bytes = new byte[record.Size];
                    stream.Position = record.Offset;
                    stream.ReadExactly(bytes);
                    return DbpfEntryFactory.CreateUnknown(tgi, bytes);
                }
            }

            return null;
        }
        catch (InvalidDataException ex)
        {
            throw new InvalidDataException($"{Path.GetFileName(path)}: {ex.Message}", ex);
        }
    }

    private static FileStream OpenShared(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    private static DBPFFile Read(string path)
    {
        using var stream = OpenShared(path);
        var index = ReadIndex(stream);
        stream.Position = 0;

        var file = new DBPFFile(stream); // closes the stream; disposing it again is harmless
        ThrowIfIncomplete(file, index);
        RestoreZeroIds(file, index);
        return file;
    }

    /// <summary>
    /// The index table of a DBPF 1.0 file with index 7.0 (the layout <see cref="DbpfWriter"/>
    /// writes). Its length comes from the number of entries, as in csDBPF: the length that the
    /// header also gives is not checked by anyone, so it can't be relied on.
    /// </summary>
    private static List<IndexRecord> ReadIndex(Stream stream)
    {
        var header = new byte[DbpfWriter.HeaderSize];
        if (stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) < header.Length
            || !header.AsSpan(0, Signature.Length).SequenceEqual(Signature))
        {
            throw new InvalidDataException("This is not a DBPF package.");
        }

        var records = new List<IndexRecord>();
        var count = LittleEndian.ToUInt32(header, DbpfWriter.IndexCountOffset);
        var position = LittleEndian.ToUInt32(header, DbpfWriter.IndexPositionOffset);
        if (count == 0)
        {
            return records;
        }

        var size = (long)count * DbpfWriter.IndexEntrySize;
        if (position + size > stream.Length)
        {
            throw new InvalidDataException("The package is damaged: its index is outside the file.");
        }

        var table = new byte[size];
        stream.Position = position;
        stream.ReadExactly(table);
        for (var at = 0; at < table.Length; at += DbpfWriter.IndexEntrySize)
        {
            var record = new IndexRecord(
                LittleEndian.ToUInt32(table, at),
                LittleEndian.ToUInt32(table, at + 4),
                LittleEndian.ToUInt32(table, at + 8),
                LittleEndian.ToUInt32(table, at + 12),
                LittleEndian.ToUInt32(table, at + 16));

            // csDBPF gives such an entry no data, or part of the next ones, without an error.
            if (record.Size > 0 && record.Offset + (long)record.Size > stream.Length)
            {
                throw new InvalidDataException($"The package is damaged: the data of entry {record} is outside the file.");
            }

            records.Add(record);
        }

        return records;
    }

    private static void ThrowIfIncomplete(DBPFFile file, List<IndexRecord> index)
    {
        var read = file.ListOfEntries.Count;
        if (read == index.Count)
        {
            return;
        }

        var problem = read < index.Count
            ? $" The first one that can't be read is {index[read]}."
            : string.Empty;
        throw new InvalidDataException(
            $"Only {read} of the {index.Count} entries can be read, so the package was not opened: saving it would lose the others.{problem}");
    }

    /// <summary>
    /// csDBPF keeps the entries in index order, so record and entry are paired by position.
    /// Type, offset and every number that isn't zero must agree too: if they don't, the
    /// pairing is wrong and opening fails, rather than risk giving an entry another one's TGI.
    /// </summary>
    private static void RestoreZeroIds(DBPFFile file, List<IndexRecord> index)
    {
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
