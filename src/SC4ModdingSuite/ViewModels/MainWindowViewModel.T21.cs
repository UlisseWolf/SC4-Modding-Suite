using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using csDBPF;
using SC4ModdingSuite.Models;

namespace SC4ModdingSuite.ViewModels;

/// <summary>
/// T21 Editor: only active/shown while <see cref="IsT21EditorMode"/> is selected (see
/// <c>DbpfWorkspaceView.axaml</c>'s "T21 Editor" radio button and the panel bound to
/// <c>IsT21EditorMode</c>). Edits a T21 Exemplar (Type 0x6534284A, Group
/// <see cref="T21Constants.T21GroupId"/> - "Network Lots"/"Base Texture" Prop&amp;Flora placement
/// exemplars) with a dedicated form instead of the raw Properties list, matching Jondor's
/// own standalone "T21 Editor" tool (see the bundled "jondor-t21-editor-main" source, in
/// particular <c>T21EditWindow.java</c> - every field and the on-disk property layout
/// below is ported from that class, re-implemented against this app's own Avalonia UI,
/// csDBPF property model and <see cref="ExemplarBinaryParser"/> instead of Jondor's
/// Swing/jDBPF stack).
///
/// Buffered like the LUA/S3D/UI editors elsewhere in this app: editing the fields below
/// only changes this in-memory buffer; nothing is written back to the entry until
/// <see cref="SaveT21Command"/> runs (Jondor's own SAVE/SAVE+CLOSE buttons).
/// </summary>
public sealed partial class MainWindowViewModel
{
    // ---------------------------------------------------------------
    // Header fields (Jondor's nameText/iidText/cancelCheck/tileText/minSlopeText/
    // maxSlopeText/patternSize3-4/patternButton[]/zonesCheck[]/wealthNone-High/
    // flipsCombo/rotsNorth-West)
    // ---------------------------------------------------------------

    private string _t21Name = "Untitled";
    public string T21Name
    {
        get => _t21Name;
        set => SetField(ref _t21Name, value);
    }

    private string _t21IidHex = "0x00000000";
    public string T21IidHex
    {
        get => _t21IidHex;
        set => SetField(ref _t21IidHex, value);
    }

    /// <summary>Jondor's "cancelCheck" - when set, the lot configuration (tile/slope/pattern/zones/wealth/flips/rotations/objects) is removed. Properties the form doesn't know stay.</summary>
    private bool _t21NoLotConfig;
    public bool T21NoLotConfig
    {
        get => _t21NoLotConfig;
        set => SetField(ref _t21NoLotConfig, value);
    }

    private string _t21TileIidHex = "0x00000000";
    public string T21TileIidHex
    {
        get => _t21TileIidHex;
        set => SetField(ref _t21TileIidHex, value);
    }

    private string _t21MinSlopeText = "0";
    public string T21MinSlopeText
    {
        get => _t21MinSlopeText;
        set => SetField(ref _t21MinSlopeText, value);
    }

    private string _t21MaxSlopeText = "64";
    public string T21MaxSlopeText
    {
        get => _t21MaxSlopeText;
        set => SetField(ref _t21MaxSlopeText, value);
    }

    private bool _t21PatternSizeIs3;
    /// <summary>
    /// Backed by a single field, exposed as two independent-but-linked bool properties
    /// (this one and <see cref="T21PatternSizeIs4"/>) instead of one property plus a
    /// <c>!Binding</c> negation on the second RadioButton - the negated-binding version
    /// didn't reliably flip both ways in the running app (switching to "4" from "3"
    /// wouldn't stick), so this uses the same "each option is its own real property"
    /// shape already proven throughout this app (see the six IsXxxEditorMode properties).
    /// </summary>
    public bool T21PatternSizeIs3
    {
        get => _t21PatternSizeIs3;
        set
        {
            if (SetField(ref _t21PatternSizeIs3, value))
            {
                OnPropertyChanged(nameof(T21PatternSizeIs4));
                RefreshT21PatternHex();
            }
        }
    }

