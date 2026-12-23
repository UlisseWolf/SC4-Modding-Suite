using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using csDBPF;
using SixLabors.ImageSharp;
using SC4ModdingSuite.Models;

namespace SC4ModdingSuite.Mcp.Tools;

/// <summary>Readers for the formats with a codec of their own, UI layouts, 3D models and textures.</summary>
internal static partial class DbpfTools
{
    private static void RegisterFormatsTools(ToolRegistry registry)
    {
        registry.Register(new ToolDefinition(
            "read_trk",
            "Decodes a TRK (Track Definition, ENT_TRK/ENT_TRK2) entry - header bytes and the full positional field list, including the XA/TLO/HLS instance-ID cross-references at fields 2/3/14.",
            TgiSchema(),
            ReadTrk));

        registry.Register(new ToolDefinition(
            "read_mco",
            "Decodes an MCO (building menu/mayor's-camera preview) entry - its FSH texture reference and F1B animation-viewpoint references.",
            TgiSchema(),
            ReadMco));

        registry.Register(new ToolDefinition(
            "read_ld",
            "Decodes an LDAT (Lot Data) entry - lot dimensions/wealth/stage/type and its required-plugin list.",
            TgiSchema(),
            ReadLd));

        registry.Register(new ToolDefinition(
            "read_hls",
            "Decodes an HLS (Hitlist/playlist) entry - read-only, matching Ilive Reader's own _hls class (decode only, no encoder even there).",
            TgiSchema(),
            ReadHls));

        registry.Register(new ToolDefinition(
            "read_f1b",
            "Decodes an AVP/F1B (Animation Viewpoints) entry - read-only, matching Ilive Reader's own _f1b class (decode only, and its own header has fields the original author only ever named \"unknown\").",
            TgiSchema(),
            ReadF1b));

        registry.Register(new ToolDefinition(
            "read_sc4path",
            "Decodes an SC4Path (Network Path) entry - transit route tag/version/type, transport segments (with coordinates), and stops. Read-only, matching Ilive Reader's own _path class (decode only).",
            TgiSchema(),
            ReadSc4Path));

        registry.Register(new ToolDefinition(
            "read_lev",
            "Decodes a LEV (Level Table) entry - the header string and every #-delimited tab-separated table section as column/value data.",
            TgiSchema(),
            ReadLev));

        registry.Register(new ToolDefinition(
            "read_ui",
            "Decodes a legacy UI entry (TypeID 0x00000000) into its element tree - IID, id, caption, and every other prop per node, recursively.",
            TgiSchema(),
            ReadUi));

        registry.Register(new ToolDefinition(
            "read_s3d",
            "Reports S3D model metadata: vertex/material/mesh-group counts and material texture references. Does not export full geometry (matching dbpf-mcp's own documented S3D scope).",
            TgiSchema(),
            ReadS3D));

        registry.Register(new ToolDefinition(
            "export_fsh_png",
            "Decodes an FSH texture entry's first image and writes it to disk as a PNG file.",
            ToolHelpers.Schema(
                ("path", "string", "Absolute path to the DBPF package file.", true),
                ("tgi", "string", "\"TTTTTTTT-GGGGGGGG-IIIIIIII\" (or use type/group/instance instead).", false),
                ("type", "string", "Type ID hex (used with group/instance instead of tgi).", false),
                ("group", "string", "Group ID hex.", false),
                ("instance", "string", "Instance ID hex.", false),
                ("outputPath", "string", "Where to write the .png file. Fails if the file exists, unless overwrite is true.", true),
                ("overwrite", "boolean", "Replace an existing file at outputPath (default false).", false)),
            ExportFshPng));
    }

    private static JsonNode ReadTrk(JsonNode? args)
    {
        var path = ToolHelpers.RequirePath(args);
        var tgi = ToolHelpers.RequireTgi(args);
        var bytes = RequireBytes(OpenPackage(path), tgi);

        if (!TkdCodec.TryDecode(bytes, out var data))
        {
            throw new InvalidOperationException($"Entry {ToolHelpers.TgiText(tgi)} doesn't decode as TRK (missing \"ETKD\" footer).");
        }

        var fields = new JsonArray();
        for (var i = 0; i < data.Fields.Count; i++)
        {
            fields.Add(new JsonObject { ["index"] = i, ["value"] = data.Fields[i] });
        }

        return new JsonObject
        {
            ["tgi"] = ToolHelpers.TgiText(tgi),
            ["headerHex"] = Convert.ToHexString(data.Header, 0, data.HeaderSize),
            ["fields"] = fields,
            ["xaInstance"] = data.Fields.Count > 2 ? data.Fields[2] : null,
            ["tloInstance"] = data.Fields.Count > 3 ? data.Fields[3] : null,
            ["hlsInstance"] = data.Fields.Count > 14 ? data.Fields[14] : null,
        };
    }

