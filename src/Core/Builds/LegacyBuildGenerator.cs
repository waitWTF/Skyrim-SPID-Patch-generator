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
    /// <param name="folders">The setup's game and mod folders: the build is never saved into them (<see cref="OutputFolderGuard"/>).</param>
    public static PatchGenerationResult Generate(Build build, WearableScanResult scan, string framework = "SPID", IProgress<string>? progress = null, GameFolders? folders = null)
    {
        if (!build.IsLegacy) throw new InvalidOperationException(Loc.T("Only the build moved from an earlier version uses the earlier patch writer."));
        if (string.IsNullOrWhiteSpace(build.OutputFolder)) throw new InvalidOperationException(Loc.T("Choose a folder for this build first."));
        OutputFolderGuard.EnsureAllowed(build.OutputFolder, folders, build.Name);
        var configurations = Configurations(build, scan, out var problems);
        if (configurations.Count == 0) throw new InvalidOperationException(string.Join(" ", problems.DefaultIfEmpty(Loc.T("Nothing to save."))));
        return PatchGenerator.Generate(configurations, build.OutputFolder, framework, null, progress);
    }

    /// <summary>
    /// "Move these rules into a new build": turns a migrated build into a normal one (new file names, its own new folder).
    /// Outfits the earlier app made from pieces are swapped for the mod's own outfit when <paramref name="findOutfit"/>
    /// finds one; otherwise the rule keeps pointing at the earlier patch's outfit and a note says so. The earlier files
    /// are not touched. Returns plain notes for the user.
    /// </summary>
    public static IReadOnlyList<string> MoveToNewBuild(Build build, string outputFolder, Func<LegacyMember, FormRefData?> findOutfit)
    {
        if (!build.IsLegacy) return [];
        var notes = new List<string>();
        var earlierFolder = build.OutputFolder;
        foreach (var assignment in build.Assignments)
        {
            if (assignment.Legacy is not { } legacy) continue;
            FormRefData Swap(FormRefData outfit)
            {
                if (!outfit.Plugin.Equals(PatchGenerator.OutputPluginName, StringComparison.OrdinalIgnoreCase)) return outfit;
                var member = legacy.Members.FirstOrDefault(m => PatchGenerator.StableEditorIdFor(m.SourcePlugin, m.OutfitName).Equals(outfit.EditorId, StringComparison.OrdinalIgnoreCase))
                    ?? (legacy.Members.Count == 1 ? legacy.Members[0] : null);
                if (member is not null && findOutfit(member) is { } found) return found.Clone();
                notes.Add(Loc.F($"The rule \"{assignment.Name}\" still uses {outfit.DisplayName} from your earlier patch. Pick an outfit for it before you turn the earlier patch off."));
                return outfit;
            }
            if (assignment.Always is { } always) assignment.Always = Swap(always);
            if (assignment.Sometimes is { } sometimes) foreach (var entry in sometimes.Entries) entry.Outfit = Swap(entry.Outfit);
            assignment.Legacy = null;
        }
        build.IsLegacy = false;
        build.Slug = Build.MakeSlug(build.Name);
        build.Priority = 10;
        build.LastPatch = null;
        build.OutputFolder = outputFolder;
        notes.Insert(0, earlierFolder.Length > 0
            ? Loc.F($"Your earlier patch files in {earlierFolder} are not changed. Both would dress the same people, so turn the earlier patch off in your mod manager once you have saved this build.")
            : Loc.T("Your earlier patch files are not changed. Both would dress the same people, so turn the earlier patch off in your mod manager once you have saved this build."));
        return notes;
    }

    private static WearableRecord Clone(WearableRecord piece, bool include) => new()
    {
        Plugin = piece.Plugin, LocalId = piece.LocalId, EditorId = piece.EditorId, Name = piece.Name, Slots = piece.Slots,
        Category = piece.Category, SourcePath = piece.SourcePath, SupportedGender = piece.SupportedGender, GenderEvidence = piece.GenderEvidence,
        WornModels = piece.WornModels, MeshEvidence = piece.MeshEvidence, PartMode = include ? "Required" : "Excluded",
    };
}