    public bool T21PatternSizeIs4
    {
        get => !_t21PatternSizeIs3;
        set
        {
            if (value)
            {
                T21PatternSizeIs3 = false;
            }
        }
    }

    /// <summary>16 toggles (4 groups of 4 bits - Jondor's <c>patternButton[0..15]</c>). No label text (matches Jondor's plain checkbox grid) - laid out as an explicit 4x4 grid in XAML, not this collection's order.</summary>
    public ObservableCollection<T21ToggleViewModel> T21PatternToggles { get; } =
        new(Enumerable.Range(0, 16).Select(i => new T21ToggleViewModel(i, string.Empty)));

    private string _t21PatternHexText = "Hex:";
    /// <summary>"Hex: 0x_, 0x_, 0x_, 0x_" (4 groups) or "Hex: 0x_, 0x_, 0x_" (3 groups, each masked to 3 bits) depending on <see cref="T21PatternSizeIs3"/> - Jondor's own <c>patternHexLabel</c>.</summary>
    public string T21PatternHexText
    {
        get => _t21PatternHexText;
        private set => SetField(ref _t21PatternHexText, value);
    }

    private void RefreshT21PatternHex()
    {
        var groups = new long[4];
        foreach (var toggle in T21PatternToggles.Where(t => t.IsSelected))
        {
            groups[toggle.Code / 4] |= 1L << (toggle.Code % 4);
        }

        T21PatternHexText = T21PatternSizeIs3
            ? "Hex: " + string.Join(", ", groups.Take(3).Select(g => $"0x{g & 0x7:X1}"))
            : "Hex: " + string.Join(", ", groups.Select(g => $"0x{g:X1}"));
    }

    public ObservableCollection<T21ToggleViewModel> T21ZoneToggles { get; } =
        new(T21Constants.ZoneNames.Select((name, i) => new T21ToggleViewModel(i, name)));

    public ObservableCollection<T21ToggleViewModel> T21WealthToggles { get; } =
        new(T21Constants.WealthNames.Select((name, i) => new T21ToggleViewModel(i, name)));

    /// <summary>Bit order matches <see cref="T21Constants.Rots"/>'s encoding directly: North=bit0, East=bit1, South=bit2, West=bit3.</summary>
    public ObservableCollection<T21ToggleViewModel> T21RotationToggles { get; } =
        new(new[] { "North", "East", "South", "West" }.Select((name, i) => new T21ToggleViewModel(i, name)));

    public IReadOnlyList<string> T21FlipOptions => T21Constants.FlipOptions;

    /// <summary>Instance-bindable copies of the static option lists in <see cref="T21Constants"/> - a plain <c>{Binding}</c> path can't reach a static member, so the detail panel's Type/LOD/Rotation combo boxes bind to these instead.</summary>
    public IReadOnlyList<string> T21ObjectTypeOptions => T21Constants.ObjectTypeOptions;
    public IReadOnlyList<string> T21LodOptions => T21Constants.LodOptions;
    public IReadOnlyList<string> T21RotationOptions => T21Constants.RotationOptions;

    private string _t21FlipsSelected = T21Constants.FlipOptions[0];
    public string T21FlipsSelected
    {
        get => _t21FlipsSelected;
        set => SetField(ref _t21FlipsSelected, value ?? T21Constants.FlipOptions[0]);
    }

    // ---------------------------------------------------------------
    // Lot objects (Jondor's propFloraList / propTable + the position/rotation/bounds
    // detail fields bound to the selected row)
    // ---------------------------------------------------------------

    public ObservableCollection<T21ObjectRowViewModel> T21Objects { get; } = new();

    private T21ObjectRowViewModel? _selectedT21Object;
    public T21ObjectRowViewModel? SelectedT21Object
    {
        get => _selectedT21Object;
        set
        {
            if (SetField(ref _selectedT21Object, value))
            {
                RemoveT21ObjectCommand.RaiseCanExecuteChanged();
                MoveT21ObjectUpCommand.RaiseCanExecuteChanged();
                MoveT21ObjectDownCommand.RaiseCanExecuteChanged();
                DuplicateT21ObjectCommand.RaiseCanExecuteChanged();
            }
        }
    }

