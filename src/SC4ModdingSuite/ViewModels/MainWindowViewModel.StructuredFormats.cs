using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using csDBPF;
using SC4ModdingSuite.Models;

namespace SC4ModdingSuite.ViewModels;

/// <summary>
/// The TRK, MCO, LDAT, LEV, HLS, F1B and SC4Path grids, on top of the codecs in
/// Models/FormatCodecs.
/// </summary>
public sealed partial class MainWindowViewModel
{
    private void InitializeStructuredFormatsCommands()
    {
        SaveTrkCommand = new RelayCommand(_ => SaveTrk(), _ => IsTrkEntry);
        SaveStructuredFormatCommand = new RelayCommand(_ => SaveStructuredFormat(), _ => IsStructuredFormatEditable);
    }

    /// <summary>
    /// TRK (Track Definition, ENT_TRK 0x5D73A611 / ENT_TRK2 0x0B8D821A - see
    /// <see cref="KnownFormats"/>) field grid - editable and byte-accurate via
    /// <see cref="TkdCodec"/> (ported from Ilive Reader's own <c>_tkd::DecodeTKD</c>/
    /// <c>EncodeTKD</c>), so SAVE TRK (see <see cref="SaveTrkCommand"/>) reconstructs the
    /// same binary shape a real TKD/TRK file has, the same way this app's other structured
    /// editors (T21, LTEXT, S3D, ...) do.
    ///
    /// Field indices 2/3/14 are TGI Instance ID cross-references to other resources this
    /// Track uses (an XA audio clip, a TLO [Track Logic Object], and an HLS
    /// [Hitlist/playlist] respectively) - see <c>FormTKD.cpp</c>'s own <c>Display()</c>,
    /// which relabels exactly those three rows.
    /// </summary>
    public ObservableCollection<TkdFieldRowViewModel> TrkFieldRows { get; } = new();

    private bool _isTrkEntry;
    public bool IsTrkEntry
    {
        get => _isTrkEntry;
        private set => SetField(ref _isTrkEntry, value);
    }

    /// <summary>The decoded entry's header bytes/size (see <see cref="TkdCodec.TkdData"/>) - not itself editable (Ilive Reader's own CFormTKD::GetData() never reads this row back either), just carried through unchanged by <see cref="SaveTrk"/>.</summary>
    private TkdCodec.TkdData? _trkData;

    private static readonly Dictionary<int, string> TrkFieldNames = new()
    {
        [2] = "XA instance",
        [3] = "TLO instance",
        [14] = "HLS instance",
    };

    /// <summary>Populates <see cref="TrkFieldRows"/> from a decoded <see cref="TkdCodec.TkdData"/> - <see cref="TrkFieldRows"/>'s own doc comment explains the field layout.</summary>
    private void LoadTrkFieldRows(TkdCodec.TkdData data)
    {
        TrkFieldRows.Clear();
        for (var i = 0; i < data.Fields.Count; i++)
        {
            var label = TrkFieldNames.TryGetValue(i, out var name) ? name : $"Field {i}";
            TrkFieldRows.Add(new TkdFieldRowViewModel(label, data.Fields[i]));
        }
    }

    public RelayCommand SaveTrkCommand { get; private set; } = null!;

    /// <summary>
    /// "SAVE TRK": re-encodes <see cref="TrkFieldRows"/>' current values (via
    /// <see cref="TkdCodec.Encode"/>) and writes the result into the selected entry's raw
    /// bytes - same swap-the-entry-object mechanics as every other in-place entry edit in
    /// this app (<see cref="SaveLuaScriptToSelectedEntry"/>, <see cref="SaveSimplePreviewText"/>,
    /// ...). Like those, this only updates the in-memory package - the main toolbar's
    /// Save/Save As is still what writes it to disk.
    /// </summary>
    private void SaveTrk()
    {
        if (SelectedEntry is null || _trkData is null)
        {
            return;
        }

        try
        {
            var updated = _trkData with { Fields = TrkFieldRows.Select(r => r.Value).ToList() };
            var bytes = TkdCodec.Encode(updated);

            var newVm = ReplaceSelectedEntryBytes(bytes);
            StatusMessage = $"Saved TRK into {newVm.TypeHex}/{newVm.GroupHex}/{newVm.InstanceHex} (remember to save the package too).";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error saving TRK: {ex.Message}";
        }
    }

