using System.Text.RegularExpressions;

namespace WearableDistributor;

public sealed class ClassifierThresholds
{
    /// <summary>At or above: assigned automatically.</summary>
    public double Auto { get; set; } = 0.75;
    /// <summary>At or above (and below <see cref="Auto"/>): Uncategorized with a one-click suggestion.</summary>
    public double Suggestion { get; set; } = 0.40;
}

public sealed class CategoryScore
{
    public string CategoryId { get; set; } = "";
    public double Score { get; set; }
    public List<CategoryEvidence> Evidence { get; set; } = [];
    public override string ToString() => $"{CategoryId} {Score:0.000}";
}

public sealed class ClassificationResult
{
    /// <summary>Primary leaf, or <see cref="TaxonomyTree.UncategorizedId"/> below the auto threshold.</summary>
    public string CategoryId { get; set; } = TaxonomyTree.UncategorizedId;
    /// <summary>Best leaf even when not auto-assigned (the suggestion when <see cref="Status"/> is Suggested).</summary>
    public string BestCategoryId { get; set; } = TaxonomyTree.UncategorizedId;
    public double Confidence { get; set; }
    public CategoryStatus Status { get; set; } = CategoryStatus.Uncategorized;
    public double GroupConfidence { get; set; }
    public double RoleConfidence { get; set; }
    public bool Mixed { get; set; }
    public string? SecondaryGroupId { get; set; }
    /// <summary>Best leaf first, then up to two alternates from other groups or roles.</summary>
    public List<CategoryScore> Ranked { get; set; } = [];
    public List<string> Tags { get; set; } = [];
    public List<CategoryEvidence> Evidence => Ranked.FirstOrDefault()?.Evidence ?? [];
    public string? SuggestedCategoryId => Status == CategoryStatus.Suggested ? BestCategoryId : null;
    public override string ToString() => $"{BestCategoryId} {Confidence:0.000} {Status}";
}

/// <summary>
/// Two-stage weighted-evidence classifier (docs/research/04-npc-taxonomy.md §3): noisy-OR scores, first per group
/// (group evidence), then per role inside the winning group (role evidence). Confidence = conf_group × conf_role.
/// Data-driven by <see cref="TaxonomySignalTable"/>.
/// </summary>
public sealed class NpcClassifier
{
    private readonly TaxonomyTree tree;
    private readonly TaxonomySignalTable table;
    private readonly Dictionary<SignalSource, Dictionary<string, List<TaxonomySignal>>> exact = [];
    private readonly Dictionary<SignalSource, List<(Regex Pattern, TaxonomySignal Signal)>> globs = [];
    private readonly Dictionary<(SignalSource, string), List<TaxonomySignal>> matchCache = [];
    private readonly object cacheLock = new();
    public ClassifierThresholds Thresholds { get; }
    public TaxonomyTree Tree => tree;