    private string _t21Status = string.Empty;
    /// <summary>Short inline status for the T21 panel (validation errors, save confirmation) - kept separate from the shared <see cref="StatusMessage"/> bar so it can sit right next to the SAVE button.</summary>
    public string T21Status
    {
        get => _t21Status;
        private set => SetField(ref _t21Status, value);
    }

    public RelayCommand AddT21ObjectCommand { get; private set; } = null!;
    public RelayCommand RemoveT21ObjectCommand { get; private set; } = null!;
    public RelayCommand DuplicateT21ObjectCommand { get; private set; } = null!;
    public RelayCommand MoveT21ObjectUpCommand { get; private set; } = null!;
    public RelayCommand MoveT21ObjectDownCommand { get; private set; } = null!;
    public RelayCommand SaveT21Command { get; private set; } = null!;
    public RelayCommand ChangeT21IidCommand { get; private set; } = null!;

    /// <summary>
    /// Wires up the T21 commands. Called once from the main constructor (see
    /// <c>MainWindowViewModel(...)</c>).
    /// </summary>
    private void InitializeT21Commands()
    {
        foreach (var toggle in T21PatternToggles)
        {
            toggle.PropertyChanged += (_, _) => RefreshT21PatternHex();
        }

        AddT21ObjectCommand = new RelayCommand(_ => AddT21Object());
        RemoveT21ObjectCommand = new RelayCommand(_ => RemoveT21Object(), _ => SelectedT21Object is not null);
        DuplicateT21ObjectCommand = new RelayCommand(_ => DuplicateT21Object(), _ => SelectedT21Object is not null);
        MoveT21ObjectUpCommand = new RelayCommand(_ => MoveT21Object(-1), _ => SelectedT21Object is not null && T21Objects.IndexOf(SelectedT21Object) > 0);
        MoveT21ObjectDownCommand = new RelayCommand(_ => MoveT21Object(1), _ => SelectedT21Object is not null && T21Objects.IndexOf(SelectedT21Object) < T21Objects.Count - 1);
        SaveT21Command = new RelayCommand(_ => SaveT21(), _ => SelectedExemplar is not null);
        ChangeT21IidCommand = new RelayCommand(_ => ApplyT21IidOnly(), _ => SelectedExemplar is not null);

        RefreshT21PatternHex();
    }

    private void AddT21Object()
    {
        var row = new T21ObjectRowViewModel();
        T21Objects.Add(row);
        SelectedT21Object = row;
    }

    private void RemoveT21Object()
    {
        if (SelectedT21Object is null)
        {
            return;
        }

        var index = T21Objects.IndexOf(SelectedT21Object);
        T21Objects.Remove(SelectedT21Object);
        SelectedT21Object = T21Objects.Count == 0 ? null : T21Objects[Math.Min(index, T21Objects.Count - 1)];
    }

    private void DuplicateT21Object()
    {
        if (SelectedT21Object is not { } source)
        {
            return;
        }

        var copy = source.Copy();
        var index = T21Objects.IndexOf(source);
        T21Objects.Insert(index + 1, copy);
        SelectedT21Object = copy;
    }

    private void MoveT21Object(int delta)
    {
        if (SelectedT21Object is not { } row)
        {
            return;
        }

        var index = T21Objects.IndexOf(row);
        var newIndex = index + delta;
        if (newIndex < 0 || newIndex >= T21Objects.Count)
        {
            return;
        }

        T21Objects.Move(index, newIndex);
        MoveT21ObjectUpCommand.RaiseCanExecuteChanged();
        MoveT21ObjectDownCommand.RaiseCanExecuteChanged();
    }

