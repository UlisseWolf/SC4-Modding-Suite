using SC4ModdingSuite.Models;
using SC4ModdingSuite.ViewModels;
using Tgi = csDBPF.TGI;

namespace SC4ModdingSuite.Tests;

/// <summary>SAVE in the T21 Editor changes only what was edited, on the real main view model.</summary>
[Collection(TestDataFolder.Shared)]
public sealed class T21EditorTests
{
    private const uint Unknown = 0x12345678;
    private const uint FirstObject = T21Constants.ObjectsBase;

    private static readonly Tgi T21 = TgiFactory.Exact(EntryTypeIds.Exemplar, T21Constants.T21GroupId, 5);

    /// <summary>A Prop with values the form can't show: rotation 7, 32 significant bits in X, a reserved value.</summary>
    private static readonly uint[] OddProp = { 1, 0x02, 7, 0x12345679, 1, 2, 3, 4, 5, 6, 99, 0xAB, 0x100, 0x200 };
    private static readonly uint[] Flora = { 4, 0, 1, 0x80000, 0, 0x80000, 0, 0, 0x100000, 0x100000, 0, 1, 0x300, 0x400 };
    private static readonly uint[] UnknownObject = { 9, 8, 7 };

    private static byte[] Exemplar() => TestExemplars.Binary(10,
        TestExemplars.SingleNumber(T21Constants.ExemplarTypeProp, 0x21),
        TestExemplars.String(T21Constants.ExemplarName, "Test"),
        TestExemplars.SingleNumber(Unknown, 42),
        TestExemplars.NumberArray(T21Constants.Zones, 1, 2, 77),
        TestExemplars.NumberArray(FirstObject, OddProp),
        TestExemplars.NumberArray(FirstObject + 1, UnknownObject),
        TestExemplars.NumberArray(FirstObject + 2, Flora),
        TestExemplars.SingleNumber(T21Constants.TileIid, 0x55),
        TestExemplars.SingleNumber(T21Constants.Rots, 0x31),
        TestExemplars.String(0xFFFFFFF0, "after the objects"));

    private static MainWindowViewModel Select(byte[] exemplar)
    {
        var viewModel = new MainWindowViewModel(
            new PropertyDefinitionsRegistry(), new PropertySourceService(), new AppOptionsService(), new AppOptions(),
            new ThemeService(), new LocalizationService(), new UiElementIndexService(),
            _ => throw new InvalidOperationException("No other document is expected in these tests."));
        using var folder = new TempFolder();
        var path = folder.File("a.dat");
        TestPackages.NewPackage((T21, exemplar, false)).SaveAs(path);
        viewModel.OpenFile(path);
        viewModel.SelectEntryByTgi(T21);
        return viewModel;
    }

    private static byte[] Bytes(MainWindowViewModel viewModel) => RawEntryBytes.GetDecompressed(viewModel.SelectedEntry!.Entry)!;

    /// <summary>Every property as text, by ID, read with the application's own parser and not with csDBPF.</summary>
    private static Dictionary<uint, string> Properties(byte[] exemplar)
    {
        var parsed = ExemplarBinaryParser.Parse(exemplar);
        Assert.True(parsed.IsWellFormed, parsed.Error);
        return parsed.Properties.ToDictionary(p => p.Id, p => string.Join(",", p.Values));
    }

    private static Dictionary<uint, string> Saved(MainWindowViewModel viewModel)
    {
        viewModel.SaveT21Command.Execute(null);
        Assert.StartsWith("Saved", viewModel.T21Status);
        return Properties(Bytes(viewModel));
    }

    [Fact]
    public void Saving_without_changes_keeps_every_byte()
    {
        var viewModel = Select(Exemplar());
        Assert.False(viewModel.T21NoLotConfig);
        Assert.Equal(2, viewModel.T21Objects.Count);
        Assert.Contains("1 more can't be shown", viewModel.T21Status);

        Saved(viewModel);
        Assert.Equal(Exemplar(), Bytes(viewModel));
    }

    [Fact]
    public void Editing_the_form_changes_only_that()
    {
        var viewModel = Select(Exemplar());
        viewModel.T21Name = "New name";
        viewModel.T21ZoneToggles[3].IsSelected = true;
        viewModel.T21RotationToggles[1].IsSelected = true;
        viewModel.T21Objects[0].Y = 2;

        var expected = Properties(Exemplar());
        expected[T21Constants.ExemplarName] = "New name";
        expected[T21Constants.Zones] = "1,2,3,77";
        expected[T21Constants.Rots] = "51"; // 0x33
        expected[FirstObject] = expected[FirstObject].Replace("305419897,1,2,", "305419897,131072,2,");
        Assert.Equal(expected.OrderBy(p => p.Key), Saved(viewModel).OrderBy(p => p.Key));
        Assert.Equal(expected.OrderBy(p => p.Key), Saved(viewModel).OrderBy(p => p.Key));
    }

