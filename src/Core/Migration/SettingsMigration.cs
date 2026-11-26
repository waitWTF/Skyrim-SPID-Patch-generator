using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using WearableDistributor.Assignments;
using WearableDistributor.Builds;

namespace WearableDistributor.Migration;

public sealed record MigrationResult(AppPreferences Preferences, int FromSchema, bool Migrated, bool ReadOnly, string? BackupPath, IReadOnlyList<string> Notes);

/// <summary>
/// Settings schema ≤ 7 → 8 (PLAN §5). On first load the old file is copied to <c>settings.v7.bak.json</c>, then every saved
/// outfit set-up becomes an <see cref="Assignment"/> and every wardrobe pool a "pick one, may change over time" assignment,
/// all in one build named "My existing patch" that points at the existing output folder and keeps the legacy file names
/// (<c>WearableDistributor.esp</c>, <c>WearableDistributor_DISTR.ini</c>, <c>WearableDistributor.patch.json</c>).
/// Settings from a newer app (schema &gt; 8) are opened read-only.
/// </summary>
public static class SettingsMigration
{
    public const string BackupFileName = "settings.v7.bak.json";
    public const string LegacyBuildName = "My existing patch";
    public const string LegacyBuildSlug = "MyExistingPatch";
    private const string OutfitSeparator = "|outfit|";

