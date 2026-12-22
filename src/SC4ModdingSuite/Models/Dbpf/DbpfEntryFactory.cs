using System;
using System.Reflection;
using csDBPF;

namespace SC4ModdingSuite.Models;

/// <summary>
/// Creates csDBPF entries from a TGI and raw bytes, as if they had just been read from a
/// file. This is also how an existing entry is "changed": <c>DBPFEntry.TGI</c> is read-only
/// and <c>ByteData</c> has no public setter, so a new entry of the same concrete type takes
/// its place.
///
/// <para>
/// Every concrete entry type (<c>DBPFEntryEXMP</c>, <c>DBPFEntryLTEXT</c>, <c>DBPFEntryPNG</c>,
/// ...) has a constructor <c>(TGI tgi, uint offset, uint size, uint index, byte[] bytes)</c>,
/// found here by reflection instead of a big type switch. Non-public constructors are
/// searched too: <c>DBPFEntryUnknown</c>, csDBPF's fallback for everything it has no decoder
/// for, is an <c>internal</c> class.
/// </para>
/// </summary>
public static class DbpfEntryFactory
{
    private static readonly Lazy<Type?> UnknownEntryType = new(() =>
        typeof(DBPFEntry).Assembly.GetType("csDBPF.DBPFEntryUnknown"));

    /// <summary>
    /// A new entry of <paramref name="entryType"/>, or null if that type can't be built this
    /// way (the package's internal Directory entry). <c>IsCompressed</c> follows from the bytes.
    /// </summary>
    public static DBPFEntry? Create(Type entryType, TGI tgi, byte[] bytes, uint offset = 0, uint indexPosition = 0)
    {
        var constructor = entryType.GetConstructor(
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
            binder: null,
            new[] { typeof(TGI), typeof(uint), typeof(uint), typeof(uint), typeof(byte[]) },
            modifiers: null);

        return (DBPFEntry?)constructor?.Invoke(new object[] { tgi, offset, (uint)bytes.Length, indexPosition, bytes });
    }

    /// <summary>A new entry with no structured decoder, or null if csDBPF has no such type.</summary>
    public static DBPFEntry? CreateUnknown(TGI tgi, byte[] bytes) =>
        UnknownEntryType.Value is { } type ? Create(type, tgi, bytes) : null;

    /// <summary>An entry of the same concrete type as <paramref name="entry"/>, with another TGI or other bytes.</summary>
    /// <exception cref="NotSupportedException">Entries of that type can't be changed.</exception>
    public static DBPFEntry CreateLike(DBPFEntry entry, TGI tgi, byte[] bytes) =>
        Create(entry.GetType(), tgi, bytes, DbpfWriter.ToUInt32(entry.Offset), DbpfWriter.ToUInt32(entry.IndexPos))
        ?? throw new NotSupportedException(
            $"Entries of type '{entry.GetType().Name}' do not support being changed " +
            "(this is probably the package's internal Directory entry, which has a fixed TGI).");
}