    [Fact]
    public void Adding_and_removing_objects_keeps_the_unknown_one()
    {
        var original = Properties(Exemplar());
        var viewModel = Select(Exemplar());

        viewModel.AddT21ObjectCommand.Execute(null);
        var added = Saved(viewModel);
        Assert.Equal(original[FirstObject], added[FirstObject]);
        Assert.Equal(original[FirstObject + 2], added[FirstObject + 1]);
        Assert.Equal(original[FirstObject + 1], added[FirstObject + 3]);
        Assert.Equal(original.Count + 1, added.Count);

        viewModel.SelectedT21Object = viewModel.T21Objects[0];
        viewModel.RemoveT21ObjectCommand.Execute(null);
        viewModel.RemoveT21ObjectCommand.Execute(null);
        viewModel.RemoveT21ObjectCommand.Execute(null);
        var removed = Saved(viewModel);
        Assert.Equal(original[FirstObject + 1], removed[FirstObject]);
        Assert.Equal(original.Count - 2, removed.Count);
        Assert.Equal("42", removed[Unknown]);
    }

    [Fact]
    public void No_lot_config_removes_the_lot_and_keeps_the_rest()
    {
        var viewModel = Select(Exemplar());
        viewModel.T21NoLotConfig = true;
        Assert.Equal(new[] { T21Constants.ExemplarTypeProp, T21Constants.ExemplarName, Unknown, 0xFFFFFFF0 }, Saved(viewModel).Keys.Order());
        Assert.True(viewModel.T21NoLotConfig);
    }

    [Fact]
    public void An_exemplar_that_can_not_be_read_whole_is_not_changed()
    {
        var damaged = Exemplar().Concat(new byte[] { 1, 2, 3 }).ToArray();
        var viewModel = Select(damaged);
        viewModel.T21Name = "New name";
        viewModel.SaveT21Command.Execute(null);
        Assert.StartsWith("Could not save", viewModel.T21Status);
        Assert.Equal(damaged, Bytes(viewModel));
    }

    [Fact]
    public void An_empty_property_does_not_stop_the_form_from_loading()
    {
        var data = TestExemplars.Binary(2,
            TestExemplars.SingleNumber(T21Constants.ExemplarTypeProp, 0x21), TestExemplars.NumberArray(FirstObject));
        var viewModel = Select(data);
        Saved(viewModel);
        Assert.Equal(data, Bytes(viewModel));
    }

    [Fact]
    public void An_empty_property_is_kept_when_something_else_changes()
    {
        var viewModel = Select(TestExemplars.Binary(2,
            TestExemplars.SingleNumber(T21Constants.ExemplarTypeProp, 0x21), TestExemplars.NumberArray(Unknown)));
        viewModel.T21Name = "New name";
        var saved = Saved(viewModel);
        Assert.Equal(string.Empty, saved[Unknown]);
        Assert.Equal("New name", saved[T21Constants.ExemplarName]);
    }

    [Fact]
    public void Ticking_none_is_saved_when_the_property_was_missing()
    {
        var viewModel = Select(TestExemplars.Binary(2,
            TestExemplars.SingleNumber(T21Constants.ExemplarTypeProp, 0x21), TestExemplars.SingleNumber(T21Constants.TileIid, 5)));
        Assert.Contains("max slope", viewModel.T21Status);
        Assert.DoesNotContain("tile IID", viewModel.T21Status);

        viewModel.T21ZoneToggles[0].IsSelected = true;
        viewModel.T21WealthToggles[0].IsSelected = true;
        var saved = Saved(viewModel);
        Assert.Equal("0", saved[T21Constants.Zones]);
        Assert.Equal("0", saved[T21Constants.Wealths]);
        Assert.Equal(4, saved.Count);
    }

    [Fact]
    public void A_decimal_comma_is_refused_not_read_as_another_number()
    {
        var viewModel = Select(Exemplar());
        viewModel.T21MinSlopeText = "1,5";
        viewModel.SaveT21Command.Execute(null);
        Assert.StartsWith("Could not save", viewModel.T21Status);
        Assert.Equal(Exemplar(), Bytes(viewModel));
    }

    [Fact]
    public void Pattern_bits_without_a_button_are_kept()
    {
        var viewModel = Select(TestExemplars.Binary(2,
            TestExemplars.SingleNumber(T21Constants.ExemplarTypeProp, 0x21), TestExemplars.NumberArray(T21Constants.Pattern, 0xF0, 1, 0, 0x20)));
        viewModel.T21PatternToggles[0].IsSelected = true;
        Assert.Equal("241,1,0,32", Saved(viewModel)[T21Constants.Pattern]);
    }

    [Fact]
    public void Lod_and_flag_do_not_change_each_other_and_a_copy_keeps_everything()
    {
        var odd = OddProp.ToArray();
        odd[1] = 0x31; // a LOD the form doesn't know, with the flag
        var viewModel = Select(TestExemplars.Binary(2,
            TestExemplars.SingleNumber(T21Constants.ExemplarTypeProp, 0x21), TestExemplars.NumberArray(FirstObject, odd)));
        viewModel.SelectedT21Object = viewModel.T21Objects[0];
        viewModel.DuplicateT21ObjectCommand.Execute(null);
        viewModel.T21Objects[1].Flag = false;

        var saved = Saved(viewModel);
        Assert.Equal(string.Join(",", odd), saved[FirstObject]);
        odd[1] = 0x30;
        Assert.Equal(string.Join(",", odd), saved[FirstObject + 1]);
    }

