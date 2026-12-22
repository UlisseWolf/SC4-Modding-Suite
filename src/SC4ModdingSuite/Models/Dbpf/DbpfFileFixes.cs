using System.Reflection;
using csDBPF;

namespace SC4ModdingSuite.Models;

/// <summary>
/// Workarounds for two more confirmed bugs in csDBPF's compiled <c>DBPFFile</c> (filed
/// upstream, no fix available yet - csDBPF ships as a compiled DLL with no source to
/// patch directly, same situation as <see cref="ExemplarEncodeWorkaround"/>):
///
/// <list type="bullet">
/// <item><description><b>RemoveEntry(int position)</b> reads
/// <c>ListOfEntries[position]</c> to compute how much to subtract from
/// <c>DataSize</c> *after* already calling <c>ListOfEntries.RemoveAt(position)</c> -
/// so it either subtracts a completely different entry's size (every other index just
/// shifted down by one), or throws <c>ArgumentOutOfRangeException</c> outright if
/// <c>position</c> was the last index.</description></item>
/// <item><description><b>UpdateEntry(DBPFEntry entry)</b> - the method
/// <c>AddOrUpdateEntry</c> calls whenever a matching TGI is already present - is an
/// empty, unimplemented stub. Every "add or update" call for a TGI that already exists
/// in the file silently does nothing: the old entry stays, the new one is discarded,
/// with no error or exception to signal it.</description></item>
/// </list>
///
/// Both replacements below work directly against <see cref="DBPFFile.ListOfEntries"/>
/// and <see cref="DBPFFile.ListOfTGIs"/> - both public, directly mutable
/// <c>List&lt;T&gt;</c> instances (only their own container property has a private
/// setter, not the lists themselves), so no reflection is needed for the actual
/// add/remove. Reflection is used only to keep <see cref="DBPFFile.DataSize"/> (a
/// private-set property) accurate afterwards - which has no effect on what
/// <see cref="DbpfWriter"/> actually writes to disk (it recomputes every offset from
/// scratch from <c>ListOfEntries</c> itself, never from <c>DataSize</c>), but keeping it
/// correct avoids surprising any other code that might read it later.
/// </summary>
public static class DbpfFileFixes
{
    private static readonly PropertyInfo? DataSizeProperty =
        typeof(DBPFFile).GetProperty(nameof(DBPFFile.DataSize));

    /// <summary>
    /// Safe replacement for <c>DBPFFile.RemoveEntry(TGI)</c>/<c>RemoveEntry(int)</c>.
    /// Finds the entry first, captures its size, then removes it from both
    /// <c>ListOfEntries</c> and <c>ListOfTGIs</c> at the correct index - unlike csDBPF's
    /// own version, which reads the removed entry's size only after it's already gone.
    /// </summary>
    /// <returns><see langword="true"/> if a matching entry was found and removed; <see langword="false"/> if no entry had that TGI.</returns>
    public static bool RemoveEntry(DBPFFile file, TGI tgi)
    {
        return RemoveAt(file, file.ListOfEntries.FindIndex(e => e.TGI.IsExactly(tgi)));
    }

    /// <summary>
    /// Removes exactly <paramref name="entry"/>, even if another entry has the same TGI.
    /// Falls back to its TGI if that object is not in the file.
    /// </summary>
    public static bool RemoveEntry(DBPFFile file, DBPFEntry entry)
    {
        var index = file.ListOfEntries.FindIndex(e => ReferenceEquals(e, entry));
        return index >= 0 ? RemoveAt(file, index) : RemoveEntry(file, entry.TGI);
    }

    /// <summary>
    /// Puts <paramref name="newEntry"/> where <paramref name="oldEntry"/> is, so the order of
    /// the package doesn't change and no other entry is touched.
    /// </summary>
    public static void ReplaceEntry(DBPFFile file, DBPFEntry oldEntry, DBPFEntry newEntry)
    {
        var index = file.ListOfEntries.FindIndex(e => ReferenceEquals(e, oldEntry));
        if (index < 0)
        {
            throw new InvalidOperationException("The entry to replace is no longer in this package.");
        }

        ReplaceAt(file, index, newEntry);
    }

