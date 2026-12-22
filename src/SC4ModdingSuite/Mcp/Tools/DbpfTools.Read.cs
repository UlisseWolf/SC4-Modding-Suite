using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using csDBPF;
using SC4ModdingSuite.Models;

namespace SC4ModdingSuite.Mcp.Tools;

/// <summary>Listing and describing entries; Exemplar, Cohort and LTEXT contents.</summary>
internal static partial class DbpfTools
{
    private static void RegisterReadTools(ToolRegistry registry)
    {
        registry.Register(new ToolDefinition(
            "list_entries",
            "Lists every entry in a DBPF package (.dat/.SC4Lot/.SC4Model/.SC4Desc) with its TGI, classified type, size, and compression state.",
            ToolHelpers.Schema(("path", "string", "Absolute path to the DBPF package file.", true)),
            ListEntries));

        registry.Register(new ToolDefinition(
            "summarize_package",
            "Overview of a DBPF package: total entry count, a breakdown by classified entry type, and a few notable/named entries.",
            ToolHelpers.Schema(("path", "string", "Absolute path to the DBPF package file.", true)),
            SummarizePackage));

        registry.Register(new ToolDefinition(
            "explain_entry",
            "Human-readable description of one entry (TGI, classified type, and - for Exemplar/Cohort - its decoded property list) - the same text this app's own Details panel shows.",
            ToolHelpers.Schema(
                ("path", "string", "Absolute path to the DBPF package file.", true),
                ("tgi", "string", "\"TTTTTTTT-GGGGGGGG-IIIIIIII\" (or use type/group/instance instead).", false),
                ("type", "string", "Type ID hex (used with group/instance instead of tgi).", false),
                ("group", "string", "Group ID hex.", false),
                ("instance", "string", "Instance ID hex.", false),
                ("propertyRegistryPath", "string", "Optional new_properties.xml path, for real property names instead of bare IDs.", false)),
            ExplainEntry));

        RegisterExemplarTool(registry, "read_exemplar", isCohort: false);
        RegisterExemplarTool(registry, "read_cohort", isCohort: true);

        registry.Register(new ToolDefinition(
            "read_ltext",
            "Decodes an LTEXT (localizable text) entry to its plain string value.",
            TgiSchema(),
            ReadLtext));
    }

    // ---------------------------------------------------------------
    // list_entries / summarize_package / explain_entry
    // ---------------------------------------------------------------

    private static JsonNode ListEntries(JsonNode? args)
    {
        var path = ToolHelpers.RequirePath(args);
        var service = OpenPackage(path);

        var array = new JsonArray();
        foreach (var entry in service.Entries)
        {
            array.Add(EntrySummary(entry));
        }

        return new JsonObject
        {
            ["path"] = path,
            ["entryCount"] = service.Entries.Count,
            ["entries"] = array,
        };
    }

    private static JsonObject EntrySummary(DBPFEntry entry) => new()
    {
        ["tgi"] = ToolHelpers.TgiText(entry.TGI),
        ["classifiedType"] = KnownFormats.TryGetName(entry.TGI.TypeID) ?? entry.TGI.GetEntryType().ToString(),
        ["sizeBytes"] = entry.ByteData?.Length ?? 0,
        ["compressed"] = entry.IsCompressed,
    };

    private static JsonNode SummarizePackage(JsonNode? args)
    {
        var path = ToolHelpers.RequirePath(args);
        var service = OpenPackage(path);

        var byType = new JsonObject();
        var counts = new Dictionary<string, int>();
        foreach (var entry in service.Entries)
        {
            var label = KnownFormats.TryGetName(entry.TGI.TypeID) ?? entry.TGI.GetEntryType().ToString();
            counts[label] = counts.GetValueOrDefault(label) + 1;
        }

        foreach (var (label, count) in counts.OrderByDescending(kv => kv.Value))
        {
            byType[label] = count;
        }

        var notable = new JsonArray();
        foreach (var entry in service.Entries)
        {
            if (entry is DBPFEntryEXMP exmp)
            {
                entry.Decode();
                var parsed = ExemplarBinaryParser.Parse(RawEntryBytes.GetDecompressed(entry));
                var nameProp = parsed.Properties.FirstOrDefault(IsNameProperty);
                notable.Add(new JsonObject
                {
                    ["tgi"] = ToolHelpers.TgiText(entry.TGI),
                    ["kind"] = exmp.IsCohort ? "Cohort" : "Exemplar",
                    ["propertyCount"] = parsed.Properties.Count,
                    ["note"] = nameProp is not null ? string.Join(", ", nameProp.Values) : null,
                });

                if (notable.Count >= 20)
                {
                    break;
                }
            }
        }

        return new JsonObject
        {
            ["path"] = path,
            ["entryCount"] = service.Entries.Count,
            ["byType"] = byType,
            ["notableExemplars"] = notable,
        };
    }

