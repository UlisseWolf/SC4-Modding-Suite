using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using csDBPF;
using SC4ModdingSuite.Models;

namespace SC4ModdingSuite.Mcp.Tools;

/// <summary>Tools that create or change a package.</summary>
internal static partial class DbpfTools
{
    private static void RegisterWriteTools(ToolRegistry registry)
    {
        registry.Register(new ToolDefinition(
            "write_exemplars",
            "Creates a new (or merges into an existing) DBPF package with new Exemplar/Cohort entries and caller-specified properties. Property type is inferred from a supplied property registry, or declared explicitly (explicit always wins).",
            ToolHelpers.Schema(
                ("entries", "array", "Array of {tgi|type/group/instance, isCohort, properties: [{id, type?, values}]}.", true),
                ("outputPath", "string", "Where to write the package.", true),
                ("overwrite", "boolean", "Replace an existing file at outputPath entirely (default false).", false),
                ("merge", "boolean", "Keep existing entries at outputPath not addressed by this call, replacing/appending by TGI (default false).", false),
                ("compressed", "boolean", "QFS-compress new entries (default true).", false),
                ("propertyRegistryPath", "string", "Optional new_properties.xml path, for inferring property types from IDs.", false)),
            WriteExemplars));

        registry.Register(new ToolDefinition(
            "write_ltext",
            "Creates a new (or merges into an existing) DBPF package with new LTEXT (localizable text) entries.",
            ToolHelpers.Schema(
                ("entries", "array", "Array of {tgi|type/group/instance, text}.", true),
                ("outputPath", "string", "Where to write the package.", true),
                ("overwrite", "boolean", "Replace an existing file at outputPath entirely (default false).", false),
                ("merge", "boolean", "Keep existing entries at outputPath not addressed by this call, replacing/appending by TGI (default false).", false)),
            WriteLtext));

        registry.Register(new ToolDefinition(
            "write_raw_entries",
            "Writes arbitrary bytes to any TGI with no format decoding - for entry kinds without a dedicated encoder here (KEYCFG, TAB, RUL, EFFDIR, PNG, FSH, ...). Bytes are supplied as a base64 string.",
            ToolHelpers.Schema(
                ("entries", "array", "Array of {tgi|type/group/instance, base64Bytes}.", true),
                ("outputPath", "string", "Where to write the package.", true),
                ("overwrite", "boolean", "Replace an existing file at outputPath entirely (default false).", false),
                ("merge", "boolean", "Keep existing entries at outputPath not addressed by this call, replacing/appending by TGI (default false).", false),
                ("compressed", "boolean", "QFS-compress new entries (default true).", false)),
            WriteRawEntries));
    }

    // ---------------------------------------------------------------
    // Write tools - see PrepareOutputPackage's own doc comment for the shared
    // create/merge/overwrite semantics every one of these follows.
    // ---------------------------------------------------------------

    /// <summary>
    /// Opens or creates the package every write_* tool saves into, matching dbpf-mcp's own
    /// documented outputPath/overwrite/merge semantics exactly:
    /// <list type="bullet">
    /// <item><description>No file at <paramref name="outputPath"/> yet - starts a fresh, empty package regardless of <paramref name="overwrite"/>/<paramref name="merge"/>.</description></item>
    /// <item><description><paramref name="merge"/> true - opens the existing file, so already-present entries this call doesn't touch survive; entries this call does address (same TGI) get replaced.</description></item>
    /// <item><description><paramref name="overwrite"/> true (and merge false) - starts a fresh, empty package, discarding whatever was there.</description></item>
    /// <item><description>Neither - refuses, rather than silently clobbering a file the caller may not have meant to replace.</description></item>
    /// </list>
    /// </summary>
    private static DbpfService PrepareOutputPackage(string outputPath, bool overwrite, bool merge)
    {
        var service = new DbpfService();

        if (File.Exists(outputPath))
        {
            if (merge)
            {
                service.Open(outputPath);
            }
            else if (overwrite)
            {
                service.CreateNew();
            }
            else
            {
                throw new InvalidOperationException(
                    $"{outputPath} already exists - pass \"overwrite\": true to replace it entirely, or \"merge\": true to keep its other entries.");
            }
        }
        else
        {
            service.CreateNew();
        }

        return service;
    }

