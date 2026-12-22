using System;
using System.IO;

namespace SC4ModdingSuite.Models;

/// <summary>
/// The per-user folder with the options, themes, texts, property databases and caches.
/// Everything that needs it asks here, so the tests can point the whole application at a
/// temporary folder and never touch the settings of whoever runs them.
/// </summary>
public static class AppDataFolder
{
    /// <summary>Changed only by the tests, before any service is created.</summary>
    public static string Root { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SC4ModdingSuite");
}
