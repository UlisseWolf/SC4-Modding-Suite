using System;
using System.Text;
using csDBPF;
using SC4ModdingSuite.Models;

namespace SC4ModdingSuite.ViewModels;

/// <summary>
/// Text or hex preview for the entries that have no editor of their own.
/// </summary>
public sealed partial class MainWindowViewModel
{
    private void InitializeSimplePreviewCommands()
    {
        SaveSimplePreviewTextCommand = new RelayCommand(_ => SaveSimplePreviewText(), _ => IsSimplePreviewEditable);
    }

    /// <summary>True when none of the special preview panels (image/S3D/WAV/simple text-or-hex) apply, so the plain text Details box should show instead.</summary>
    public bool ShowTextDetails => !HasImagePreview && !HasS3DPreview && !HasWavPreview && !HasSimplePreview && !ShowExemplarPropertiesPanel;

    // ---------------------------------------------------------------
    // Simple read-only preview: LTEXT/UI/etc. text, or a hex dump for
    // Directory/Unknown entries. Editable (IsSimplePreviewEditable + SAVE TEXT) only for
    // the generic "recognized-as-text-but-no-structured-decoder" fallback case - matching
    // Ilive Reader's own default CFormRichEdit view (FrameTabBase.cpp's switch statement:
    // RUL/SC4Path/KEYCFG/TLO and anything else with no dedicated Form* all fall through to
    // that same plain, editable text view). LTEXT/UI already have their own dedicated
    // editors elsewhere (the LTEXT panel, the UI Editor) and stay read-only here; DIR is
    // purely informational (rebuilt on save, editing it by hand would be meaningless); a
    // hex dump means the bytes aren't text at all, so editing them as text would corrupt
    // them; XA is a compressed codec this app can't re-encode.
    // ---------------------------------------------------------------

    private string _simplePreviewLabel = string.Empty;
    public string SimplePreviewLabel
    {
        get => _simplePreviewLabel;
        private set => SetField(ref _simplePreviewLabel, value);
    }

    private string _simplePreviewContent = string.Empty;
    public string SimplePreviewContent
    {
        get => _simplePreviewContent;
        set => SetField(ref _simplePreviewContent, value);
    }

    public bool HasSimplePreview => SimplePreviewLabel.Length > 0;

    private bool _isSimplePreviewEditable;
    public bool IsSimplePreviewEditable
    {
        get => _isSimplePreviewEditable;
        private set => SetField(ref _isSimplePreviewEditable, value);
    }

    public RelayCommand SaveSimplePreviewTextCommand { get; private set; } = null!;

    /// <summary>
    /// "SAVE TEXT" - writes the (possibly hand-edited) generic text fallback preview back
    /// into the selected entry's raw bytes, exactly like <see cref="SaveLuaScriptToSelectedEntry"/>
    /// does for the LUA Editor. Only ever enabled while <see cref="IsSimplePreviewEditable"/>
    /// is true. Like every other entry edit in this app, this only updates the in-memory
    /// package - the main toolbar's Save/Save As is still what writes it to disk.
    /// </summary>
    private void SaveSimplePreviewText()
    {
        if (SelectedEntry is null || !IsSimplePreviewEditable)
        {
            return;
        }

        try
        {
            var bytes = Encoding.UTF8.GetBytes(SimplePreviewContent);
            var newVm = ReplaceSelectedEntryBytes(bytes);
            StatusMessage = $"Saved text into {newVm.TypeHex}/{newVm.GroupHex}/{newVm.InstanceHex} (remember to save the package too).";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error saving text: {ex.Message}";
        }
    }

    /// <summary>
    /// Populates a clean, dedicated **read-only** preview for entry types that don't get
    /// their own richer panel elsewhere: the plain text of LTEXT/UI entries, or a hex+ASCII
    /// dump for the package's internal Directory subfile and any other entry csDBPF has no
    /// structured decoder for (<c>DBPFEntryUnknown</c>). Display only, by design - unlike
    /// TGI or Exemplar properties elsewhere in the app, nothing here is editable.
    /// </summary>
    private void LoadSimplePreview()
    {
        if (SelectedEntry is null)
        {
            return;
        }

        try
        {
            ShowSimplePreview(SelectedEntry.Entry);
        }
        catch (Exception ex)
        {
            SimplePreviewLabel = "PREVIEW ERROR";
            SimplePreviewContent = $"(Error reading preview: {ex.Message})";
            IsSimplePreviewEditable = false;
            IsTrkEntry = false;
            ResetStructuredFormat();
        }

        SaveSimplePreviewTextCommand.RaiseCanExecuteChanged();
        SaveTrkCommand.RaiseCanExecuteChanged();
        SaveStructuredFormatCommand.RaiseCanExecuteChanged();
        OnPropertyChanged(nameof(HasSimplePreview));
        OnPropertyChanged(nameof(ShowTextDetails));
    }

