namespace WearableDistributor.Assignments;

/// <summary>The NPCs a <see cref="TargetSpec"/> reaches, with counts for the UI.</summary>
public sealed record ResolvedTarget(
    IReadOnlyList<NpcRecord> Npcs,
    /// <summary>A few display names ("Hilde, Lars, Ulfric").</summary>
    IReadOnlyList<string> Samples,
    /// <summary>People the exclusions removed, per reason (children, followers…).</summary>
    IReadOnlyDictionary<string, int> ExcludedCounts)
{
    public int Count => Npcs.Count;
    public IReadOnlySet<NpcKey> Keys { get; } = Npcs.Select(n => n.Key).ToHashSet();
    /// <summary>"e.g. Hilde, Lars…" (empty when nobody matches).</summary>
    public string SampleText => Samples.Count == 0 ? "" : Loc.F($"e.g. {string.Join(", ", Samples)}") + (Count > Samples.Count ? "…" : "");
}

/// <summary>Turns a <see cref="TargetSpec"/> into the set of NPCs from the <see cref="NpcDatabase"/> (PLAN §3.1).</summary>
public static class TargetResolver
{
    public const string ExcludedChildren = "children", ExcludedFollowers = "followers", ExcludedEssential = "essential",
        ExcludedNamed = "named", ExcludedCustom = "custom", ExcludedRace = "race", ExcludedSex = "sex", ExcludedLevel = "level";

    public static ResolvedTarget Resolve(TargetSpec spec, NpcDatabase database, int samples = 3)
    {
        var include = spec.Categories.Where(c => !c.Excluded && c.Id.Length > 0).Select(c => c.Id).ToList();
        var exclude = spec.Categories.Where(c => c.Excluded && c.Id.Length > 0).Select(c => c.Id).ToList();
        var uniques = spec.UniqueNpcs.ToHashSet();
        var customExcluded = spec.Exclude.Custom.ToHashSet();
        var races = spec.ExcludedRaces.Select(r => NpcKey.TryParse(r, out var k) ? k : default).Where(k => !k.IsEmpty).ToHashSet();
        var level = spec.LevelRange();
        var excluded = new Dictionary<string, int>(StringComparer.Ordinal);
        var result = new List<NpcRecord>();
        foreach (var npc in database.Records)
        {
            var picked = uniques.Contains(npc.Key);
            var inCategory = include.Any(id => NpcDatabase.InCategory(npc, id)) || MatchesLegacy(npc, spec.LegacyAudiences);
            if (!picked && !(inCategory && npc.IsHumanoid)) continue;
            if (!picked && exclude.Any(id => NpcDatabase.InCategory(npc, id))) continue;
            string? reason = null;
            if (customExcluded.Contains(npc.Key)) reason = ExcludedCustom;
            else if (spec.Sex == SexChoice.Men && npc.Sex != NpcSex.Male || spec.Sex == SexChoice.Women && npc.Sex != NpcSex.Female) reason = ExcludedSex;
            else if (npc.Race is { } race && NpcKey.TryParse(race.Form, out var raceKey) && races.Contains(raceKey)) reason = ExcludedRace;
            else if (!picked)
            {
                // Hand-picked people are kept even when a broad exclusion would leave them out.
                if (spec.Exclude.Children && IsChild(npc)) reason = ExcludedChildren;
                else if (spec.Exclude.Followers && IsFollower(npc)) reason = ExcludedFollowers;
                else if (spec.Exclude.Essential && npc.Flags.HasFlag(NpcFlags.Essential)) reason = ExcludedEssential;
                else if (spec.Exclude.UniqueNamed && npc.IsUnique) reason = ExcludedNamed;
                else if (level is { } range && !InLevel(npc, range)) reason = ExcludedLevel;
            }
            if (reason is not null) { excluded[reason] = excluded.GetValueOrDefault(reason) + 1; continue; }
            result.Add(npc);
        }
        result.Sort((a, b) => a.Key.CompareTo(b.Key));
        var names = result.Where(n => !string.IsNullOrWhiteSpace(n.Name)).Select(n => n.Name.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(samples).ToList();
        return new ResolvedTarget(result, names, excluded);
    }

    public static bool IsChild(NpcRecord npc) => npc.IsChild || npc.IsChildRace;
    public static bool IsFollower(NpcRecord npc) => npc.HasTag("follower") || npc.FollowerEvidence.Count > 0;

    public static bool InLevel(NpcRecord npc, (int Min, int? Max) range)
    {
        var level = NpcSpidActor.EffectiveLevel(npc);
        return level >= range.Min && (range.Max is null || level <= range.Max);
    }

    private static bool MatchesLegacy(NpcRecord npc, List<List<FilterFormRef>> audiences) =>
        audiences.Any(audience => audience.Count > 0 && audience.All(filter => Has(npc, filter)));

    private static bool Has(NpcRecord npc, FilterFormRef filter)
    {
        bool Same(string form, string editorId) =>
            (filter.Form.Length > 0 && NpcKey.TryParse(filter.Form, out var a) && NpcKey.TryParse(form, out var b) && a == b) ||
            (filter.EditorId.Length > 0 && filter.EditorId.Equals(editorId, StringComparison.OrdinalIgnoreCase));
        return filter.Kind.ToLowerInvariant() switch
        {
            "faction" => npc.Factions.Any(f => Same(f.Form, f.EditorId)),
            "class" => npc.Classes.Any(f => Same(f.Form, f.EditorId)),
            "race" => npc.Races.Any(f => Same(f.Form, f.EditorId)) || npc.Race is { } r && Same(r.Form, r.EditorId),
            "npc" => Same(npc.Key.ScanFormId, npc.EditorId),
            "outfit" => npc.DefaultOutfits.Any(f => Same(f.Form, f.EditorId)),
            "voicetype" => npc.VoiceTypes.Any(f => Same(f.Form, f.EditorId)),
            "combatstyle" => npc.CombatStyles.Any(f => Same(f.Form, f.EditorId)),
            _ => npc.Keywords.Concat(npc.RaceKeywords).Any(f => Same(f.Form, f.EditorId)),
        };
    }
}
