using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using csDBPF;
using SC4ModdingSuite.Models;

namespace SC4ModdingSuite.ViewModels;

/// <summary>
/// Analysis mode: the tools that search and audit whole folders (Find/Index Analyser, Plugins
/// Analyser, Exemplar/Cohort Analyser, Property Find/Count, Property Manager) and saved filters.
/// </summary>
public sealed partial class MainWindowViewModel
{
    private void InitializeAnalysisCommands()
    {
        FindSearchCommand = new RelayCommand(_ => RunFind());
        PluginsAnalyserCommand = new RelayCommand(_ => RunPluginsAnalyser());
        ExemplarAnalyserCommand = new RelayCommand(_ => RunExemplarAnalyser());
        PropertyFindCommand = new RelayCommand(_ => RunPropertyFind());
        SaveFilterCommand = new RelayCommand(_ => SaveFilter(), _ => !string.IsNullOrWhiteSpace(NewFilterName));
        LoadFilterCommand = new RelayCommand(_ => LoadFilter(), _ => SelectedSavedFilter is not null);
        DeleteFilterCommand = new RelayCommand(_ => DeleteFilter(), _ => SelectedSavedFilter is not null);

        foreach (var filter in _filterService.Load())
        {
            SavedFilters.Add(filter);
        }

        RefreshPropertyManagerResults();
    }

    // ---------------------------------------------------------------
    // Analysis mode's own five tools (Find/Index Analyser, Plugins Analyser, Exemplar/Cohort
    // Analyser, Property Find/Count, Property Manager) used to be TabItems inside a nested
    // TabControl, with their own tab strip - that strip wrapped onto a second line as soon
    // as the window wasn't wide enough for all five headers, which looked broken. Replaced
    // with the same "radio buttons in a box below the EDITOR: row" pattern already used for
    // the outer Sc4/Ltext/S3D/Lua/Ui/T21/Analysis switch, for one consistent look
    // and no more wrapping tab strip.
    // ---------------------------------------------------------------

    private enum AnalysisSubMode { Find, PluginsAnalyser, ExemplarAnalyser, PropertyFind, PropertyManager, UiElements }

    private AnalysisSubMode _analysisSubMode = AnalysisSubMode.Find;

    private void SetAnalysisSubMode(AnalysisSubMode mode)
    {
        if (_analysisSubMode == mode)
        {
            return;
        }

        _analysisSubMode = mode;
        OnPropertyChanged(nameof(IsAnalysisFindMode));
        OnPropertyChanged(nameof(IsAnalysisPluginsMode));
        OnPropertyChanged(nameof(IsAnalysisExemplarMode));
        OnPropertyChanged(nameof(IsAnalysisPropertyFindMode));
        OnPropertyChanged(nameof(IsAnalysisPropertyManagerMode));
        OnPropertyChanged(nameof(IsAnalysisUiElementsMode));
    }

    public bool IsAnalysisFindMode
    {
        get => _analysisSubMode == AnalysisSubMode.Find;
        set { if (value) SetAnalysisSubMode(AnalysisSubMode.Find); }
    }

    public bool IsAnalysisPluginsMode
    {
        get => _analysisSubMode == AnalysisSubMode.PluginsAnalyser;
        set { if (value) SetAnalysisSubMode(AnalysisSubMode.PluginsAnalyser); }
    }

    public bool IsAnalysisExemplarMode
    {
        get => _analysisSubMode == AnalysisSubMode.ExemplarAnalyser;
        set { if (value) SetAnalysisSubMode(AnalysisSubMode.ExemplarAnalyser); }
    }

    public bool IsAnalysisPropertyFindMode
    {
        get => _analysisSubMode == AnalysisSubMode.PropertyFind;
        set { if (value) SetAnalysisSubMode(AnalysisSubMode.PropertyFind); }
    }

    public bool IsAnalysisPropertyManagerMode
    {
        get => _analysisSubMode == AnalysisSubMode.PropertyManager;
        set { if (value) SetAnalysisSubMode(AnalysisSubMode.PropertyManager); }
    }