    // ---------------------------------------------------------------
    // MCO/LD/HLS/F1B - four binary formats decoded (see or_dat/cl_*.cpp in Ilive Reader's
    // own source), sharing one flat Label/Value grid (StructuredFormatRows) and one SAVE
    // button, since each is simple enough not to need its own dedicated UI the way TRK's
    // variable field count did. MCO and LD are fully editable - Ilive Reader's own source
    // has a complete Decode+Encode pair for both. HLS and F1B are read-only: Ilive Reader's
    // own _hls/_f1b classes only implement Decode, never Encode (same reasoning as
    // KnownFormats' note on TLO/LDAT/EFFDIR/MAD).
    // ---------------------------------------------------------------

    private enum StructuredFormatKind { None, Mco, Ld, Hls, F1b, Lev, Sc4Path }

    private StructuredFormatKind _structuredFormatKind;
    private McoCodec.McoData? _mcoData;
    private LdCodec.LdData? _ldData;

    public ObservableCollection<TkdFieldRowViewModel> StructuredFormatRows { get; } = new();

    private bool _isStructuredFormatVisible;
    public bool IsStructuredFormatVisible
    {
        get => _isStructuredFormatVisible;
        private set => SetField(ref _isStructuredFormatVisible, value);
    }

    private string _structuredFormatLabel = string.Empty;
    public string StructuredFormatLabel
    {
        get => _structuredFormatLabel;
        private set => SetField(ref _structuredFormatLabel, value);
    }

    private bool _isStructuredFormatEditable;
    public bool IsStructuredFormatEditable
    {
        get => _isStructuredFormatEditable;
        private set => SetField(ref _isStructuredFormatEditable, value);
    }

    public RelayCommand SaveStructuredFormatCommand { get; private set; } = null!;

    private const string EditableSuffix = " (editable)";
    private const string LockedSuffix = " (read-only: this entry has data this editor can't keep)";

    /// <summary>Makes a grid that was just loaded read-only, unless SAVE keeps everything (see <see cref="LosslessSave"/>).</summary>
    private void LockGridUnless(bool saveKeepsEverything)
    {
        if (saveKeepsEverything)
        {
            return;
        }

        IsStructuredFormatEditable = false;
        StructuredFormatLabel = StructuredFormatLabel.Replace(EditableSuffix, LockedSuffix);
        for (var i = 0; i < StructuredFormatRows.Count; i++)
        {
            var row = StructuredFormatRows[i];
            StructuredFormatRows[i] = new TkdFieldRowViewModel(row.Label, row.Value, isReadOnly: true);
        }
    }

    private void LoadMco(McoCodec.McoData data)
    {
        _structuredFormatKind = StructuredFormatKind.Mco;
        _mcoData = data;
        StructuredFormatLabel = "MCO - Building Menu/Camera Preview" + EditableSuffix;
        IsStructuredFormatEditable = true;
        StructuredFormatRows.Clear();
        StructuredFormatRows.Add(new TkdFieldRowViewModel("MCO type", data.McoType.ToString()));
        StructuredFormatRows.Add(new TkdFieldRowViewModel("FSH Type ID", $"0x{data.FshType:X8}"));
        StructuredFormatRows.Add(new TkdFieldRowViewModel("FSH Group ID", $"0x{data.FshGroup:X8}"));
        StructuredFormatRows.Add(new TkdFieldRowViewModel("FSH Instance ID", $"0x{data.FshInstance:X8}"));
        StructuredFormatRows.Add(new TkdFieldRowViewModel("F1B Type ID", $"0x{data.F1BType:X8}"));
        StructuredFormatRows.Add(new TkdFieldRowViewModel("F1B Group ID", $"0x{data.F1BGroup:X8}"));
        StructuredFormatRows.Add(new TkdFieldRowViewModel("F1B Instance (zoom 1)", $"0x{data.F1BInstanceZoom1:X8}"));
        StructuredFormatRows.Add(new TkdFieldRowViewModel("F1B Instance (zoom 2)", $"0x{data.F1BInstanceZoom2:X8}"));
        StructuredFormatRows.Add(new TkdFieldRowViewModel("F1B Instance (zoom 3)", $"0x{data.F1BInstanceZoom3:X8}"));
        StructuredFormatRows.Add(new TkdFieldRowViewModel("F1B Instance (zoom 4)", $"0x{data.F1BInstanceZoom4:X8}"));
        StructuredFormatRows.Add(new TkdFieldRowViewModel("F1B Instance (zoom 5)", $"0x{data.F1BInstanceZoom5:X8}"));
        StructuredFormatRows.Add(new TkdFieldRowViewModel("Frame count", data.FrameCount.ToString()));
    }