    /// <summary>
    /// Populates every T21 field from the selected entry, independently of whether "T21
    /// Editor" mode is currently active - cheap, and keeps the panel correct the instant
    /// the person switches into T21 mode without needing to re-select the entry. Reads via
    /// <see cref="ExemplarBinaryParser"/> (not csDBPF's own <c>ListOfProperties</c> decode),
    /// same as <see cref="LoadPropertiesForSelectedEntry"/>, since T21 exemplars are the
    /// same array-property-heavy kind of Exemplar where csDBPF's own decode desyncs (see
    /// that method's remarks).
    /// </summary>
    private void LoadT21EditorForSelectedEntry()
    {
        LoadT21Form();
        _t21LoadedText = T21FormText();
    }

    private void LoadT21Form()
    {
        ResetT21Form();
        _t21Source = null;
        _t21Loaded = Array.Empty<DBPFProperty>();
        if (SelectedEntry?.Entry is not DBPFEntryEXMP exemplar)
        {
            return;
        }

        // The exemplar's own TGI Instance ID is always the source of truth for the IID
        // field, regardless of what the (redundant, Jondor also writes it) ExemplarID
        // property says.
        T21IidHex = $"0x{exemplar.TGI.InstanceID:X8}";

        ParsedExemplar parsed;
        try
        {
            parsed = ExemplarBinaryParser.Parse(RawEntryBytes.GetDecompressed(exemplar));
        }
        catch (Exception ex)
        {
            T21Status = $"Could not read this entry's bytes: {ex.Message}";
            return;
        }

        if (!parsed.IsWellFormed)
        {
            // SAVE refuses too: writing the form would lose what can't be read.
            T21Status = $"This exemplar can't be read whole, so it can't be edited here: {parsed.Error}";
            return;
        }

        if (T21Numbers(parsed, T21Constants.ExemplarTypeProp).FirstOrDefault() != T21Constants.T21ExemplarType)
        {
            // E.g. a blank/template entry just inserted into this group by mistake.
            T21Status = "This entry's ExemplarType isn't 0x21 (T21) - showing a blank form; SAVE will turn it into a proper T21.";
            return;
        }

        _t21Source = parsed;
        LoadT21Fields(parsed);
        LoadT21Toggles(parsed);
        LoadT21Objects(parsed);
        _t21Loaded = BuildT21Properties(exemplar.TGI.InstanceID);

        var unknown = UnknownT21Objects().Count();
        T21Status = $"Loaded {T21Objects.Count} lot object(s)."
            + (unknown > 0 ? $" {unknown} more can't be shown here; SAVE keeps them." : string.Empty)
            + MissingT21FieldsNote(parsed);
    }

    /// <summary>
    /// The form has to show some value for these fields even when the T21 has none. SAVE adds
    /// one only if it is changed, so the person is told which values are not really there.
    /// </summary>
    private string MissingT21FieldsNote(ParsedExemplar parsed)
    {
        if (T21NoLotConfig)
        {
            return string.Empty;
        }

        var missing = new[]
        {
            (T21Constants.TileIid, "tile IID"), (T21Constants.MinSlope, "min slope"), (T21Constants.MaxSlope, "max slope"),
            (T21Constants.PatternSize, "pattern size"), (T21Constants.Flips, "flips"),
        }.Where(field => parsed.Properties.All(p => p.Id != field.Item1)).Select(field => field.Item2).ToList();
        return missing.Count == 0
            ? string.Empty
            : $" Not in this T21, shown with a default that is only saved if you change it: {string.Join(", ", missing)}.";
    }

    /// <summary>The T21 as it was when the form was filled in; null if the form started blank.</summary>
    private ParsedExemplar? _t21Source;

    /// <summary>What the form gave right after loading (see <see cref="T21PropertyMerge"/>).</summary>
    private IReadOnlyList<DBPFProperty> _t21Loaded = Array.Empty<DBPFProperty>();

    /// <summary>The values the loaded T21 has for a property; empty for a new T21.</summary>
    private long[] LoadedT21Numbers(uint id) => _t21Source is null ? Array.Empty<long>() : T21Numbers(_t21Source, id);

