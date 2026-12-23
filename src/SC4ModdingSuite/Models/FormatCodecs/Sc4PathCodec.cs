using System;
using System.Collections.Generic;
using System.Globalization;

namespace SC4ModdingSuite.Models;

/// <summary>
/// Port of Ilive Reader's <c>_path::DecodeSC4Path</c> (<c>or_dat/cl_path.cpp</c>,
/// ENT_SC4PATH 0x296678F7) - a plain-text, CRLF-line-delimited format describing a
/// transit route: a header (tag/version/transport-path count/[sim-path count if
/// version&gt;1]/path type), then that many "transport" segments (each an optional
/// "--name" comment line, type/elevation/two values/a coordinate-block count, then that
/// many Z,X,Y coordinate lines), then - reusing the <i>same</i> transport-path count again
/// (not a separate stop count, reproduced as-is) - that many "stop" segments (an optional
/// name, type/transit/class/two values, then a single Z,X,Y coordinate line).
///
/// Read-only, matching Ilive Reader: <c>_path</c> has no <c>EncodeSC4Path</c>, only decode.
///
/// <para>
/// Confidence: <b>probable</b>. Follows the reference source above; not checked on real files.
/// Read-only, so an error here can show a wrong value but not damage a file.
/// </para>
/// </summary>
public static class Sc4PathCodec
{
    public sealed record Coord(int X, int Y, int Z)
    {
        public override string ToString() => $"{X},{Y},{Z}";
    }

    public sealed record TransportElement(string? Name, int TransportationType, int ElevationType, int Val1, int Val2, IReadOnlyList<Coord> Coords);

    public sealed record StopElement(string? Name, int StopType, int TransitType, int Class, int Val1, int Val2, Coord? Coord);

    public sealed record PathData(string Tag, float Version, int TransportPathCount, int? SimPath, int PathType,
        IReadOnlyList<TransportElement> Transports, IReadOnlyList<StopElement> Stops);

    public static bool TryDecode(byte[] input, out PathData data)
    {
        data = new PathData(string.Empty, 0, 0, null, 0, Array.Empty<TransportElement>(), Array.Empty<StopElement>());

        var text = System.Text.Encoding.Latin1.GetString(input);
        var lines = new Queue<string>(text.Split(new[] { "\r\n" }, StringSplitOptions.None));

        // The header: a missing or empty line means this isn't an SC4Path.
        if (NextLine(lines) is not { Length: > 0 } tag || NextLine(lines) is not { Length: > 0 } versionText)
        {
            return false;
        }

        var version = float.TryParse(versionText, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0f;
        if (NextLine(lines) is not { Length: > 0 } countText)
        {
            return false;
        }

        int? simPath = null;
        if (version > 1.0f)
        {
            if (NextLine(lines) is not { Length: > 0 } simPathText)
            {
                return false;
            }

            simPath = ParseLeadingInt(simPathText);
        }

        if (NextLine(lines) is not { Length: > 0 } pathTypeText)
        {
            return false;
        }

        // Both lists have the same declared length.
        var count = ParseLeadingInt(countText);
        var transports = new List<TransportElement>();
        for (var i = 0; i < count; i++)
        {
            transports.Add(ReadTransport(lines));
        }

        var stops = new List<StopElement>();
        for (var i = 0; i < count; i++)
        {
            stops.Add(ReadStop(lines));
        }

        data = new PathData(tag, version, count, simPath, ParseLeadingInt(pathTypeText), transports, stops);
        return true;
    }

    private static string? NextLine(Queue<string> lines) => lines.Count > 0 ? lines.Dequeue() : null;

    private static int NextInt(Queue<string> lines) => ParseLeadingInt(NextLine(lines));

    /// <summary>The optional "--name" comment line before an element, and the element's first number.</summary>
    private static (string? Name, int First) ReadNameAndFirst(Queue<string> lines)
    {
        var line = NextLine(lines);
        return line is { Length: > 2 } && line.StartsWith("--", StringComparison.Ordinal)
            ? (line, NextInt(lines))
            : (null, ParseLeadingInt(line));
    }

    private static TransportElement ReadTransport(Queue<string> lines)
    {
        var (name, transportationType) = ReadNameAndFirst(lines);
        var elevationType = NextInt(lines);
        var val1 = NextInt(lines);
        var val2 = NextInt(lines);
        var coordCount = NextInt(lines);

        var coords = new List<Coord>();
        for (var i = 0; i < coordCount; i++)
        {
            coords.Add(ParseCoord(NextLine(lines)));
        }

        return new TransportElement(name, transportationType, elevationType, val1, val2, coords);
    }

    private static StopElement ReadStop(Queue<string> lines)
    {
        var (name, stopType) = ReadNameAndFirst(lines);
        var transitType = NextInt(lines);
        var classValue = NextInt(lines);
        var val1 = NextInt(lines);
        var val2 = NextInt(lines);
        return new StopElement(name, stopType, transitType, classValue, val1, val2, ParseCoord(NextLine(lines)));
    }

    private static int ParseLeadingInt(string? text) =>
        int.TryParse(text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : 0;

    private static Coord ParseCoord(string? line)
    {
        // DecodeSC4Path reads Z, then X, then Y, in that comma-separated order - reproduced
        // as-is (the field order in the resulting Coord record here is X,Y,Z for readability
        // elsewhere in this app, but which raw token maps to which axis matches the original
        // exactly).
        var parts = (line ?? string.Empty).Split(',');
        var z = parts.Length > 0 ? ParseLeadingInt(parts[0]) : 0;
        var x = parts.Length > 1 ? ParseLeadingInt(parts[1]) : 0;
        var y = parts.Length > 2 ? ParseLeadingInt(parts[2]) : 0;
        return new Coord(x, y, z);
    }
}