    private static JsonNode ReadMco(JsonNode? args)
    {
        var path = ToolHelpers.RequirePath(args);
        var tgi = ToolHelpers.RequireTgi(args);
        var bytes = RequireBytes(OpenPackage(path), tgi);

        if (!McoCodec.TryDecode(bytes, out var data))
        {
            throw new InvalidOperationException($"Entry {ToolHelpers.TgiText(tgi)} is too short to be MCO (needs {McoCodec.Size} bytes).");
        }

        return new JsonObject
        {
            ["tgi"] = ToolHelpers.TgiText(tgi),
            ["mcoType"] = data.McoType,
            ["fshTgi"] = $"{data.FshType:X8}-{data.FshGroup:X8}-{data.FshInstance:X8}",
            ["f1bType"] = $"0x{data.F1BType:X8}",
            ["f1bGroup"] = $"0x{data.F1BGroup:X8}",
            ["f1bInstanceZoom1"] = $"0x{data.F1BInstanceZoom1:X8}",
            ["f1bInstanceZoom2"] = $"0x{data.F1BInstanceZoom2:X8}",
            ["f1bInstanceZoom3"] = $"0x{data.F1BInstanceZoom3:X8}",
            ["f1bInstanceZoom4"] = $"0x{data.F1BInstanceZoom4:X8}",
            ["f1bInstanceZoom5"] = $"0x{data.F1BInstanceZoom5:X8}",
            ["frameCount"] = data.FrameCount,
        };
    }

    private static JsonNode ReadLd(JsonNode? args)
    {
        var path = ToolHelpers.RequirePath(args);
        var tgi = ToolHelpers.RequireTgi(args);
        var bytes = RequireBytes(OpenPackage(path), tgi);

        if (!LdCodec.TryDecode(bytes, out var data))
        {
            throw new InvalidOperationException($"Entry {ToolHelpers.TgiText(tgi)} doesn't decode as LDAT.");
        }

        return new JsonObject
        {
            ["tgi"] = ToolHelpers.TgiText(tgi),
            ["version"] = data.Version,
            ["compatibility"] = data.Compatibility,
            ["wealth"] = data.Wealth,
            ["subtype"] = data.Subtype,
            ["type"] = data.Type,
            ["stageLot"] = data.StageLot,
            ["newLot"] = data.NewLot,
            ["lotWidth"] = data.LotWidth,
            ["lotDepth"] = data.LotDepth,
            ["numberProp"] = data.NumberProp,
            ["lotName"] = data.LotName,
            ["requiredPlugins"] = new JsonArray(data.Plugins.Select(p => (JsonNode)JsonValue.Create(p)!).ToArray()),
        };
    }

    private static JsonNode ReadHls(JsonNode? args)
    {
        var path = ToolHelpers.RequirePath(args);
        var tgi = ToolHelpers.RequireTgi(args);
        var bytes = RequireBytes(OpenPackage(path), tgi);

        if (!HlsCodec.TryDecode(bytes, out var data))
        {
            throw new InvalidOperationException($"Entry {ToolHelpers.TgiText(tgi)} doesn't decode as HLS.");
        }

        return new JsonObject
        {
            ["tgi"] = ToolHelpers.TgiText(tgi),
            ["header"] = $"0x{data.Header:X8}",
            ["instances"] = new JsonArray(data.Instances.Select(i => (JsonNode)JsonValue.Create($"0x{i:X8}")!).ToArray()),
        };
    }

