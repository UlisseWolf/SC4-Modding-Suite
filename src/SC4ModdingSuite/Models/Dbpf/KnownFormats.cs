using System.Collections.Generic;
using csDBPF;

namespace SC4ModdingSuite.Models;

/// <summary>
/// Friendly names for TGI Type IDs that Ilive Reader recognizes (its <c>ENT_*</c>
/// constants in <c>or_dat/sim015.h</c>) - used to label the fallback preview
/// (<see cref="MainWindowViewModel.LoadSimplePreview"/>) with the correct format name
/// instead of a plain "RAW DATA (HEX)"/"TEXT", for every Type ID that doesn't get its own
/// fully separate preview panel elsewhere in this app (PNG/FSH/S3D/WAV do).
///
/// Several of these have a structured decoder ported from Ilive Reader's own
/// <c>or_dat/cl_*.cpp</c> source:
/// <list type="bullet">
/// <item><description><b>TRK</b> (<see cref="TkdCodec"/>), <b>MCO</b>/<b>LDAT</b>
/// (<see cref="McoCodec"/>/<see cref="LdCodec"/>), and <b>LEV</b>
/// (<see cref="LevCodec"/> - shares this Type ID with LTEXT/WAV/XA, see
/// <see cref="EntryTypeClassifier.IsLtextWavXaType"/>) are fully editable: the reference
/// implementation has a complete Decode+Encode pair for all but MCO, whose twelve plain numbers
/// can be written back without one.</description></item>
/// <item><description><b>HLS</b>, <b>AVP</b>, and <b>SC4Path</b>
/// (<see cref="HlsCodec"/>/<see cref="F1bCodec"/>/<see cref="Sc4PathCodec"/>) are decoded
/// but read-only: Ilive Reader's own <c>_hls</c>/<c>_f1b</c>/<c>_path</c> classes only
/// implement Decode, never Encode.</description></item>
/// </list>
///
/// The rest - <b>TLO</b>, <b>EFFDIR</b>, <b>MAD</b> - are listed as "not fully decoded" or
/// "properties not yet defined" by the community's own official SC4 file format reference
/// (Ilive Reader's own source has no <c>cl_*.cpp</c> for them either), so a structural
/// parser here would be guesswork rather than a documented decoder. EFFDIR already has a
/// dedicated external editor elsewhere in the SC4 modding community, so a read-only hex
/// view is the deliberate end state for it here. TLO/MAD fall back the same way: the
/// generic hex dump, or for genuinely text-shaped undecoded formats like RUL/SC4Path/
/// KEYCFG, the generic editable text box (matching Ilive Reader's own default
/// <c>CFormRichEdit</c> fallback - see <c>FrameTabBase.cpp</c>'s switch statement).
/// </summary>
public static class KnownFormats
{
    private static readonly Dictionary<uint, string> Names = new()
    {
        // csDBPF names a UI layout only in Group 96A006B0. Same short name as csDBPF's.
        [EntryTypeIds.Ui] = "UI",
        [EntryTypeIds.Track] = "TRK - Track Definition",
        [EntryTypeIds.TrackSecondary] = "TRK - Track Definition (secondary)",
        [EntryTypeIds.TrackLogic] = "TLO - Track Logic Object",
        [EntryTypeIds.Hitlist] = "HLS - Hitlist Playlist",
        [EntryTypeIds.AnimationViewpoints] = "AVP - Animation Viewpoints",
        [EntryTypeIds.Sc4Path] = "SC4Path - Network Path",
        [EntryTypeIds.NetworkRules] = "RUL - Network Rules",
        [EntryTypeIds.Lua] = "LUA - Lua Script",
        [EntryTypeIds.MadVideo] = "MAD - EA MAD Video",
        [EntryTypeIds.KeyConfig] = "KEYCFG/TAB - Keyboard Accelerator Table",
        [EntryTypeIds.LotData] = "LDAT - Lot Data",
        [EntryTypeIds.MenuPreview] = "MCO - Building Menu/Camera Preview",
        [EntryTypeIds.EffectDirectory] = "EFFDIR - Effect Resource Tree",
        [EntryTypeIds.EffectDirectorySecondary] = "EFFDIR - Effect Resource Tree",
        [EntryTypeIds.NestedPackage] = "DBPF - Nested Package",
        // SC4Radio-Station station packs (.sc4radio) - see RadioStationPack.
        [RadioStationPack.TypeSong] = "SC4Radio - Song (MP3)",
        [RadioStationPack.TypeDj] = "SC4Radio - DJ announcement (MP3)",
        [RadioStationPack.TypeJingle] = "SC4Radio - Jingle (MP3)",
        [RadioStationPack.TypeCommercial] = "SC4Radio - Commercial (MP3)",
        [RadioStationPack.TypeSongList] = "SC4Radio - Song list",
        [RadioStationPack.TypeLogo] = "SC4Radio - Station logo",
        [RadioStationPack.TypeStationName] = "SC4Radio - Station name",
    };

    /// <summary>What csDBPF's <c>GetEntryType()</c> answers for a type it doesn't know.</summary>
    private const string CsDbpfUnknownType = "BLANK";

    public static string? TryGetName(uint typeId) => Names.GetValueOrDefault(typeId);

    /// <summary>
    /// This app's name for a type csDBPF has none for, or null if csDBPF names it or nobody
    /// does. csDBPF calls TRK, HLS, TLO, LUA, RUL and others "BLANK / BLANKTGI", as if they
    /// were not recognized. Checked with the committed csDBPF.dll.
    /// </summary>
    public static string? TryGetNameMissingInCsDbpf(TGI tgi) =>
        tgi.GetEntryType() == CsDbpfUnknownType ? TryGetName(tgi.TypeID) : null;

    /// <summary>The entry's general type name: csDBPF's, or this app's where csDBPF has none.</summary>
    public static string GetTypeName(TGI tgi) => TryGetNameMissingInCsDbpf(tgi) ?? tgi.GetEntryType();

    /// <summary>
    /// Same, looking at the data where the TGI is not enough: WAV, LTEXT and LEV share a Type ID
    /// (see <see cref="EntryTypeClassifier.TryGetSharedTypeName"/>).
    /// </summary>
    public static string GetTypeName(DBPFEntry entry) =>
        EntryTypeClassifier.TryGetSharedTypeName(entry) ?? GetTypeName(entry.TGI);

    /// <summary>The name <see cref="GetTypeName(DBPFEntry)"/> gives, or null if csDBPF gives the same one.</summary>
    public static string? TryGetNameMissingInCsDbpf(DBPFEntry entry)
    {
        var name = GetTypeName(entry);
        return name == entry.TGI.GetEntryType() ? null : name;
    }
}