    [Fact]
    public void An_object_added_in_the_properties_panel_is_not_overwritten()
    {
        var added = ExemplarBinaryParser.ToDbpfProperty(new ParsedExemplarProperty
        {
            Id = FirstObject + 3, DataType = csDBPF.DBPFProperty.PropertyDataType.UINT32, Values = Flora.Cast<object>().ToArray(),
        });

        var viewModel = Select(Exemplar());
        viewModel.AddOrUpdateProperty(added);
        Assert.Equal(3, viewModel.T21Objects.Count);

        // With changes in both places, SAVE stops instead of choosing one.
        viewModel = Select(Exemplar());
        viewModel.T21Name = "New name";
        viewModel.AddOrUpdateProperty(added);
        Assert.Equal("New name", viewModel.T21Name);
        var before = Bytes(viewModel);
        viewModel.SaveT21Command.Execute(null);
        Assert.StartsWith("Could not save", viewModel.T21Status);
        Assert.Equal(before, Bytes(viewModel));
    }

    [Fact]
    public void Correcting_the_type_in_the_properties_panel_loads_the_t21()
    {
        var other = TestExemplars.Binary(3, TestExemplars.SingleNumber(T21Constants.ExemplarTypeProp, 0x20),
            TestExemplars.String(T21Constants.ExemplarName, "Mine"), TestExemplars.SingleNumber(T21Constants.TileIid, 0x55));
        var type = ExemplarBinaryParser.ToDbpfProperty(new ParsedExemplarProperty
        {
            Id = T21Constants.ExemplarTypeProp, DataType = csDBPF.DBPFProperty.PropertyDataType.UINT32, Values = new object[] { 0x21u },
        });

        var viewModel = Select(other);
        viewModel.AddOrUpdateProperty(type);
        Assert.Equal("Mine", viewModel.T21Name);
        var saved = Saved(viewModel);
        Assert.Equal("Mine", saved[T21Constants.ExemplarName]);
        Assert.Equal("85", saved[T21Constants.TileIid]);

        // With something typed in the blank form, SAVE stops instead of wiping the T21.
        viewModel = Select(other);
        viewModel.T21MaxSlopeText = "9";
        viewModel.AddOrUpdateProperty(type);
        var before = Bytes(viewModel);
        viewModel.SaveT21Command.Execute(null);
        Assert.StartsWith("Could not save", viewModel.T21Status);
        Assert.Equal(before, Bytes(viewModel));
    }

    [Fact]
    public void A_panel_edit_does_not_discard_what_was_typed()
    {
        var unrelated = ExemplarBinaryParser.ToDbpfProperty(new ParsedExemplarProperty
        {
            Id = Unknown, DataType = csDBPF.DBPFProperty.PropertyDataType.UINT32, Values = new object[] { 43u },
        });
        var viewModel = Select(Exemplar());
        viewModel.T21IidHex = "0x00000009";
        viewModel.AddOrUpdateProperty(unrelated);
        Assert.Equal("0x00000009", viewModel.T21IidHex);
        var saved = Saved(viewModel);
        Assert.Equal("43", saved[Unknown]);
        Assert.Equal("9", saved[T21Constants.ExemplarId]);
    }

    [Fact]
    public void A_text_where_numbers_are_expected_does_not_stop_the_selection()
    {
        var data = TestExemplars.Binary(3, TestExemplars.SingleNumber(T21Constants.ExemplarTypeProp, 0x21),
            TestExemplars.String(T21Constants.Zones, "oops"), TestExemplars.NumberArray(T21Constants.Wealths));
        var viewModel = Select(data);
        Saved(viewModel);
        Assert.Equal(data, Bytes(viewModel));

        viewModel.T21WealthToggles[0].IsSelected = true;
        Assert.Equal("0", Saved(viewModel)[T21Constants.Wealths]);
    }

    [Fact]
    public void A_property_without_values_can_not_be_added()
    {
        var viewModel = Select(Exemplar());
        viewModel.AddOrUpdateProperty(ExemplarBinaryParser.ToDbpfProperty(new ParsedExemplarProperty
        {
            Id = Unknown, DataType = csDBPF.DBPFProperty.PropertyDataType.UINT32, Values = Array.Empty<object>(),
        }));
        Assert.Contains("needs at least one value", viewModel.StatusMessage);
        Assert.Equal(Exemplar(), Bytes(viewModel));
    }

    [Fact]
    public void A_blank_exemplar_becomes_a_t21()
    {
        var saved = Saved(Select(TestExemplars.Binary(0)));
        Assert.Equal("33", saved[T21Constants.ExemplarTypeProp]);
        Assert.Equal("Untitled", saved[T21Constants.ExemplarName]);
        Assert.Equal("5", saved[T21Constants.ExemplarId]);
        Assert.Equal(13, saved.Count);
    }
}
