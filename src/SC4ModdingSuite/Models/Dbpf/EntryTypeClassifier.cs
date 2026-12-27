using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using csDBPF;

namespace SC4ModdingSuite.Models;

/// <summary>
/// Small helpers for entry classification edge cases around the TGI Type ID
/// <c>0x2026960B</c>, which - confirmed directly in Ilive Reader's own constants
/// (<c>or_dat/sim015.h</c>: <c>ENT_XA</c>, <c>ENT_LTEXT</c>, <c>ENT_WAV</c> are all
/// <c>0x2026960B</c>) and in csDBPF's docs (<c>DBPFTGI.WAV</c> = "(0x2026960b,
/// 0xaa4d1933, #)", <c>DBPFTGI.LTEXT</c> = "(0x2026960b, #, #)") - is shared between
/// **three** different formats: WAV, LTEXT, and the rarer compressed EA audio format
/// "XA". Ilive Reader tells them apart by sniffing the actual bytes (its
/// <c>_entry::SetFlag</c>, <c>or_dat/cl_entry.cpp</c>), not by trusting Group ID alone -
/// the same technique is used here:
///
/// <list type="bullet">
/// <item>bytes starting with the RIFF container magic → WAV;</item>
/// <item>the 0x1000 marker after the character count → LTEXT;</item>
/// <item>a LEV table (see <see cref="LevCodec.LooksLikeLev"/>) → LEV;</item>
/// <item>only readable characters → LTEXT without a header (see
/// <see cref="TryDecodeAsHeaderlessText"/>);</item>
/// <item>otherwise → not a text. That is mostly XA audio, which isn't decoded here.</item>
/// </list>
///
/// Important: Type ID <c>0x00000000</c> is <b>not</b> "blank/unrecognized" - it is the
/// legitimate, documented Type ID for SC4 "UI" resource entries (<c>ENT_UI</c> in Ilive
/// Reader, <c>DBPFTGI.UI</c> in csDBPF, which already has a dedicated
/// <see cref="DBPFEntryUI"/> class for it) - so this class does **not** special-case it
/// to "Unknown" the way an earlier version of this app incorrectly did.
///
/// <para>
/// Confidence: <b>probable</b>. Follows the reference source above. On the game's own Sound.dat it
/// tells apart 71 LEV, 21 WAV and 1,587 XA entries, and takes none of them for a text.
/// </para>
/// </summary>
public static class EntryTypeClassifier
{
    /// <summary>True if this entry's Type ID is the one shared between WAV/LTEXT/XA.</summary>
    public static bool IsLtextWavXaType(TGI tgi) => tgi.TypeID == EntryTypeIds.LtextWavXaLev;

    /// <summary>True if <paramref name="data"/> starts with the RIFF container magic every WAV file has.</summary>
    public static bool LooksLikeRiffWav(byte[]? data) =>
        data is { Length: >= 4 } &&
        data[0] == (byte)'R' && data[1] == (byte)'I' && data[2] == (byte)'F' && data[3] == (byte)'F';

    /// <summary>
    /// Best-effort decode of the LTEXT binary layout (a little-endian UTF-16 character
    /// count, a 0x1000 marker, then the UTF-16LE string itself) for entries under the
    /// shared WAV/LTEXT/XA Type ID that csDBPF didn't itself construct as a
    /// <see cref="DBPFEntryLTEXT"/> - i.e. the "special"/non-standard-group LTEXT entries
    /// the app was previously mislabeling as "Unknown". Returns null if the bytes don't
    /// look like this layout at all (e.g. they are actually XA audio).
    /// </summary>
    public static string? TryDecodeAsLtext(byte[]? data)
    {
        if (data is not { Length: >= 4 })
        {
            return null;
        }

        var declaredChars = data[0] | (data[1] << 8);
        var marker = data[2] | (data[3] << 8);
        if (marker != 0x1000)
        {
            return null;
        }

        var maxChars = (data.Length - 4) / 2;
        var charCount = Math.Clamp(declaredChars, 0, maxChars);
        return Encoding.Unicode.GetString(data, 4, charCount * 2);
    }

