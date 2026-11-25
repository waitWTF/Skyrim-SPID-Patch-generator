using System.Text.Json;
using System.Text.RegularExpressions;

namespace WearableDistributor;

/// <summary>A user's category choice for one NPC, keyed by plugin + local id.</summary>
public sealed class CategoryCorrection
{
    public string CategoryId { get; set; } = "";
    /// <summary>EditorID when the correction was made: re-keys the correction if the local id changes (ESL compaction).</summary>
    public string EditorId { get; set; } = "";
    /// <summary><see cref="NpcRecord.RecordHash"/> when the correction was made.</summary>
    public string RecordHash { get; set; } = "";
    public List<string> TagsAdd { get; set; } = [];
    public List<string> TagsRemove { get; set; } = [];
    public DateTime SetAtUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>A generalised correction: every NPC that uses a template, or whose EditorID in a plugin matches a glob.</summary>
public sealed class CategoryRule
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    public string CategoryId { get; set; } = "";
    /// <summary>Template (NPC or leveled list) key, e.g. <c>Skyrim.esm|01E770</c>; matched against the NPC's template.</summary>
    public string? Template { get; set; }
    public string? Plugin { get; set; }
    /// <summary><c>MBP_Archer*</c>; needs <see cref="Plugin"/> or applies to every plugin.</summary>
    public string? EditorIdGlob { get; set; }
    public DateTime SetAtUtc { get; set; } = DateTime.UtcNow;

    private static bool UsesTemplate(NpcRecord npc, string template)
    {
        if (npc.Template is null || !NpcKey.TryParse(template, out var wanted)) return false;
        return npc.Template.LeveledAncestry.Select(r => r.Form).Append(npc.Template.TemplateForm)
            .Any(form => NpcKey.TryParse(form, out var key) && key == wanted);
    }

    internal int Specificity => Template is not null ? 3 : EditorIdGlob is not null ? 2 : Plugin is not null ? 1 : 0;

    public bool Matches(NpcRecord npc)
    {
        if (Template is null && Plugin is null && EditorIdGlob is null) return false;
        if (Template is not null && !UsesTemplate(npc, Template)) return false;
        if (Plugin is not null && !npc.OriginPlugin.Equals(Plugin, StringComparison.OrdinalIgnoreCase)) return false;
        if (EditorIdGlob is not null && !Regex.IsMatch(npc.EditorId, "^" + Regex.Escape(EditorIdGlob).Replace("\\*", ".*") + "$", RegexOptions.IgnoreCase)) return false;
        return true;
    }
}

/// <summary>On-disk form (schema-versioned JSON).</summary>
public sealed class CategoryCorrectionsFile
{
    public int SchemaVersion { get; set; } = CategoryCorrections.SchemaVersion;
    public Dictionary<string, CategoryCorrection> Corrections { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<CategoryRule> Rules { get; set; } = [];
}

public sealed record ResolvedCorrection(string CategoryId, CategoryStatus Status, string Source, bool Stale, IReadOnlyList<string> TagsAdd, IReadOnlyList<string> TagsRemove);

/// <summary>
/// User corrections: single-NPC correction &gt; rule (template &gt; plugin + EditorID glob &gt; plugin) &gt; classifier.
/// Stored as <c>category-corrections.json</c> in <see cref="PlatformPaths.SettingsRoot"/>.
/// </summary>
public sealed class CategoryCorrections
{
    public const int SchemaVersion = 1;
    public const string FileName = "category-corrections.json";
    private readonly CategoryCorrectionsFile data;

    public CategoryCorrections() : this(new CategoryCorrectionsFile()) { }
    private CategoryCorrections(CategoryCorrectionsFile data) { this.data = data; }

    public static string DefaultPath => Path.Combine(PlatformPaths.SettingsRoot, FileName);
    public IReadOnlyDictionary<string, CategoryCorrection> Corrections => data.Corrections;
    public IReadOnlyList<CategoryRule> Rules => data.Rules;
    /// <summary>True when the file was written by a newer version: it is read but never overwritten.</summary>
    public bool IsReadOnly { get; private set; }