    public NpcClassifier(TaxonomyTree? tree = null, TaxonomySignalTable? table = null, ClassifierThresholds? thresholds = null)
    {
        this.tree = tree ?? TaxonomyTree.Default;
        this.table = table ?? TaxonomySignalTable.Default;
        Thresholds = thresholds ?? new ClassifierThresholds();
        foreach (var signal in this.table.Signals)
        {
            if (!this.tree.Contains(signal.Target)) throw new InvalidOperationException("Signal targets unknown category " + signal.Target);
            if (signal.Pattern.Contains('*'))
            {
                var regex = new Regex("^" + Regex.Escape(signal.Pattern).Replace("\\*", ".*") + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
                (globs.TryGetValue(signal.Source, out var list) ? list : globs[signal.Source] = []).Add((regex, signal));
            }
            else
            {
                var map = exact.TryGetValue(signal.Source, out var m) ? m : exact[signal.Source] = new(StringComparer.OrdinalIgnoreCase);
                (map.TryGetValue(signal.Pattern, out var list) ? list : map[signal.Pattern] = []).Add(signal);
            }
        }
    }

    // ------------------------------------------------------------------ evidence

    private sealed record Hit(TaxonomySignal Signal, string Target, double Strength, double Share, string Detail, bool FromTemplate);

    private List<TaxonomySignal> Lookup(SignalSource source, string editorId)
    {
        if (string.IsNullOrEmpty(editorId)) return [];
        lock (cacheLock)
        {
            if (matchCache.TryGetValue((source, editorId), out var cached)) return cached;
            var found = new List<TaxonomySignal>();
            if (exact.TryGetValue(source, out var map) && map.TryGetValue(editorId, out var rows)) found.AddRange(rows);
            if (globs.TryGetValue(source, out var list)) found.AddRange(list.Where(item => item.Pattern.IsMatch(editorId)).Select(item => item.Signal));
            return matchCache[(source, editorId)] = found;
        }
    }

    private List<Hit> Collect(NpcRecord npc)
    {
        var official = NpcDatabase.IsOfficialPlugin(npc.OriginPlugin);
        var reliability = (official ? 1.0 : 0.9) * (npc.Template?.Unresolved == true ? 0.7 : 1.0);
        var raw = new List<Hit>();
        void Match(SignalSource source, string editorId, double share, bool fromTemplate = false)
        {
            foreach (var signal in Lookup(source, editorId))
                raw.Add(new Hit(signal, !official && signal.ModTarget is { } mod ? mod : signal.Target, signal.Weight * reliability * share, share, editorId, fromTemplate));
        }
        var templated = npc.Template is { } t ? t.TemplateFlags : 0;
        foreach (var faction in npc.Factions) Match(SignalSource.Faction, faction.EditorId, faction.Share, (templated & 0x04) != 0);
        foreach (var faction in npc.Factions.Where(f => f.IsVendor)) Match(SignalSource.VendorFaction, faction.EditorId, faction.Share, (templated & 0x04) != 0);
        foreach (var item in npc.Classes) Match(SignalSource.Class, item.EditorId, item.Share, (templated & 0x02) != 0);
        foreach (var item in npc.Keywords.Concat(npc.RaceKeywords)) Match(SignalSource.Keyword, item.EditorId, item.Share, (templated & 0x1000) != 0);
        foreach (var item in npc.Races) Match(SignalSource.Race, item.EditorId, item.Share, (templated & 0x01) != 0);
        foreach (var item in npc.VoiceTypes) Match(SignalSource.Voice, item.EditorId, item.Share, (templated & 0x01) != 0);
        foreach (var item in npc.CombatStyles) Match(SignalSource.CombatStyle, item.EditorId, item.Share, (templated & 0x10) != 0);
        foreach (var item in npc.DefaultOutfits) Match(SignalSource.Outfit, item.EditorId, item.Share, (templated & 0x100) != 0);
        foreach (var item in npc.Packages) Match(SignalSource.Package, item.EditorId, item.Share, (templated & 0x20) != 0);
        var ancestry = npc.Template?.LeveledAncestry ?? [];
        foreach (var item in ancestry) Match(SignalSource.LeveledList, item.EditorId, item.Share, true);
        Match(SignalSource.EditorIdOrTemplate, npc.EditorId, 1);
        foreach (var id in (npc.Template?.ChainEditorIds ?? []).Distinct(StringComparer.OrdinalIgnoreCase)) Match(SignalSource.EditorIdOrTemplate, id, 1, true);
        foreach (var token in Tokens(npc.EditorId).Distinct()) MatchToken(SignalSource.EditorIdToken, token, npc.EditorId, false);
        foreach (var id in (npc.Template?.ChainEditorIds ?? []).Distinct(StringComparer.OrdinalIgnoreCase))
            foreach (var token in Tokens(id).Distinct()) MatchToken(SignalSource.EditorIdToken, token, id, true);
        foreach (var token in Words(npc.Name).Distinct()) MatchToken(SignalSource.NameToken, token, npc.Name, false);
        if (!official) foreach (var token in Words(Path.GetFileNameWithoutExtension(npc.OriginPlugin)).Concat(Tokens(Path.GetFileNameWithoutExtension(npc.OriginPlugin))).Distinct())
            MatchToken(SignalSource.PluginToken, token, npc.OriginPlugin, false);

        // Flag and race evidence that the tables cannot express.
        void Code(string target, double weight, SignalStage stage, string because, string detail, string family) =>
            raw.Add(new Hit(new TaxonomySignal(SignalSource.Race, detail, target, weight, stage, because, family), target, weight * reliability, 1, detail, false));
        if (npc.IsChild) Code("children.children", 0.95, SignalStage.Both, "Belongs to a child race", npc.Race?.EditorId ?? "child race", "childrace");
        if (npc.Flags.HasFlag(NpcFlags.Summonable)) Code("special.summoned", 0.95, SignalStage.Both, "Can only be summoned", "Summonable flag", "summonable");
        if (npc.Flags.HasFlag(NpcFlags.CharGenPreset)) Code("special.presets", 0.95, SignalStage.Both, "Is a character-creation preset", "CharGen preset flag", "preset");
        if (npc.Flags.HasFlag(NpcFlags.Ghost)) Code("unique.ghosts", 0.7, SignalStage.Both, "Is a ghost", "Ghost flag", "ghost");
        if (npc.IsUnique)
        {
            Code("unique", 0.30, SignalStage.Group, "Has a unique name and record", "Unique flag", "unique");
            if (npc.Flags.HasFlag(NpcFlags.Essential) || npc.Flags.HasFlag(NpcFlags.Protected))
                Code("unique.story", 0.5, SignalStage.Hint, "Is protected from dying by accident", "Essential/Protected flag", "story");
            if (npc.Flags.HasFlag(NpcFlags.Essential) && npc.Flags.HasFlag(NpcFlags.PcLevelMult))
                Code(official ? "followers.vanilla" : "followers.modded", 0.25, SignalStage.Both, "Levels with the player and cannot die, like most followers", "Unique + Essential + PC level", "followerprofile");
        }

        // One hit per family (or per signal when no family): the strongest.
        return raw.GroupBy(hit => (hit.Signal.Family ?? hit.Signal.Source + ":" + hit.Signal.Pattern) + "→" + hit.Target)
            .Select(group => group.MaxBy(hit => hit.Strength)!).ToList();

        void MatchToken(SignalSource source, string token, string detail, bool fromTemplate)
        {
            foreach (var signal in Lookup(source, token).Concat(token.EndsWith('s') ? Lookup(source, token[..^1]) : []))
                raw.Add(new Hit(signal, !official && signal.ModTarget is { } mod ? mod : signal.Target, signal.Weight * reliability, 1, detail, fromTemplate));
        }
    }

    // ------------------------------------------------------------------ scoring

    private static double NoisyOr(IEnumerable<double> strengths) => 1 - strengths.Aggregate(1.0, (product, w) => product * (1 - Math.Clamp(w, 0, 1)));
    private static double Credit(double s1, double s2) => Math.Min(1, 0.6 + 2 * (s1 - s2));

    private Dictionary<string, double> Penalties(NpcRecord npc, IReadOnlyCollection<string> groups)
    {
        var factor = groups.ToDictionary(g => g, _ => 1.0, StringComparer.OrdinalIgnoreCase);
        foreach (var penalty in table.Penalties)
        {
            var applies = penalty.Source switch
            {
                SignalSource.Faction => npc.Factions.Any(f => Glob(penalty.Pattern, f.EditorId)),
                SignalSource.Class => npc.Classes.Any(f => Glob(penalty.Pattern, f.EditorId)),
                SignalSource.Keyword => npc.Keywords.Any(f => Glob(penalty.Pattern, f.EditorId)),
                SignalSource.Race => npc.Races.Any(f => Glob(penalty.Pattern, f.EditorId)),
                _ => false
            };
            if (applies && factor.ContainsKey(penalty.Group)) factor[penalty.Group] *= 1 - penalty.P;
        }
        foreach (var group in groups)
        {
            if (npc.IsChild && group is not "children" and not "special" and not TaxonomyTree.UncategorizedGroupId) factor[group] *= 0.1;
            if ((npc.Flags.HasFlag(NpcFlags.Summonable) || npc.Flags.HasFlag(NpcFlags.CharGenPreset)) && group != "special") factor[group] *= 0.1;
        }
        return factor;
    }

    private static bool Glob(string pattern, string value) => pattern.Contains('*')
        ? Regex.IsMatch(value, "^" + Regex.Escape(pattern).Replace("\\*", ".*") + "$", RegexOptions.IgnoreCase)
        : pattern.Equals(value, StringComparison.OrdinalIgnoreCase);

    private static CategoryEvidence Evidence(Hit hit) => new()
    { CategoryId = hit.Target, Text = hit.Signal.Because, Detail = hit.Detail, Weight = Math.Round(hit.Strength, 3) };

    /// <summary>Two-stage classification (the default).</summary>
    public ClassificationResult Classify(NpcRecord npc)
    {
        var hits = Collect(npc);
        var result = new ClassificationResult();
        // Stage 1: groups.
        var groupIds = hits.Select(h => TaxonomyTree.GroupIdOf(h.Target)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var groupScores = new Dictionary<string, (double Score, List<Hit> Hits)>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in groupIds)
        {
            var mine = hits.Where(h => TaxonomyTree.GroupIdOf(h.Target).Equals(group, StringComparison.OrdinalIgnoreCase)).ToList();
            var direct = mine.Where(h => h.Signal.Stage is SignalStage.Group or SignalStage.Both).ToList();
            var score = direct.Count > 0 ? NoisyOr(direct.Select(h => h.Strength))
                : NoisyOr(mine.Where(h => h.Signal.Stage == SignalStage.Role).Select(h => h.Strength * 0.5));
            groupScores[group] = (score, direct.Count > 0 ? direct : mine.Where(h => h.Signal.Stage == SignalStage.Role).ToList());
        }
        TemplateFactionOverride(npc, hits, groupScores);
        var factors = Penalties(npc, groupScores.Keys);
        var ranked = groupScores.Select(pair => (Group: pair.Key, Score: pair.Value.Score * factors[pair.Key], pair.Value.Hits))
            .Where(item => item.Score > 0).OrderByDescending(item => item.Score).ToList();
        result.Tags = Tags(npc);
        if (ranked.Count == 0) return Finish(npc, result);
        var (topGroup, s1, groupHits) = ranked[0];
        var s2 = ranked.Count > 1 ? ranked[1].Score : 0;
        result.GroupConfidence = s1 * Credit(s1, s2);

        // Stage 2: roles inside the winning group.
        var (leaf, roleConfidence, roleHits, roleRanked) = Role(topGroup, hits);
        result.RoleConfidence = roleConfidence;
        result.BestCategoryId = leaf;
        result.Confidence = Math.Round(result.GroupConfidence * roleConfidence, 4);
        var evidence = groupHits.Concat(roleHits).DistinctBy(h => h.Signal).OrderByDescending(h => h.Strength).Select(Evidence).ToList();
        result.Ranked.Add(new CategoryScore { CategoryId = leaf, Score = result.Confidence, Evidence = evidence });
        foreach (var alternative in roleRanked.Skip(1).Take(1).Where(r => r.Score > 0))
            result.Ranked.Add(new CategoryScore { CategoryId = alternative.Leaf, Score = Math.Round(result.GroupConfidence * alternative.Score, 4), Evidence = alternative.Hits.Select(Evidence).ToList() });
        foreach (var other in ranked.Skip(1).Take(3 - result.Ranked.Count))
        {
            var (otherLeaf, otherRole, otherHits, _) = Role(other.Group, hits);
            result.Ranked.Add(new CategoryScore { CategoryId = otherLeaf, Score = Math.Round(other.Score * Credit(other.Score, s1) * otherRole, 4),
                Evidence = other.Hits.Concat(otherHits).DistinctBy(h => h.Signal).Select(Evidence).ToList() });
        }
        if (ranked.Count > 1 && ranked[1].Score >= Thresholds.Auto && result.GroupConfidence >= Thresholds.Auto) { result.Mixed = true; result.SecondaryGroupId = ranked[1].Group; result.Tags.Add("mixed"); }
        return Finish(npc, result);
    }

    private (string Leaf, double Confidence, List<Hit> Hits, List<(string Leaf, double Score, List<Hit> Hits)> Ranked) Role(string group, List<Hit> hits)
    {
        var roles = hits.Where(h => !tree.IsGroup(h.Target) && TaxonomyTree.GroupIdOf(h.Target).Equals(group, StringComparison.OrdinalIgnoreCase) &&
                h.Signal.Stage is SignalStage.Role or SignalStage.Both or SignalStage.Hint)
            .GroupBy(h => h.Target, StringComparer.OrdinalIgnoreCase)
            .Select(g => (Leaf: g.Key, Score: NoisyOr(g.Select(h => h.Strength)), Hits: g.ToList()))
            .OrderByDescending(r => r.Score).ToList();
        if (roles.Count == 0 || roles[0].Score <= 0)
            return (tree.DefaultLeafOf(group), tree.LeavesOf(group).Count == 1 ? 1.0 : 0.6, [], roles);
        var r1 = roles[0].Score; var r2 = roles.Count > 1 ? roles[1].Score : 0;
        var confidence = Credit(r1, r2);
        // A role that only some leveled outcomes have ("varies") is not decisive.
        if (roles[0].Hits.Max(h => h.Share) < 0.6) confidence *= 0.75;
        return (roles[0].Leaf, confidence, roles[0].Hits, roles);
    }

    private void TemplateFactionOverride(NpcRecord npc, List<Hit> hits, Dictionary<string, (double Score, List<Hit> Hits)> groups)
    {
        if (npc.Template is not { } template || (template.TemplateFlags & 0x04) != 0) return;
        var factionGroups = hits.Where(h => h.Signal.Source == SignalSource.Faction && !h.FromTemplate).Select(h => TaxonomyTree.GroupIdOf(h.Target)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (factionGroups.Count == 0) return;
        foreach (var group in groups.Keys.ToList())
            if (!factionGroups.Contains(group) && groups[group].Hits.All(h => h.FromTemplate))
                groups[group] = (groups[group].Score * 0.5, groups[group].Hits);
    }

    private ClassificationResult Finish(NpcRecord npc, ClassificationResult result)
    {
        // Unique & Story NPCs are the fallback for named NPCs with no other category (04 §1.2 P1/P2).
        if (result.Confidence < Thresholds.Suggestion && npc.IsUnique && !npc.IsChild)
        {
            var story = npc.Flags.HasFlag(NpcFlags.Essential) || npc.Flags.HasFlag(NpcFlags.Protected);
            result.BestCategoryId = story ? "unique.story" : "unique.named";
            result.Confidence = 0.8;
            result.Ranked.Insert(0, new CategoryScore { CategoryId = result.BestCategoryId, Score = 0.8, Evidence =
            [
                new CategoryEvidence { CategoryId = result.BestCategoryId, Text = "Has a unique name and record", Detail = "Unique flag", Weight = 0.8 },
                new CategoryEvidence { CategoryId = result.BestCategoryId, Text = "No job or group was found", Detail = "", Weight = 0 }
            ] });
        }
        result.Status = result.Confidence >= Thresholds.Auto ? CategoryStatus.Auto : result.Confidence >= Thresholds.Suggestion ? CategoryStatus.Suggested : CategoryStatus.Uncategorized;
        result.CategoryId = result.Status == CategoryStatus.Auto ? result.BestCategoryId : TaxonomyTree.UncategorizedId;
        if (TaxonomyTree.GroupIdOf(result.CategoryId) == "followers" && !result.Tags.Contains("follower")) result.Tags.Add("follower");
        if (result.Ranked.Count > 3) result.Ranked.RemoveRange(3, result.Ranked.Count - 3);
        return result;
    }

    /// <summary>Single-stage scoring (group evidence spread to every leaf). Kept to show why two stages exist.</summary>
    public ClassificationResult ClassifySingleStage(NpcRecord npc)
    {
        var hits = Collect(npc);
        var leafHits = new Dictionary<string, List<Hit>>(StringComparer.OrdinalIgnoreCase);
        foreach (var hit in hits)
            foreach (var leaf in tree.IsGroup(hit.Target) ? tree.LeavesOf(hit.Target).Select(l => l.Id) : [hit.Target])
                (leafHits.TryGetValue(leaf, out var list) ? list : leafHits[leaf] = []).Add(hit);
        var factors = Penalties(npc, leafHits.Keys.Select(TaxonomyTree.GroupIdOf).Distinct(StringComparer.OrdinalIgnoreCase).ToList());
        var ranked = leafHits.Select(pair => (Leaf: pair.Key, Score: NoisyOr(pair.Value.Select(h => h.Strength)) * factors[TaxonomyTree.GroupIdOf(pair.Key)], Hits: pair.Value))
            .OrderByDescending(r => r.Score).ToList();
        var result = new ClassificationResult { Tags = Tags(npc) };
        if (ranked.Count == 0) return Finish(npc, result);
        var s1 = ranked[0].Score; var s2 = ranked.Count > 1 ? ranked[1].Score : 0;
        result.BestCategoryId = ranked[0].Leaf;
        result.Confidence = Math.Round(s1 * Credit(s1, s2), 4);
        result.Ranked = ranked.Take(3).Select(r => new CategoryScore { CategoryId = r.Leaf, Score = Math.Round(r.Score, 4), Evidence = r.Hits.Select(Evidence).ToList() }).ToList();
        return Finish(npc, result);
    }

    // ------------------------------------------------------------------ tags

    public List<string> Tags(NpcRecord npc)
    {
        var tags = new List<string>();
        if (npc.Races.Count > 1 && npc.Races[0].Share < 0.999) tags.Add("race.varies");
        else if (npc.Race is { } race && RaceTag(race.EditorId) is { } raceTag) tags.Add("race." + raceTag);
        foreach (var hold in npc.Factions.Select(f => table.HoldCrimeFactions.GetValueOrDefault(f.EditorId)).OfType<string>().Distinct()) tags.Add("hold." + hold);
        if (npc.Factions.Any(f => f.EditorId.StartsWith("CWImperialFaction", StringComparison.OrdinalIgnoreCase)) ||
            UniformedNpcPolicy.HasGuardIdentity(npc.EditorId) && Tokens(npc.EditorId).Contains("imperial")) tags.Add("side.imperial");
        if (npc.Factions.Any(f => f.EditorId.StartsWith("CWSonsFaction", StringComparison.OrdinalIgnoreCase)) ||
            UniformedNpcPolicy.HasGuardIdentity(npc.EditorId) && Tokens(npc.EditorId).Contains("sons")) tags.Add("side.stormcloak");
        if (npc.FollowerEvidence.Count > 0) tags.Add("follower");
        if (npc.InFaction("PotentialMarriageFaction") && !npc.InFaction("MarriageExcludedFaction")) tags.Add("spouse");
        if (npc.IsUnique) { tags.Add("named"); tags.Add("unique"); }
        if (npc.Flags.HasFlag(NpcFlags.Essential)) tags.Add("essential");
        if (npc.Flags.HasFlag(NpcFlags.Protected)) tags.Add("protected");
        if (npc.IsChild) tags.Add("child");
        if (npc.Flags.HasFlag(NpcFlags.Leveled)) tags.Add("leveled");
        if (npc.Flags.HasFlag(NpcFlags.TemplateOnly)) tags.Add("template");
        return tags;
    }

    private static string? RaceTag(string editorId)
    {
        if (string.IsNullOrEmpty(editorId)) return null;
        var stem = Regex.Replace(editorId, "(RaceVampire|RaceChildVampire|RaceChild|Race)$", "", RegexOptions.IgnoreCase);
        if (stem.StartsWith("DLC1", StringComparison.OrdinalIgnoreCase) || stem.StartsWith("DLC2", StringComparison.OrdinalIgnoreCase)) stem = stem[4..];
        return stem.Length == 0 ? null : string.Join("-", Tokens(stem));
    }

    // ------------------------------------------------------------------ apply to a record

    /// <summary>Classifies <paramref name="npc"/> and writes category, status, evidence and tags. Corrections and rules win.</summary>
    public ClassificationResult Apply(NpcRecord npc, CategoryCorrections? corrections = null)
    {
        var result = Classify(npc);
        npc.Tags = result.Tags;
        npc.Mixed = result.Mixed;
        npc.Categories = result.Ranked.Select((score, index) => new NpcCategory
        {
            CategoryId = score.CategoryId, Confidence = score.Score, Evidence = score.Evidence, IsPrimary = index == 0 && result.Status == CategoryStatus.Auto,
            Status = index == 0 ? result.Status : CategoryStatus.Suggested
        }).ToList();
        npc.CategoryId = result.CategoryId; npc.Confidence = result.Confidence; npc.Status = result.Status; npc.SuggestedCategoryId = result.SuggestedCategoryId;
        if (corrections?.Resolve(npc) is { } correction && tree.Contains(correction.CategoryId))
        {
            foreach (var category in npc.Categories) category.IsPrimary = false;
            npc.Categories.Insert(0, new NpcCategory
            {
                CategoryId = correction.CategoryId, Confidence = 1, IsPrimary = true, Status = correction.Status,
                Evidence = [new CategoryEvidence { CategoryId = correction.CategoryId, Text = correction.Status == CategoryStatus.Corrected ? "You chose this category" : "Your rule puts it here", Detail = correction.Source, Weight = 1 }]
            });
            npc.CategoryId = correction.CategoryId; npc.Confidence = 1; npc.Status = correction.Status; npc.SuggestedCategoryId = null;
            foreach (var tag in correction.TagsAdd) if (!npc.Tags.Contains(tag)) npc.Tags.Add(tag);
            npc.Tags.RemoveAll(tag => correction.TagsRemove.Contains(tag, StringComparer.OrdinalIgnoreCase));
        }
        if (TaxonomyTree.GroupIdOf(npc.CategoryId) == "followers" && !npc.Tags.Contains("follower")) npc.Tags.Add("follower");
        return result;
    }

    // ------------------------------------------------------------------ text helpers

    /// <summary>Lower-case camel-case words of an EditorID: <c>EncBandit06MissileNordM</c> → enc, bandit, 06, missile, nord, m.</summary>
    public static List<string> Tokens(string? text)
    {
        if (string.IsNullOrEmpty(text)) return [];
        var split = Regex.Replace(Regex.Replace(text, "([A-Z]+)([A-Z][a-z])", "$1 $2"), "([a-z])([A-Z0-9])|([0-9])([A-Za-z])", "$1$3 $2$4");
        return Regex.Split(split, "[^A-Za-z0-9]+").Where(t => t.Length > 0).Select(t => t.ToLowerInvariant()).ToList();
    }

    private static IEnumerable<string> Words(string? text) => string.IsNullOrEmpty(text) ? [] :
        Regex.Split(text.ToLowerInvariant(), "[^a-z0-9']+").Where(t => t.Length > 0);
}
