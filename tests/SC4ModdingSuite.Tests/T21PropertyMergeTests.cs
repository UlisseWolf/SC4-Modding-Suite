using csDBPF;
using SC4ModdingSuite.Models;

namespace SC4ModdingSuite.Tests;

public sealed class T21PropertyMergeTests
{
    private const uint Known = 0x10;
    private const uint KnownAsWell = 0x20;
    private const uint Unknown = 0x12345678;

    private static ParsedExemplarProperty Has(uint id, params uint[] values) => new()
    {
        Id = id, DataType = DBPFProperty.PropertyDataType.UINT32, Values = values.Cast<object>().ToArray(),
    };

    private static DBPFProperty Shows(uint id, params long[] values) =>
        new DBPFPropertyLong(DBPFProperty.PropertyDataType.UINT32, values, DBPF.Encoding.Binary) { ID = id };

    private static string Text(IReadOnlyList<DBPFProperty>? properties) => properties is null
        ? "unchanged"
        : string.Join(" ", properties.OrderBy(p => p.ID).Select(p => $"{p.ID:X}={string.Join(",", p.GetTypedData().Cast<object>())}"));

    [Fact]
    public void Nothing_changed_writes_nothing_even_if_the_form_shows_another_value() =>
        Assert.Equal("unchanged", Text(T21PropertyMerge.Apply(
            new[] { Has(Known, 7), Has(Unknown, 1, 2) }, new[] { Shows(Known, 0), Shows(KnownAsWell, 5) }, new[] { Shows(Known, 0), Shows(KnownAsWell, 5) })));

    [Fact]
    public void Only_the_changed_property_is_replaced() =>
        Assert.Equal("10=9 20=3 12345678=1,2", Text(T21PropertyMerge.Apply(
            new[] { Has(Known, 7), Has(KnownAsWell, 3), Has(Unknown, 1, 2) },
            new[] { Shows(Known, 7), Shows(KnownAsWell, 0) },
            new[] { Shows(Known, 9), Shows(KnownAsWell, 0) })));

    [Fact]
    public void A_property_is_removed_only_if_the_form_had_it() =>
        Assert.Equal("12345678=1", Text(T21PropertyMerge.Apply(
            new[] { Has(Known, 7), Has(Unknown, 1) }, new[] { Shows(Known, 7) }, Array.Empty<DBPFProperty>())));

    [Fact]
    public void A_new_t21_gets_everything_the_form_shows() =>
        Assert.Equal("10=1 20=2 12345678=1", Text(T21PropertyMerge.Apply(
            new[] { Has(Unknown, 1) }, Array.Empty<DBPFProperty>(), new[] { Shows(Known, 1), Shows(KnownAsWell, 2) })));

    [Fact]
    public void A_repeated_property_is_not_lost_silently() =>
        Assert.Throws<InvalidOperationException>(() => T21PropertyMerge.Apply(
            new[] { Has(Unknown, 1), Has(Unknown, 2) }, Array.Empty<DBPFProperty>(), new[] { Shows(Known, 1) }));
}