    private static JsonNode ReadF1b(JsonNode? args)
    {
        var path = ToolHelpers.RequirePath(args);
        var tgi = ToolHelpers.RequireTgi(args);
        var bytes = RequireBytes(OpenPackage(path), tgi);

        if (!F1bCodec.TryDecode(bytes, out var data))
        {
            throw new InvalidOperationException($"Entry {ToolHelpers.TgiText(tgi)} is too short to be AVP/F1B.");
        }

        var frames = new JsonArray();
        foreach (var frame in data.Frames)
        {
            frames.Add(new JsonObject
            {
                ["plane"] = frame.Plane,
                ["unknown1"] = frame.Unknown1,
                ["filePosition"] = frame.FilePosition,
                ["width"] = frame.Width,
                ["height"] = frame.Height,
                ["pos1"] = frame.Pos1,
                ["pos2"] = frame.Pos2,
            });
        }

        return new JsonObject
        {
            ["tgi"] = ToolHelpers.TgiText(tgi),
            ["f1bType"] = data.F1BType,
            ["entries"] = data.Entries,
            ["unknown1"] = data.Unknown1,
            ["unknown2"] = data.Unknown2,
            ["unknown3Hex"] = Convert.ToHexString(data.Unknown3),
            ["frames"] = frames,
        };
    }

    private static JsonNode ReadSc4Path(JsonNode? args)
    {
        var path = ToolHelpers.RequirePath(args);
        var tgi = ToolHelpers.RequireTgi(args);
        var bytes = RequireBytes(OpenPackage(path), tgi);

        if (!Sc4PathCodec.TryDecode(bytes, out var data))
        {
            throw new InvalidOperationException($"Entry {ToolHelpers.TgiText(tgi)} doesn't decode as SC4Path.");
        }

        JsonObject CoordToJson(Sc4PathCodec.Coord c) => new() { ["x"] = c.X, ["y"] = c.Y, ["z"] = c.Z };

        var transports = new JsonArray();
        foreach (var t in data.Transports)
        {
            transports.Add(new JsonObject
            {
                ["name"] = t.Name,
                ["transportationType"] = t.TransportationType,
                ["elevationType"] = t.ElevationType,
                ["val1"] = t.Val1,
                ["val2"] = t.Val2,
                ["coords"] = new JsonArray(t.Coords.Select(c => (JsonNode)CoordToJson(c)).ToArray()),
            });
        }

        var stops = new JsonArray();
        foreach (var s in data.Stops)
        {
            stops.Add(new JsonObject
            {
                ["name"] = s.Name,
                ["stopType"] = s.StopType,
                ["transitType"] = s.TransitType,
                ["class"] = s.Class,
                ["val1"] = s.Val1,
                ["val2"] = s.Val2,
                ["coord"] = s.Coord is { } coord ? CoordToJson(coord) : null,
            });
        }

        return new JsonObject
        {
            ["tgi"] = ToolHelpers.TgiText(tgi),
            ["tag"] = data.Tag,
            ["version"] = data.Version,
            ["transportPathCount"] = data.TransportPathCount,
            ["simPath"] = data.SimPath,
            ["pathType"] = data.PathType,
            ["transports"] = transports,
            ["stops"] = stops,
        };
    }

    private static JsonNode ReadLev(JsonNode? args)
    {
        var path = ToolHelpers.RequirePath(args);
        var tgi = ToolHelpers.RequireTgi(args);
        var bytes = RequireBytes(OpenPackage(path), tgi);

        if (!LevCodec.LooksLikeLev(bytes) || !LevCodec.TryDecode(bytes, out var data))
        {
            throw new InvalidOperationException($"Entry {ToolHelpers.TgiText(tgi)} doesn't decode as LEV (no line starting with the '#' section marker, or not table-shaped text).");
        }

        var sections = new JsonArray();
        foreach (var section in data.Sections)
        {
            var columns = new JsonArray();
            foreach (var column in section.Columns)
            {
                columns.Add(new JsonObject
                {
                    ["title"] = column.Title,
                    ["values"] = new JsonArray(column.Values.Select(v => (JsonNode)JsonValue.Create(v)!).ToArray()),
                });
            }

            sections.Add(new JsonObject { ["columns"] = columns });
        }

        return new JsonObject
        {
            ["tgi"] = ToolHelpers.TgiText(tgi),
            ["header"] = data.Header,
            ["sections"] = sections,
        };
    }

    // ---------------------------------------------------------------
    // Legacy UI
    // ---------------------------------------------------------------

    private static JsonNode ReadUi(JsonNode? args)
    {
        var path = ToolHelpers.RequirePath(args);
        var tgi = ToolHelpers.RequireTgi(args);
        var bytes = RequireBytes(OpenPackage(path), tgi);

        var text = System.Text.Encoding.UTF8.GetString(bytes);
        var root = UiLegacyParser.Parse(text);

        var children = new JsonArray();
        foreach (var child in root.Children)
        {
            children.Add(UiNodeToJson(child));
        }

        return new JsonObject
        {
            ["tgi"] = ToolHelpers.TgiText(tgi),
            ["topLevelElements"] = children,
        };
    }