    private void LoadLd(LdCodec.LdData data)
    {
        _structuredFormatKind = StructuredFormatKind.Ld;
        _ldData = data;
        StructuredFormatLabel = "LDAT - Lot Data" + EditableSuffix;
        IsStructuredFormatEditable = true;
        StructuredFormatRows.Clear();
        StructuredFormatRows.Add(new TkdFieldRowViewModel("Version", data.Version.ToString()));
        StructuredFormatRows.Add(new TkdFieldRowViewModel("Compatibility", data.Compatibility.ToString()));
        StructuredFormatRows.Add(new TkdFieldRowViewModel("Wealth", data.Wealth.ToString()));
        StructuredFormatRows.Add(new TkdFieldRowViewModel("Subtype", data.Subtype.ToString()));
        StructuredFormatRows.Add(new TkdFieldRowViewModel("Type", data.Type.ToString()));
        StructuredFormatRows.Add(new TkdFieldRowViewModel("Stage lot", data.StageLot.ToString()));
        StructuredFormatRows.Add(new TkdFieldRowViewModel("New lot", data.NewLot.ToString()));
        StructuredFormatRows.Add(new TkdFieldRowViewModel("Lot width", data.LotWidth.ToString()));
        StructuredFormatRows.Add(new TkdFieldRowViewModel("Lot depth", data.LotDepth.ToString()));
        StructuredFormatRows.Add(new TkdFieldRowViewModel("Number of props", data.NumberProp.ToString()));
        StructuredFormatRows.Add(new TkdFieldRowViewModel("Lot name", data.LotName));
        for (var i = 0; i < data.Plugins.Count; i++)
        {
            StructuredFormatRows.Add(new TkdFieldRowViewModel($"Required plugin {i}", data.Plugins[i]));
        }
    }

    private void LoadHls(HlsCodec.HlsData data)
    {
        _structuredFormatKind = StructuredFormatKind.Hls;
        StructuredFormatLabel = "HLS - Hitlist Playlist (read-only - Ilive Reader itself has no writer for this format)";
        IsStructuredFormatEditable = false;
        StructuredFormatRows.Clear();
        StructuredFormatRows.Add(new TkdFieldRowViewModel("Header", $"0x{data.Header:X8}", isReadOnly: true));
        for (var i = 0; i < data.Instances.Count; i++)
        {
            StructuredFormatRows.Add(new TkdFieldRowViewModel($"XA Instance {i}", $"0x{data.Instances[i]:X8}", isReadOnly: true));
        }
    }

    /// <summary>
    /// Row labels follow "Section {s} Col {c} Title"/"Section {s} Col {c} Row {r}" - parsed
    /// back by <see cref="SaveStructuredFormat"/>'s Lev case to reconstruct the nested
    /// section/column/value structure <see cref="LevCodec.Encode"/> needs. Labels
    /// themselves are never user-editable (only Value cells are - see
    /// TkdFieldRowViewModel/the AXAML template), so this round-trips safely.
    /// </summary>
    private void LoadLev(LevCodec.LevData data)
    {
        _structuredFormatKind = StructuredFormatKind.Lev;
        StructuredFormatLabel = "LEV - Level Table" + EditableSuffix;
        IsStructuredFormatEditable = true;
        StructuredFormatRows.Clear();
        StructuredFormatRows.Add(new TkdFieldRowViewModel("Header", data.Header));

        for (var s = 0; s < data.Sections.Count; s++)
        {
            var section = data.Sections[s];
            for (var c = 0; c < section.Columns.Count; c++)
            {
                var column = section.Columns[c];
                StructuredFormatRows.Add(new TkdFieldRowViewModel($"Section {s} Col {c} Title", column.Title));
                for (var r = 0; r < column.Values.Count; r++)
                {
                    StructuredFormatRows.Add(new TkdFieldRowViewModel($"Section {s} Col {c} Row {r}", column.Values[r]));
                }
            }
        }
    }