    public bool IsAnalysisUiElementsMode
    {
        get => _analysisSubMode == AnalysisSubMode.UiElements;
        set { if (value) SetAnalysisSubMode(AnalysisSubMode.UiElements); }
    }

    // ---------------------------------------------------------------
    // Analysis mode (Ilive Reader's DlgIdxAnalyser/DlgPropFind*/DlgPropFindPCohort/
    // DlgPropCount/FormProperty's ID_MGR_PROP): Find/Index Analyser (TGI-range + optional
    // hex byte-pattern search, current tab or a whole folder), Plugins Analyser (folder
    // scan stats), Exemplar/Cohort Analyser (property usage stats - folds in DlgPropCount),
    // Property Find/Count (search by property ID/value across files) and Property Manager
    // (browse the loaded property database - the "global manager" FormProperty/ID_MGR_PROP
    // opened, reusing PropertyRegistry directly rather than a second copy of the data).
    // All read-only reporting tools; none of them mutate entries. DlgDirectory::Search is
    // already covered by the standalone Directory sync dialog (its own Refresh already does
    // exactly that - decode + re-list on open), and "advanced saveable filters"
    // (DlgFilters/Ex, WorkspaceFilter) are the Save/Load buttons on the Find tab below,
    // backed by AnalysisFilterService.
    // ---------------------------------------------------------------

    private static readonly string[] Sc4FileExtensions = { ".dat", ".sc4lot", ".sc4desc", ".sc4model" };

