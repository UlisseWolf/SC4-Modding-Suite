using SC4ModdingSuite.Models;

namespace SC4ModdingSuite.Tests;

/// <summary>Every language and theme file must have the same keys (AGENTS.md, section 7.1).</summary>
public sealed class LocalizationFilesTests
{
    [Theory]
    [InlineData("Localization", "en.toml", 9)]
    [InlineData("Themes", "bloomberg.toml", 10)]
    public void All_files_have_the_same_keys(string folder, string reference, int fileCount)
    {
        var prefix = $"SC4ModdingSuite.{folder}.";
        var assembly = typeof(TomlParser).Assembly;
        var files = assembly.GetManifestResourceNames().Where(n => n.StartsWith(prefix, StringComparison.Ordinal)).ToList();
        Assert.Equal(fileCount, files.Count);

        var expected = Keys(prefix + reference);
        foreach (var file in files)
        {
            Assert.Equal(expected, Keys(file));
        }

        List<string> Keys(string resource)
        {
            using var reader = new StreamReader(assembly.GetManifestResourceStream(resource)!);
            return TomlParser.Parse(reader.ReadToEnd()).Keys.Order(StringComparer.Ordinal).ToList();
        }
    }
}
