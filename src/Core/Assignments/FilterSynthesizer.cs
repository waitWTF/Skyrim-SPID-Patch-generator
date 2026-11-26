using WearableDistributor.Spid;

namespace WearableDistributor.Assignments;

/// <summary>What the filter for one group of people must express.</summary>
public sealed record FilterRequest(IReadOnlySet<NpcKey> Targets)
{
    public SexChoice Sex { get; init; } = SexChoice.Any;
    public bool ExcludeChildren { get; init; }
    public bool ExcludeFollowers { get; init; }
    public bool ExcludeUnique { get; init; }
    public (int Min, int? Max)? Level { get; init; }
    public IReadOnlyList<SpidFormRef> ExcludedRaces { get; init; } = [];
    public IReadOnlyCollection<NpcKey> ExcludedNpcs { get; init; } = [];
    /// <summary>People the user picked by hand: listing them by name is expected, not a staleness risk.</summary>
    public IReadOnlySet<NpcKey> HandPicked { get; init; } = new HashSet<NpcKey>();
}

public enum FilterMethod
{
    /// <summary>Only groups (factions, classes) and traits.</summary>
    Filters,
    /// <summary>Groups plus some people listed by name.</summary>
    Mixed,
    /// <summary>Everyone listed by name.</summary>
    ExplicitList,
}

/// <summary>The filter sections of a line, with the proof result.</summary>
public sealed record FilterSet(
    SpidFilter<SpidStringAtom> Strings,
    SpidFilter<SpidFormRef> Forms,
    SpidLevelFilters Levels,
    SpidTraits Traits,
    /// <summary>The simulator's filter evaluator matched exactly the requested people over the whole NPC database.</summary>
    bool Exact,
    FilterMethod Method,
    /// <summary>People named in the line who were not hand-picked (a newly installed mod's NPCs will not be included automatically).</summary>
    int StaleRiskCount,
    int MatchedCount,
    int MismatchCount)
{
    public SpidEntry ToEntry(SpidKey key, SpidFormRef target, SpidChance chance, SpidCount? count = null) =>
        new(key, target, Strings, Forms, Levels, Traits, count, chance);
}

/// <summary>
/// Expresses a set of NPCs as SPID filters (PLAN §4.5): traits (<c>M</c>/<c>F</c>, <c>-C</c>, <c>-T</c>, <c>-U</c>), level,
/// race and person exclusions, and a minimal OR of factions and classes found by a greedy cover. The result is
/// proven with <see cref="SpidFilterEvaluator"/> over every NPC; when no exact filter exists, the people are listed
/// by name and the result says so.
/// </summary>
public static class FilterSynthesizer
{
    private const int MaxNegatedExtras = 8;

    public static FilterSet Synthesize(FilterRequest request, NpcSpidWorld world, SpidOptions? options = null)
    {
        options ??= SpidOptions.Default;
        var targets = request.Targets;
        var members = world.Actors.Where(a => targets.Contains(a.Record.Key)).ToList();
        var resolver = world.Resolver;

        var traits = new SpidTraits(
            Sex: request.Sex == SexChoice.Men ? SpidSex.Male : request.Sex == SexChoice.Women ? SpidSex.Female : SpidSex.Any,
            Unique: request.ExcludeUnique && members.All(m => !m.IsUnique) ? false : null,
            Child: request.ExcludeChildren && members.All(m => !SpidFilterEvaluator.IsChild(m, resolver)) ? false : null,
            Teammate: request.ExcludeFollowers && members.All(m => !SpidFilterEvaluator.IsTeammate(m, resolver)) ? false : null);
        var levels = SpidLevelFilters.None;
        if (request.Level is { } range && members.All(m => m.Level >= range.Min && (range.Max is null || m.Level <= range.Max)))
            levels = new SpidLevelFilters(new SpidRange((uint)range.Min, range.Max is null ? null : (uint)range.Max), ValueList<SpidSkillFilter>.Empty);
        var negations = request.ExcludedRaces.Select(r => SpidFilterClause<SpidFormRef>.One(r, true))
            .Concat(request.ExcludedNpcs.OrderBy(k => k).Select(k => SpidFilterClause<SpidFormRef>.One(SpidFormRef.FormId(k.LocalId, k.Plugin), true)))
            .ToList();

        var best = TryCover(request, world, options, traits, levels, negations);
        if (!best.Exact && traits.Sex == SpidSex.Any && members.Count > 0 && members.All(m => m.Sex == members[0].Sex))
        {
            var sexed = TryCover(request, world, options, traits with { Sex = members[0].Sex }, levels, negations);
            if (sexed.Exact) best = sexed;
        }
        if (best.Exact) return best;
        var list = ExplicitList(request, world, options, traits, levels, negations);
        return list.Exact || list.MismatchCount <= best.MismatchCount ? list : best;
    }

