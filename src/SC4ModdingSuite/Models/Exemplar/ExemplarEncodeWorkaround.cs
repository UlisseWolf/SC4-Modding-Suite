using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using csDBPF;

namespace SC4ModdingSuite.Models;

/// <summary>
/// Replaces <c>DBPFEntryEXMP.Encode(bool compress)</c>, which has four bugs in this csDBPF
/// build:
///
/// <list type="number">
/// <item><description>It starts with <c>if (!_isDecoded) return;</c>, but <c>Decode()</c> never
/// sets that private field, so it silently does nothing: a changed property showed in the UI
/// and was dropped on save.</description></item>
/// <item><description>It unconditionally calls <c>QFS.Compress(ByteData)</c> regardless of
/// the <c>compress</c> argument, and never null-checks the result.
/// <c>QfsCompression.Compress</c> returns <see langword="null"/> for any payload under 50
/// bytes (<c>UncompressedDataMinSize</c>), so <c>Encode()</c> throws a bare
/// <see cref="NullReferenceException"/> for any small/near-empty Exemplar.</description></item>
/// <item><description><c>DBPFEntryEXMP.ParentCohort</c> is never read from the file and
/// defaults to a random Group/Instance, which <c>Encode()</c> then writes into the header
/// as a (non-existent) parent cohort - making SC4 reject the exemplar. See
/// <see cref="ReadParentCohort"/>.</description></item>
/// <item><description><c>DBPFPropertyString.ToBytes()</c> writes a STRING property's
/// characters as UTF-16 while its length field is measured in characters, not bytes -
/// desynchronizing the property from the single-byte-ANSI, length-in-bytes layout real
/// Exemplar STRING properties use on disk. <c>DBPFPropertyString.GetData(int)</c> is
/// separately broken - it returns the literal text "System.Char[]" instead of the value.
/// See <see cref="EncodeProperty"/>, which builds the correct layout directly and reads
/// the value via <c>GetTypedData()</c> instead.</description></item>
/// </list>
///
/// <para>
/// Otherwise reproduces <c>Encode()</c>'s real logic (same id string, same
/// parent-cohort/property-count/property-bytes framing) for the
/// <see cref="DBPF.Encoding.Binary"/> case this app uses.
/// </para>
/// </summary>
public static class ExemplarEncodeWorkaround
{
    private static readonly FieldInfo? IsDecodedField =
        typeof(DBPFEntryEXMP).GetField("_isDecoded", BindingFlags.NonPublic | BindingFlags.Instance);

    // DBPFEntry.ByteData's setter is `protected`; reflection bypasses that. The setter's
    // own body derives IsCompressed/UncompressedSize/CompressedSize from the QFS magic
    // header (0x10FB) in the bytes it's given, so invoking it with the final byte array is
    // all that's needed.
    private static readonly MethodInfo? ByteDataSetter =
        typeof(DBPFEntry).GetProperty("ByteData")?.GetSetMethod(nonPublic: true);

    public static void Encode(DBPFEntryEXMP exemplar, bool compress)
    {
        var existing = ExemplarBinaryParser.Parse(RawEntryBytes.GetDecompressed(exemplar));

        if (exemplar.Encoding == DBPF.Encoding.Text && !existing.IsWellFormed)
        {
            // A text exemplar our own parser can't read: nothing better to start from than
            // csDBPF's original Encode() (previous behavior).
            IsDecodedField?.SetValue(exemplar, true);
            exemplar.Encode(compress);
            return;
        }

        // Text-format (EQZT) exemplars are written back as binary (EQZB) - SC4 reads both,
        // and the properties were already re-read correctly by ExemplarBinaryParser
        // (DbpfService.ResyncPropertiesFromBytes). csDBPF's own text Encode() would write a
        // random parent cohort (lot vanishes in game) and floats mis-read with the PC's
        // regional settings (Occupant Size 15.997 -> 15997 on a German/Italian Windows).

        // Same id string Encode() itself builds: "E"/"C" + "QZB1###".
        var id = (exemplar.IsCohort ? "C" : "E") + "QZB1###";

        // NOT exemplar.ParentCohort: csDBPF never reads the parent cohort out of the file, and
        // its TGI constructor replaces any zero Group/Instance with a fresh random value - so
        // every Exemplar/Cohort re-saved through it silently gained a bogus, random parent
        // cohort reference (e.g. 00000000/EE862B54/D7EFEE0F) where the original said
        // 00000000/00000000/00000000 (= no parent). SC4 then tries to resolve that
        // non-existent cohort, rejects the exemplar, and the lot vanishes from the game -
        // even after the edit that triggered the save is undone. The entry's own existing
        // bytes are the only reliable source for the real value.
        var parent = existing.IsWellFormed ? existing.ParentCohort : ReadParentCohort(exemplar);

        var bytes = new List<byte>();
        bytes.AddRange(id.ToBytes(true));
        bytes.AddRange(LittleEndian.GetBytes(parent.Type));
        bytes.AddRange(LittleEndian.GetBytes(parent.Group));
        bytes.AddRange(LittleEndian.GetBytes(parent.Instance));
        bytes.AddRange(LittleEndian.GetBytes(exemplar.ListOfProperties.Count));
        foreach (var property in exemplar.ListOfProperties.Values)
        {
            bytes.AddRange(EncodeProperty(property));
        }

        var uncompressed = bytes.ToArray();
        var compressed = compress ? QFS.Compress(uncompressed) : null;

        SetByteData(exemplar, compressed ?? uncompressed);

        // Encode() itself starts with "if (!_isDecoded) return;" - set unconditionally so a
        // later real Encode() call on this same object doesn't silently no-op.
        IsDecodedField?.SetValue(exemplar, true);
    }

