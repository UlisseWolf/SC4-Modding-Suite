using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using csDBPF;
using SC4ModdingSuite.Models;

namespace SC4ModdingSuite.ViewModels;

/// <summary>
/// One open package (one tab): its entries, the selected entry and everything the panels show
/// about it. Each editor or panel has its own MainWindowViewModel.*.cs file; this one holds what
/// they share.
/// </summary>
public sealed partial class MainWindowViewModel : ViewModelBase
{
    private readonly DbpfService _service = new();
    private readonly AnalysisFilterService _filterService = new();

    public MainWindowViewModel(
        PropertyDefinitionsRegistry propertyRegistry,
        PropertySourceService propertySourceService,
        AppOptionsService appOptionsService,
        AppOptions appOptions,
        ThemeService themeService,
        LocalizationService localizationService,
        UiElementIndexService uiElementIndex,
        Func<string, MainWindowViewModel>? openDocumentInNewTab = null)
    {
        PropertyRegistry = propertyRegistry;
        PropertySourceService = propertySourceService;
        AppOptionsService = appOptionsService;
        AppOptions = appOptions;
        ThemeService = themeService;
        LocalizationService = localizationService;
        UiElementIndex = uiElementIndex;
        OpenDocumentInNewTab = openDocumentInNewTab;

        LaunchPimXCommand = new RelayCommand(_ => LaunchTool(AppOptions.PimXPath, "SC4 PIM-X"));
        LaunchDataNodeCommand = new RelayCommand(_ => LaunchTool(AppOptions.DataNodePath, "SC4 DataNode"));
        LaunchMapperCommand = new RelayCommand(_ => LaunchTool(AppOptions.MapperPath, "SC4 Mapper"));
        LaunchTerraformerCommand = new RelayCommand(_ => LaunchTool(AppOptions.TerraformerPath, "SC4 Terraformer"));
        LaunchSc4PacEditorCommand = new RelayCommand(_ => LaunchTool(AppOptions.Sc4PacEditorPath, "SC4pac Editor"));
        LaunchNamDevelopmentSuiteCommand = new RelayCommand(_ => LaunchTool(AppOptions.NamDevelopmentSuitePath, "NAM Development Suite"));

        InitializeAnalysisCommands();
        InitializeEntriesCommands();
        InitializePropertiesCommands();
        InitializeImagesCommands();
        InitializeS3DCommands();
        InitializeSimplePreviewCommands();
        InitializeS3DGeometryCommands();
        InitializeStructuredFormatsCommands();
        InitializeAudioCommands();
        InitializeRadioCommands();
        InitializeLuaCommands();
        InitializeS3DMaterialsCommands();
        InitializeS3DAnimationCommands();
        InitializeS3DPropsCommands();
        InitializeS3DUVCommands();
        InitializeS3DRegPointsCommands();
        InitializeUiEditorCommands();
        InitializeT21Commands();
        InitializeLtextCommands();

        IsSc4EditorMode = true;
        RefreshDisplayedEntries();
    }

    /// <summary>
    /// True only if the hidden, unshipped developer flag file is present and set - see
    /// <see cref="Models.DevFeatureFlags"/>. Checked once at startup; everything gated on
    /// this (the External Tools button, its path field in Options) stays fully hidden,
    /// not just disabled, when false.
    /// </summary>
    public bool IsNamDevelopmentSuiteEnabled { get; } = DevFeatureFlags.IsNamDevelopmentSuiteEnabled();

    public RelayCommand LaunchSc4PacEditorCommand { get; }
    public RelayCommand LaunchNamDevelopmentSuiteCommand { get; }

    /// <summary>Currently loaded new_properties.xml database, used to resolve friendly property names.</summary>
    public PropertyDefinitionsRegistry PropertyRegistry { get; private set; }

    public PropertySourceService PropertySourceService { get; }
    public AppOptionsService AppOptionsService { get; }
    public AppOptions AppOptions { get; }

    /// <summary>
    /// "Readable values" tick box under the Exemplar/Cohort property list - option names /
    /// decimals instead of hex (see <see cref="PropertyValueFormatter.FormatReadable"/>).
    /// Saved to options.json right away; shared by every tab (one AppOptions instance).
    /// </summary>
    public bool ShowReadablePropertyValues
    {
        get => AppOptions.ShowReadablePropertyValues;
        set
        {
            if (AppOptions.ShowReadablePropertyValues == value)
            {
                return;
            }

            AppOptions.ShowReadablePropertyValues = value;
            if (AppOptionsService.Save(AppOptions) is { } problem)
            {
                StatusMessage = $"This choice could not be saved: {problem}";
            }

            OnPropertyChanged();
            foreach (var property in Properties)
            {
                property.Refresh();
            }
        }
    }
    public ThemeService ThemeService { get; }
    public LocalizationService LocalizationService { get; }

