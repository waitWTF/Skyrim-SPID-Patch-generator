using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WearableDistributor.Core.Tests.Localization;

/// <summary>
/// Every language shows the new desktop app in that language: each <c>{l:Tr '…'}</c> text in the desktop views and
/// each taxonomy name has a translation with the same placeholders in de, fr, es and zh-Hans (AGENTS rule 5).
/// </summary>
public sealed class CatalogCoverageTests
{
    private static readonly string[] Languages = ["de", "fr", "es", "zh-Hans"];

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "SkyrimSpidPatchGenerator.sln"))) return dir.FullName;
        throw new DirectoryNotFoundException("Repository root not found.");
    }

    private static Dictionary<string, string> Catalog(string language)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "src", "Core", "Translations", language + ".json")));
        return doc.RootElement.GetProperty("strings").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString() ?? "");
    }

    private static IEnumerable<string> ViewTexts()
    {
        var views = Path.Combine(RepoRoot(), "src", "Desktop");
        foreach (var file in Directory.EnumerateFiles(views, "*.axaml", SearchOption.AllDirectories))
            foreach (Match m in Regex.Matches(File.ReadAllText(file), @"\{l:Tr '((?:[^'\\]|\\.)*)'\}"))
                yield return WebUtility.HtmlDecode(m.Groups[1].Value.Replace("\\'", "'"));
    }

    private static string Placeholders(string text) =>
        string.Join(",", Regex.Matches(text, @"\{\d+(?::[^}]*)?\}").Select(m => m.Value).Order(StringComparer.Ordinal));

    [Fact]
    public void EveryDesktopViewTextIsTranslated()
    {
        var texts = ViewTexts().Distinct().ToList();
        Assert.NotEmpty(texts);
        foreach (var language in Languages)
        {
            var catalog = Catalog(language);
            var missing = texts.Where(t => !catalog.TryGetValue(t, out var v) || string.IsNullOrWhiteSpace(v)).ToList();
            Assert.True(missing.Count == 0, $"{language} is missing: {string.Join(" | ", missing.Take(10))}");
        }
    }

    [Fact]
    public void EveryTaxonomyNameIsTranslated()
    {
        var names = TaxonomyTree.Default.AllNodes.Select(n => n.Name).Distinct().ToList();
        foreach (var language in Languages)
        {
            var catalog = Catalog(language);
            Assert.All(names, name => Assert.True(catalog.ContainsKey(name), $"{language}: {name}"));
        }
    }

    [Fact]
    public void TranslationsKeepTheirPlaceholders()
    {
        foreach (var language in Languages)
            foreach (var (key, value) in Catalog(language).Where(p => p.Value.Length > 0 && p.Key.Contains('{')))
                Assert.True(Placeholders(key) == Placeholders(value), $"{language}: {key} → {value}");
    }

    [Fact]
    public void TheModManagerProfileLabelIsGeneral()
    {
        var texts = ViewTexts().ToList();
        Assert.Contains("Mod manager profile:", texts);
        Assert.DoesNotContain(texts, t => t.Contains("Mod Organizer 2 profile", StringComparison.Ordinal));
    }
}