    private static IEnumerable<string> EnumerateSc4Files(string folder)
    {
        try
        {
            return Directory.EnumerateFiles(folder, "*.*", SearchOption.AllDirectories)
                .Where(f => Sc4FileExtensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
                .ToArray();
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    /// <summary>Folder shared by every Analysis tab's "whole folder" scope - defaults to whatever Options has set as the Plugins folder.</summary>
    private string _analysisFolder = string.Empty;
    public string AnalysisFolder
    {
        get => string.IsNullOrEmpty(_analysisFolder) ? AppOptions.PluginsFolder ?? string.Empty : _analysisFolder;
        set => SetField(ref _analysisFolder, value);
    }

    /// <summary>Jumps to this result's TGI: selects it in place if it belongs to the document
    /// already open in this tab, otherwise opens the file it actually came from (a "whole
    /// folder" scan hit) into a brand-new tab and selects it there instead.</summary>
    public void SelectAnalysisResult(AnalysisResultRowViewModel row)
    {
        if (_service.CurrentPath is { } currentPath &&
            string.Equals(Path.GetFullPath(currentPath), Path.GetFullPath(row.FilePath), StringComparison.OrdinalIgnoreCase))
        {
            SelectEntryByTgi(row.Tgi);
            return;
        }

        var newDoc = OpenDocumentInNewTab?.Invoke(row.FilePath);
        newDoc?.SelectEntryByTgi(row.Tgi);
    }

    // --- Find / Index Analyser (DlgIdxAnalyser) ---

    private bool _findWholeFolder;
    public bool FindWholeFolder
    {
        get => _findWholeFolder;
        set => SetField(ref _findWholeFolder, value);
    }

    private bool _findFilterType;
    public bool FindFilterType
    {
        get => _findFilterType;
        set => SetField(ref _findFilterType, value);
    }

    private string _findTypeHex = "0x00000000";
    public string FindTypeHex
    {
        get => _findTypeHex;
        set => SetField(ref _findTypeHex, value);
    }

    private bool _findFilterGroup;
    public bool FindFilterGroup
    {
        get => _findFilterGroup;
        set => SetField(ref _findFilterGroup, value);
    }

    private string _findGroupHex = "0x00000000";
    public string FindGroupHex
    {
        get => _findGroupHex;
        set => SetField(ref _findGroupHex, value);
    }

    private bool _findFilterInstance;
    public bool FindFilterInstance
    {
        get => _findFilterInstance;
        set => SetField(ref _findFilterInstance, value);
    }

    private string _findInstanceHex = "0x00000000";
    public string FindInstanceHex
    {
        get => _findInstanceHex;
        set => SetField(ref _findInstanceHex, value);
    }

    /// <summary>Optional raw hex byte pattern (e.g. "DE AD BE EF") to also require somewhere in the entry's decompressed content - Ilive Reader's Hex Find.</summary>
    private string _findHexPattern = string.Empty;
    public string FindHexPattern
    {
        get => _findHexPattern;
        set => SetField(ref _findHexPattern, value);
    }

    public ObservableCollection<AnalysisResultRowViewModel> FindResults { get; } = new();

    private string _findStatusMessage = "Set Type/Group/Instance filters (leave unchecked to match any) and/or a hex byte pattern, then Search.";
    public string FindStatusMessage
    {
        get => _findStatusMessage;
        private set => SetField(ref _findStatusMessage, value);
    }

    public RelayCommand FindSearchCommand { get; private set; } = null!;

    private void RunFind()
    {
        FindResults.Clear();
        try
        {
            var typeFilter = FindFilterType ? EntryClipboard.ParseHex(FindTypeHex) : (uint?)null;
            var groupFilter = FindFilterGroup ? EntryClipboard.ParseHex(FindGroupHex) : (uint?)null;
            var instanceFilter = FindFilterInstance ? EntryClipboard.ParseHex(FindInstanceHex) : (uint?)null;
            var hexPattern = ParseHexPattern(FindHexPattern);
            var scanned = 0;

            var scan = ScanPackages(FindWholeFolder, (path, entry) =>
            {
                scanned++;
                var tgi = entry.TGI;
                if ((typeFilter ?? tgi.TypeID) == tgi.TypeID
                    && (groupFilter ?? tgi.GroupID) == tgi.GroupID
                    && (instanceFilter ?? tgi.InstanceID) == tgi.InstanceID
                    && (hexPattern is null || ContainsSequence(RawEntryBytes.GetDecompressed(entry), hexPattern)))
                {
                    FindResults.Add(ResultRow(path, entry));
                }
            });

            FindStatusMessage = scan.Problem
                ?? $"{FindResults.Count} match(es) out of {scanned} entr{(scanned == 1 ? "y" : "ies")} scanned{scan.UnreadableNote}.";
        }
        catch (Exception ex)
        {
            FindStatusMessage = $"Error: {ex.Message}";
        }
    }

    /// <summary>How a scan ended: why it couldn't start, or how many files were read and skipped.</summary>
    private readonly record struct ScanOutcome(string? Problem, int ReadFiles, int UnreadableFiles)
    {
        public string UnreadableNote => UnreadableFiles == 0 ? string.Empty : $" ({UnreadableFiles} unreadable file(s) skipped)";
    }

    /// <summary>
    /// Visits every entry of the open package or, with <paramref name="wholeFolder"/>, of every
    /// SC4 file under <see cref="AnalysisFolder"/>. A file that can't be read doesn't stop the
    /// scan; it is counted, so the tool can say its results are incomplete.
    /// </summary>
    private ScanOutcome ScanPackages(bool wholeFolder, Action<string, DBPFEntry> visit)
    {
        if (!wholeFolder)
        {
            foreach (var entry in _service.Entries)
            {
                visit(_service.CurrentPath ?? "(unsaved)", entry);
            }

            return default;
        }

        if (string.IsNullOrWhiteSpace(AnalysisFolder) || !Directory.Exists(AnalysisFolder))
        {
            return new ScanOutcome("Choose a valid folder first.", 0, 0);
        }

        var read = 0;
        var unreadable = 0;
        foreach (var path in EnumerateSc4Files(AnalysisFolder))
        {
            try
            {
                foreach (var entry in DbpfFileReader.Open(path).ListOfEntries)
                {
                    visit(path, entry);
                }

                read++;
            }
            catch
            {
                unreadable++;
            }
        }

        return new ScanOutcome(null, read, unreadable);
    }

    private static AnalysisResultRowViewModel ResultRow(string path, DBPFEntry entry) => new()
    {
        FilePath = path,
        Tgi = entry.TGI,
        EntryType = KnownFormats.GetTypeName(entry.TGI),
        SizeBytes = StoredEntrySize.Of(entry),
    };

    private static byte[]? ParseHexPattern(string text)
    {
        var cleaned = new string((text ?? string.Empty).Where(Uri.IsHexDigit).ToArray());
        if (cleaned.Length < 2)
        {
            return null;
        }

        if (cleaned.Length % 2 != 0)
        {
            cleaned = cleaned[..^1];
        }

        var bytes = new byte[cleaned.Length / 2];
        for (var i = 0; i < bytes.Length; i++)
        {
            bytes[i] = Convert.ToByte(cleaned.Substring(i * 2, 2), 16);
        }

        return bytes;
    }

    private static bool ContainsSequence(byte[]? haystack, byte[] needle)
    {
        if (haystack is null || needle.Length == 0 || needle.Length > haystack.Length)
        {
            return false;
        }

        for (var i = 0; i <= haystack.Length - needle.Length; i++)
        {
            var match = true;
            for (var j = 0; j < needle.Length; j++)
            {
                if (haystack[i + j] != needle[j])
                {
                    match = false;
                    break;
                }
            }

            if (match)
            {
                return true;
            }
        }

        return false;
    }

    // --- Plugins Analyser ---

    private string _pluginsAnalyserReport = string.Empty;
    public string PluginsAnalyserReport
    {
        get => _pluginsAnalyserReport;
        private set => SetField(ref _pluginsAnalyserReport, value);
    }

    public RelayCommand PluginsAnalyserCommand { get; private set; } = null!;

    private void RunPluginsAnalyser()
    {
        var totalEntries = 0;
        var byType = new Dictionary<string, int>();

        var scan = ScanPackages(wholeFolder: true, (_, entry) =>
        {
            totalEntries++;
            var label = KnownFormats.GetTypeName(entry.TGI);
            byType[label] = byType.GetValueOrDefault(label) + 1;
        });

        if (scan.Problem is not null)
        {
            PluginsAnalyserReport = scan.Problem;
            return;
        }

        var sb = new StringBuilder();
        sb.AppendLine($"Folder: {AnalysisFolder}");
        sb.AppendLine($"Files scanned: {scan.ReadFiles} ({scan.UnreadableFiles} unreadable/skipped)");
        sb.AppendLine($"Total entries: {totalEntries:N0}");
        sb.AppendLine();
        sb.AppendLine("By type:");
        foreach (var kvp in byType.OrderByDescending(k => k.Value))
        {
            sb.AppendLine($"  {kvp.Value,6:N0}  {kvp.Key}");
        }

        PluginsAnalyserReport = sb.ToString();
    }

    // --- Exemplar/Cohort Analyser (folds in DlgPropCount's property-usage counting) ---

    private bool _exemplarAnalyserWholeFolder;
    public bool ExemplarAnalyserWholeFolder
    {
        get => _exemplarAnalyserWholeFolder;
        set => SetField(ref _exemplarAnalyserWholeFolder, value);
    }

    private string _exemplarAnalyserReport = string.Empty;
    public string ExemplarAnalyserReport
    {
        get => _exemplarAnalyserReport;
        private set => SetField(ref _exemplarAnalyserReport, value);
    }

    public RelayCommand ExemplarAnalyserCommand { get; private set; } = null!;

    private void RunExemplarAnalyser()
    {
        if (!ExemplarAnalyserWholeFolder && _service.CurrentFile is null)
        {
            ExemplarAnalyserReport = "No document open in this tab.";
            return;
        }

        var exemplarCount = 0;
        var cohortCount = 0;
        var byProperty = new Dictionary<uint, int>();

        var scan = ScanPackages(ExemplarAnalyserWholeFolder, (_, entry) =>
        {
            if (entry is not DBPFEntryEXMP exmp)
            {
                return;
            }

            if (exmp.IsCohort) cohortCount++; else exemplarCount++;

            foreach (var propertyId in exmp.ListOfProperties.Keys)
            {
                byProperty[propertyId] = byProperty.GetValueOrDefault(propertyId) + 1;
            }
        });

        ExemplarAnalyserReport = scan.Problem ?? DescribeExemplarStatistics(exemplarCount, cohortCount, byProperty, scan.UnreadableFiles);
    }

    private string DescribeExemplarStatistics(int exemplarCount, int cohortCount, Dictionary<uint, int> byProperty, int unreadableFiles)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Exemplars: {exemplarCount:N0}   Cohorts: {cohortCount:N0}");
        sb.AppendLine($"Total property occurrences: {byProperty.Values.Sum():N0} across {byProperty.Count:N0} distinct property IDs");
        if (unreadableFiles > 0)
        {
            sb.AppendLine($"Unreadable files skipped: {unreadableFiles:N0}");
        }

        sb.AppendLine();
        sb.AppendLine("Most common properties:");
        foreach (var kvp in byProperty.OrderByDescending(k => k.Value).Take(30))
        {
            var name = PropertyRegistry.FindById(kvp.Key)?.Name ?? "(unknown)";
            sb.AppendLine($"  {kvp.Value,6:N0}  0x{kvp.Key:X8}  {name}");
        }

        return sb.ToString();
    }

    // --- Property Find/Count (DlgPropFind/DlgPropFindValue/DlgPropFindPCohort) ---

    private string _propertyFindIdHex = "0x00000000";
    public string PropertyFindIdHex
    {
        get => _propertyFindIdHex;
        set => SetField(ref _propertyFindIdHex, value);
    }

    /// <summary>Empty = match presence of the property only (DlgPropFind); non-empty = also require this value (DlgPropFindValue).</summary>
    private string _propertyFindValueText = string.Empty;
    public string PropertyFindValueText
    {
        get => _propertyFindValueText;
        set => SetField(ref _propertyFindValueText, value);
    }

    private bool _propertyFindWholeFolder;
    public bool PropertyFindWholeFolder
    {
        get => _propertyFindWholeFolder;
        set => SetField(ref _propertyFindWholeFolder, value);
    }

    public ObservableCollection<AnalysisResultRowViewModel> PropertyFindResults { get; } = new();

    private string _propertyFindStatusMessage = "Enter a property ID (hex), optionally a value to match, then Search.";
    public string PropertyFindStatusMessage
    {
        get => _propertyFindStatusMessage;
        private set => SetField(ref _propertyFindStatusMessage, value);
    }

    public RelayCommand PropertyFindCommand { get; private set; } = null!;

    private void RunPropertyFind()
    {
        PropertyFindResults.Clear();
        try
        {
            var propertyId = EntryClipboard.ParseHex(PropertyFindIdHex);
            var matchValue = PropertyFindValueText.Trim();

            var scan = ScanPackages(PropertyFindWholeFolder, (path, entry) =>
            {
                if (entry is DBPFEntryEXMP exmp
                    && exmp.ListOfProperties.TryGetValue(propertyId, out var prop)
                    && (matchValue.Length == 0 || PropertyValueMatches(prop, matchValue)))
                {
                    PropertyFindResults.Add(ResultRow(path, entry));
                }
            });

            var matched = PropertyFindResults.Count;
            PropertyFindStatusMessage = scan.Problem
                ?? $"{matched} entr{(matched == 1 ? "y" : "ies")} found{scan.UnreadableNote}.";
        }
        catch (Exception ex)
        {
            PropertyFindStatusMessage = $"Error: {ex.Message}";
        }
    }

    private static bool PropertyValueMatches(DBPFProperty prop, string matchValue)
    {
        try
        {
            var data = prop.GetTypedData();
            foreach (var raw in data)
            {
                if (string.Equals(raw?.ToString(), matchValue, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                try
                {
                    if (string.Equals($"0x{Convert.ToInt64(raw):X}", matchValue, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
                catch
                {
                    // Not numeric (e.g. STRING-typed property) - the plain ToString() comparison above already covers it.
                }
            }
        }
        catch
        {
            return false;
        }

        return false;
    }

    // --- Property Manager (FormProperty / ID_MGR_PROP) - browses the loaded property database ---

    private string _propertyManagerSearchText = string.Empty;
    public string PropertyManagerSearchText
    {
        get => _propertyManagerSearchText;
        set
        {
            if (SetField(ref _propertyManagerSearchText, value))
            {
                RefreshPropertyManagerResults();
            }
        }
    }

    public ObservableCollection<PropertyDefinition> PropertyManagerResults { get; } = new();

    private void RefreshPropertyManagerResults()
    {
        PropertyManagerResults.Clear();

        var query = PropertyManagerSearchText.Trim();
        IEnumerable<PropertyDefinition> source = PropertyRegistry.All.OrderBy(d => d.Name);
        if (query.Length > 0)
        {
            source = source.Where(d =>
                d.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                || $"{d.Id:X8}".Contains(query, StringComparison.OrdinalIgnoreCase));
        }

        // Capped so typing a broad/empty query in a 10000+ property database stays snappy.
        foreach (var definition in source.Take(500))
        {
            PropertyManagerResults.Add(definition);
        }
    }

    // --- Saved filter presets (Ilive Reader's DlgFilters/DlgFiltersEx, WorkspaceFilter pane) ---

    public ObservableCollection<SavedAnalysisFilter> SavedFilters { get; } = new();

    private SavedAnalysisFilter? _selectedSavedFilter;
    public SavedAnalysisFilter? SelectedSavedFilter
    {
        get => _selectedSavedFilter;
        set
        {
            if (SetField(ref _selectedSavedFilter, value))
            {
                LoadFilterCommand.RaiseCanExecuteChanged();
                DeleteFilterCommand.RaiseCanExecuteChanged();
            }
        }
    }

    private string _newFilterName = string.Empty;
    public string NewFilterName
    {
        get => _newFilterName;
        set
        {
            if (SetField(ref _newFilterName, value))
            {
                SaveFilterCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public RelayCommand SaveFilterCommand { get; private set; } = null!;
    public RelayCommand LoadFilterCommand { get; private set; } = null!;
    public RelayCommand DeleteFilterCommand { get; private set; } = null!;

    private void SaveFilter()
    {
        var name = NewFilterName.Trim();
        if (name.Length == 0)
        {
            return;
        }

        var filter = new SavedAnalysisFilter
        {
            Name = name,
            FilterType = FindFilterType,
            TypeHex = FindTypeHex,
            FilterGroup = FindFilterGroup,
            GroupHex = FindGroupHex,
            FilterInstance = FindFilterInstance,
            InstanceHex = FindInstanceHex,
            HexPattern = FindHexPattern,
        };

        // Replace an existing preset with the same name rather than piling up duplicates.
        var existingIndex = -1;
        for (var i = 0; i < SavedFilters.Count; i++)
        {
            if (string.Equals(SavedFilters[i].Name, name, StringComparison.OrdinalIgnoreCase))
            {
                existingIndex = i;
                break;
            }
        }

        if (existingIndex >= 0)
        {
            SavedFilters[existingIndex] = filter;
        }
        else
        {
            SavedFilters.Add(filter);
        }

        FindStatusMessage = _filterService.Save(SavedFilters.ToList()) is { } problem
            ? $"Filter \"{name}\" is available until the app closes, but could not be saved: {problem}"
            : $"Filter \"{name}\" saved.";
    }

    private void LoadFilter()
    {
        if (SelectedSavedFilter is not { } filter)
        {
            return;
        }

        FindFilterType = filter.FilterType;
        FindTypeHex = filter.TypeHex;
        FindFilterGroup = filter.FilterGroup;
        FindGroupHex = filter.GroupHex;
        FindFilterInstance = filter.FilterInstance;
        FindInstanceHex = filter.InstanceHex;
        FindHexPattern = filter.HexPattern;
        FindStatusMessage = $"Filter \"{filter.Name}\" loaded - press Search to run it.";
    }

    private void DeleteFilter()
    {
        if (SelectedSavedFilter is not { } filter)
        {
            return;
        }

        SavedFilters.Remove(filter);
        if (_filterService.Save(SavedFilters.ToList()) is { } problem)
        {
            FindStatusMessage = $"Filter \"{filter.Name}\" will be back next time, the list could not be saved: {problem}";
        }
    }
}