    private static JsonObject UiNodeToJson(UiLegacyNode node)
    {
        var props = new JsonObject();
        foreach (var prop in node.Properties)
        {
            props[prop.Key] = prop.Value;
        }

        var children = new JsonArray();
        foreach (var child in node.Children)
        {
            children.Add(UiNodeToJson(child));
        }

        return new JsonObject
        {
            ["iid"] = node.GetProp("iid"),
            ["properties"] = props,
            ["children"] = children,
        };
    }

    // ---------------------------------------------------------------
    // S3D (metadata only - matching dbpf-mcp's own documented scope: "does not export full
    // geometry, and there is no write_s3d")
    // ---------------------------------------------------------------

    private static JsonNode ReadS3D(JsonNode? args)
    {
        var path = ToolHelpers.RequirePath(args);
        var tgi = ToolHelpers.RequireTgi(args);
        var bytes = RequireBytes(OpenPackage(path), tgi);

        var model = S3DParser.Parse(bytes) ?? throw new InvalidOperationException($"Entry {ToolHelpers.TgiText(tgi)} doesn't decode as S3D.");

        var materials = new JsonArray();
        foreach (var material in model.Materials)
        {
            var textures = new JsonArray();
            foreach (var texture in material.Textures)
            {
                textures.Add(new JsonObject
                {
                    ["textureId"] = $"0x{texture.TextureId:X8}",
                    ["name"] = texture.Name,
                });
            }

            materials.Add(new JsonObject
            {
                ["materialClass"] = $"0x{material.MaterialClass:X8}",
                ["textures"] = textures,
            });
        }

        var meshes = new JsonArray();
        foreach (var mesh in model.Animation.Meshes)
        {
            meshes.Add(new JsonObject { ["name"] = mesh.Name, ["frameCount"] = mesh.Frames.Count });
        }

        return new JsonObject
        {
            ["tgi"] = ToolHelpers.TgiText(tgi),
            ["version"] = $"{model.MajorRevision}.{model.MinorRevision}",
            ["vertexBlockCount"] = model.VertexBlocks.Count,
            ["totalVertexCount"] = model.TotalVertexCount,
            ["indexBlockCount"] = model.IndexBlocks.Count,
            ["primBlockCount"] = model.PrimBlocks.Count,
            ["materialCount"] = model.MaterialCount,
            ["materials"] = materials,
            ["hasAnimation"] = model.HasAnimation,
            ["animationMeshes"] = meshes,
        };
    }

    // ---------------------------------------------------------------
    // FSH export (decode + PNG encode only - see write_fsh's own absence, noted in README)
    // ---------------------------------------------------------------

    private static JsonNode ExportFshPng(JsonNode? args)
    {
        var path = ToolHelpers.RequirePath(args);
        var tgi = ToolHelpers.RequireTgi(args);
        var outputPath = args?["outputPath"]?.GetValue<string>() ?? throw new ArgumentException("Missing required \"outputPath\" argument.");

        var service = OpenPackage(path);
        var entry = FindEntry(service, tgi);
        if (entry is not DBPFEntryFSH fsh)
        {
            throw new InvalidOperationException($"Entry {ToolHelpers.TgiText(tgi)} is not an FSH texture.");
        }

        entry.Decode();
        var image = fsh.Image ?? throw new InvalidOperationException($"Entry {ToolHelpers.TgiText(tgi)} decoded but has no image data.");

        ProtectedFileNames.ThrowIfReplacing(outputPath);
        if (string.Equals(Path.GetFullPath(outputPath), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("outputPath is the package itself: the picture would replace it.");
        }

        if (File.Exists(outputPath) && args?["overwrite"]?.GetValue<bool>() != true)
        {
            throw new InvalidOperationException($"{outputPath} already exists: pass overwrite=true to replace it.");
        }

        var directory = Path.GetDirectoryName(Path.GetFullPath(outputPath));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        image.SaveAsPng(outputPath);

        return new JsonObject
        {
            ["tgi"] = ToolHelpers.TgiText(tgi),
            ["outputPath"] = outputPath,
            ["width"] = image.Width,
            ["height"] = image.Height,
        };
    }
}