    private void ResetT21Form()
    {
        T21Objects.Clear();
        SelectedT21Object = null;
        T21Status = string.Empty;
        ResetT21TogglesTo(false);

        T21Name = "Untitled";
        T21IidHex = "0x00000000";
        T21NoLotConfig = false;
        T21TileIidHex = "0x00000000";
        T21MinSlopeText = "0";
        T21MaxSlopeText = "64";
        T21PatternSizeIs3 = false;
        T21FlipsSelected = T21Constants.FlipOptions[0];
    }

    /// <summary>A property's values as whole numbers; empty if the exemplar doesn't have it, or has a text or decimals there.</summary>
    private static long[] T21Numbers(ParsedExemplar parsed, uint id) =>
        parsed.Properties.FirstOrDefault(p => p.Id == id) is { } property && !property.Values.Any(v => v is string or float)
            ? property.Values.Select(Convert.ToInt64).ToArray()
            : Array.Empty<long>();

    private static object? T21FirstValue(ParsedExemplar parsed, uint id) =>
        parsed.Properties.FirstOrDefault(p => p.Id == id)?.Values.FirstOrDefault();

    private void LoadT21Fields(ParsedExemplar parsed)
    {
        T21Name = T21FirstValue(parsed, T21Constants.ExemplarName) as string ?? "Untitled";
        T21NoLotConfig = !parsed.Properties.Any(p => T21Constants.IsLotConfig(p.Id));
        T21TileIidHex = $"0x{(uint)T21Numbers(parsed, T21Constants.TileIid).FirstOrDefault():X8}";
        T21MinSlopeText = SlopeText(T21Constants.MinSlope, "0");
        T21MaxSlopeText = SlopeText(T21Constants.MaxSlope, "64");
        T21PatternSizeIs3 = T21Numbers(parsed, T21Constants.PatternSize).FirstOrDefault() == 3;

        var flips = T21Numbers(parsed, T21Constants.Flips).FirstOrDefault();
        T21FlipsSelected = T21Constants.FlipOptions[flips >= 0 && flips < T21Constants.FlipOptions.Count ? (int)flips : 0];

        string SlopeText(uint id, string missing) =>
            T21FirstValue(parsed, id) is float slope ? slope.ToString(CultureInfo.InvariantCulture) : missing;
    }

    private void LoadT21Toggles(ParsedExemplar parsed)
    {
        var pattern = T21Numbers(parsed, T21Constants.Pattern);
        if (pattern.Length >= 4)
        {
            foreach (var toggle in T21PatternToggles)
            {
                toggle.IsSelected = ((pattern[toggle.Code / 4] >> (toggle.Code % 4)) & 1) != 0;
            }
        }

        SelectT21Codes(T21ZoneToggles, T21Numbers(parsed, T21Constants.Zones));
        SelectT21Codes(T21WealthToggles, T21Numbers(parsed, T21Constants.Wealths));

        var rotations = T21Numbers(parsed, T21Constants.Rots).FirstOrDefault();
        foreach (var toggle in T21RotationToggles)
        {
            toggle.IsSelected = ((rotations >> toggle.Code) & 1) != 0;
        }
    }

    private static void SelectT21Codes(IReadOnlyList<T21ToggleViewModel> toggles, long[] codes)
    {
        foreach (var code in codes.Where(c => c >= 0 && c < toggles.Count))
        {
            toggles[(int)code].IsSelected = true;
        }
    }

    private void LoadT21Objects(ParsedExemplar parsed)
    {
        foreach (var property in T21ObjectProperties(parsed).Where(IsKnownT21Object))
        {
            T21Objects.Add(T21ObjectRowViewModel.FromRawValues(property.Values.Select(Convert.ToInt64).ToArray()));
        }
    }

    private static IEnumerable<ParsedExemplarProperty> T21ObjectProperties(ParsedExemplar parsed) =>
        parsed.Properties.Where(p => T21Constants.IsObjectId(p.Id)).OrderBy(p => p.Id);

