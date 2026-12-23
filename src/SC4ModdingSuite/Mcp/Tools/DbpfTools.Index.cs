using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using csDBPF;
using SC4ModdingSuite.Models;

namespace SC4ModdingSuite.Mcp.Tools;

/// <summary>The index of a whole Plugins folder.</summary>
internal static partial class DbpfTools
{
    private static void RegisterIndexTools(ToolRegistry registry)
    {
        registry.Register(new ToolDefinition(
            "index_plugins",
            "Recursively scans a Plugins folder for DBPF packages (.dat/.SC4Lot/.SC4Model/.SC4Desc) and writes a persistent JSONL index of every Exemplar/Cohort entry's TGI, name, class, and property IDs, cached under ~/.cache/sc4-mcp-server/indexes/. Re-run after adding/removing files.",
            ToolHelpers.Schema(("pluginsPath", "string", "Absolute path to the Plugins folder to index.", true)),
            IndexPlugins));

        registry.Register(new ToolDefinition(
            "index_status",
            "Reports whether a Plugins folder already has a persistent index, when it was built, how many entries it covers, and whether it looks stale (a file changed since indexing).",
            ToolHelpers.Schema(("pluginsPath", "string", "Absolute path to the Plugins folder.", true)),
            IndexStatus));

        registry.Register(new ToolDefinition(
            "search_index",
            "Searches a previously built index (see index_plugins) by TGI substring, resource kind, exemplar name substring, object class, or property ID - without rescanning the folder.",
            ToolHelpers.Schema(
                ("pluginsPath", "string", "Absolute path to the indexed Plugins folder.", true),
                ("tgiContains", "string", "Substring match against \"TTTTTTTT-GGGGGGGG-IIIIIIII\".", false),
                ("nameContains", "string", "Case-insensitive substring match against the Exemplar's own name property.", false),
                ("hasPropertyId", "string", "Only entries that have this property ID (hex).", false),
                ("packagePathContains", "string", "Substring match against the containing package's own file path.", false),
                ("limit", "number", "Maximum results to return (default 100).", false)),
            SearchIndex));
    }

    // ---------------------------------------------------------------
    // index_plugins / index_status / search_index
    // ---------------------------------------------------------------

    private static readonly string[] IndexableExtensions = { ".dat", ".sc4lot", ".sc4model", ".sc4desc" };

    private static string GetIndexCacheDir() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache", "sc4-mcp-server", "indexes");