    private void LoadF1b(F1bCodec.F1bData data)
    {
        _structuredFormatKind = StructuredFormatKind.F1b;
        StructuredFormatLabel = "F1B - Animation Viewpoints (read-only - Ilive Reader itself has no writer for this format)";
        IsStructuredFormatEditable = false;
        StructuredFormatRows.Clear();
        StructuredFormatRows.Add(new TkdFieldRowViewModel("F1B type", data.F1BType.ToString(), isReadOnly: true));
        StructuredFormatRows.Add(new TkdFieldRowViewModel("Entries", data.Entries.ToString(), isReadOnly: true));
        StructuredFormatRows.Add(new TkdFieldRowViewModel("Unknown 1", data.Unknown1.ToString(), isReadOnly: true));
        StructuredFormatRows.Add(new TkdFieldRowViewModel("Unknown 2", data.Unknown2.ToString(), isReadOnly: true));
        StructuredFormatRows.Add(new TkdFieldRowViewModel("Unknown 3 (hex)", Convert.ToHexString(data.Unknown3), isReadOnly: true));
        for (var i = 0; i < data.Frames.Count; i++)
        {
            var frame = data.Frames[i];
            StructuredFormatRows.Add(new TkdFieldRowViewModel($"Frame {i}",
                $"plane={frame.Plane} unk={frame.Unknown1} filePos={frame.FilePosition} " +
                $"w={frame.Width} h={frame.Height} pos1={frame.Pos1} pos2={frame.Pos2}", isReadOnly: true));
        }
    }

    /// <summary>SC4Path (ENT_SC4PATH) - read-only, matching Ilive Reader exactly (its own <c>_path</c> class has no <c>EncodeSC4Path</c> either).</summary>
    private void LoadSc4Path(Sc4PathCodec.PathData data)
    {
        _structuredFormatKind = StructuredFormatKind.Sc4Path; // read-only - never reconstructed by SaveStructuredFormat, but tracked like Hls/F1b for clarity
        StructuredFormatLabel = "SC4Path - Network Path (read-only - Ilive Reader itself has no writer for this format)";
        IsStructuredFormatEditable = false;
        StructuredFormatRows.Clear();
        StructuredFormatRows.Add(new TkdFieldRowViewModel("Tag", data.Tag, isReadOnly: true));
        StructuredFormatRows.Add(new TkdFieldRowViewModel("Version", data.Version.ToString(System.Globalization.CultureInfo.InvariantCulture), isReadOnly: true));
        StructuredFormatRows.Add(new TkdFieldRowViewModel("Transport path count", data.TransportPathCount.ToString(), isReadOnly: true));
        if (data.SimPath is { } simPath)
        {
            StructuredFormatRows.Add(new TkdFieldRowViewModel("Sim path", simPath.ToString(), isReadOnly: true));
        }

        StructuredFormatRows.Add(new TkdFieldRowViewModel("Path type", data.PathType.ToString(), isReadOnly: true));

        for (var i = 0; i < data.Transports.Count; i++)
        {
            var t = data.Transports[i];
            StructuredFormatRows.Add(new TkdFieldRowViewModel($"Transport {i}",
                $"{(t.Name is null ? "" : t.Name + " ")}type={t.TransportationType} elevation={t.ElevationType} " +
                $"val1={t.Val1} val2={t.Val2} coords=[{string.Join("; ", t.Coords)}]", isReadOnly: true));
        }

        for (var i = 0; i < data.Stops.Count; i++)
        {
            var s = data.Stops[i];
            StructuredFormatRows.Add(new TkdFieldRowViewModel($"Stop {i}",
                $"{(s.Name is null ? "" : s.Name + " ")}type={s.StopType} transit={s.TransitType} " +
                $"class={s.Class} val1={s.Val1} val2={s.Val2} coord={s.Coord}", isReadOnly: true));
        }
    }