    /// <summary>A Prop or a Flora with all its fields: the only objects the form can show (Jondor's typeEnum).</summary>
    private static bool IsKnownT21Object(ParsedExemplarProperty property) =>
        property.DataType == DBPFProperty.PropertyDataType.UINT32
        && property.Values.Length >= 12
        && Convert.ToInt64(property.Values[0]) is 0x1L or 0x4L;

    /// <summary>The loaded objects that the form can't show, and SAVE keeps as they are.</summary>
    private IEnumerable<ParsedExemplarProperty> UnknownT21Objects() =>
        _t21Source is null ? Array.Empty<ParsedExemplarProperty>() : T21ObjectProperties(_t21Source).Where(p => !IsKnownT21Object(p));

    private void ResetT21TogglesTo(bool value)
    {
        foreach (var toggle in T21PatternToggles) toggle.IsSelected = value;
        foreach (var toggle in T21ZoneToggles) toggle.IsSelected = value;
        foreach (var toggle in T21WealthToggles) toggle.IsSelected = value;
        foreach (var toggle in T21RotationToggles) toggle.IsSelected = value;
    }

    /// <summary>Applies just an IID change (Group is always kept at <see cref="T21Constants.T21GroupId"/>), without touching any property - for when the person only wants to re-key the entry, mirroring Jondor's own free-standing IID field/editor.</summary>
    private void ApplyT21IidOnly()
    {
        if (SelectedEntry is null || SelectedExemplar is null)
        {
            return;
        }

        uint newInstance;
        try
        {
            newInstance = EntryClipboard.ParseHex(T21IidHex);
        }
        catch (Exception ex)
        {
            T21Status = $"Invalid IID: {ex.Message}";
            return;
        }

        ApplyT21NewTgiIfNeeded(newInstance);
    }

    private void ApplyT21NewTgiIfNeeded(uint newInstance)
    {
        if (SelectedEntry is null)
        {
            return;
        }

        var current = SelectedEntry.Entry.TGI;
        if (current.InstanceID == newInstance && current.GroupID == T21Constants.T21GroupId)
        {
            return;
        }

        var oldVm = SelectedEntry;
        var index = Entries.IndexOf(oldVm);

        var newEntry = _service.ChangeEntryTgi(
            oldVm.Entry,
            current.TypeID,
            T21Constants.T21GroupId,
            newInstance,
            randomizeGroup: false,
            randomizeInstance: false);

        var newVm = new EntryItemViewModel(newEntry);
        if (index >= 0)
        {
            Entries[index] = newVm;
        }
        else
        {
            Entries.Add(newVm);
        }

        RefreshDisplayedEntries();
        SelectedEntry = newVm;
    }

    /// <summary>
    /// Applies what was changed in the form to the selected exemplar, and keeps everything
    /// else (see <see cref="T21PropertyMerge"/>). Then, if the IID field changed, re-keys the
    /// entry's TGI last, the order Jondor's own <c>saveData</c>/<c>triggerSave</c> follow.
    /// </summary>
    private void SaveT21()
    {
        if (SelectedEntry is null || SelectedExemplar is not { } exemplar)
        {
            return;
        }

        uint newInstance;
        try
        {
            newInstance = EntryClipboard.ParseHex(T21IidHex);
            var edited = BuildT21Properties(newInstance);

            var current = ExemplarBinaryParser.Parse(RawEntryBytes.GetDecompressed(exemplar));
            if (!current.IsWellFormed)
            {
                T21Status = $"Could not save: this entry has data that can't be read and would be lost ({current.Error})";
                return;
            }

            var isFormOutdated = _t21Source is null
                ? T21Numbers(current, T21Constants.ExemplarTypeProp).FirstOrDefault() == T21Constants.T21ExemplarType
                : !HasSameT21Objects(_t21Source, current);
            if (isFormOutdated)
            {
                T21Status = "Could not save: this T21 was changed in the Properties panel while the form had changes too. Select the entry again to load it.";
                return;
            }

            if (T21PropertyMerge.Apply(current.Properties, _t21Loaded, edited) is { } properties)
            {
                _service.ReplaceAllProperties(exemplar, properties);
            }
        }
        catch (Exception ex)
        {
            T21Status = $"Could not save: {ex.Message} (check IID / Tile IID / slopes / lot objects).";
            return;
        }

        ApplyT21NewTgiIfNeeded(newInstance);
        RefreshPropertiesAfterEdit();
        ReloadT21Form();

        T21Status = $"Saved ({T21Objects.Count} lot object(s)). Remember to save the file.";
        StatusMessage = $"T21 '{T21Name}' saved (remember to save the file).";
    }

