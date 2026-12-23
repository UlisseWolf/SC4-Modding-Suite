using System;
using System.Collections.ObjectModel;
using System.Linq;
using csDBPF;
using SC4ModdingSuite.Models;

namespace SC4ModdingSuite.ViewModels;

/// <summary>
/// The selected Exemplar/Cohort's property list and its edits.
/// </summary>
public sealed partial class MainWindowViewModel
{
    private void InitializePropertiesCommands()
    {
        RemoveSelectedPropertyCommand = new RelayCommand(_ => RemoveSelectedProperty(), _ => SelectedProperty is not null);
    }

    public RelayCommand RemoveSelectedPropertyCommand { get; private set; } = null!;

    // ---------------------------------------------------------------
    // Exemplar/Cohort property list (populated when the selected entry is one)
    // ---------------------------------------------------------------

    public ObservableCollection<PropertyItemViewModel> Properties { get; } = new();

    /// <summary>The exemplar/cohort currently selected, or null if the selected entry isn't one.</summary>
    public DBPFEntryEXMP? SelectedExemplar => SelectedEntry?.Entry as DBPFEntryEXMP;

    public bool IsExemplarSelected => SelectedExemplar is not null;

    /// <summary>
    /// Whether the raw EXEMPLAR/COHORT PROPERTIES panel (Grid.Column="2") should show.
    /// True under the same condition as before (<see cref="IsExemplarSelected"/>) except
    /// while the T21 Editor is active - the T21 Editor's own dedicated fields replace it
    /// there, and showing both side by side was redundant/confusing (and the raw panel's
    /// ADD/EDIT/REMOVE buttons let a person accidentally edit properties SAVE T21 would
    /// then immediately overwrite anyway).
    /// </summary>
    public bool ShowExemplarPropertiesPanel => IsExemplarSelected && !IsT21EditorMode;

    private PropertyItemViewModel? _selectedProperty;
    public PropertyItemViewModel? SelectedProperty
    {
        get => _selectedProperty;
        set
        {
            if (SetField(ref _selectedProperty, value))
            {
                RemoveSelectedPropertyCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>
    /// Populates the Properties panel for the selected Exemplar/Cohort. Uses an
    /// independent binary parser (<see cref="ExemplarBinaryParser"/>) instead of csDBPF's
    /// own <c>DBPFEntryEXMP.ListOfProperties</c>, which produces implausible property IDs
    /// for entries with many "array-mode" properties (the encoding
    /// <c>LotConfigPropertyLotObject</c> and similar repeating properties use). Falls back
    /// to csDBPF's own decode only if this parser can't make sense of the bytes either.
    ///
    /// <c>exemplar.Decode()</c> is still called regardless, since <see cref="SelectedExemplar"/>
    /// and the Add/Edit/Remove commands operate on csDBPF's own internal state; its own
    /// property count routinely disagrees with this independent parser's for entries with
    /// array-mode properties (that mismatch is exactly the known, already-worked-around
    /// csDBPF decode bug, not a new problem each time it happens), so it is not surfaced to
    /// the user - the properties shown and edited here are always the independently-parsed
    /// ones, which is what matters for correctness on save.
    /// </summary>
    private void LoadPropertiesForSelectedEntry()
    {
        if (SelectedEntry?.Entry is not DBPFEntryEXMP exemplar)
        {
            return;
        }

        try
        {
            exemplar.Decode();

            var rawBytes = RawEntryBytes.GetDecompressed(exemplar);
            var parsed = ExemplarBinaryParser.Parse(rawBytes);

            if (parsed.IsWellFormed)
            {
                foreach (var property in parsed.Properties.OrderBy(p => p.Id))
                {
                    var dbpfProperty = ExemplarBinaryParser.ToDbpfProperty(property);
                    Properties.Add(new PropertyItemViewModel(dbpfProperty, PropertyRegistry.FindById(property.Id), AppOptions));
                }
            }
            else
            {
                // Our own parser couldn't make sense of the bytes either - fall back to
                // csDBPF's own decode rather than showing nothing.
                foreach (var property in exemplar.ListOfProperties.Values.OrderBy(p => p.ID))
                {
                    Properties.Add(new PropertyItemViewModel(property, PropertyRegistry.FindById(property.ID), AppOptions));
                }
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error reading properties: {ex.Message}";
        }
    }

    private void RefreshPropertiesAfterEdit()
    {
        Properties.Clear();
        SelectedProperty = null;
        LoadPropertiesForSelectedEntry();
        ReloadT21FormIfUnchanged();
        SelectedEntry?.Refresh();

        if (SelectedEntry is not null)
        {
            try
            {
                Details = EntryDescriber.Describe(SelectedEntry.Entry, PropertyRegistry);
            }
            catch (Exception ex)
            {
                Details = $"(Error reading details: {ex.Message})";
            }
        }
    }

    /// <summary>Called from MainWindow code-behind after the Add/Edit property dialog returns a result.</summary>
    public void AddOrUpdateProperty(DBPFProperty property)
    {
        if (SelectedExemplar is null)
        {
            return;
        }

        try
        {
            _service.AddOrUpdateProperty(SelectedExemplar, property);
            RefreshPropertiesAfterEdit();
            StatusMessage = $"Property 0x{property.ID:X8} saved (remember to save the file).";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error saving property: {ex.Message}";
        }
    }

    private void RemoveSelectedProperty()
    {
        if (SelectedExemplar is null || SelectedProperty is null)
        {
            return;
        }

        try
        {
            var id = SelectedProperty.Property.ID;
            _service.RemoveProperty(SelectedExemplar, id);
            RefreshPropertiesAfterEdit();
            StatusMessage = $"Property 0x{id:X8} removed (remember to save the file).";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error removing property: {ex.Message}";
        }
    }
}
