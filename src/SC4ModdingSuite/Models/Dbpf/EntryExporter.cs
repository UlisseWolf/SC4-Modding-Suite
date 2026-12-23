using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
        var tgiPath = Path.Combine(folder, baseName + SidecarExtension);
        File.WriteAllText(tgiPath, $"{tgi.TypeID:X8}\r\n{tgi.GroupID:X8}\r\n{tgi.InstanceID:X8}\r\n");

        return filePath;
    }

    private const string SidecarExtension = ".TGI";
    private const string ReadableExtension = ".readable.txt";

    /// <summary>The files that <see cref="ExportAll"/> would replace in <paramref name="folder"/>.</summary>
    public static IReadOnlyList<string> ExistingFiles(IEnumerable<DBPFEntry> entries, string folder) =>
        Existing(entries.SelectMany(FileNamesFor), folder);

    private static IEnumerable<string> FileNamesFor(DBPFEntry entry)
    {
        try
        {
            return new[] { FileNameFor(entry), BaseFileName(entry) + SidecarExtension };
        }
        catch
        {
            return Array.Empty<string>(); // Its data can't be read: the export counts it as failed and writes nothing.
        }
    }

    /// <summary>The files that <see cref="ExportAllReadable"/> would replace in <paramref name="folder"/>.</summary>
    public static IReadOnlyList<string> ExistingReadableFiles(IEnumerable<DBPFEntry> entries, string folder) =>
        Existing(entries.Select(e => BaseFileName(e) + ReadableExtension), folder);

    private static List<string> Existing(IEnumerable<string> fileNames, string folder) =>
        fileNames.Distinct().Select(name => Path.Combine(folder, name)).Where(File.Exists).ToList();

    /// <summary>
    /// Exports every entry in <paramref name="entries"/> into <paramref name="folder"/>,
    /// mirroring Ilive Reader's bulk "Export" ribbon button. Continues past individual
    /// failures (e.g. an entry that fails to decompress) instead of aborting the whole
    /// batch, returning counts of successes/failures for the caller to report. An entry with
    /// the same TGI as one already exported counts as a failure: it would replace its file.
    /// </summary>
    /// <exception cref="IOException">Files would be replaced and <paramref name="overwrite"/> is false; nothing was written.</exception>
    public static (int Succeeded, int Failed) ExportAll(IReadOnlyCollection<DBPFEntry> entries, string folder, bool overwrite)
    {
        ThrowIfAny(ExistingFiles(entries, folder), overwrite);
        return ExportEach(entries, entry => ExportEntryWithSidecar(entry, folder));
    }

    /// <summary>Like <see cref="ExportAll"/>, but writes the text that <paramref name="describe"/> gives for each entry.</summary>
    public static (int Succeeded, int Failed) ExportAllReadable(
        IReadOnlyCollection<DBPFEntry> entries, string folder, Func<DBPFEntry, string> describe, bool overwrite)
    {
        ThrowIfAny(ExistingReadableFiles(entries, folder), overwrite);
        return ExportEach(entries, entry => File.WriteAllText(Path.Combine(folder, BaseFileName(entry) + ReadableExtension), describe(entry)));
    }

    private static void ThrowIfAny(IReadOnlyList<string> existing, bool overwrite)
    {
        if (existing.Count > 0 && !overwrite)
        {
            throw new IOException($"{existing.Count} file(s) already exist, for example {existing[0]}. Nothing was exported.");
        }
    }

    private static (int Succeeded, int Failed) ExportEach(IEnumerable<DBPFEntry> entries, Action<DBPFEntry> export)
    {
        var succeeded = 0;
        var failed = 0;
        var exported = new HashSet<string>();

        foreach (var entry in entries)
        {
            try
            {
                if (!exported.Add(BaseFileName(entry)))
                {
                    failed++;
                    continue;
                }

                export(entry);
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