    private static FilterSet TryCover(FilterRequest request, NpcSpidWorld world, SpidOptions options, SpidTraits traits,
        SpidLevelFilters levels, List<SpidFilterClause<SpidFormRef>> negations)
    {
        var resolver = world.Resolver;
        var baseEntry = new SpidEntry(SpidKey.Outfit, SpidFormRef.EditorId("x"), SpidFilter<SpidStringAtom>.None,
            new SpidFilter<SpidFormRef>(negations.ToValueList()), levels, traits, null, SpidChance.Always);
        var eligible = world.Actors.Where(a => SpidFilterEvaluator.Matches(baseEntry, a, resolver, options)).ToList();
        var targets = request.Targets;

        // Candidate atoms: factions and classes that at least two target people share.
        var atomMembers = new Dictionary<string, (SpidFormRef Atom, string Sort, HashSet<NpcKey> Members)>(StringComparer.Ordinal);
        void Index(SpidFormRef? atom, NpcSpidActor actor, string kind)
        {
            if (atom is null || atom.Kind != SpidFormRefKind.FormIdPlugin) return;
            var id = kind + ":" + atom.IdentityKey;
            if (!atomMembers.TryGetValue(id, out var entry))
                atomMembers[id] = entry = (atom, kind + ":" + (resolver.Resolve(atom)?.EditorId ?? atom.Text), []);
            entry.Members.Add(actor.Record.Key);
        }
        foreach (var actor in eligible)
        {
            foreach (var faction in actor.Factions) Index(faction.Faction, actor, "faction");
            Index(actor.Class, actor, "class");
        }
        var candidates = atomMembers.Values.Where(a => a.Members.Count(targets.Contains) >= 2).OrderBy(a => a.Sort, StringComparer.Ordinal).ToList();

        var uncovered = eligible.Select(a => a.Record.Key).Where(targets.Contains).ToHashSet();
        var chosen = new List<SpidFormRef>();
        var extras = new HashSet<NpcKey>();
        while (uncovered.Count > 0)
        {
            (SpidFormRef Atom, string Sort, HashSet<NpcKey> Members)? pick = null;
            int bestGain = 1, bestExtra = int.MaxValue;
            foreach (var candidate in candidates)
            {
                var gain = candidate.Members.Count(uncovered.Contains);
                if (gain < 2) continue;
                var newExtras = candidate.Members.Count(k => !targets.Contains(k) && !extras.Contains(k));
                if (extras.Count + newExtras > MaxNegatedExtras || newExtras * 4 > gain) continue;
                if (newExtras < bestExtra || newExtras == bestExtra && gain > bestGain)
                { pick = candidate; bestGain = gain; bestExtra = newExtras; }
            }
            if (pick is not { } p) break;
            chosen.Add(p.Atom);
            uncovered.ExceptWith(p.Members);
            extras.UnionWith(p.Members.Where(k => !targets.Contains(k)));
            candidates.Remove(p);
        }
        var named = uncovered.OrderBy(k => k).ToList();
        var positives = chosen.Select(a => SpidFilterClause<SpidFormRef>.One(a))
            .Concat(named.Select(k => SpidFilterClause<SpidFormRef>.One(SpidFormRef.FormId(k.LocalId, k.Plugin))));
        var excluded = extras.OrderBy(k => k).Select(k => SpidFilterClause<SpidFormRef>.One(SpidFormRef.FormId(k.LocalId, k.Plugin), true));
        var forms = new SpidFilter<SpidFormRef>(positives.Concat(negations).Concat(excluded).ToValueList());
        var method = chosen.Count == 0 ? FilterMethod.ExplicitList : named.Count > 0 || extras.Count > 0 ? FilterMethod.Mixed : FilterMethod.Filters;
        var stale = named.Count(k => !request.HandPicked.Contains(k)) + extras.Count;
        return Prove(request, world, options, SpidFilter<SpidStringAtom>.None, forms, levels, traits, method, stale);
    }

    private static FilterSet ExplicitList(FilterRequest request, NpcSpidWorld world, SpidOptions options, SpidTraits traits,
        SpidLevelFilters levels, List<SpidFilterClause<SpidFormRef>> negations)
    {
        var keys = request.Targets.OrderBy(k => k).ToList();
        var forms = new SpidFilter<SpidFormRef>(keys.Select(k => SpidFormRef.FormId(k.LocalId, k.Plugin)).Select(f => SpidFilterClause<SpidFormRef>.One(f))
            .Concat(negations).ToValueList());
        var first = Prove(request, world, options, SpidFilter<SpidStringAtom>.None, forms, levels, traits, FilterMethod.ExplicitList,
            keys.Count(k => !request.HandPicked.Contains(k)));
        if (first.Exact) return first;
        // Leveled NPCs built from a listed template also match; leave out such extras by name.
        var entry = first.ToEntry(SpidKey.Outfit, SpidFormRef.EditorId("x"), SpidChance.Always);
        var extras = world.Actors.Where(a => !request.Targets.Contains(a.Record.Key) && SpidFilterEvaluator.Matches(entry, a, world.Resolver, options))
            .Select(a => a.Record.Key).OrderBy(k => k).ToList();
        if (extras.Count == 0) return first;
        var withExclusions = new SpidFilter<SpidFormRef>(forms.Clauses.Concat(extras.Select(k => SpidFilterClause<SpidFormRef>.One(SpidFormRef.FormId(k.LocalId, k.Plugin), true))).ToValueList());
        var second = Prove(request, world, options, SpidFilter<SpidStringAtom>.None, withExclusions, levels, traits, FilterMethod.ExplicitList, first.StaleRiskCount + extras.Count);
        return second.MismatchCount < first.MismatchCount ? second : first;
    }

    private static FilterSet Prove(FilterRequest request, NpcSpidWorld world, SpidOptions options, SpidFilter<SpidStringAtom> strings,
        SpidFilter<SpidFormRef> forms, SpidLevelFilters levels, SpidTraits traits, FilterMethod method, int stale)
    {
        var entry = new SpidEntry(SpidKey.Outfit, SpidFormRef.EditorId("x"), strings, forms, levels, traits, null, SpidChance.Always);
        int matched = 0, mismatch = 0;
        foreach (var actor in world.Actors)
        {
            var hit = SpidFilterEvaluator.Matches(entry, actor, world.Resolver, options);
            var wanted = request.Targets.Contains(actor.Record.Key);
            if (hit) matched++;
            if (hit != wanted) mismatch++;
        }
        return new FilterSet(strings, forms, levels, traits, mismatch == 0, method, stale, matched, mismatch);
    }
}