    private void SetSimplePreview(string label, string content, bool editable = false)
    {
        SimplePreviewLabel = label;
        SimplePreviewContent = content;
        IsSimplePreviewEditable = editable;
    }

    private void ShowSimplePreview(DBPFEntry entry)
    {
        switch (entry)
        {
            case DBPFEntryLTEXT ltext:
                entry.Decode();
                SetSimplePreview("LTEXT TEXT", ltext.Text ?? string.Empty);
                break;

            case DBPFEntryUI ui:
                entry.Decode();
                SetSimplePreview("UI DEFINITION", ui.Definition ?? string.Empty);
                break;

            case DBPFEntryDIR:
                SetSimplePreview("DIRECTORY (INTERNAL)",
                    "This is the package's internal Directory subfile, listing every " +
                    "compressed entry's uncompressed size. It is rebuilt automatically " +
                    "whenever the package is saved, so its raw content isn't meaningful " +
                    "to inspect by hand.");
                break;

            case DBPFEntryEXMP:
            case DBPFEntryPNG:
            case DBPFEntryFSH:
                // These already have their own dedicated panel (properties / image
                // preview) - nothing to show here for them.
                break;

            default:
                ShowRawPreview(entry);
                break;
        }
    }

    /// <summary>
    /// Covers <c>DBPFEntryUnknown</c> (internal to csDBPF, so it can't be named in a case
    /// label) and any other entry type csDBPF has no structured decoder for. The checks go
    /// from the most to the least specific; the last two always have something to show.
    /// </summary>
    private void ShowRawPreview(DBPFEntry entry)
    {
        // S3D has its own panel (HasS3DPreview).
        if (entry.TGI.TypeID == EntryTypeIds.S3D)
        {
            return;
        }

        var bytes = RawEntryBytes.GetDecompressed(entry);
        if (TryShowRadioPackPreview(entry, bytes))
        {
            return;
        }

        if (EntryTypeClassifier.IsLtextWavXaType(entry.TGI))
        {
            ShowLtextWavXaLevPreview(bytes);
            return;
        }

        var knownName = KnownFormats.TryGetName(entry.TGI.TypeID);
        if (bytes is not null && TryShowStructuredFormat(entry.TGI.TypeID, bytes, knownName))
        {
            return;
        }

        if (EntryTypeClassifier.LooksLikePlainText(bytes))
        {
            // Covers Lua scripts (ENT_LUA), network intersection rule files (ENT_RUL), and
            // any other text-based format Ilive Reader recognizes that csDBPF has no
            // structured decoder for at all - detected by content instead of a list of
            // types. Matches Ilive Reader's own default CFormRichEdit fallback, which is
            // editable, so this one is too (SAVE TEXT).
            SetSimplePreview(TextLabel(knownName), Encoding.UTF8.GetString(bytes!), editable: true);
            return;
        }

        // Genuine binary, no decoder matched. For EFFDIR (Effect Resource Tree) this hex view
        // is the intended end state, not a placeholder: it already has a capable dedicated
        // external editor elsewhere in the SC4 modding community. TLO and MAD have no
        // documented layout to build a decoder on (see KnownFormats).
        SetSimplePreview(knownName is not null ? $"{knownName} (raw data, hex)" : "RAW DATA (HEX)", HexDump.Format(bytes));
    }

    private static string TextLabel(string? knownName) => knownName is not null ? $"{knownName} (text)" : "TEXT";

    /// <summary>The parts of an SC4Radio-Station pack; false for any other entry.</summary>
    private bool TryShowRadioPackPreview(DBPFEntry entry, byte[]? bytes)
    {
        var tgi = entry.TGI;
        if (RadioStationPack.IsAudioType(tgi.TypeID))
        {
            var names = RadioStationPack.ParseSongList(RadioSongListBytes());
            SetSimplePreview(
                KnownFormats.TryGetName(tgi.TypeID) ?? "SC4Radio",
                RadioStationPack.DescribeAudio(tgi.TypeID, tgi.InstanceID, bytes, names.GetValueOrDefault(tgi.InstanceID)));
            return true;
        }

        switch (tgi.TypeID)
        {
            case RadioStationPack.TypeLogo when HasImagePreview:
                return true;

            case RadioStationPack.TypeStationName:
                // Editable UTF-8 text (SAVE TEXT): the name SC4Radio-Station shows for a pack installed by sc4pac.
                SetSimplePreview("SC4Radio - Station name (shown in the game for packs installed by sc4pac)",
                    Utf8WithoutMark(bytes).TrimEnd('\r', '\n'), editable: true);
                return true;

            case RadioStationPack.TypeSongList:
                // Editable UTF-8 text (SAVE TEXT): one "<instance hex><TAB><file name>" line per audio entry.
                SetSimplePreview("SC4Radio - Song list (instance <TAB> file name)", Utf8WithoutMark(bytes), editable: true);
                return true;

            default:
                return false;
        }
    }

