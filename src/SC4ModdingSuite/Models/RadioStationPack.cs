using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace SC4ModdingSuite.Models;

/// <summary>
/// Station packs (<c>.sc4radio</c>) of the SC4Radio-Station DLL
/// (https://github.com/UlisseWolf/SC4Radio-Station): a whole radio station - songs, DJ
/// announcements, jingles, commercials and logo - in one DBPF 1.0 file. The DLL plays
/// the MP3 entries straight from the file, so they must stay uncompressed.
///
/// <code>
/// 0x5AD10CA0 / 0x5AD10CA3 / 1..n   music (MP3 files as they are)
/// 0x5AD10CA4 / 0x5AD10CA3 / n..    DJ announcements
/// 0x5AD10CA5 / 0x5AD10CA3 / n..    jingles
/// 0x5AD10CA6 / 0x5AD10CA3 / n..    commercials      (instances unique across the four kinds)
/// 0x5AD10CA1 / 0x5AD10CA3 / 0      song list, UTF-8 lines "&lt;instance hex&gt;\t&lt;file name&gt;"
/// 0x5AD10CA2 / 0x5AD10CA3 / 0      the logo image (PNG, JPEG, BMP or GIF)
/// 0x5AD10CA7 / 0x5AD10CA3 / 0      the station name, UTF-8 (DLL 1.3.0+: used for packs installed by
///                                  sc4pac, whose folder name is not the station name)
/// </code>
///
/// The song list gives every audio entry its file name; the DLL uses the name for the
/// game's playlist, so an audio entry missing from the list plays as "Song N".
///
/// <para>
/// Confidence: <b>probable</b>. Follows the DLL's own layout; not checked here on packs made by
/// other tools.
/// </para>
/// </summary>
public static class RadioStationPack
{
    public const string Extension = ".sc4radio";

    public const uint TypeSong = 0x5AD10CA0;
    public const uint TypeSongList = 0x5AD10CA1;
    public const uint TypeLogo = 0x5AD10CA2;
    public const uint Group = 0x5AD10CA3;
    public const uint TypeDj = 0x5AD10CA4;
    public const uint TypeJingle = 0x5AD10CA5;
    public const uint TypeCommercial = 0x5AD10CA6;
    public const uint TypeStationName = 0x5AD10CA7;

    public enum Kind { Music, DJ, Jingle, Commercial }

    /// <summary>Audio kinds with their Type ID and the station subfolder the DLL and the game use for them.</summary>
    public static readonly IReadOnlyList<(Kind Kind, uint Type, string Folder, string Label)> Kinds = new[]
    {
        (Kind.Music, TypeSong, "", "songs"),
        (Kind.DJ, TypeDj, "DJ", "DJ"),
        (Kind.Jingle, TypeJingle, "Jingle", "jingles"),
        (Kind.Commercial, TypeCommercial, "Commercials", "commercials"),
    };

    private static readonly string[] ImageExtensions = { ".png", ".jpg", ".jpeg", ".bmp", ".gif" };

    public static bool IsAudioType(uint type) => type is TypeSong or TypeDj or TypeJingle or TypeCommercial;

    public static bool IsPackType(uint type) => IsAudioType(type) || type is TypeSongList or TypeLogo or TypeStationName;

    public static uint TypeOf(Kind kind) => Kinds.First(k => k.Kind == kind).Type;

    public static bool IsPackPath(string? path) =>
        path is not null && string.Equals(Path.GetExtension(path), Extension, StringComparison.OrdinalIgnoreCase);

    /// <summary>Name shown in the entry list for the pack's Type IDs, or null for any other type.</summary>
    public static string? TryGetTypeName(uint type) => type switch
    {
        TypeSong => "SC4Radio Song (MP3)",
        TypeDj => "SC4Radio DJ (MP3)",
        TypeJingle => "SC4Radio Jingle (MP3)",
        TypeCommercial => "SC4Radio Commercial (MP3)",
        TypeSongList => "SC4Radio Song list",
        TypeLogo => "SC4Radio Logo",
        TypeStationName => "SC4Radio Station name",
        _ => null,
    };

    // ---------------------------------------------------------------
    // Song list
    // ---------------------------------------------------------------