    private static JsonNode ExplainEntry(JsonNode? args)
    {
        var path = ToolHelpers.RequirePath(args);
        var tgi = ToolHelpers.RequireTgi(args);
        var service = OpenPackage(path);
        var entry = FindEntry(service, tgi);
        var registry = LoadRegistry(args);

        return new JsonObject
        {
            ["tgi"] = ToolHelpers.TgiText(entry.TGI),
            ["description"] = EntryDescriber.Describe(entry, registry),
        };
    }

    // ---------------------------------------------------------------
    // Exemplar / Cohort
    // ---------------------------------------------------------------

    private static void RegisterExemplarTool(ToolRegistry registry, string name, bool isCohort)
    {
        registry.Register(new ToolDefinition(
            name,
            $"Decodes an {(isCohort ? "Cohort" : "Exemplar")} entry to JSON: every property's ID, name (if a property registry is supplied), data type, and values.",
            ToolHelpers.Schema(
                ("path", "string", "Absolute path to the DBPF package file.", true),
                ("tgi", "string", "\"TTTTTTTT-GGGGGGGG-IIIIIIII\" (or use type/group/instance instead).", false),
                ("type", "string", "Type ID hex (used with group/instance instead of tgi).", false),
                ("group", "string", "Group ID hex.", false),
                ("instance", "string", "Instance ID hex.", false),
                ("propertyRegistryPath", "string", "Optional new_properties.xml path, for real property names instead of bare IDs.", false)),
            args => ReadExemplar(args)));
    }

    private static JsonNode ReadExemplar(JsonNode? args)
    {
        var path = ToolHelpers.RequirePath(args);
        var tgi = ToolHelpers.RequireTgi(args);
        var service = OpenPackage(path);
        var entry = FindEntry(service, tgi);

        if (entry is not DBPFEntryEXMP exmp)
        {
            throw new InvalidOperationException($"Entry {ToolHelpers.TgiText(tgi)} is not an Exemplar/Cohort (Type ID 0x{tgi.TypeID:X8}).");
        }

        var registry = LoadRegistry(args);
        var bytes = RawEntryBytes.GetDecompressed(entry);
        var parsed = ExemplarBinaryParser.Parse(bytes);

        var properties = new JsonArray();
        foreach (var property in parsed.Properties.OrderBy(p => p.Id))
        {
            var definition = registry?.FindById(property.Id);
            properties.Add(new JsonObject
            {
                ["id"] = $"0x{property.Id:X8}",
                ["name"] = definition?.Name,
                ["dataType"] = property.DataType.ToString(),
                ["values"] = ValuesToJson(property.Values),
            });
        }

        return new JsonObject
        {
            ["tgi"] = ToolHelpers.TgiText(entry.TGI),
            ["isCohort"] = exmp.IsCohort,
            ["wellFormed"] = parsed.IsWellFormed,
            ["parseError"] = parsed.Error,
            ["propertyCount"] = parsed.Properties.Count,
            ["properties"] = properties,
        };
    }

    private static JsonArray ValuesToJson(object[] values)
    {
        var array = new JsonArray();
        foreach (var value in values)
        {
            array.Add(ValueToJson(value));
        }

        return array;
    }

    private static JsonNode? ValueToJson(object value) => value switch
    {
        byte b => JsonValue.Create(b),
        sbyte sb => JsonValue.Create(sb),
        ushort us => JsonValue.Create(us),
        short s => JsonValue.Create(s),
        uint ui => JsonValue.Create(ui),
        int i => JsonValue.Create(i),
        ulong ul => JsonValue.Create(ul),
        long l => JsonValue.Create(l),
        float f => JsonValue.Create(f),
        double d => JsonValue.Create(d),
        bool bo => JsonValue.Create(bo),
        string str => JsonValue.Create(str),
        null => null,
        _ => JsonValue.Create(value.ToString()),
    };

    // ---------------------------------------------------------------
    // LTEXT
    // ---------------------------------------------------------------

    private static JsonNode ReadLtext(JsonNode? args)
    {
        var path = ToolHelpers.RequirePath(args);
        var tgi = ToolHelpers.RequireTgi(args);
        var service = OpenPackage(path);
        var entry = FindEntry(service, tgi);

        string? text;
        if (entry is DBPFEntryLTEXT ltext)
        {
            entry.Decode();
            text = ltext.Text;
        }
        else
        {
            var bytes = RawEntryBytes.GetDecompressed(entry);
            text = EntryTypeClassifier.LooksLikeRiffWav(bytes) ? null : EntryTypeClassifier.TryDecodeAsLtext(bytes);
        }

        if (text is null)
        {
            throw new InvalidOperationException($"Entry {ToolHelpers.TgiText(tgi)} doesn't decode as LTEXT (it may be WAV/XA audio, which shares this Type ID).");
        }

        return new JsonObject
        {
            ["tgi"] = ToolHelpers.TgiText(entry.TGI),
            ["text"] = text,
        };
    }
}