    private static void AddEntryToPackage(DbpfService service, DBPFEntry entry) =>
        DbpfFileFixes.AddOrUpdateEntry(service.CurrentFile!, entry);

    private static JsonArray RequireEntriesArray(JsonNode? args)
    {
        if (args?["entries"] is not JsonArray array || array.Count == 0)
        {
            throw new ArgumentException("Missing or empty required \"entries\" array.");
        }

        return array;
    }

    private static string RequireOutputPath(JsonNode? args) =>
        args?["outputPath"]?.GetValue<string>() ?? throw new ArgumentException("Missing required \"outputPath\" argument.");

    private static void CheckNoDuplicateTgi(HashSet<TGI> seen, TGI tgi)
    {
        if (!seen.Add(tgi))
        {
            throw new InvalidOperationException($"Duplicate TGI {ToolHelpers.TgiText(tgi)} within this request - each entries[] item must have a distinct TGI.");
        }
    }

    private static JsonNode WriteExemplars(JsonNode? args)
    {
        var entriesArg = RequireEntriesArray(args);
        var outputPath = RequireOutputPath(args);
        var overwrite = args?["overwrite"]?.GetValue<bool>() ?? false;
        var merge = args?["merge"]?.GetValue<bool>() ?? false;
        var compressed = args?["compressed"]?.GetValue<bool>() ?? true;
        var registry = LoadRegistry(args);

        var service = PrepareOutputPackage(outputPath, overwrite, merge);
        var seen = new HashSet<TGI>();
        var warnings = new JsonArray();
        var written = new JsonArray();

        foreach (var entryNode in entriesArg)
        {
            var tgi = ToolHelpers.RequireTgi(entryNode);
            CheckNoDuplicateTgi(seen, tgi);

            var exemplar = new DBPFEntryEXMP(tgi) { IsCohort = entryNode?["isCohort"]?.GetValue<bool>() ?? false };

            if (entryNode?["properties"] is JsonArray properties)
            {
                foreach (var propNode in properties)
                {
                    var id = ToolHelpers.ParseHex(propNode?["id"]?.GetValue<string>() ?? throw new ArgumentException("Each property needs an \"id\"."), "id");
                    var explicitType = propNode?["type"]?.GetValue<string>();
                    var valuesNode = propNode?["values"] as JsonArray ?? throw new ArgumentException($"Property 0x{id:X8} needs a \"values\" array.");

                    var (dataType, inferred) = ResolveDataType(id, explicitType, registry);
                    if (inferred)
                    {
                        warnings.Add($"Property 0x{id:X8}: type inferred as {dataType} from the property registry (no explicit \"type\" given).");
                    }

                    var property = BuildProperty(id, dataType, valuesNode);
                    ExemplarEncodeWorkaround.ThrowIfEmpty(property);
                    exemplar.AddOrUpdateProperty(property);
                }
            }

            ExemplarEncodeWorkaround.Encode(exemplar, compressed);
            AddEntryToPackage(service, exemplar);
            written.Add(ToolHelpers.TgiText(tgi));
        }

        service.SaveAs(outputPath);

        return new JsonObject
        {
            ["outputPath"] = outputPath,
            ["entriesWritten"] = written,
            ["warnings"] = warnings,
        };
    }

    private static (DBPFProperty.PropertyDataType DataType, bool Inferred) ResolveDataType(uint id, string? explicitType, PropertyDefinitionsRegistry? registry)
    {
        if (explicitType is not null)
        {
            return (Enum.Parse<DBPFProperty.PropertyDataType>(explicitType, ignoreCase: true), false);
        }

        var fromRegistry = registry?.FindById(id)?.DataType;
        if (fromRegistry is { } dt && dt != DBPFProperty.PropertyDataType.UNKNOWN)
        {
            return (dt, true);
        }

        throw new ArgumentException(
            $"Property 0x{id:X8}: no explicit \"type\" given and no property registry entry found to infer one from - pass \"type\" explicitly (Uint8/Uint16/Uint32/Sint32/Sint64/Float32/Bool/String) or \"propertyRegistryPath\".");
    }

