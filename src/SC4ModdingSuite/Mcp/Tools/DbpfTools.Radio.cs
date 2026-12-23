using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using csDBPF;
using SC4ModdingSuite.Models;

namespace SC4ModdingSuite.Mcp.Tools;

/// <summary>SC4Radio-Station packs - see <see cref="RadioStationPack"/>.</summary>
internal static partial class DbpfTools
{
    private static void RegisterRadioTools(ToolRegistry registry)
    {
        registry.Register(new ToolDefinition(
            "read_radio_pack",
            "Reads an SC4Radio-Station station pack (.sc4radio): every song, DJ announcement, jingle and commercial with its file name, ID3 title/artist/album/track and length, the logo format, and any problem that would stop the DLL from playing part of it.",
            ToolHelpers.Schema(("path", "string", "Absolute path to the .sc4radio file.", true)),
            ReadRadioPack));

        registry.Register(new ToolDefinition(
            "create_radio_pack",
            "Packs an SC4Radio-Station radio station folder into one .sc4radio file: the MP3 files directly inside (music), those in its DJ, Jingle and Commercials subfolders, and its logo (logo.png or the first image). Same layout as the DLL's make_station_dat.py.",
            ToolHelpers.Schema(
                ("folder", "string", "Absolute path to the station folder (its name is the station name).", true),
                ("outputPath", "string", "Absolute path of the .sc4radio file to write (default: <folder>/../dist/<Station>/<Station>.sc4radio, ready to zip).", false),
                ("overwrite", "boolean", "Replace an existing file at outputPath (default false).", false)),
            CreateRadioPack));
    }

    private static JsonNode ReadRadioPack(JsonNode? args)
    {
        var path = ToolHelpers.RequirePath(args);
        var service = OpenPackage(path);
        var songListEntry = service.Entries.FirstOrDefault(e => e.TGI.TypeID == RadioStationPack.TypeSongList && e.TGI.GroupID == RadioStationPack.Group);
        var songList = songListEntry is null ? null : RawEntryBytes.GetDecompressed(songListEntry);
        var names = RadioStationPack.ParseSongList(songList);
        var nameEntry = service.Entries.FirstOrDefault(e => e.TGI.TypeID == RadioStationPack.TypeStationName && e.TGI.GroupID == RadioStationPack.Group);
        var stationName = nameEntry is null ? null : System.Text.Encoding.UTF8.GetString(RawEntryBytes.GetDecompressed(nameEntry) ?? Array.Empty<byte>()).Trim();

        var audio = new JsonArray();
        string? logo = null;
        foreach (var entry in service.Entries.OrderBy(e => e.TGI.InstanceID))
        {
            var type = entry.TGI.TypeID;
            if (type == RadioStationPack.TypeLogo)
            {
                logo = RadioStationPack.ImageExtension(RawEntryBytes.GetDecompressed(entry))?.TrimStart('.') ?? "unknown";
            }

            if (!RadioStationPack.IsAudioType(type))
            {
                continue;
            }

            audio.Add(DescribeRadioAudio(entry, names));
        }

        var packEntries = service.Entries
            .Where(e => RadioStationPack.IsPackType(e.TGI.TypeID))
            .Select(e => new RadioStationPack.PackEntry(e.TGI.TypeID, e.TGI.GroupID, e.TGI.InstanceID, e.IsCompressed, e.ByteData?.Length ?? 0))
            .ToList();

        return new JsonObject
        {
            ["path"] = path,
            ["station"] = stationName ?? Path.GetFileNameWithoutExtension(path),
            ["stationNameStored"] = stationName is not null,
            ["counts"] = new JsonObject
            {
                ["songs"] = audio.Count(a => a?["kind"]?.GetValue<string>() == "Music"),
                ["dj"] = audio.Count(a => a?["kind"]?.GetValue<string>() == "DJ"),
                ["jingles"] = audio.Count(a => a?["kind"]?.GetValue<string>() == "Jingle"),
                ["commercials"] = audio.Count(a => a?["kind"]?.GetValue<string>() == "Commercial"),
            },
            ["logo"] = logo,
            ["audio"] = audio,
            ["problems"] = new JsonArray(RadioStationPack.Validate(packEntries, songList).Select(p => (JsonNode?)p).ToArray()),
        };
    }

    private static JsonObject DescribeRadioAudio(DBPFEntry entry, IReadOnlyDictionary<uint, string> names)
    {
        var bytes = RawEntryBytes.GetDecompressed(entry) ?? Array.Empty<byte>();
        var kind = RadioStationPack.Kinds.First(k => k.Type == entry.TGI.TypeID).Kind;
        var item = new JsonObject
        {
            ["kind"] = kind.ToString(),
            ["instance"] = $"{entry.TGI.InstanceID:X8}",
            ["fileName"] = names.GetValueOrDefault(entry.TGI.InstanceID),
            ["sizeBytes"] = bytes.Length,
            ["compressed"] = entry.IsCompressed,
        };
        if (RadioStationPack.LooksLikeMp3(bytes))
        {
            var info = RadioStationPack.ReadMp3Info(bytes);
            item["title"] = info.Title;
            item["artist"] = info.Artist;
            item["album"] = info.Album;
            item["track"] = info.Track;
            item["seconds"] = info.Duration is { } d ? Math.Round(d.TotalSeconds) : null;
            item["bitrateKbps"] = info.BitrateKbps;
        }
        else
        {
            item["notMp3"] = true;
        }

        return item;
    }

    private static JsonNode CreateRadioPack(JsonNode? args)
    {
        var folder = args?["folder"]?.GetValue<string>() ?? throw new ArgumentException("Missing required \"folder\" argument.");
        folder = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var station = Path.GetFileName(folder);
        var outputPath = args?["outputPath"]?.GetValue<string>()
                         ?? RadioStationPack.DefaultOutputPath(folder, Path.Combine(Path.GetDirectoryName(folder) ?? folder, "dist"));

        if (File.Exists(outputPath) && args?["overwrite"]?.GetValue<bool>() != true)
        {
            throw new InvalidOperationException($"{outputPath} already exists: pass overwrite=true to replace it.");
        }

        var result = RadioStationPack.CreateFromFolder(folder, outputPath, bytes => RadioLogo.Normalize(bytes).Bytes);
        var counts = new JsonObject();
        foreach (var (label, count) in result.Counts)
        {
            counts[label] = count;
        }

        return new JsonObject
        {
            ["outputPath"] = result.Path,
            ["counts"] = counts,
            ["logo"] = result.Logo,
            ["sizeBytes"] = result.Size,
            ["warnings"] = new JsonArray(result.Warnings.Select(w => (JsonNode?)w).ToArray()),
            ["note"] = "Install the pack in its own folder of Plugins\\160-radio-stations\\" + station + "\\ (the only folder SC4Radio-Station 1.3.0 reads), or ship it with sc4pac (subfolder 160-radio-stations).",
        };
    }
}