    private static bool HasSameT21Objects(ParsedExemplar a, ParsedExemplar b) =>
        T21PropertyMerge.AreSame(
            T21ObjectProperties(a).Select(ExemplarBinaryParser.ToDbpfProperty).ToList(),
            T21ObjectProperties(b).Select(ExemplarBinaryParser.ToDbpfProperty).ToList());

    /// <summary>
    /// After an edit in the Properties panel: shows it in the form too, unless the form has
    /// changes of its own that this would throw away.
    /// </summary>
    private void ReloadT21FormIfUnchanged()
    {
        if (SelectedEntry is not null && T21FormText() == _t21LoadedText)
        {
            ReloadT21Form();
        }
    }

    /// <summary>Everything the form shows, as it was right after loading.</summary>
    private string _t21LoadedText = string.Empty;

    /// <summary>
    /// Everything the form shows, as one text: what is typed counts as a change even if it
    /// isn't valid, or if SAVE would not write it.
    /// </summary>
    private string T21FormText()
    {
        var toggles = T21PatternToggles.Concat(T21ZoneToggles).Concat(T21WealthToggles).Concat(T21RotationToggles)
            .Select(t => t.IsSelected ? "1" : "0");
        return string.Join("\n", new[]
            {
                T21Name, T21IidHex, T21NoLotConfig.ToString(), T21TileIidHex, T21MinSlopeText, T21MaxSlopeText,
                T21PatternSizeIs3.ToString(), T21FlipsSelected, string.Concat(toggles),
            }
            .Concat(T21Objects.Select(o => o.FieldsText())));
    }

    /// <summary>The next SAVE must compare the form with what was just written, not with what was there before.</summary>
    private void ReloadT21Form()
    {
        var selected = SelectedT21Object is { } row ? T21Objects.IndexOf(row) : -1;
        LoadT21EditorForSelectedEntry();
        SelectedT21Object = selected >= 0 && selected < T21Objects.Count ? T21Objects[selected] : null;
    }

    /// <summary>The properties that say what the form shows.</summary>
    private List<DBPFProperty> BuildT21Properties(uint instance)
    {
        var properties = new List<DBPFProperty>
        {
            NewLong(T21Constants.ExemplarTypeProp, DBPFProperty.PropertyDataType.UINT32, T21Constants.T21ExemplarType),
            new DBPFPropertyString(T21Name, DBPF.Encoding.Binary) { ID = T21Constants.ExemplarName },
            NewLong(T21Constants.ExemplarId, DBPFProperty.PropertyDataType.UINT32, instance),
            NewLong(T21Constants.Version, DBPFProperty.PropertyDataType.UINT8, 2L),
        };

        if (!T21NoLotConfig)
        {
            AddT21LotConfig(properties);
            AddT21Objects(properties);
        }

        return properties;
    }