    public static MigrationResult LoadAndMigrate(string settingsPath)
    {
        if (!File.Exists(settingsPath)) return new MigrationResult(new AppPreferences(), SchemaVersions.Builds, false, false, null, []);
        var text = File.ReadAllText(settingsPath);
        var schema = ReadSchema(text);
        if (schema > SchemaVersions.Latest)
        {
            var lenient = JsonSerializer.Deserialize<AppPreferences>(text, BuildStore.JsonOptions) ?? new AppPreferences();
            return new MigrationResult(lenient, schema, false, true, null,
                [Loc.T("These settings were made by a newer version of the app. You can look at them, but nothing is saved until you update.")]);
        }
        var preferences = PreferencesService.Load(settingsPath);
        if (preferences.Builds.Count > 0 || preferences.MigratedFromSchema > 0 || schema >= SchemaVersions.Builds)
            return new MigrationResult(preferences, schema, false, false, null, []);

        var backup = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(settingsPath))!, BackupFileName);
        if (!File.Exists(backup)) File.Copy(settingsPath, backup, false);
        var notes = new List<string>();
        Migrate(preferences, schema, notes);
        PreferencesService.Save(settingsPath, preferences);
        return new MigrationResult(preferences, schema, true, false, backup, notes);
    }

    /// <summary>Reads <c>SchemaVersion</c> without normalizing (missing = 1).</summary>
    public static int ReadSchema(string json)
    {
        try
        {
            if (JsonNode.Parse(json) is JsonObject root)
                foreach (var (name, value) in root)
                    if (name.Equals("SchemaVersion", StringComparison.OrdinalIgnoreCase) && value is JsonValue v && v.TryGetValue<int>(out var n)) return n;
        }
        catch (JsonException) { }
        return 1;
    }

    /// <summary>Converts the schema ≤ 7 outfit set-ups of <paramref name="preferences"/> into the "My existing patch" build (in place).</summary>
    public static void Migrate(AppPreferences preferences, int fromSchema, List<string>? notes = null, PatchManifest? existingManifest = null)
    {
        notes ??= [];
        preferences.MigratedFromSchema = Math.Max(1, fromSchema);
        if (preferences.DistributionSettings.Count == 0 && string.IsNullOrWhiteSpace(preferences.OutputPath)) return;
        existingManifest ??= TryReadManifest(preferences.OutputPath);
        var build = new Build
        {
            Name = LegacyBuildName, Slug = LegacyBuildSlug, OutputFolder = preferences.OutputPath, Priority = 0, IsLegacy = true,
            SpidTarget = new SpidTarget { Version = "7.3" },
        };
        var order = 0;
        var entries = preferences.DistributionSettings.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var pool in entries.Where(p => !string.IsNullOrWhiteSpace(p.Value.WardrobeName))
                     .GroupBy(p => p.Value.WardrobeName.Trim(), StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
            build.Assignments.Add(FromWardrobe(pool.Key, pool.ToList(), order++, existingManifest));
        foreach (var (key, options) in entries.Where(p => string.IsNullOrWhiteSpace(p.Value.WardrobeName)))
            build.Assignments.Add(FromSetting(key, options, order++, existingManifest));
        preferences.Builds.Add(build);
        preferences.ActiveBuildId = build.Id;
        notes.Add(Loc.F($"Your {build.Assignments.Count} saved outfit set-up(s) are now rules in the build \"{LegacyBuildName}\". Its files keep their old names."));
    }

    private static (string Plugin, string Outfit) SplitKey(string key, SavedDistributionOptions options)
    {
        var at = key.IndexOf(OutfitSeparator, StringComparison.OrdinalIgnoreCase);
        var plugin = at < 0 ? key : key[..at];
        var outfit = options.OutfitName.Length > 0 ? options.OutfitName : at < 0 ? Path.GetFileNameWithoutExtension(plugin) : key[(at + OutfitSeparator.Length)..];
        return (plugin, outfit);
    }

    private static FormRefData LegacyOutfit(string plugin, string outfitName) =>
        new(PatchGenerator.OutputPluginName, 0, PatchGenerator.StableEditorIdFor(plugin, outfitName), outfitName);

    private static LegacyMember Member(string key, SavedDistributionOptions options)
    {
        var (plugin, outfit) = SplitKey(key, options);
        var copy = JsonSerializer.Deserialize<SavedDistributionOptions>(JsonSerializer.Serialize(options))!;
        return new LegacyMember { SettingsKey = key, SourcePlugin = plugin, OutfitName = outfit, Options = copy };
    }

    private static Assignment FromSetting(string key, SavedDistributionOptions options, int order, PatchManifest? manifest)
    {
        var (plugin, outfitName) = SplitKey(key, options);
        var outfit = LegacyOutfit(plugin, outfitName);
        var chance = Chance(options.Chance);
        var assignment = new Assignment
        {
            Name = options.DistributeToNpcs ? outfitName : Loc.F($"{outfitName} (traders only)"),
            Order = order,
            Enabled = true,
            Who = Target(options, manifest?.Entries.FirstOrDefault(e => Same(e, plugin, outfitName))),
            Legacy = new LegacyPayload { Members = [Member(key, options)] },
        };
        if (!options.DistributeToNpcs) return assignment;
        if (chance >= 100) assignment.Always = outfit;
        else assignment.Sometimes = new SometimesSpec
        {
            Entries = [new PickOneEntry { Outfit = outfit, Share = chance }],
            KeepOriginalShare = 100 - chance,
            // The old patch wrote plain chances: re-rolled each game launch.
            Stability = Stability.ReRollEachLaunch,
        };
        return assignment;
    }

    private static Assignment FromWardrobe(string name, List<KeyValuePair<string, SavedDistributionOptions>> members, int order, PatchManifest? manifest)
    {
        var first = members[0].Value;
        var chance = Chance(first.Chance);
        var totalWeight = Math.Max(1, members.Sum(m => Math.Clamp(m.Value.WardrobeWeight, 1, 10)));
        var entries = members.Select(m =>
        {
            var (plugin, outfitName) = SplitKey(m.Key, m.Value);
            return new PickOneEntry { Outfit = LegacyOutfit(plugin, outfitName), Share = Math.Round(chance * Math.Clamp(m.Value.WardrobeWeight, 1, 10) / (decimal)totalWeight, 4) };
        }).ToList();
        var sum = entries.Sum(e => e.Share);
        if (entries.Count > 0 && sum != chance) entries[^1].Share += chance - sum;
        var firstKey = SplitKey(members[0].Key, first);
        return new Assignment
        {
            Name = name, Order = order,
            Who = Target(first, manifest?.Entries.FirstOrDefault(e => Same(e, firstKey.Plugin, firstKey.Outfit))),
            Sometimes = new SometimesSpec { Entries = entries, KeepOriginalShare = 100 - chance, Stability = Stability.MayChangeOverTime },
            Legacy = new LegacyPayload { Members = members.Select(m => Member(m.Key, m.Value)).ToList() },
        };
    }

    private static bool Same(PatchManifestEntry entry, string plugin, string outfit) =>
        entry.SourcePlugin.Equals(plugin, StringComparison.OrdinalIgnoreCase) && entry.OutfitName.Equals(outfit, StringComparison.OrdinalIgnoreCase);

    /// <summary>Audiences → categories where a named group matches the category tree, else the old filters; resolved NPCs → uniques.</summary>
    private static TargetSpec Target(SavedDistributionOptions options, PatchManifestEntry? manifestEntry)
    {
        var spec = new TargetSpec
        {
            Sex = options.Gender switch { "Female" => SexChoice.Women, "Male" => SexChoice.Men, _ => SexChoice.Any },
            // The old patch had no automatic exclusions beyond its own protected groups; keep reach unchanged.
            Exclude = new ExclusionSpec { Children = true, Followers = false, Essential = false },
        };
        foreach (var rule in options.TargetRules)
        {
            var node = TaxonomyTree.Default.AllNodes.FirstOrDefault(n => n.Kind != TaxonomyNodeKind.Virtual &&
                (n.Name.Equals(rule.Group, StringComparison.OrdinalIgnoreCase) || n.Name.Equals(rule.Group + "s", StringComparison.OrdinalIgnoreCase)));
            var refinements = rule.Filters.Where(f => !f.Category.Equals("NPC audience", StringComparison.OrdinalIgnoreCase)).ToList();
            if (node is not null && refinements.Count == 0) { spec.Categories.Add(new CategoryPick(node.Id)); continue; }
            var audience = rule.Filters.Select(f => new FilterFormRef
            {
                Kind = f.TargetKind, EditorId = f.EditorId,
                Form = "0x" + f.LocalId.ToString("X6", CultureInfo.InvariantCulture) + "~" + f.Plugin,
            }).ToList();
            if (audience.Count > 0) spec.LegacyAudiences.Add(audience);
        }
        var resolved = manifestEntry?.WardrobeTargets.SelectMany(r => r.ResolvedNpcFormIds) ?? [];
        foreach (var id in resolved.Distinct(StringComparer.OrdinalIgnoreCase))
            if (NpcKey.TryParse(id, out var key) && !spec.UniqueNpcs.Contains(key)) spec.UniqueNpcs.Add(key);
        return spec;
    }

    private static decimal Chance(string? text) =>
        int.TryParse((text ?? "").Trim().TrimEnd('%'), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n is >= 1 and <= 100 ? n : 25;

    private static PatchManifest? TryReadManifest(string outputPath)
    {
        try { return string.IsNullOrWhiteSpace(outputPath) || !File.Exists(PatchGenerator.ManifestPathFor(outputPath)) ? null : PatchInventoryService.ReadManifest(outputPath); }
        catch (Exception error) when (error is IOException or InvalidDataException or JsonException or UnauthorizedAccessException) { return null; }
    }
}