    /// <summary>Shared, app-wide index of every UI element across the SC4 installation folder
    /// and the Plugins folder - one instance for the whole app (see App.axaml.cs), not per-tab.
    /// Bound directly in Views/DbpfWorkspaceView.axaml's Analysis "UI Elements" tool.</summary>
    public UiElementIndexService UiElementIndex { get; }

    /// <summary>Opens <c>path</c> into a brand-new MDI tab and returns that tab's own document -
    /// null if this document isn't hosted in the shell (e.g. tests). Used by
    /// SelectAnalysisResult/SelectUiFinderResult to jump to a "whole folder" scan hit that came
    /// from a different file than the one open in this tab, instead of silently doing nothing.</summary>
    public Func<string, MainWindowViewModel>? OpenDocumentInNewTab { get; }

    public RelayCommand LaunchPimXCommand { get; }
    public RelayCommand LaunchDataNodeCommand { get; }
    public RelayCommand LaunchMapperCommand { get; }
    public RelayCommand LaunchTerraformerCommand { get; }

    private void LaunchTool(string? path, string toolName)
    {
        StatusMessage = ExternalToolLauncher.TryLaunch(path, out var error)
            ? $"{toolName} launched."
            : $"{toolName}: {error}";
    }

    /// <summary>Called after the person picks a (possibly different) source from the reopenable dialog.</summary>
    public void SetPropertyRegistry(PropertyDefinitionsRegistry registry)
    {
        PropertyRegistry = registry;
        OnPropertyChanged(nameof(PropertyRegistry));
        StatusMessage = $"Property database: {registry.SourceDescription}.";

        // Re-resolve names for whatever properties are currently displayed.
        foreach (var propertyVm in Properties)
        {
            propertyVm.SetDefinition(PropertyRegistry.FindById(propertyVm.Property.ID));
        }
    }

    /// <summary>Every entry currently in the open package, unfiltered.</summary>
    public ObservableCollection<EntryItemViewModel> Entries { get; } = new();

    /// <summary>
    /// The entries actually shown in the list, after applying the current "editor" mode
    /// filter (see the <c>IsXxxEditorMode</c> properties below). Equal to <see cref="Entries"/>
    /// unfiltered when "SC4 Editor" (the default) is selected.
    /// </summary>
    public ObservableCollection<EntryItemViewModel> DisplayedEntries { get; } = new();

    // ---------------------------------------------------------------
    // "Editor" mode filter buttons (a second row of "dot buttons" below External Tools):
    // quick filters over the entry list by format, mirroring the type-filter checkboxes
    // in Ilive Reader's own DlgFilters.cpp. "SC4 Editor" - the default, active as soon as
    // a file is opened - means "no filter, show everything" (the normal DBPF/TGI editing
    // view this app already provides); the other five each filter down to one specific
    // format. T21 is not a distinct TGI Type ID - it's a regular Exemplar (Type
    // 0x6534284A) with Group ID 0x89AC5643, confirmed via csDBPF's own
    // DBPFTGI.EXEMPLAR_T21 constant ("Network Lots, often referred to as T21 Exemplars").
    // ---------------------------------------------------------------

    private enum EditorMode { None, Sc4, S3D, Lua, Ui, T21, Radio, Analysis }

    private EditorMode _editorMode;

    /// <summary>
    /// Switches to <paramref name="mode"/>: notifies all six <c>IsXxxEditorMode</c>
    /// properties (only one of which is ever true at a time) and refreshes the filtered
    /// entry list once. A no-op if <paramref name="mode"/> is already active, matching the
    /// old per-property setters which only acted on an actual change to <c>true</c>.
    /// </summary>
    private void SetEditorMode(EditorMode mode)
    {
        if (_editorMode == mode)
        {
            return;
        }

        _editorMode = mode;
        OnPropertyChanged(nameof(IsSc4EditorMode));
        OnPropertyChanged(nameof(IsS3DEditorMode));
        OnPropertyChanged(nameof(IsLuaEditorMode));
        OnPropertyChanged(nameof(IsUiEditorMode));
        OnPropertyChanged(nameof(IsT21EditorMode));
        OnPropertyChanged(nameof(IsRadioEditorMode));
        OnPropertyChanged(nameof(IsAnalysisMode));
        OnPropertyChanged(nameof(ShowMainEditorPanel));
        OnPropertyChanged(nameof(ShowExemplarPropertiesPanel));
        OnPropertyChanged(nameof(ShowTextDetails));
        OnPropertyChanged(nameof(ShowLtextEditor));
        RefreshDisplayedEntries();
    }