    /// <summary>
    /// Compresses or decompresses the entry's existing bytes, without decoding the exemplar.
    /// Compression doesn't need its properties, and rebuilding it from csDBPF's
    /// <c>Decode()</c> went wrong in two ways: on text exemplars it threw, because csDBPF then
    /// loads <c>new_properties.xml</c> from a folder on its author's PC
    /// (<c>C:\source\repos\csDBPF\...</c>), and bytes csDBPF can't read (a damaged
    /// exemplar, data after the last property) were silently dropped.
    /// Payloads that QFS can't make smaller stay uncompressed.
    /// </summary>
    public static void SetCompression(DBPFEntryEXMP exemplar, bool compress)
    {
        if (exemplar.IsCompressed == compress)
        {
            return;
        }

        var uncompressed = RawEntryBytes.GetDecompressed(exemplar)
            ?? throw new InvalidOperationException("The exemplar's data could not be read.");
        SetByteData(exemplar, (compress ? QFS.Compress(uncompressed) : null) ?? uncompressed);
    }

    private static void SetByteData(DBPFEntryEXMP exemplar, byte[] bytes)
    {
        if (ByteDataSetter is null)
        {
            throw new InvalidOperationException("csDBPF's DBPFEntry.ByteData setter wasn't found by reflection - csDBPF version mismatch?");
        }

        ByteDataSetter.Invoke(exemplar, new object[] { bytes });
    }

    /// <summary>
    /// The parent cohort TGI stored at bytes 8..19 of the entry's current (decompressed)
    /// binary Exemplar/Cohort header, or all zeros ("no parent cohort", what the vast
    /// majority of building/lot exemplars use) if the entry has no existing bytes yet - e.g.
    /// a brand-new exemplar built from scratch - or they aren't a binary EQZB/CQZB header.
    /// </summary>
    private static (uint Type, uint Group, uint Instance) ReadParentCohort(DBPFEntryEXMP exemplar)
    {
        try
        {
            var raw = RawEntryBytes.GetDecompressed(exemplar);
            if (raw is { Length: >= 20 }
                && (raw[0] == (byte)'E' || raw[0] == (byte)'C')
                && raw[1] == (byte)'Q' && raw[2] == (byte)'Z' && raw[3] == (byte)'B')
            {
                return (LittleEndian.ToUInt32(raw, 8), LittleEndian.ToUInt32(raw, 12), LittleEndian.ToUInt32(raw, 16));
            }
        }
        catch
        {
            // Unreadable/corrupt existing bytes: fall through to "no parent" rather than fail the save.
        }

        return (0u, 0u, 0u);
    }

    /// <summary>
    /// For properties typed in by a person or sent by an MCP client. A file may hold a numeric
    /// property without values, and it is kept, but creating one is a mistake.
    /// </summary>
    public static void ThrowIfEmpty(DBPFProperty property)
    {
        if (property is not DBPFPropertyString && property.GetTypedData().Length == 0)
        {
            throw new ArgumentException($"Property 0x{property.ID:X8} needs at least one value.");
        }
    }

    /// <summary>
    /// A numeric property with no values, which csDBPF's <c>ToBytes()</c> can't write (it reads
    /// the first value). Same layout as any other array: ID, DataType, KeyType 0x80, an unused
    /// byte, then a count of zero.
    /// </summary>
    private static byte[] EncodeEmptyArray(DBPFProperty property) =>
        LittleEndian.GetBytes(property.ID)
            .Concat(LittleEndian.GetBytes((ushort)property.DataType))
            .Concat(LittleEndian.GetBytes((ushort)0x80))
            .Append((byte)0)
            .Concat(LittleEndian.GetBytes(0u))
            .ToArray();

    /// <summary>
    /// <c>property.ToBytes()</c>, except for STRING properties (see this class's own doc
    /// comment for why): builds the layout directly instead - ID, DataType, KeyType
    /// (always 0x80 for String), an unused flag byte, then the string's byte length and
    /// single-byte-ANSI bytes, matching <see cref="ExemplarBinaryParser"/>'s STRING case.
    /// </summary>
    private static byte[] EncodeProperty(DBPFProperty property)
    {
        if (property is not DBPFPropertyString stringProperty)
        {
            return property.GetTypedData().Length == 0 ? EncodeEmptyArray(property) : property.ToBytes();
        }

        var text = new string((char[])stringProperty.GetTypedData());
        var textBytes = text.ToBytes(true);

        var bytes = new List<byte>();
        bytes.AddRange(LittleEndian.GetBytes(property.ID));
        bytes.AddRange(LittleEndian.GetBytes((ushort)property.DataType));
        bytes.AddRange(LittleEndian.GetBytes((ushort)0x80));
        bytes.Add(0);
        bytes.AddRange(LittleEndian.GetBytes((uint)textBytes.Length));
        bytes.AddRange(textBytes);
        return bytes.ToArray();
    }
}
