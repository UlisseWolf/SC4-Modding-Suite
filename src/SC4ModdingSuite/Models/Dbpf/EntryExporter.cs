using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using csDBPF;

namespace SC4ModdingSuite.Models;

/// <summary>
/// Exports entries as raw files on disk, mirroring Ilive Reader's own "Export" feature
/// (<c>CChildFrame::OnFileExport</c> in <c>reader/ChildFrm.cpp</c>): each file is named
/// <c>TTTTTTTT-GGGGGGGG-IIIIIIII.ext</c> (hex TGI joined by dashes, matching Ilive Reader's
/// own <c>"%08X-%08X-%08X"</c> format string) with a companion <c>.TGI</c> text file
/// listing the three hex IDs on separate lines - the same convention Ilive Reader uses,
/// so an export from either tool is recognizable/re-importable by the other.
/// </summary>
public static class EntryExporter
{
    /// <summary>Base filename (without extension) for an entry, matching Ilive Reader's own format string.</summary>
    public static string BaseFileName(DBPFEntry entry)
    {
        var tgi = entry.TGI;
        return $"{tgi.TypeID:X8}-{tgi.GroupID:X8}-{tgi.InstanceID:X8}";
    }

    /// <summary>
    /// Extension guessed from the entry's runtime type/TGI, mirroring Ilive Reader's
    /// <c>GetExt()</c> (<c>or_dat/sim015.cpp</c>) for the handful of formats this app
    /// specifically knows how to preview (PNG, FSH, S3D, WAV, Exemplar/Cohort, LTEXT, UI);
    /// everything else falls back to <c>.bin</c>, matching Ilive Reader's own default.
    ///
    /// TGI Type ID 0x2026960B is shared between WAV, LTEXT, and XA audio (see
    /// <see cref="EntryTypeClassifier"/>), so - matching Ilive Reader's own
    /// <c>_entry::SetFlag</c> - the ".wav" guess additionally checks that the bytes
    /// actually start with the RIFF magic, instead of trusting the Type ID alone. LEV tables
    /// are also recognised by their bytes; what is left (XA audio) exports as ".bin".
    /// Type ID 0x00000000 is the legitimate "UI" format, not a "blank/unknown" marker, so
    /// it is not special-cased here - <see cref="DBPFEntryUI"/> covers it below.
    /// </summary>
    public static string ExtensionFor(DBPFEntry entry) => entry switch
    {
        DBPFEntryPNG => ".png",
        DBPFEntryFSH => ".fsh",
        DBPFEntryLTEXT when EntryTypeClassifier.IsLtext(entry) => ".txt",
        DBPFEntryUI => ".ui.txt",
        DBPFEntryEXMP exmp => exmp.IsCohort ? ".cohort" : ".exmp",
        _ when entry.TGI.TypeID == EntryTypeIds.S3D => ".s3d",
        _ when RadioStationPack.IsAudioType(entry.TGI.TypeID) => ".mp3",
        _ when entry.TGI.TypeID is RadioStationPack.TypeSongList or RadioStationPack.TypeStationName => ".txt",
        _ when entry.TGI.TypeID == RadioStationPack.TypeLogo => LogoExtension(entry),
        _ when EntryTypeClassifier.IsLtextWavXaType(entry.TGI) => SharedTypeExtension(entry),
        _ => ".bin",
    };

    private static string LogoExtension(DBPFEntry entry)
    {
        try
        {
            return RadioStationPack.ImageExtension(RawEntryBytes.GetDecompressed(entry)) ?? ".bin";
        }
        catch
        {
            return ".bin";
        }
    }

    /// <summary>For the Type ID that WAV, LTEXT, LEV and XA share: told apart by the bytes.</summary>
    private static string SharedTypeExtension(DBPFEntry entry)
    {
        try
        {
            var bytes = RawEntryBytes.GetDecompressed(entry);
            return EntryTypeClassifier.LooksLikeRiffWav(bytes) ? ".wav"
                : LevCodec.LooksLikeLev(bytes) ? ".lev"
                : EntryTypeClassifier.TryDecodeAsLtext(bytes) is not null ? ".ltext"
                : ".bin";
        }
        catch
        {
            return ".bin";
        }
    }

    public static string FileNameFor(DBPFEntry entry) => BaseFileName(entry) + ExtensionFor(entry);

    /// <summary>
    /// Writes one entry's raw (decompressed) bytes to <paramref name="filePath"/>.
    ///
    /// <para>
    /// LTEXT is special-cased to write its decoded plain text (UTF-8) instead of the raw
    /// on-disk bytes: an LTEXT entry's raw layout is a 2-byte character count plus a 2-byte
    /// 0x1000 control marker in front of the actual UTF-16LE string, not plain text, so
    /// writing those raw bytes to a file named ".txt" would produce garbage bytes up front.
    /// Every other exported format is either meant to be opened by a dedicated tool, or -
    /// UI's case - is already stored as plain UTF-8 text on disk. For a readable dump of
    /// formats that are still genuinely binary on disk (Exemplar/Cohort above all), see
    /// <see cref="MainWindowViewModel.ExportSelectedEntriesReadable"/> instead, which
    /// decodes the whole property list by name/value rather than just the payload bytes.
    /// </para>
    /// </summary>
    public static void ExportEntryTo(DBPFEntry entry, string filePath)
    {
        if (entry is DBPFEntryLTEXT && EntryTypeClassifier.ReadLtext(entry) is { } text)
        {
            File.WriteAllText(filePath, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            return;
        }

        var bytes = RawEntryBytes.GetDecompressed(entry) ?? Array.Empty<byte>();
        File.WriteAllBytes(filePath, bytes);
    }

    /// <summary>
    /// Writes one entry's raw bytes plus its <c>.TGI</c> sidecar file into
    /// <paramref name="folder"/>, using the standard <c>TTTTTTTT-GGGGGGGG-IIIIIIII</c> name.
    /// </summary>
    /// <returns>The written file's path.</returns>
    public static string ExportEntryWithSidecar(DBPFEntry entry, string folder)
    {
        var baseName = BaseFileName(entry);
        var filePath = Path.Combine(folder, baseName + ExtensionFor(entry));
        ExportEntryTo(entry, filePath);

        var tgi = entry.TGI;
        var tgiPath = Path.Combine(folder, baseName + ".TGI");
        File.WriteAllText(tgiPath, $"{tgi.TypeID:X8}\r\n{tgi.GroupID:X8}\r\n{tgi.InstanceID:X8}\r\n");

        return filePath;
    }

    /// <summary>
    /// Exports every entry in <paramref name="entries"/> into <paramref name="folder"/>,
    /// mirroring Ilive Reader's bulk "Export" ribbon button. Continues past individual
    /// failures (e.g. an entry that fails to decompress) instead of aborting the whole
    /// batch, returning counts of successes/failures for the caller to report.
    /// </summary>
    public static (int Succeeded, int Failed) ExportAll(IEnumerable<DBPFEntry> entries, string folder)
    {
        var succeeded = 0;
        var failed = 0;

        foreach (var entry in entries)
        {
            try
            {
                ExportEntryWithSidecar(entry, folder);
                succeeded++;
            }
            catch
            {
                failed++;
            }
        }

        return (succeeded, failed);
    }
}