    /// <summary>Same idea as dbpf-mcp's own index cache naming - one file per distinct Plugins path, named from a stable hash of the full path so it survives re-runs and doesn't collide across different folders.</summary>
    private static string GetIndexFilePath(string pluginsPath)
    {
        var normalized = Path.GetFullPath(pluginsPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(normalized)))[..16];
        return Path.Combine(GetIndexCacheDir(), $"{hash}.jsonl");
    }

    private static JsonNode IndexPlugins(JsonNode? args)
    {
        var pluginsPath = args?["pluginsPath"]?.GetValue<string>() ?? throw new ArgumentException("Missing required \"pluginsPath\" argument.");
        if (!Directory.Exists(pluginsPath))
        {
            throw new DirectoryNotFoundException($"No such folder: {pluginsPath}");
        }

        var files = IndexableFiles(pluginsPath).ToList();

        var indexPath = GetIndexFilePath(pluginsPath);
        Directory.CreateDirectory(GetIndexCacheDir());

        var entryCount = 0;
        var packageCount = 0;
        var errorCount = 0;

        using (var writer = new StreamWriter(indexPath, append: false))
        {
            foreach (var filePath in files)
            {
                DbpfService fileService;
                try
                {
                    fileService = OpenPackage(filePath);
                }
                catch (Exception ex)
                {
                    McpHttpServer.Log($"index_plugins: skipping unreadable file {filePath}: {ex.Message}");
                    errorCount++;
                    continue;
                }

                packageCount++;
                foreach (var entry in fileService.Entries)
                {
                    writer.WriteLine(IndexRecord(entry, filePath).ToJsonString());
                    entryCount++;
                }
            }
        }

        return new JsonObject
        {
            ["pluginsPath"] = Path.GetFullPath(pluginsPath),
            ["indexFile"] = indexPath,
            ["packagesIndexed"] = packageCount,
            ["packagesSkipped"] = errorCount,
            ["entriesIndexed"] = entryCount,
            ["indexedAt"] = DateTimeOffset.UtcNow.ToString("O"),
        };
    }

    private static IEnumerable<string> IndexableFiles(string pluginsPath) =>
        Directory.EnumerateFiles(pluginsPath, "*", SearchOption.AllDirectories)
            .Where(f => IndexableExtensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase));

    /// <summary>One line of the index: what <see cref="SearchIndex"/> can search by.</summary>
    private static JsonObject IndexRecord(DBPFEntry entry, string filePath)
    {
        var record = new JsonObject
        {
            ["packagePath"] = filePath,
            ["tgi"] = ToolHelpers.TgiText(entry.TGI),
            ["classifiedType"] = KnownFormats.TryGetName(entry.TGI.TypeID) ?? entry.TGI.GetEntryType().ToString(),
        };

        if (entry is DBPFEntryEXMP exmp)
        {
            try
            {
                entry.Decode();
                var parsed = ExemplarBinaryParser.Parse(RawEntryBytes.GetDecompressed(entry));
                var nameProp = parsed.Properties.FirstOrDefault(IsNameProperty);
                record["isCohort"] = exmp.IsCohort;
                record["name"] = nameProp is not null ? string.Join(", ", nameProp.Values) : null;
                record["propertyIds"] = new JsonArray(parsed.Properties.Select(p => (JsonNode)JsonValue.Create($"0x{p.Id:X8}")!).ToArray());
            }
            catch (Exception ex)
            {
                McpHttpServer.Log($"index_plugins: couldn't decode Exemplar {ToolHelpers.TgiText(entry.TGI)} in {filePath}: {ex.Message}");
            }
        }

        return record;
    }

    private static JsonNode IndexStatus(JsonNode? args)
    {
        var pluginsPath = args?["pluginsPath"]?.GetValue<string>() ?? throw new ArgumentException("Missing required \"pluginsPath\" argument.");
        var indexPath = GetIndexFilePath(pluginsPath);

        if (!File.Exists(indexPath))
        {
            return new JsonObject
            {
                ["pluginsPath"] = Path.GetFullPath(pluginsPath),
                ["indexed"] = false,
                ["message"] = "No index yet - run index_plugins first.",
            };
        }

        var indexWriteTime = File.GetLastWriteTimeUtc(indexPath);
        var lineCount = File.ReadLines(indexPath).Count();

        var stale = false;
        if (Directory.Exists(pluginsPath))
        {
            stale = IndexableFiles(pluginsPath).Any(f => File.GetLastWriteTimeUtc(f) > indexWriteTime);
        }

        return new JsonObject
        {
            ["pluginsPath"] = Path.GetFullPath(pluginsPath),
            ["indexed"] = true,
            ["indexFile"] = indexPath,
            ["indexedAt"] = indexWriteTime.ToString("O"),
            ["entryCount"] = lineCount,
            ["stale"] = stale,
        };
    }

    private static JsonNode SearchIndex(JsonNode? args)
    {
        var pluginsPath = args?["pluginsPath"]?.GetValue<string>() ?? throw new ArgumentException("Missing required \"pluginsPath\" argument.");
        var indexPath = GetIndexFilePath(pluginsPath);
        if (!File.Exists(indexPath))
        {
            throw new InvalidOperationException($"No index for {pluginsPath} yet - run index_plugins first.");
        }

        var tgiContains = args?["tgiContains"]?.GetValue<string>();
        var nameContains = args?["nameContains"]?.GetValue<string>();
        var hasPropertyId = args?["hasPropertyId"]?.GetValue<string>();
        var hasPropertyIdNormalized = hasPropertyId is not null ? $"0x{ToolHelpers.ParseHex(hasPropertyId, "hasPropertyId"):X8}" : null;
        var packagePathContains = args?["packagePathContains"]?.GetValue<string>();
        var limit = (int?)args?["limit"]?.GetValue<double>() ?? 100;

        var results = new JsonArray();
        foreach (var line in File.ReadLines(indexPath))
        {
            if (results.Count >= limit)
            {
                break;
            }

            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            var record = JsonNode.Parse(line);
            if (record is null)
            {
                continue;
            }

            if (FieldContains(record, "tgi", tgiContains)
                && FieldContains(record, "name", nameContains)
                && FieldContains(record, "packagePath", packagePathContains)
                && HasProperty(record, hasPropertyIdNormalized))
            {
                results.Add(record);
            }
        }

        return new JsonObject
        {
            ["pluginsPath"] = Path.GetFullPath(pluginsPath),
            ["resultCount"] = results.Count,
            ["results"] = results,
        };
    }

    /// <summary>True if there is nothing to look for, or the field contains it.</summary>
    private static bool FieldContains(JsonNode record, string field, string? text) =>
        text is null || (record[field]?.GetValue<string>() ?? string.Empty).Contains(text, StringComparison.OrdinalIgnoreCase);

    private static bool HasProperty(JsonNode record, string? propertyId) =>
        propertyId is null
        || (record["propertyIds"] is JsonArray ids
            && ids.Any(id => string.Equals(id?.GetValue<string>(), propertyId, StringComparison.OrdinalIgnoreCase)));
}