    public bool IsSc4EditorMode
    {
        get => _editorMode == EditorMode.Sc4;
        set { if (value) SetEditorMode(EditorMode.Sc4); }
    }

    public bool IsS3DEditorMode
    {
        get => _editorMode == EditorMode.S3D;
        set { if (value) SetEditorMode(EditorMode.S3D); }
    }

    public bool IsLuaEditorMode
    {
        get => _editorMode == EditorMode.Lua;
        set { if (value) SetEditorMode(EditorMode.Lua); }
    }

    public bool IsUiEditorMode
    {
        get => _editorMode == EditorMode.Ui;
        set { if (value) SetEditorMode(EditorMode.Ui); }
    }

    public bool IsT21EditorMode
    {
        get => _editorMode == EditorMode.T21;
        set { if (value) SetEditorMode(EditorMode.T21); }
    }

    /// <summary>
    /// "Radio Station" mode: the entry list shows only the SC4Radio-Station station pack
    /// entries (songs, DJ, jingles, commercials, song list, logo, station name), with the
    /// usual preview panel (PLAY/STOP for songs, image viewer for the logo) and the RADIO
    /// STATION toolbar that groups every station pack command.
    /// </summary>
    public bool IsRadioEditorMode
    {
        get => _editorMode == EditorMode.Radio;
        set { if (value) SetEditorMode(EditorMode.Radio); }
    }

    /// <summary>
    /// "Analysis" mode (same radio group as SC4/LUA Editor etc.): swaps the TGI editor/
    /// preview panel for the Analysis tools panel (Find/Index Analyser, Plugins Analyser,
    /// Exemplar/Cohort Analyser, Property Find/Count, Property Manager - Ilive Reader's
    /// DlgIdxAnalyser/DlgPropFind*/DlgPropCount/FormProperty). No entry-list filtering of
    /// its own (behaves like SC4 Editor for the list itself), it's just a different tools
    /// panel.
    /// </summary>
    public bool IsAnalysisMode
    {
        get => _editorMode == EditorMode.Analysis;
        set { if (value) SetEditorMode(EditorMode.Analysis); }
    }

    /// <summary>True while the ordinary TGI editor/preview panel (Grid.Column="1") should show - hidden for LUA Editor, Analysis and UI Editor modes, which each replace that whole panel with their own.</summary>
    public bool ShowMainEditorPanel => !IsLuaEditorMode && !IsAnalysisMode && !IsUiEditorMode && !IsT21EditorMode;

    private EntryItemViewModel? _selectedEntry;
    public EntryItemViewModel? SelectedEntry
    {
        get => _selectedEntry;
        set
        {
            if (SetField(ref _selectedEntry, value))
            {
                OnSelectedEntryChanged();
            }
        }
    }

    private string _details = "Open a .dat / .sc4lot / .sc4desc / .sc4model file to get started.";
    public string Details
    {
        get => _details;
        private set => SetField(ref _details, value);
    }