    /// <summary>Mirrors the GUI app's own proven PropertyEditDialogViewModel.BuildProperty exactly (same concrete DBPFProperty subtypes, same DBPF.Encoding.Binary), just taking a JSON values array instead of one comma-separated string.</summary>
    private static DBPFProperty BuildProperty(uint id, DBPFProperty.PropertyDataType dataType, JsonArray valuesNode)
    {
        DBPFProperty property = dataType switch
        {
            DBPFProperty.PropertyDataType.FLOAT32 => new DBPFPropertyFloat(
                valuesNode.Select(v => v!.GetValue<float>()).ToArray(), DBPF.Encoding.Binary),
            DBPFProperty.PropertyDataType.STRING => new DBPFPropertyString(
                valuesNode.Count > 0 ? valuesNode[0]!.GetValue<string>() : string.Empty, DBPF.Encoding.Binary),
            _ => new DBPFPropertyLong(
                dataType,
                valuesNode.Select(v => dataType == DBPFProperty.PropertyDataType.BOOL
                    ? (v!.GetValue<bool>() ? 1L : 0L)
                    : v!.GetValue<long>()).ToArray(),
                DBPF.Encoding.Binary),
        };

        property.ID = id;
        return property;
    }

    private static JsonNode WriteLtext(JsonNode? args)
    {
        var entriesArg = RequireEntriesArray(args);
        var outputPath = RequireOutputPath(args);
        var overwrite = args?["overwrite"]?.GetValue<bool>() ?? false;
        var merge = args?["merge"]?.GetValue<bool>() ?? false;

        var service = PrepareOutputPackage(outputPath, overwrite, merge);
        var seen = new HashSet<TGI>();
        var written = new JsonArray();

        foreach (var entryNode in entriesArg)
        {
            var tgi = ToolHelpers.RequireTgi(entryNode);
            CheckNoDuplicateTgi(seen, tgi);
            var text = entryNode?["text"]?.GetValue<string>() ?? throw new ArgumentException($"Entry {ToolHelpers.TgiText(tgi)} needs a \"text\" field.");

            service.UpsertLtextEntry(tgi, text);
            written.Add(ToolHelpers.TgiText(tgi));
        }

        service.SaveAs(outputPath);

        return new JsonObject
        {
            ["outputPath"] = outputPath,
            ["entriesWritten"] = written,
        };
    }

    private static JsonNode WriteRawEntries(JsonNode? args)
    {
        var entriesArg = RequireEntriesArray(args);
        var outputPath = RequireOutputPath(args);
        var overwrite = args?["overwrite"]?.GetValue<bool>() ?? false;
        var merge = args?["merge"]?.GetValue<bool>() ?? false;
        var compressed = args?["compressed"]?.GetValue<bool>() ?? true;

        var service = PrepareOutputPackage(outputPath, overwrite, merge);
        var seen = new HashSet<TGI>();
        var written = new JsonArray();

        foreach (var entryNode in entriesArg)
        {
            var tgi = ToolHelpers.RequireTgi(entryNode);
            CheckNoDuplicateTgi(seen, tgi);
            var base64 = entryNode?["base64Bytes"]?.GetValue<string>() ?? throw new ArgumentException($"Entry {ToolHelpers.TgiText(tgi)} needs a \"base64Bytes\" field.");

            byte[] bytes;
            try
            {
                bytes = Convert.FromBase64String(base64);
            }
            catch (FormatException ex)
            {
                throw new ArgumentException($"Entry {ToolHelpers.TgiText(tgi)}: \"base64Bytes\" isn't valid base64 ({ex.Message}).");
            }

            service.AddNewEntry(tgi, bytes, compressed);
            written.Add(ToolHelpers.TgiText(tgi));
        }

        service.SaveAs(outputPath);

        return new JsonObject
        {
            ["outputPath"] = outputPath,
            ["entriesWritten"] = written,
        };
    }
}