    public void Set(NpcRecord npc, string categoryId, IEnumerable<string>? tagsAdd = null, IEnumerable<string>? tagsRemove = null)
    {
        if (!TaxonomyTree.Default.IsLeaf(categoryId)) throw new ArgumentException("Not a category leaf: " + categoryId, nameof(categoryId));
        data.Corrections[npc.Key.ToString()] = new CategoryCorrection
        {
            CategoryId = categoryId, EditorId = npc.EditorId, RecordHash = npc.RecordHash,
            TagsAdd = tagsAdd?.ToList() ?? [], TagsRemove = tagsRemove?.ToList() ?? []
        };
    }

    public bool Remove(NpcKey key) => data.Corrections.Remove(key.ToString());

    public CategoryRule AddRule(CategoryRule rule)
    {
        if (!TaxonomyTree.Default.IsLeaf(rule.CategoryId)) throw new ArgumentException("Not a category leaf: " + rule.CategoryId, nameof(rule));
        data.Rules.Add(rule); return rule;
    }

    public bool RemoveRule(string id) => data.Rules.RemoveAll(rule => rule.Id == id) > 0;

    /// <summary>The user's category for <paramref name="npc"/>, or null to use the classifier.</summary>
    public ResolvedCorrection? Resolve(NpcRecord npc)
    {
        if (data.Corrections.TryGetValue(npc.Key.ToString(), out var correction))
            return new ResolvedCorrection(correction.CategoryId, CategoryStatus.Corrected, "Correction " + npc.Key,
                correction.RecordHash.Length > 0 && npc.RecordHash.Length > 0 && correction.RecordHash != npc.RecordHash, correction.TagsAdd, correction.TagsRemove);
        var rule = data.Rules.Where(r => r.Matches(npc)).OrderByDescending(r => r.Specificity).FirstOrDefault();
        return rule is null ? null : new ResolvedCorrection(rule.CategoryId, CategoryStatus.Rule, "Rule " + rule.Id, false, [], []);
    }

    /// <summary>True when the NPC changed since the user categorised it ("record changed since you categorised it").</summary>
    public bool IsStale(NpcRecord npc) => Resolve(npc)?.Stale == true;

    /// <summary>
    /// Moves corrections whose key no longer exists but whose EditorID does (same plugin) to the new key.
    /// Corrections for missing plugins stay dormant. Returns the moved keys (old → new).
    /// </summary>
    public IReadOnlyList<(string From, string To)> Rekey(NpcDatabase database)
    {
        var moved = new List<(string, string)>();
        foreach (var (key, correction) in data.Corrections.ToList())
        {
            if (!NpcKey.TryParse(key, out var parsed) || database.Find(parsed) is not null || correction.EditorId.Length == 0) continue;
            var match = database.Records.FirstOrDefault(npc => npc.OriginPlugin.Equals(parsed.Plugin, StringComparison.OrdinalIgnoreCase) &&
                npc.EditorId.Equals(correction.EditorId, StringComparison.OrdinalIgnoreCase));
            if (match is null || data.Corrections.ContainsKey(match.Key.ToString())) continue;
            data.Corrections.Remove(key); data.Corrections[match.Key.ToString()] = correction; moved.Add((key, match.Key.ToString()));
        }
        return moved;
    }

    public static CategoryCorrections Load(string? path = null)
    {
        path ??= DefaultPath;
        if (!File.Exists(path)) return new CategoryCorrections();
        var file = JsonSerializer.Deserialize(File.ReadAllText(path), NpcJsonContext.Default.CategoryCorrectionsFile) ?? new CategoryCorrectionsFile();
        var corrections = new CategoryCorrections(new CategoryCorrectionsFile
        {
            SchemaVersion = file.SchemaVersion, Rules = file.Rules,
            Corrections = new Dictionary<string, CategoryCorrection>(file.Corrections, StringComparer.OrdinalIgnoreCase)
        }) { IsReadOnly = file.SchemaVersion > SchemaVersion };
        return corrections;
    }

    public void Save(string? path = null)
    {
        if (IsReadOnly) throw new InvalidOperationException("The category corrections file was written by a newer version and is read-only.");
        path ??= DefaultPath;
        if (Path.GetDirectoryName(Path.GetFullPath(path)) is { Length: > 0 } folder) Directory.CreateDirectory(folder);
        data.SchemaVersion = SchemaVersion;
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(data, new JsonSerializerOptions(NpcJsonContext.Default.Options) { WriteIndented = true, TypeInfoResolver = NpcJsonContext.Default }));
        File.Move(temp, path, true);
    }
}
