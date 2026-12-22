using System;
using System.Collections.Generic;
using System.IO;

namespace SC4ModdingSuite.Models;

/// <summary>
/// The core SC4 game data files. Editing and re-saving these in place is extremely risky
/// (corrupting one can break the whole game installation or an active region), so the app
/// allows opening them - e.g. to inspect building/prop/audio entries - but always forces
/// "Salva con nome..." instead of an in-place "Salva", regardless of where on disk a file
/// with one of these names happens to be found.
/// </summary>
public static class ProtectedFileNames
{
    private static readonly HashSet<string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        "SimCity_1.dat",
        "SimCity_2.dat",
        "SimCity_3.dat",
        "SimCity_4.dat",
        "SimCity_5.dat",
        "SimCityLocale.dat",
    };

    public static bool IsProtected(string? path) =>
        path is not null && Names.Contains(Path.GetFileName(path));

    /// <summary>
    /// Throws if writing to <paramref name="path"/> would replace an existing protected file.
    /// Called by the code that actually writes, so that no route (Save As, merge, convert, the
    /// MCP write tools, ...) can skip it. Creating a new file with one of these names is
    /// allowed: nothing is lost.
    /// </summary>
    public static void ThrowIfReplacing(string path)
    {
        // GetFullPath first: Windows ignores trailing dots and spaces, so "SimCity_1.dat."
        // would otherwise reach the real file under a name that isn't in the list.
        var fullPath = Path.GetFullPath(path);
        if (IsProtected(fullPath) && File.Exists(fullPath))
        {
            throw new InvalidOperationException(
                $"{Path.GetFileName(fullPath)} is a protected SC4 system file and cannot be replaced: choose another file name.");
        }
    }
}
