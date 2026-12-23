using System.Runtime.CompilerServices;
using SC4ModdingSuite.Models;

namespace SC4ModdingSuite.Tests;

/// <summary>
/// Gives the application a temporary data folder before any test runs, so options, caches and
/// texts of the person running the tests are never read or changed.
/// </summary>
internal static class TestDataFolder
{
    /// <summary>Test classes that write in the folder share this collection, so they don't run at the same time.</summary>
    public const string Shared = "Application data folder";

#pragma warning disable CA2255 // Meant for libraries; here it must run before every test, whichever comes first.
    [ModuleInitializer]
    internal static void Use() => AppDataFolder.Root = Directory.CreateTempSubdirectory("sc4suite-data").FullName;
#pragma warning restore CA2255
}