    /// <summary>Every property that "no lot config" leaves out, except the objects.</summary>
    private void AddT21LotConfig(List<DBPFProperty> properties)
    {
        properties.Add(NewLong(T21Constants.TileIid, DBPFProperty.PropertyDataType.UINT32, EntryClipboard.ParseHex(T21TileIidHex)));
        properties.Add(NewSlope(T21Constants.MinSlope, T21MinSlopeText));
        properties.Add(NewSlope(T21Constants.MaxSlope, T21MaxSlopeText));
        properties.Add(NewLong(T21Constants.PatternSize, DBPFProperty.PropertyDataType.UINT8, T21PatternSizeIs3 ? 3L : 4L));

        var pattern = LoadedT21Numbers(T21Constants.Pattern) is { Length: >= 4 } loaded ? loaded : new long[4];
        foreach (var toggle in T21PatternToggles)
        {
            pattern[toggle.Code / 4] = WithBit(pattern[toggle.Code / 4], toggle.Code % 4, toggle.IsSelected);
        }

        properties.Add(NewLong(T21Constants.Pattern, DBPFProperty.PropertyDataType.UINT8, pattern));

        AddT21Codes(properties, T21Constants.Zones, T21ZoneToggles);
        AddT21Codes(properties, T21Constants.Wealths, T21WealthToggles);

        var flipsIndex = Math.Max(0, T21Constants.FlipOptions.ToList().IndexOf(T21FlipsSelected));
        properties.Add(NewLong(T21Constants.Flips, DBPFProperty.PropertyDataType.UINT8, flipsIndex));

        var rotations = LoadedT21Numbers(T21Constants.Rots).FirstOrDefault();
        foreach (var toggle in T21RotationToggles)
        {
            rotations = WithBit(rotations, toggle.Code, toggle.IsSelected);
        }

        properties.Add(NewLong(T21Constants.Rots, DBPFProperty.PropertyDataType.UINT8, rotations));
    }

    /// <summary>
    /// The lot objects. They keep their IDs while their number is the same. Otherwise all of
    /// them, those that can't be shown included, are numbered again without gaps, as Jondor's
    /// editor does: whether the game reads past a missing ID is not known.
    /// </summary>
    private void AddT21Objects(List<DBPFProperty> properties)
    {
        var loadedIds = _t21Source is null
            ? new List<uint>()
            : T21ObjectProperties(_t21Source).Where(IsKnownT21Object).Select(p => p.Id).ToList();
        var keepIds = T21Objects.Count == loadedIds.Count;
        var nextId = T21Constants.ObjectsBase;

        for (var i = 0; i < T21Objects.Count; i++)
        {
            var id = keepIds ? loadedIds[i] : nextId++;
            properties.Add(NewLong(id, DBPFProperty.PropertyDataType.UINT32, T21Objects[i].ToRawValues()));
        }

        foreach (var unknown in UnknownT21Objects())
        {
            var property = ExemplarBinaryParser.ToDbpfProperty(unknown);
            property.ID = keepIds ? unknown.Id : nextId++;
            properties.Add(property);
        }
    }

    /// <summary>
    /// The selected codes, and those of the loaded T21 that have no toggle. The property can't
    /// be empty: with none selected it is the first code, or stays as it is if the loaded T21
    /// has none either.
    /// </summary>
    private void AddT21Codes(List<DBPFProperty> properties, uint propertyId, IReadOnlyList<T21ToggleViewModel> toggles)
    {
        var codes = toggles.Where(t => t.IsSelected).Select(t => (long)t.Code)
            .Concat(LoadedT21Numbers(propertyId).Where(code => code < 0 || code >= toggles.Count))
            .ToArray();
        if (codes.Length == 0)
        {
            if (_t21Source is not null && LoadedT21Numbers(propertyId).Length == 0)
            {
                return;
            }

            codes = new[] { (long)toggles[0].Code };
        }

        properties.Add(NewLong(propertyId, DBPFProperty.PropertyDataType.UINT8, codes));
    }

    private static long WithBit(long value, int bit, bool isSet) => isSet ? value | (1L << bit) : value & ~(1L << bit);

    private static DBPFPropertyFloat NewSlope(uint id, string text) =>
        new(new[] { float.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture) }, DBPF.Encoding.Binary) { ID = id };

    private static DBPFPropertyLong NewLong(uint id, DBPFProperty.PropertyDataType type, long value) =>
        new(type, new[] { value }, DBPF.Encoding.Binary) { ID = id };

    private static DBPFPropertyLong NewLong(uint id, DBPFProperty.PropertyDataType type, long[] values) =>
        new(type, values, DBPF.Encoding.Binary) { ID = id };
}
