using csDBPF;

namespace SC4ModdingSuite.Models;

/// <summary>
/// The size of an entry's data as it is stored in the package: compressed, if the entry is.
/// Use this instead of csDBPF's <c>DBPFEntry.GetSize()</c>, which answers 0 for every
/// uncompressed entry read from a file: it returns <c>UncompressedSize</c>, and csDBPF only
/// fills that in for compressed ones. Checked with the committed csDBPF.dll, on packages with
/// both kinds of entry.
/// </summary>
public static class StoredEntrySize
{
    public static uint Of(DBPFEntry entry) => (uint)(entry.ByteData?.Length ?? 0);
}