    private static string Utf8WithoutMark(byte[]? bytes) =>
        Encoding.UTF8.GetString(bytes ?? Array.Empty<byte>()).TrimStart('\uFEFF');

    /// <summary>
    /// Four formats share this Type ID, told apart by their contents. WAV has its own panel
    /// (HasWavPreview), so nothing is shown here for it.
    /// </summary>
    private void ShowLtextWavXaLevPreview(byte[]? bytes)
    {
        if (EntryTypeClassifier.LooksLikeRiffWav(bytes))
        {
            return;
        }

        // LTEXT entries in a non-standard group: csDBPF doesn't recognize them as LTEXT.
        if (EntryTypeClassifier.TryDecodeAsLtext(bytes) is { } text)
        {
            SetSimplePreview("LTEXT TEXT (non-standard variant)", text);
            return;
        }

        // LEV (or_dat/cl_lev.cpp) is a plain-text table, so it is checked before concluding
        // "must be XA", whose compressed data LooksLikeLev never accepts.
        if (bytes is not null && LevCodec.LooksLikeLev(bytes) && LevCodec.TryDecode(bytes, out var levData))
        {
            IsStructuredFormatVisible = true;
            LoadLev(levData);
            SetSimplePreview("LEV - Level Table (raw bytes)", Encoding.Latin1.GetString(bytes));
            return;
        }

        // What is left is Maxis' compressed "XA" audio (ENT_XA in Ilive Reader), a proprietary
        // codec this app doesn't implement - say so instead of a meaningless hex dump.
        SetSimplePreview("XA - Maxis Extendable Audio (compressed)",
            "This entry is compressed EA \"XA\" audio, which shares its Type " +
            "ID with WAV and LTEXT. SC4 Modding Suite doesn't implement the XA " +
            "codec, so playback isn't available here - only standard RIFF/WAVE " +
            "audio (regular WAV entries) can be played.");
    }

    /// <summary>
    /// The formats with a codec of their own in Models/FormatCodecs, shown in a grid. They
    /// come before the plain-text fallback: passing their binary data through UTF-8 text, as
    /// SAVE TEXT does, would corrupt it. That is also why the raw view stays read-only here;
    /// editing goes through the grid and its own SAVE button.
    /// </summary>
    private bool TryShowStructuredFormat(uint typeId, byte[] bytes, string? knownName)
    {
        var hexLabel = $"{knownName} (raw data, hex)";
        switch (typeId)
        {
            case EntryTypeIds.Track or EntryTypeIds.TrackSecondary when TkdCodec.TryDecode(bytes, out var track):
                IsTrkEntry = true;
                _trkData = track;
                LoadTrkFieldRows(track);
                SetSimplePreview($"{knownName} (raw bytes)", TkdCodec.FormatRawWithDots(bytes));
                return true;

            case EntryTypeIds.MenuPreview when McoCodec.TryDecode(bytes, out var menuPreview):
                IsStructuredFormatVisible = true;
                LoadMco(menuPreview);
                SetSimplePreview(hexLabel, HexDump.Format(bytes));
                ProtectUnreadBytes(bytes, McoCodec.Encode(menuPreview));
                return true;

            case EntryTypeIds.LotData when LdCodec.TryDecode(bytes, out var lotData):
                IsStructuredFormatVisible = true;
                LoadLd(lotData);
                SetSimplePreview(hexLabel, HexDump.Format(bytes));
                ProtectUnreadBytes(bytes, LdCodec.Encode(lotData));
                return true;

            case EntryTypeIds.Hitlist when HlsCodec.TryDecode(bytes, out var hitlist):
                IsStructuredFormatVisible = true;
                LoadHls(hitlist);
                SetSimplePreview(hexLabel, HexDump.Format(bytes));
                return true;

            case EntryTypeIds.AnimationViewpoints when F1bCodec.TryDecode(bytes, out var viewpoints):
                IsStructuredFormatVisible = true;
                LoadF1b(viewpoints);
                SetSimplePreview(hexLabel, HexDump.Format(bytes));
                return true;

            case EntryTypeIds.Sc4Path when Sc4PathCodec.TryDecode(bytes, out var paths):
                IsStructuredFormatVisible = true;
                LoadSc4Path(paths);
                SetSimplePreview(TextLabel(knownName), Encoding.Latin1.GetString(bytes));
                return true;

            default:
                return false;
        }
    }

    /// <summary>
    /// Makes the grid read-only if saving it without any change would already alter the entry:
    /// it then contains something the codec doesn't understand, which SAVE would throw away.
    /// </summary>
    private void ProtectUnreadBytes(byte[] original, byte[] encoded)
    {
        if (!original.AsSpan().SequenceEqual(encoded))
        {
            IsStructuredFormatEditable = false;
            SimplePreviewLabel += " - read-only: this entry has data this editor can't keep";
        }
    }
}
