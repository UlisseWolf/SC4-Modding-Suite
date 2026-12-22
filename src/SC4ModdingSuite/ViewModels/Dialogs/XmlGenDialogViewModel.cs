using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Text;
using csDBPF;
using SC4ModdingSuite.Models;

namespace SC4ModdingSuite.ViewModels;

/// <summary>
/// Ilive Reader's "XML Property Generator" (DlgXmlGen/DlgXmlGenName): picks an Exemplar of
/// a chosen ExemplarType (property 0x10) from the currently open package and builds an
/// SC4PLUGINDESC XML descriptor from its properties - the same format Ilive Reader itself
/// writes (see DlgXmlGen.cpp's OnGenerate), then adds it as a new entry in the open
/// package (type 0x88777602, matching Ilive Reader's own AddFile call).
///
/// ponytail: the model filename prompt (Ilive Reader's separate DlgXmlGenName modal) is
/// folded into a text field on this same dialog instead of a second popup - one dialog,
/// same information.
/// </summary>
public sealed class XmlGenDialogViewModel : ViewModelBase
{
    /// <summary>"Exemplar Type": what an exemplar describes (building, prop, lot...).</summary>
    private const uint ExemplarTypePropertyId = 0x00000010;

    private readonly MainWindowViewModel _document;

    public XmlGenDialogViewModel(MainWindowViewModel document)
    {
        _document = document;
        RefreshCommand = new RelayCommand(_ => Refresh());
        GenerateCommand = new RelayCommand(_ => Generate(), _ => SelectedCandidate is not null);
        Refresh();
    }

    private string _exemplarTypeHex = "02";
    public string ExemplarTypeHex
    {
        get => _exemplarTypeHex;
        set => SetField(ref _exemplarTypeHex, value);
    }

    public ObservableCollection<EntryItemViewModel> Candidates { get; } = new();

    private EntryItemViewModel? _selectedCandidate;
    public EntryItemViewModel? SelectedCandidate
    {
        get => _selectedCandidate;
        set
        {
            if (SetField(ref _selectedCandidate, value))
            {
                GenerateCommand.RaiseCanExecuteChanged();
            }
        }
    }

    private string _modelFileName = string.Empty;
    public string ModelFileName
    {
        get => _modelFileName;
        set => SetField(ref _modelFileName, value);
    }

    private string _statusMessage = "Set the ExemplarType (hex, e.g. 02 = Building), REFRESH, pick an exemplar, then GENERATE.";
    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetField(ref _statusMessage, value);
    }

    public RelayCommand RefreshCommand { get; }
    public RelayCommand GenerateCommand { get; }

    private void Refresh()
    {
        Candidates.Clear();
        SelectedCandidate = null;

        if (!uint.TryParse(ExemplarTypeHex.Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var wantedType))
        {
            StatusMessage = "ExemplarType must be a hex byte (e.g. 02).";
            return;
        }

        foreach (var vm in _document.Entries)
        {
            if (vm.Entry is not DBPFEntryEXMP exemplar)
            {
                continue;
            }

            try
            {
                exemplar.Decode();
                if (exemplar.ListOfProperties.TryGetValue(ExemplarTypePropertyId, out var typeProp))
                {
                    var data = typeProp.GetTypedData();
                    if (data.Length > 0 && Convert.ToInt64(data.GetValue(0)) == wantedType)
                    {
                        Candidates.Add(vm);
                    }
                }
            }
            catch
            {
                // Skip exemplars that don't decode cleanly - same as every other batch scan in this app.
            }
        }

        StatusMessage = $"{Candidates.Count} exemplar(s) with ExemplarType 0x{wantedType:X2}.";
    }

    private void Generate()
    {
        if (SelectedCandidate?.Entry is not DBPFEntryEXMP exemplar)
        {
            return;
        }

        try
        {
            var bytes = Encoding.UTF8.GetBytes(PluginDescriptionXml.Generate(exemplar, ModelFileName));
            var tgi = TgiFactory.Exact(EntryTypeIds.Xml, exemplar.TGI.GroupID, exemplar.TGI.InstanceID);
            var newEntry = _document.Service.AddNewEntryRaw(tgi, bytes);
            if (newEntry is null)
            {
                StatusMessage = "Could not add the XML entry (internal entry type unavailable).";
                return;
            }

            _document.ReloadEntries();
            StatusMessage = $"SC4PLUGINDESC XML added as entry 0x{EntryTypeIds.Xml:X8}/{exemplar.TGI.GroupID:X8}/{exemplar.TGI.InstanceID:X8} (remember to save the package).";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error generating XML: {ex.Message}";
        }
    }
}
