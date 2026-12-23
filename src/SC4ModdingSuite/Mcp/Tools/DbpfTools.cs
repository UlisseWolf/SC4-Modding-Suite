using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using csDBPF;
using SC4ModdingSuite.Models;

namespace SC4ModdingSuite.Mcp.Tools;

/// <summary>
/// The actual SC4 DBPF tools - registered by <see cref="Register"/>, one method per tool,
/// in one DbpfTools.*.cs file per group. Each opens the requested package fresh (this server
/// is stateless between calls, unlike the GUI app's own <see cref="DbpfService"/> which keeps
/// one package "open" across many user actions) via the very same
/// <see cref="DbpfService"/>/codec classes that app uses.
///
/// They cover the same ground as dbpf-mcp (https://github.com/caspervg/dbpf-mcp) plus readers
/// for TRK, MCO, LDAT, HLS, AVP, SC4Path, LEV and legacy UI entries, all backed by this
/// repository's own codecs. The application README lists them all, and what is missing.
/// </summary>
internal static partial class DbpfTools
{
    // Exemplar Name, plus a second ID some exemplars carry a name under.
    private const uint AlternativeNamePropertyId = 0x00002026;

    private static readonly Dictionary<string, PropertyDefinitionsRegistry> RegistryCache = new();

    public static void Register(ToolRegistry registry)
    {
        RegisterReadTools(registry);
        RegisterFormatsTools(registry);
        RegisterWriteTools(registry);
        RegisterIndexTools(registry);
        RegisterRadioTools(registry);
    }

    private static bool IsNameProperty(ParsedExemplarProperty property) =>
        property.Id is T21Constants.ExemplarName or AlternativeNamePropertyId;

    private static JsonObject TgiSchema() => ToolHelpers.Schema(
        ("path", "string", "Absolute path to the DBPF package file.", true),
        ("tgi", "string", "\"TTTTTTTT-GGGGGGGG-IIIIIIII\" (or use type/group/instance instead).", false),
        ("type", "string", "Type ID hex (used with group/instance instead of tgi).", false),
        ("group", "string", "Group ID hex.", false),
        ("instance", "string", "Instance ID hex.", false));

    // ---------------------------------------------------------------
    // Shared open/find plumbing
    // ---------------------------------------------------------------

    private static DbpfService OpenPackage(string path)
    {
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"No such file: {path}");
        }

        var service = new DbpfService();
        service.Open(path);
        return service;
    }

    private static DBPFEntry FindEntry(DbpfService service, TGI tgi)
    {
        var entry = service.TryGetEntry(tgi);
        if (entry is null)
        {
            throw new InvalidOperationException($"No entry with TGI {ToolHelpers.TgiText(tgi)} in this package.");
        }

        return entry;
    }

    private static PropertyDefinitionsRegistry? LoadRegistry(JsonNode? args)
    {
        var path = args?["propertyRegistryPath"]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        if (RegistryCache.TryGetValue(path, out var cached))
        {
            return cached;
        }

        var registry = new PropertyDefinitionsRegistry();
        registry.Load(path, "MCP-supplied");
        RegistryCache[path] = registry;
        return registry;
    }

    // ---------------------------------------------------------------
    // TRK / MCO / LDAT / HLS / F1B / SC4Path / LEV
    // ---------------------------------------------------------------

    private static byte[] RequireBytes(DbpfService service, TGI tgi)
    {
        var entry = FindEntry(service, tgi);
        return RawEntryBytes.GetDecompressed(entry) ?? throw new InvalidOperationException($"Entry {ToolHelpers.TgiText(tgi)} has no data.");
    }
}
