using WearableDistributor.Assignments;

namespace WearableDistributor.Builds;

/// <summary>
/// Saves a migrated ("My existing patch") build with the existing <see cref="PatchGenerator"/>, so the legacy files
/// <c>WearableDistributor.esp</c>, <c>WearableDistributor_DISTR.ini</c> and <c>WearableDistributor.patch.json</c> keep their
/// names, records and format. The saved part choices, variants, wardrobes and audiences are restored from each
/// assignment's legacy payload against a fresh scan, the same way the earlier app restored them.
/// </summary>
public static class LegacyBuildGenerator
{
    public static IReadOnlyList<PluginPatchOptions> Configurations(Build build, WearableScanResult scan, out IReadOnlyList<string> problems)
    {
        var list = new List<PluginPatchOptions>();
        var issues = new List<string>();
        var targeting = new NpcTargetingService(scan.Targets, scan.Npcs);
        var available = scan.Targets.GroupBy(t => t.TargetKind + "|" + t.FormId, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        foreach (var assignment in build.ActiveAssignments.Where(a => a.Legacy is not null))
        foreach (var member in assignment.Legacy!.Members)
        {
            var plugin = scan.Plugins.FirstOrDefault(p => p.Plugin.Equals(member.SourcePlugin, StringComparison.OrdinalIgnoreCase));
            if (plugin is null) { issues.Add(Loc.F($"{member.SourcePlugin} is not installed any more, so {member.OutfitName} was left as it is.")); continue; }
            var saved = member.Options;
            var excluded = saved.ExcludedPieceFormIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var config = new PluginPatchOptions
            {
                Source = plugin, OutfitName = member.OutfitName,
                WardrobeName = saved.WardrobeName, WardrobeWeight = saved.WardrobeWeight,
                DistributeToNpcs = saved.DistributeToNpcs, Chance = saved.Chance, Gender = saved.Gender,
                Pieces = plugin.Pieces.Select(p => Clone(p, !excluded.Contains(p.FormId))).ToList(),
                Keywords = scan.Targets.ToList(),
                MerchantCategories = saved.MerchantCategories.ToList(), IncludeMerchandiseWeapons = saved.IncludeMerchandiseWeapons,
                MerchantTargets = scan.Merchants.ToList(), AllowLewdParts = saved.AllowLewdParts, PartPreset = saved.PartPreset,
                PreferredColor = saved.PreferredColor, MatchVariants = saved.MatchVariants,
            };
            foreach (var piece in config.Pieces)
            {
                var choice = saved.PartChoices.FirstOrDefault(c => c.FormId.Equals(piece.FormId, StringComparison.OrdinalIgnoreCase));
                if (choice is not null) { piece.PartMode = choice.Mode; piece.OptionalChance = choice.Chance; }
                if (piece.IsLewd && !config.AllowLewdParts) piece.PartMode = "Excluded";
            }
            foreach (var savedRule in saved.TargetRules)
            {
                var collection = savedRule.Collection == "All installed mods" ? NpcTargetingService.AllCollection : savedRule.Collection;
                var known = targeting.GetGroupLabels(collection).Contains(savedRule.Group, StringComparer.OrdinalIgnoreCase);
                var filters = known ? savedRule.Filters.Where(f => !f.Category.Equals("NPC audience", StringComparison.OrdinalIgnoreCase)).ToList() : savedRule.Filters;
                var resolved = filters.Select(f => available.GetValueOrDefault(f.TargetKind + "|0x" + f.LocalId.ToString("X6") + "~" + f.Plugin)).ToList();
                if (resolved.Any(r => r is null)) { issues.Add(Loc.F($"A saved group of {member.OutfitName} no longer exists. Choose its people again.")); continue; }
                var rule = known ? targeting.BuildRule(savedRule.Group, collection) : new DistributionTargetRule { Collection = collection, Group = savedRule.Group };
                rule.Filters.AddRange(resolved.Select(r => new KeywordChoice { EditorId = r!.EditorId, Plugin = r.Plugin, Category = r.Category, TargetKind = r.TargetKind, LocalId = r.LocalId, Selected = true }));
                if (rule.Filters.Count == 0) continue;
                targeting.Resolve(rule, config.Gender);
                config.TargetRules.Add(rule);
            }
            list.Add(config);
        }
        problems = issues;
        return list;
    }

    /// <summary>Writes the legacy output into the build's folder (backup first, through <see cref="PatchGenerator"/>).</summary>
    public static PatchGenerationResult Generate(Build build, WearableScanResult scan, string framework = "SPID", IProgress<string>? progress = null)
    {
        if (!build.IsLegacy) throw new InvalidOperationException(Loc.T("Only the build moved from an earlier version uses the earlier patch writer."));
        var configurations = Configurations(build, scan, out var problems);
        if (configurations.Count == 0) throw new InvalidOperationException(string.Join(" ", problems.DefaultIfEmpty(Loc.T("Nothing to save."))));
        return PatchGenerator.Generate(configurations, build.OutputFolder, framework, null, progress);
    }

    private static WearableRecord Clone(WearableRecord piece, bool include) => new()
    {
        Plugin = piece.Plugin, LocalId = piece.LocalId, EditorId = piece.EditorId, Name = piece.Name, Slots = piece.Slots,
        Category = piece.Category, SourcePath = piece.SourcePath, SupportedGender = piece.SupportedGender, GenderEvidence = piece.GenderEvidence,
        WornModels = piece.WornModels, MeshEvidence = piece.MeshEvidence, PartMode = include ? "Required" : "Excluded",
    };
}
