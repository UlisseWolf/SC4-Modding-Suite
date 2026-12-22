namespace SC4ModdingSuite.Models;

/// <summary>
/// The Type IDs this app handles by name. Source: Ilive Reader's <c>ENT_*</c> constants
/// (<c>or_dat/sim015.h</c>), except where a comment says otherwise. The types of
/// SC4Radio-Station packs are in <see cref="RadioStationPack"/>.
/// </summary>
public static class EntryTypeIds
{
    /// <summary>Legacy UI layout (text). Zero is its real Type ID, not "unknown".</summary>
    public const uint Ui = 0x00000000;

    public const uint Exemplar = 0x6534284A;
    public const uint Cohort = 0x05342861;

    /// <summary>3D model.</summary>
    public const uint S3D = 0x5AD0E817;

    /// <summary>Texture.</summary>
    public const uint Fsh = 0x7AB50E44;

    /// <summary>PNG, BMP and JPEG images share this type; the data says which one it is.</summary>
    public const uint Image = 0x856DDBAC;

    /// <summary>Shared by LTEXT, WAV, XA and LEV - see <see cref="EntryTypeClassifier"/>.</summary>
    public const uint LtextWavXaLev = 0x2026960B;

    public const uint Xml = 0x88777602;
    public const uint Lua = 0xCA63E2A3;

    /// <summary>TRK, track definition: two types, same layout.</summary>
    public const uint Track = 0x5D73A611;
    public const uint TrackSecondary = 0x0B8D821A;

    /// <summary>TLO, track logic object.</summary>
    public const uint TrackLogic = 0x9D796DB4;

    /// <summary>HLS, hitlist (playlist).</summary>
    public const uint Hitlist = 0x7B1ACFCD;

    /// <summary>AVP/F1B, animation viewpoints.</summary>
    public const uint AnimationViewpoints = 0x09ADCD75;

    public const uint Sc4Path = 0x296678F7;

    /// <summary>RUL, network rules.</summary>
    public const uint NetworkRules = 0x0A5BCF4B;

    /// <summary>EA MAD video.</summary>
    public const uint MadVideo = 0x0A8B0E70;

    /// <summary>KEYCFG/TAB, keyboard accelerators.</summary>
    public const uint KeyConfig = 0xA2E3D533;

    /// <summary>LDAT, lot data.</summary>
    public const uint LotData = 0x6BE74C60;

    /// <summary>MCO, building menu/camera preview.</summary>
    public const uint MenuPreview = 0x29A5D1EC;

    /// <summary>EFFDIR, effect resource tree: two types.</summary>
    public const uint EffectDirectory = 0xEA5118B0;
    public const uint EffectDirectorySecondary = 0xEA5118B1;

    /// <summary>A DBPF package stored inside another one.</summary>
    public const uint NestedPackage = 0x6A5B7BF5;
}
