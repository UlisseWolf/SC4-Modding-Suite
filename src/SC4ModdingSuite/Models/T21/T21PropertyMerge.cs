using System;
using System.Collections.Generic;
using System.Linq;
using csDBPF;

namespace SC4ModdingSuite.Models;

/// <summary>
/// Decides what SAVE in the T21 Editor writes. The form shows only part of an exemplar, so it
/// can't simply write what it shows: Jondor's T21 Editor does that, and every property it
/// doesn't know is lost. Here the form's properties right after loading are compared with
/// those at SAVE, and only what the user changed is applied to the exemplar.
///
/// <para>
/// Works on properties already read by <see cref="ExemplarBinaryParser"/>; it knows nothing
/// about the file layout.
/// </para>
/// </summary>
public static class T21PropertyMerge
{
    /// <param name="original">Every property the exemplar has now.</param>
    /// <param name="loaded">What the form would have written before any change; empty for a new T21.</param>
    /// <param name="edited">What the form would write now.</param>
    /// <returns>The properties to write, or null if they are the same as the original ones.</returns>
    /// <exception cref="InvalidOperationException">The exemplar has the same property twice: csDBPF can only keep one.</exception>
    public static IReadOnlyList<DBPFProperty>? Apply(
        IReadOnlyList<ParsedExemplarProperty> original, IReadOnlyList<DBPFProperty> loaded, IReadOnlyList<DBPFProperty> edited)
    {
        if (original.GroupBy(p => p.Id).FirstOrDefault(g => g.Count() > 1) is { } repeated)
        {
            throw new InvalidOperationException($"property 0x{repeated.Key:X8} is there more than once, and one would be lost");
        }

        var before = loaded.ToDictionary(p => p.ID);
        var result = original.ToDictionary(p => p.Id, ExemplarBinaryParser.ToDbpfProperty);
        var isChanged = false;

        foreach (var property in edited)
        {
            if (before.TryGetValue(property.ID, out var old) && IsSame(old, property))
            {
                continue;
            }

            if (!result.TryGetValue(property.ID, out var current) || !IsSame(current, property))
            {
                result[property.ID] = property;
                isChanged = true;
            }
        }

        foreach (var id in before.Keys.Except(edited.Select(p => p.ID)))
        {
            isChanged |= result.Remove(id);
        }

        return isChanged ? result.Values.ToList() : null;
    }

    /// <summary>Whether two lists hold the same properties with the same values, in any order.</summary>
    public static bool AreSame(IReadOnlyList<DBPFProperty> a, IReadOnlyList<DBPFProperty> b) =>
        a.Count == b.Count && a.OrderBy(p => p.ID).Zip(b.OrderBy(p => p.ID)).All(pair => pair.First.ID == pair.Second.ID && IsSame(pair.First, pair.Second));

    private static bool IsSame(DBPFProperty a, DBPFProperty b) =>
        a.DataType == b.DataType && a.GetTypedData().Cast<object>().SequenceEqual(b.GetTypedData().Cast<object>());
}