    /// <summary>Reconstructs a <see cref="LevCodec.LevData"/> from <see cref="StructuredFormatRows"/>'s flattened "Section {s} Col {c} Title"/"...Row {r}" labels - see <see cref="LoadLev"/>'s own doc comment.</summary>
    private LevCodec.LevData RebuildLevData()
    {
        var header = StructuredFormatRows[0].Value;
        var sections = new List<LevCodec.LevSection>();

        for (var i = 1; i < StructuredFormatRows.Count; i++)
        {
            var row = StructuredFormatRows[i];
            var parts = row.Label.Split(' ');
            // "Section {s} Col {c} Title" (5 parts) or "Section {s} Col {c} Row {r}" (6 parts)
            var sectionIndex = int.Parse(parts[1]);
            var columnIndex = int.Parse(parts[3]);

            while (sections.Count <= sectionIndex)
            {
                sections.Add(new LevCodec.LevSection(new List<LevCodec.LevColumn>()));
            }

            var columns = sections[sectionIndex].Columns;
            while (columns.Count <= columnIndex)
            {
                columns.Add(new LevCodec.LevColumn(string.Empty, new List<string>()));
            }

            if (parts[4] == "Title")
            {
                columns[columnIndex] = columns[columnIndex] with { Title = row.Value };
            }
            else
            {
                columns[columnIndex].Values.Add(row.Value);
            }
        }

        return new LevCodec.LevData(header, sections);
    }

    /// <summary>Parses a "0x..."-prefixed (or bare) hex string, used by <see cref="SaveStructuredFormat"/> to read back MCO's TGI-reference fields.</summary>
    private static uint ParseHex(string text)
    {
        var trimmed = text.Trim();
        if (trimmed.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[2..];
        }

        return trimmed.Length == 0 ? 0 : uint.Parse(trimmed, System.Globalization.NumberStyles.HexNumber);
    }

    private void ResetStructuredFormat()
    {
        _structuredFormatKind = StructuredFormatKind.None;
        _mcoData = null;
        _ldData = null;
        IsStructuredFormatVisible = false;
        IsStructuredFormatEditable = false;
        StructuredFormatLabel = string.Empty;
        StructuredFormatRows.Clear();
        SaveStructuredFormatCommand.RaiseCanExecuteChanged();
    }

    /// <summary>
    /// "SAVE" for the MCO/LD structured grid - only ever enabled
    /// (<see cref="IsStructuredFormatEditable"/>) for those two, never HLS/F1B. Same
    /// swap-the-entry-object mechanics as every other in-place entry edit in this app.
    /// </summary>
    private void SaveStructuredFormat()
    {
        if (SelectedEntry is null || !IsStructuredFormatEditable)
        {
            return;
        }

        try
        {
            byte[] bytes;
            switch (_structuredFormatKind)
            {
                case StructuredFormatKind.Mco when _mcoData is not null:
                    var rows = StructuredFormatRows;
                    var updatedMco = new McoCodec.McoData(
                        uint.Parse(rows[0].Value), ParseHex(rows[1].Value), ParseHex(rows[2].Value), ParseHex(rows[3].Value),
                        ParseHex(rows[4].Value), ParseHex(rows[5].Value),
                        ParseHex(rows[6].Value), ParseHex(rows[7].Value), ParseHex(rows[8].Value), ParseHex(rows[9].Value), ParseHex(rows[10].Value),
                        uint.Parse(rows[11].Value));
                    bytes = McoCodec.Encode(updatedMco);
                    break;

                case StructuredFormatKind.Ld when _ldData is not null:
                    var plugins = StructuredFormatRows.Skip(11).Select(r => r.Value).ToList();
                    var updatedLd = new LdCodec.LdData(
                        uint.Parse(StructuredFormatRows[0].Value),
                        uint.Parse(StructuredFormatRows[1].Value),
                        uint.Parse(StructuredFormatRows[2].Value),
                        uint.Parse(StructuredFormatRows[3].Value),
                        uint.Parse(StructuredFormatRows[4].Value),
                        uint.Parse(StructuredFormatRows[5].Value),
                        ushort.Parse(StructuredFormatRows[6].Value),
                        ushort.Parse(StructuredFormatRows[7].Value),
                        ushort.Parse(StructuredFormatRows[8].Value),
                        ushort.Parse(StructuredFormatRows[9].Value),
                        StructuredFormatRows[10].Value,
                        plugins);
                    bytes = LdCodec.Encode(updatedLd);
                    break;

                case StructuredFormatKind.Lev:
                    bytes = LevCodec.Encode(RebuildLevData());
                    break;

                default:
                    return;
            }

            var newVm = ReplaceSelectedEntryBytes(bytes);
            StatusMessage = $"Saved {_structuredFormatKind} into {newVm.TypeHex}/{newVm.GroupHex}/{newVm.InstanceHex} (remember to save the package too).";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error saving {_structuredFormatKind}: {ex.Message}";
        }
    }
}