    /// <summary>Reads the song list: instance → file name. Lines without a tab are ignored, like the DLL does.</summary>
    public static SortedDictionary<uint, string> ParseSongList(byte[]? data)
    {
        var names = new SortedDictionary<uint, string>();
        if (data is null || data.Length == 0)
        {
            return names;
        }

        var text = Encoding.UTF8.GetString(data).TrimStart('﻿');
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            var tab = line.IndexOf('\t');
            if (tab <= 0)
            {
                continue;
            }

            if (uint.TryParse(line[..tab].Trim(), System.Globalization.NumberStyles.HexNumber, null, out var instance))
            {
                names[instance] = line[(tab + 1)..];
            }
        }

        return names;
    }

    public static byte[] FormatSongList(IEnumerable<KeyValuePair<uint, string>> names) =>
        Encoding.UTF8.GetBytes(string.Concat(names.OrderBy(n => n.Key).Select(n => $"{n.Key:X8}\t{n.Value}\n")));

    // ---------------------------------------------------------------
    // Content sniffing
    // ---------------------------------------------------------------

    public static bool LooksLikeMp3(byte[]? data) =>
        data is { Length: >= 3 } &&
        ((data[0] == 'I' && data[1] == 'D' && data[2] == '3') || (data[0] == 0xFF && (data[1] & 0xE0) == 0xE0));

    /// <summary>File extension of an image, from its first bytes (null if it is not one of the logo formats).</summary>
    public static string? ImageExtension(byte[]? data)
    {
        if (data is not { Length: >= 4 })
        {
            return null;
        }

        if (data[0] == 0x89 && data[1] == 'P' && data[2] == 'N' && data[3] == 'G') return ".png";
        if (data[0] == 0xFF && data[1] == 0xD8) return ".jpg";
        if (data[0] == 'B' && data[1] == 'M') return ".bmp";
        if (data[0] == 'G' && data[1] == 'I' && data[2] == 'F') return ".gif";
        return null;
    }

    // ---------------------------------------------------------------
    // MP3 information (ID3 tags and length)
    // ---------------------------------------------------------------

    public sealed record Mp3Info(string? Title, string? Artist, string? Album, string? Track,
        int BitrateKbps, int SampleRate, bool Vbr, TimeSpan? Duration);

    /// <summary>What an ID3 tag says; null for what it doesn't.</summary>
    private sealed record Id3Tags(string? Title = null, string? Artist = null, string? Album = null, string? Track = null);

    public static Mp3Info ReadMp3Info(byte[] data)
    {
        var (tags, audioStart) = ReadId3V2(data);

        // ID3v1 at the end, for whatever ID3v2 did not give.
        var audioEnd = data.Length;
        if (data.Length >= Id3V1Size && data.AsSpan(data.Length - Id3V1Size, 3).SequenceEqual("TAG"u8))
        {
            audioEnd -= Id3V1Size;
            var v1 = ReadId3V1(data, audioEnd);
            tags = new Id3Tags(tags.Title ?? v1.Title, tags.Artist ?? v1.Artist, tags.Album ?? v1.Album, tags.Track ?? v1.Track);
        }

        var (bitrate, sampleRate, vbr, duration) = ReadAudioLength(data, audioStart, audioEnd);
        return new Mp3Info(tags.Title, tags.Artist, tags.Album, tags.Track, bitrate, sampleRate, vbr, duration);
    }

    private const int Id3V1Size = 128;
    private const int Id3V2HeaderSize = 10;

    /// <summary>ID3v2 at the start: "ID3", version, revision, flags, 4-byte synchsafe size, then frames.</summary>
    /// <returns>The tags and where the audio begins.</returns>
    private static (Id3Tags Tags, int AudioStart) ReadId3V2(byte[] data)
    {
        var tags = new Id3Tags();
        if (data.Length < Id3V2HeaderSize || !data.AsSpan(0, 3).SequenceEqual("ID3"u8))
        {
            return (tags, 0);
        }

        var version = data[3];
        var flags = data[5];
        var tagSize = Synchsafe(data, 6);
        var hasFooter = (flags & 0x10) != 0;
        var hasExtendedHeader = (flags & 0x40) != 0 && version >= 3;
        var end = Math.Min(data.Length, Id3V2HeaderSize + tagSize);
        var pos = Id3V2HeaderSize;

        if (hasExtendedHeader && pos + 4 <= end)
        {
            // v2.4 size includes itself (synchsafe), v2.3 does not.
            pos += version == 4 ? Synchsafe(data, pos) : 4 + (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(pos, 4));
        }

        var idLength = version == 2 ? 3 : 4;
        var headerLength = version == 2 ? 6 : 10;
        while (pos + headerLength <= end && data[pos] != 0)
        {
            var id = Encoding.ASCII.GetString(data, pos, idLength);
            int size = version switch
            {
                2 => (data[pos + 3] << 16) | (data[pos + 4] << 8) | data[pos + 5],
                4 => Synchsafe(data, pos + 4),
                _ => (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(pos + 4, 4)),
            };
            var body = pos + headerLength;
            if (size <= 0 || body + size > end)
            {
                break;
            }

            tags = id switch
            {
                "TIT2" or "TT2" => tags with { Title = tags.Title ?? DecodeTextFrame(data, body, size) },
                "TPE1" or "TP1" => tags with { Artist = tags.Artist ?? DecodeTextFrame(data, body, size) },
                "TALB" or "TAL" => tags with { Album = tags.Album ?? DecodeTextFrame(data, body, size) },
                "TRCK" or "TRK" => tags with { Track = tags.Track ?? DecodeTextFrame(data, body, size) },
                _ => tags,
            };
            pos = body + size;
        }

        return (tags, Math.Min(data.Length, Id3V2HeaderSize + tagSize + (hasFooter ? Id3V2HeaderSize : 0)));
    }

    /// <summary>The fixed 128 bytes of an ID3v1 tag: "TAG", then 30-byte fields; the track number is the last byte of the comment.</summary>
    private static Id3Tags ReadId3V1(byte[] data, int start)
    {
        var hasTrack = data[start + 125] == 0 && data[start + 126] != 0;
        return new Id3Tags(
            Latin1Field(data, start + 3, 30),
            Latin1Field(data, start + 33, 30),
            Latin1Field(data, start + 63, 30),
            hasTrack ? data[start + 126].ToString() : null);
    }

    private static int Synchsafe(byte[] d, int p) =>
        ((d[p] & 0x7F) << 21) | ((d[p + 1] & 0x7F) << 14) | ((d[p + 2] & 0x7F) << 7) | (d[p + 3] & 0x7F);

    private static string? DecodeTextFrame(byte[] data, int offset, int size)
    {
        if (size < 2)
        {
            return null;
        }

        var encoding = data[offset];
        var bytes = data.AsSpan(offset + 1, size - 1);
        string text;
        if (encoding == 1)
        {
            var utf16 = StripBom(bytes, out var bigEndian);
            text = (bigEndian ? Encoding.BigEndianUnicode : Encoding.Unicode).GetString(utf16);
        }
        else text = encoding switch
        {
            2 => Encoding.BigEndianUnicode.GetString(bytes),
            3 => Encoding.UTF8.GetString(bytes),
            _ => Encoding.Latin1.GetString(bytes),
        };
        text = text.Replace('\0', '/').Trim('/', ' ', '﻿');
        return text.Length == 0 ? null : text;
    }

    private static byte[] StripBom(ReadOnlySpan<byte> bytes, out bool bigEndian)
    {
        bigEndian = bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF;
        var hasBom = bytes.Length >= 2 && ((bytes[0] == 0xFF && bytes[1] == 0xFE) || bigEndian);
        return (hasBom ? bytes[2..] : bytes).ToArray();
    }

    private static string? Latin1Field(byte[] data, int offset, int length)
    {
        var text = Encoding.Latin1.GetString(data, offset, length).TrimEnd('\0', ' ');
        var nul = text.IndexOf('\0');
        if (nul >= 0)
        {
            text = text[..nul];
        }

        return text.Length == 0 ? null : text;
    }

    private static readonly int[,] Bitrates =
    {
        // MPEG-1 Layer III, MPEG-2/2.5 Layer III (kbps)
        { 0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320, 0 },
        { 0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160, 0 },
    };

    private static readonly int[] SampleRates = { 44100, 48000, 32000 };

    /// <summary>
    /// Bitrate, sample rate and length from the first MPEG Layer III frame: the frame count
    /// of a Xing/Info header when there is one, otherwise the size at the first frame's bitrate.
    /// </summary>
    private static (int Bitrate, int SampleRate, bool Vbr, TimeSpan? Duration) ReadAudioLength(byte[] data, int start, int end)
    {
        for (var p = start; p + 4 <= end && p < start + 65536; p++)
        {
            if (data[p] != 0xFF || (data[p + 1] & 0xE0) != 0xE0)
            {
                continue;
            }

            var versionBits = (data[p + 1] >> 3) & 3;  // 3 = MPEG-1, 2 = MPEG-2, 0 = MPEG-2.5
            var layerBits = (data[p + 1] >> 1) & 3;    // 1 = Layer III
            var bitrateIndex = data[p + 2] >> 4;
            var rateIndex = (data[p + 2] >> 2) & 3;
            if (versionBits == 1 || layerBits != 1 || bitrateIndex is 0 or 15 || rateIndex == 3)
            {
                continue;
            }

            var mpeg1 = versionBits == 3;
            var bitrate = Bitrates[mpeg1 ? 0 : 1, bitrateIndex];
            var sampleRate = SampleRates[rateIndex] / (mpeg1 ? 1 : versionBits == 2 ? 2 : 4);
            var samplesPerFrame = mpeg1 ? 1152 : 576;
            var mono = (data[p + 3] >> 6) == 3;

            var side = mpeg1 ? (mono ? 17 : 32) : (mono ? 9 : 17);
            var xing = p + 4 + side;
            if (xing + 12 <= end)
            {
                var tag = Encoding.ASCII.GetString(data, xing, 4);
                if ((tag == "Xing" || tag == "Info") && (data[xing + 7] & 1) != 0)
                {
                    var frames = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(xing + 8, 4));
                    var seconds = (double)frames * samplesPerFrame / sampleRate;
                    var average = seconds > 0 ? (int)Math.Round((end - p) * 8 / seconds / 1000) : bitrate;
                    return (average, sampleRate, tag == "Xing", TimeSpan.FromSeconds(seconds));
                }
            }

            return (bitrate, sampleRate, false, TimeSpan.FromSeconds((end - p) * 8.0 / (bitrate * 1000.0)));
        }

        return (0, 0, false, null);
    }

    // ---------------------------------------------------------------
    // Text for the preview panel
    // ---------------------------------------------------------------

    public static string DescribeAudio(uint type, uint instance, byte[]? data, string? fileName)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"{TryGetTypeName(type)}, instance 0x{instance:X8}");
        sb.AppendLine($"File name: {fileName ?? "(not in the song list: the game shows it as \"Song " + instance + "\")"}");
        sb.AppendLine($"Size: {data?.Length ?? 0:N0} bytes");

        if (data is null || !LooksLikeMp3(data))
        {
            sb.AppendLine();
            sb.AppendLine("This is not an MP3 file: SC4Radio-Station plays only MP3 files from a pack.");
            return sb.ToString();
        }

        var info = ReadMp3Info(data);
        sb.AppendLine();
        sb.AppendLine($"Title:  {info.Title ?? "-"}");
        sb.AppendLine($"Artist: {info.Artist ?? "-"}");
        sb.AppendLine($"Album:  {info.Album ?? "-"}");
        sb.AppendLine($"Track:  {info.Track ?? "-"}");
        if (info.Duration is { } duration)
        {
            sb.AppendLine();
            sb.AppendLine($"Length: {(int)duration.TotalMinutes}:{duration.Seconds:00}");
            sb.AppendLine($"Audio:  {info.BitrateKbps} kbps{(info.Vbr ? " (VBR)" : "")}, {info.SampleRate:N0} Hz");
        }

        sb.AppendLine();
        if (type == TypeSong)
        {
            sb.AppendLine("SC4Radio-Station plays the songs by Track number, then by file name.");
        }

        sb.AppendLine("Use PLAY above to listen.");
        return sb.ToString();
    }

    public sealed record PackEntry(uint Type, uint Group, uint Instance, bool Compressed, long Size);

    /// <summary>Problems that would stop SC4Radio-Station from playing something in the pack.</summary>
    public static List<string> Validate(IReadOnlyCollection<PackEntry> entries, byte[]? songListBytes)
    {
        var problems = new List<string>();
        var audio = entries.Where(e => IsAudioType(e.Type)).ToList();
        var names = ParseSongList(songListBytes);

        foreach (var e in audio.Where(e => e.Group != Group))
        {
            problems.Add($"0x{e.Type:X8}/0x{e.Group:X8}/0x{e.Instance:X8}: wrong Group ID, the DLL ignores it (use 0x{Group:X8}).");
        }

        foreach (var e in audio.Where(e => e.Compressed))
        {
            problems.Add($"Instance 0x{e.Instance:X8} is compressed: it is saved uncompressed, as the DLL needs.");
        }

        foreach (var dup in audio.GroupBy(e => e.Instance).Where(g => g.Count() > 1))
        {
            problems.Add($"Instance 0x{dup.Key:X8} is used by {dup.Count()} audio entries: instances must be unique across songs, DJ, jingles and commercials.");
        }

        if (audio.Count > 0 && songListBytes is null)
        {
            problems.Add("No song list (0x5AD10CA1): the songs play as \"Song 1\", \"Song 2\"...");
        }

        foreach (var e in audio.Where(e => !names.ContainsKey(e.Instance)))
        {
            problems.Add($"Instance 0x{e.Instance:X8} is not in the song list.");
        }

        foreach (var instance in names.Keys.Where(i => audio.All(e => e.Instance != i)))
        {
            problems.Add($"Song list line {instance:X8} ({names[instance]}) has no audio entry.");
        }

        if (entries.All(e => e.Type != TypeStationName))
        {
            problems.Add("No station name (0x5AD10CA7): installed by sc4pac, the station is named after the .sc4radio file.");
        }

        if (audio.All(e => e.Type != TypeSong))
        {
            problems.Add("No music (0x5AD10CA0): the station has nothing to play between clips.");
        }

        return problems;
    }

    /// <summary>First instance after every audio entry and song list line, so new songs keep the order of the file.</summary>
    public static uint NextInstance(IEnumerable<uint> used)
    {
        var max = used.DefaultIfEmpty(0u).Max();
        return max == uint.MaxValue ? throw new InvalidOperationException("No free instance left.") : max + 1;
    }

    // ---------------------------------------------------------------
    // Creating a pack from a station folder (same as make_station_dat.py)
    // ---------------------------------------------------------------

    public sealed record CreateResult(string Path, IReadOnlyDictionary<string, int> Counts, string? Logo, long Size, IReadOnlyList<string> Warnings);

    /// <summary>
    /// Packs a station folder: the MP3 files directly inside (music), those in its DJ,
    /// Jingle and Commercials subfolders, and its logo (logo.png, or the first image).
    /// Files are taken in natural name order; instances start at 1. <paramref name="prepareLogo"/>
    /// can convert the logo bytes (the app passes <see cref="RadioLogo"/> to resize it).
    /// </summary>
    public static CreateResult CreateFromFolder(string folder, string outputPath, Func<byte[], byte[]>? prepareLogo = null)
    {
        if (!Directory.Exists(folder))
        {
            throw new DirectoryNotFoundException($"No such folder: {folder}");
        }

        var entries = new List<(uint Type, uint Instance, byte[] Data)>();
        var names = new List<KeyValuePair<uint, string>>();
        var counts = new Dictionary<string, int>();
        var warnings = new List<string>();
        uint instance = 0;

        foreach (var (_, type, sub, label) in Kinds)
        {
            var dir = sub.Length == 0 ? folder : FindSubfolder(folder, sub);
            var files = dir is null ? new List<string>() : Mp3Files(dir);
            foreach (var file in files)
            {
                var data = File.ReadAllBytes(file);
                if (!LooksLikeMp3(data))
                {
                    warnings.Add($"{Path.GetFileName(file)} does not look like an MP3 file.");
                }

                instance++;
                entries.Add((type, instance, data));
                names.Add(new(instance, Path.GetFileName(file)));
            }

            counts[label] = files.Count;
        }

        if (counts["songs"] == 0)
        {
            throw new InvalidOperationException($"No MP3 files directly in {folder}.");
        }

        entries.Add((TypeSongList, 0, FormatSongList(names)));
        entries.Add((TypeStationName, 0, Encoding.UTF8.GetBytes(new DirectoryInfo(folder).Name)));

        var logo = FindLogo(folder);
        if (logo is not null)
        {
            var logoBytes = File.ReadAllBytes(logo);
            entries.Add((TypeLogo, 0, prepareLogo is null ? logoBytes : prepareLogo(logoBytes)));
        }

        WritePack(outputPath, entries);
        return new CreateResult(outputPath, counts, logo is null ? null : Path.GetFileName(logo), new FileInfo(outputPath).Length, warnings);
    }

    /// <summary>Writes a DBPF 1.0 file with index 7.0, nothing compressed - the layout the DLL reads.</summary>
    public static void WritePack(string path, IReadOnlyList<(uint Type, uint Instance, byte[] Data)> entries)
    {
        ProtectedFileNames.ThrowIfReplacing(path);

        const int headerSize = 0x60;
        long total = headerSize + entries.Sum(e => (long)e.Data.Length) + entries.Count * 20L;
        if (total >= uint.MaxValue)
        {
            throw new InvalidOperationException("The station is too large for one file (4 GB): split it into two stations.");
        }

        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tempPath = path + ".tmp";
        using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write))
        {
            var header = new byte[headerSize];
            "DBPF"u8.CopyTo(header);
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(0x04), 1);  // file version 1.0
            var indexOffset = headerSize + entries.Sum(e => (long)e.Data.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(0x20), 7);  // index 7.0
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(0x24), (uint)entries.Count);
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(0x28), (uint)indexOffset);
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(0x2C), (uint)(entries.Count * 20));
            stream.Write(header);

            foreach (var e in entries)
            {
                stream.Write(e.Data);
            }

            var record = new byte[20];
            long offset = headerSize;
            foreach (var e in entries)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(0), e.Type);
                BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(4), Group);
                BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(8), e.Instance);
                BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(12), (uint)offset);
                BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(16), (uint)e.Data.Length);
                stream.Write(record);
                offset += e.Data.Length;
            }
        }

        File.Move(tempPath, path, overwrite: true);
    }

    /// <summary>Where a pack for <paramref name="folder"/> goes: &lt;output&gt;\&lt;Station&gt;\&lt;Station&gt;.sc4radio (SC4Radio-Station 1.3.0: one station per folder of Plugins\160-radio-stations).</summary>
    public static string DefaultOutputPath(string folder, string outputRoot)
    {
        var station = new DirectoryInfo(folder).Name;
        return Path.Combine(outputRoot, station, station + Extension);
    }

    private static string? FindSubfolder(string folder, string name) =>
        Directory.EnumerateDirectories(folder).FirstOrDefault(d => string.Equals(Path.GetFileName(d), name, StringComparison.OrdinalIgnoreCase));

    private static List<string> Mp3Files(string folder) =>
        Directory.EnumerateFiles(folder)
            .Where(f => string.Equals(Path.GetExtension(f), ".mp3", StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => Path.GetFileName(f), NaturalComparer.Instance)
            .ToList();

    private static string? FindLogo(string folder)
    {
        var logo = Directory.EnumerateFiles(folder).FirstOrDefault(f => string.Equals(Path.GetFileName(f), "logo.png", StringComparison.OrdinalIgnoreCase));
        if (logo is not null)
        {
            return logo;
        }

        var files = Directory.EnumerateFiles(folder).OrderBy(f => Path.GetFileName(f), NaturalComparer.Instance).ToList();
        return ImageExtensions
            .Select(ext => files.FirstOrDefault(f => string.Equals(Path.GetExtension(f), ext, StringComparison.OrdinalIgnoreCase)))
            .FirstOrDefault(f => f is not null);
    }

    /// <summary>"2 - x" before "10 - x": digit runs compare as numbers, the rest ignoring case.</summary>
    public sealed class NaturalComparer : IComparer<string>
    {
        public static readonly NaturalComparer Instance = new();

        public int Compare(string? a, string? b)
        {
            a ??= string.Empty;
            b ??= string.Empty;
            int i = 0, j = 0;
            while (i < a.Length && j < b.Length)
            {
                if (char.IsAsciiDigit(a[i]) && char.IsAsciiDigit(b[j]))
                {
                    var si = i;
                    var sj = j;
                    while (i < a.Length && char.IsAsciiDigit(a[i])) i++;
                    while (j < b.Length && char.IsAsciiDigit(b[j])) j++;
                    var na = a[si..i].TrimStart('0');
                    var nb = b[sj..j].TrimStart('0');
                    var c = na.Length != nb.Length ? na.Length.CompareTo(nb.Length) : string.CompareOrdinal(na, nb);
                    if (c != 0) return c;
                }
                else
                {
                    var c = char.ToLowerInvariant(a[i]).CompareTo(char.ToLowerInvariant(b[j]));
                    if (c != 0) return c;
                    i++;
                    j++;
                }
            }

            return (a.Length - i).CompareTo(b.Length - j);
        }
    }
}