    private string _statusMessage = "No file open.";
    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetField(ref _statusMessage, value);
    }

    /// <summary>Adds a problem to the status message, without hiding what it already says.</summary>
    public void ReportProblem(string problem) => StatusMessage = $"{StatusMessage} {problem}".Trim();

    /// <summary>
    /// Lets shell-level batch tools (Clone/TGI Editor/Group Patch/Insert Batch/Insert
    /// Template/Reindex - opened from DbpfWorkspaceView's code-behind, same pattern as
    /// every other dialog in this app) and other windows' own code-behind (e.g.
    /// LtextTranslationDialog's AI Translate button) post a one-line update to this
    /// document's own status bar, since <see cref="StatusMessage"/>'s own setter is
    /// private.
    /// </summary>
    public void SetStatusMessage(string message) => StatusMessage = message;

    private string _windowTitle = "SC4 Modding Suite";
    public string WindowTitle
    {
        get => _windowTitle;
        private set => SetField(ref _windowTitle, value);
    }

    public bool HasOpenFile => _service.HasOpenFile;
    public bool CanSaveInPlace => _service.CanSaveInPlace;

    /// <summary>
    /// The underlying DBPF service for this document. Exposed so multi-file tools that need to
    /// work across several open documents at once - Compare/Merge/Directory sync, all reached
    /// from the MDI shell (<see cref="Views.MainWindow"/>/MainWindowShellViewModel) - can read
    /// this document's entries/path without duplicating DbpfService's own logic.
    /// </summary>
    public DbpfService Service => _service;

    /// <summary>Short label for this document's MDI tab header (just the file name, or "(new file)").</summary>
    public string DocumentTitle => _service.CurrentPath is null ? "(new file)" : Path.GetFileName(_service.CurrentPath);

    /// <summary>
    /// Selects the entry with the given TGI in the main list, if present - used by the
    /// Directory sync dialog's "Select in list" action (Ilive Reader's DlgDirectory::OnMenuSync).
    /// </summary>
    public void SelectEntryByTgi(TGI tgi) =>
        SelectedEntry = Entries.FirstOrDefault(e =>
            e.Entry.TGI.IsExactly(tgi));

    private void OnSelectedEntryChanged()
    {
        RemoveSelectedCommand.RaiseCanExecuteChanged();
        ApplyTgiCommand.RaiseCanExecuteChanged();
        RandomizeBothCommand.RaiseCanExecuteChanged();
        LuaSaveCommand.RaiseCanExecuteChanged();
        SaveT21Command.RaiseCanExecuteChanged();
        ChangeT21IidCommand.RaiseCanExecuteChanged();

        ClearPropertiesAndImages();
        ClearS3DPreview();
        ClearAudioPreview();
        ClearSimplePreview();

        if (SelectedEntry is null)
        {
            Details = "Select an entry from the list to see its details.";
            LoadLtextEditorForSelectedEntry();
            return;
        }

        NewTypeText = SelectedEntry.TypeHex;
        NewGroupText = SelectedEntry.GroupHex;
        NewInstanceText = SelectedEntry.InstanceHex;
        RandomizeGroup = false;
        RandomizeInstance = false;

        try
        {
            Details = EntryDescriber.Describe(SelectedEntry.Entry, PropertyRegistry);
        }
        catch (Exception ex)
        {
            Details = $"(Error reading details: {ex.Message})";
        }

        LoadPropertiesForSelectedEntry();
        LoadImagePreview();
        LoadS3DPreview();
        LoadWavPreview();
        LoadRadioPackPreview();
        LoadSimplePreview();
        LoadLuaEditorForSelectedEntry();
        LoadUiEditorForSelectedEntry();
        LoadT21EditorForSelectedEntry();
        LoadLtextEditorForSelectedEntry();
    }

    private void ClearPropertiesAndImages()
    {
        Properties.Clear();
        SelectedProperty = null;
        OnPropertyChanged(nameof(SelectedExemplar));
        OnPropertyChanged(nameof(IsExemplarSelected));
        OnPropertyChanged(nameof(ShowExemplarPropertiesPanel));

        PreviewImages.Clear();
        SelectedPreviewImage = null;
        ZoomFactor = 1.0;
        OnPropertyChanged(nameof(HasImagePreview));
        OnPropertyChanged(nameof(ShowTextDetails));
    }

    private void ClearS3DPreview()
    {
        StopS3DAnimation();
        SelectedS3DModel = null;
        S3DInfo = string.Empty;
        DisposeS3DTexture();
        IsS3DWireframe = true;
        IsS3DSolid = false;
        RefreshS3DGroupToggles();
        S3DEditGroupIndex = 0;
        RefreshS3DEditRows();
        OnPropertyChanged(nameof(HasS3DPreview));
        OnPropertyChanged(nameof(ShowTextDetails));
    }

    private void ClearAudioPreview()
    {
        StopAudio();
        _currentWavBytes = null;
        _currentMp3Bytes = null;
        OnPropertyChanged(nameof(HasWavPreview));
        OnPropertyChanged(nameof(HasAudioPlayback));
        OnPropertyChanged(nameof(ShowTextDetails));
        PlayWavCommand.RaiseCanExecuteChanged();
        StopWavCommand.RaiseCanExecuteChanged();
    }

    private void ClearSimplePreview()
    {
        SimplePreviewLabel = string.Empty;
        IsSimplePreviewEditable = false;
        IsTrkEntry = false;
        _trkData = null;
        TrkFieldRows.Clear();
        ResetStructuredFormat();
        SimplePreviewContent = string.Empty;
        SaveSimplePreviewTextCommand.RaiseCanExecuteChanged();
        SaveTrkCommand.RaiseCanExecuteChanged();
        OnPropertyChanged(nameof(HasSimplePreview));
        OnPropertyChanged(nameof(ShowTextDetails));
    }
}