    /// <summary>
    /// Decodes a text stored without the character count and the 0x1000 marker, as plain
    /// ASCII or UTF-8 text: names of props, texts of queries, down to a single character.
    /// Returns null for anything else.
    ///
    /// <para>
    /// Confidence: <b>probable</b>. No documentation describes this variant. It was found in 1,164 of
    /// the 38,205 entries of this Type ID in 25,912 plugin files: 1,126 are ASCII and 38 are UTF-8,
    /// those with a byte order mark. Text that is not UTF-8 was never found, so its encoding
    /// is not guessed. Neither are the entries with control characters, such as the
    /// "Don't localize" string of Maxis' own plugins, which starts with a 32-bit length.
    /// </para>
    /// </summary>
    public static string? TryDecodeAsHeaderlessText(byte[]? data)
    {
        if (data is not { Length: > 0 } || Array.Exists(data, IsControlCharacter) || LevCodec.HasTable(data))
        {
            return null;
        }

        try
        {
            return StrictUtf8.GetString(data).TrimStart('\uFEFF');
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private static bool IsControlCharacter(byte value) =>
        value is < 0x20 or 0x7F && value is not ((byte)'\t' or (byte)'\r' or (byte)'\n');

    /// <summary>
    /// True if the entry really holds an LTEXT. csDBPF gives the class
    /// <see cref="DBPFEntryLTEXT"/> to everything with this Type ID outside the WAV group,
    /// whatever its bytes are: LEV tables and XA audio too, with a null text. Trusting the
    /// class showed them as empty texts, and saving that text destroyed them. Checked by
    /// opening one entry of each kind with the committed csDBPF.dll.
    /// </summary>
    public static bool IsLtext(DBPFEntry entry) => ReadLtext(entry) is not null;

    /// <summary>
    /// The entry's text, or null if it isn't an LTEXT (see <see cref="IsLtext"/>). Also null if
    /// its data can't be decompressed: this is asked while the window is being drawn, where an
    /// error would close the application. The preview then reads the data and reports the error.
    /// </summary>
    public static string? ReadLtext(DBPFEntry entry)
    {
        var bytes = ReadSharedTypeData(entry);
        return LooksLikeRiffWav(bytes) ? null : TryDecodeAsLtext(bytes) ?? TryDecodeAsHeaderlessText(bytes);
    }

    /// <summary>
    /// The name of the format an entry of the shared Type ID really holds: "WAV", "LEV" or
    /// "LTEXT", spelled as csDBPF spells them. Null for any other Type ID, for data that is none
    /// of the three (mostly XA audio), and for data that can't be decompressed.
    ///
    /// <para>
    /// csDBPF's own name comes from the Group: only 0xAA4D1933 is a WAV, everything else an
    /// LTEXT. That is wrong for real files: BSC Essentials v2026a has 53 WAV in that Group and
    /// 3 more in 0x0A4D1926.
    /// </para>
    /// </summary>
    public static string? TryGetSharedTypeName(DBPFEntry entry)
    {
        var bytes = ReadSharedTypeData(entry);
        if (LooksLikeRiffWav(bytes))
        {
            return "WAV";
        }

        if (LevCodec.LooksLikeLev(bytes))
        {
            return "LEV";
        }

        return (TryDecodeAsLtext(bytes) ?? TryDecodeAsHeaderlessText(bytes)) is null ? null : "LTEXT";
    }

    /// <summary>The decompressed data of an entry of the shared Type ID; null for another type, or if it is damaged.</summary>
    private static byte[]? ReadSharedTypeData(DBPFEntry entry)
    {
        if (!IsLtextWavXaType(entry.TGI))
        {
            return null;
        }

        try
        {
            return RawEntryBytes.GetDecompressed(entry);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// For work on every LTEXT of a package, where one left out without a word would be missing
    /// from the result: stops if an entry of this Type ID can't be decompressed.
    /// </summary>
    /// <exception cref="InvalidDataException">Names the damaged entry.</exception>
    public static void ThrowIfAnyIsDamaged(IEnumerable<DBPFEntry> entries)
    {
        foreach (var entry in entries.Where(e => IsLtextWavXaType(e.TGI)))
        {
            try
            {
                RawEntryBytes.GetDecompressed(entry);
            }
            catch (Exception ex)
            {
                var tgi = entry.TGI;
                throw new InvalidDataException(
                    $"entry {tgi.TypeID:X8}-{tgi.GroupID:X8}-{tgi.InstanceID:X8} is damaged and can't be decompressed.", ex);
            }
        }
    }

    /// <summary>
    /// Checks whether raw bytes look like plain readable text rather than binary data -
    /// used as a generic fallback preview for entry types Ilive Reader recognizes as
    /// script/text formats but csDBPF has no structured decoder for at all, notably Lua
    /// scripts (<c>ENT_LUA</c>, <c>or_dat/sim015.h</c>) and network intersection rule
    /// files (<c>ENT_RUL</c>). Rather than hardcoding every such Type ID from Ilive
    /// Reader's long constant list (most of which are savegame-internal subsystem data out
    /// of scope for a building/prop modding tool), this sniffs content directly: if at
    /// least 95% of the bytes are printable ASCII or common whitespace, it's shown as text
    /// instead of an unhelpful hex dump - covering LUA/RUL and any other unlisted
    /// text-based format the same way.
    /// </summary>
    public static bool LooksLikePlainText(byte[]? data)
    {
        if (data is not { Length: > 0 })
        {
            return false;
        }

        var sampleLength = Math.Min(data.Length, 4096);
        var printable = 0;

        for (var i = 0; i < sampleLength; i++)
        {
            var b = data[i];
            if (b is 0x09 or 0x0A or 0x0D || b is >= 0x20 and < 0x7F)
            {
                printable++;
            }
        }

        return printable >= sampleLength * 0.95;
    }
}