    private static void ReplaceAt(DBPFFile file, int index, DBPFEntry newEntry)
    {
        var oldSize = file.ListOfEntries[index].ByteData?.LongLength ?? 0L;
        var newSize = newEntry.ByteData?.LongLength ?? 0L;

        file.ListOfEntries[index] = newEntry;
        file.ListOfTGIs[index] = newEntry.TGI;

        AdjustDataSize(file, newSize - oldSize);
    }

    /// <summary>
    /// The first entry with exactly this TGI, or null. Replaces <c>DBPFFile.GetEntry</c>,
    /// which reads a zero as "any value" (see <see cref="TgiFactory"/>).
    /// </summary>
    public static DBPFEntry? FindEntry(DBPFFile file, TGI tgi) =>
        file.ListOfEntries.Find(e => e.TGI.IsExactly(tgi));

    private static bool RemoveAt(DBPFFile file, int index)
    {
        if (index < 0)
        {
            return false;
        }

        var removedSize = file.ListOfEntries[index].ByteData?.LongLength ?? 0L;

        file.ListOfEntries.RemoveAt(index);
        file.ListOfTGIs.RemoveAt(index);

        AdjustDataSize(file, -removedSize);
        return true;
    }

    /// <summary>
    /// Safe replacement for <c>DBPFFile.AddOrUpdateEntry(entry)</c>. Behaves exactly like
    /// the original when no entry with <paramref name="entry"/>'s TGI exists yet (falls
    /// through to the file's own, non-buggy <c>AddEntry</c>) - but when a matching TGI
    /// *is* already present, this actually replaces it in place instead of silently
    /// discarding <paramref name="entry"/> the way csDBPF's own <c>UpdateEntry</c> stub does.
    /// </summary>
    /// <param name="insertAfter">
    /// Optional: when the TGI is new, place it right after this entry instead of at the end
    /// of the file (so a paste lands next to the entry the user had selected). Ignored when
    /// the TGI already exists (that entry is replaced in place) or the anchor isn't found.
    /// </param>
    public static void AddOrUpdateEntry(DBPFFile file, DBPFEntry entry, DBPFEntry? insertAfter = null)
    {
        var index = file.ListOfEntries.FindIndex(e => e.TGI.IsExactly(entry.TGI));
        if (index < 0)
        {
            file.AddEntry(entry);
            if (insertAfter is not null)
            {
                MoveLastEntryAfter(file, insertAfter);
            }
            return;
        }

        ReplaceAt(file, index, entry);
    }

    /// <summary>
    /// Moves the entry csDBPF's own <c>AddEntry</c> just appended (always the last one) to
    /// the slot right after <paramref name="anchor"/>, keeping <c>ListOfTGIs</c> parallel.
    /// Only reorders the two lists - <see cref="DbpfWriter"/> recomputes every offset from
    /// <c>ListOfEntries</c> order on save, so nothing else needs touching.
    /// </summary>
    private static void MoveLastEntryAfter(DBPFFile file, DBPFEntry anchor)
    {
        var entries = file.ListOfEntries;
        var last = entries.Count - 1;
        var target = entries.IndexOf(anchor) + 1;
        if (target <= 0 || target >= last)
        {
            return; // anchor missing, or already the slot right before the new entry
        }

        var moved = entries[last];
        entries.RemoveAt(last);
        entries.Insert(target, moved);

        var tgis = file.ListOfTGIs;
        if (tgis.Count == entries.Count && tgis[last].IsExactly(moved.TGI))
        {
            var movedTgi = tgis[last];
            tgis.RemoveAt(last);
            tgis.Insert(target, movedTgi);
        }
    }

    private static void AdjustDataSize(DBPFFile file, long delta)
    {
        if (DataSizeProperty is null)
        {
            return;
        }

        var current = (long)(DataSizeProperty.GetValue(file) ?? 0L);
        DataSizeProperty.SetValue(file, current + delta);
    }
}
