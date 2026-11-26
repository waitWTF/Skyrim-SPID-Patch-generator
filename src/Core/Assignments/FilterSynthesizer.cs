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
/// race and person exclusions, and a minimal OR of groups found by a greedy cover: factions and classes first, then races,
/// faction+class AND pairs, keywords (string section), and a keyword AND factions/classes/races. Each result is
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


        var best = Search(request, world, options, traits, levels, negations);
        if (!IsClean(best) && traits.Sex == SpidSex.Any && members.Count > 0 && members.All(m => m.Sex == members[0].Sex))
        {
            var sexed = Search(request, world, options, traits with { Sex = members[0].Sex }, levels, negations);
            if (Better(sexed, best)) best = sexed;
        }
        if (best.Exact) return best;
        var list = ExplicitList(request, world, options, traits, levels, negations);
        return list.Exact || list.MismatchCount <= best.MismatchCount ? list : best;
    }

    /// <summary>A group-only filter: proven exact, nobody named.</summary>
    private static bool IsClean(FilterSet set) => set.Exact && set.Method == FilterMethod.Filters;

    /// <summary>Exact beats inexact; then fewer named people (staleness), then fewer clauses (shorter line).</summary>
    private static bool Better(FilterSet candidate, FilterSet current)
    {
        if (candidate.Exact != current.Exact) return candidate.Exact;
        if (!candidate.Exact) return candidate.MismatchCount < current.MismatchCount;
        if (candidate.StaleRiskCount != current.StaleRiskCount) return candidate.StaleRiskCount < current.StaleRiskCount;
        return Size(candidate) < Size(current);
    }

    private static int Size(FilterSet set) => set.Strings.Clauses.Sum(c => c.AllOf.Count) + set.Forms.Clauses.Sum(c => c.AllOf.Count);

    /// <summary>One candidate clause and the eligible people it matches.</summary>
    private sealed record Atom(ValueList<SpidFormRef> Forms, SpidStringAtom? Keyword, string Sort, HashSet<NpcKey> Members);

    private const int MaxPairAtoms = 40, MaxRestrictingKeywords = 6;

    /// <summary>
    /// Tries the strategies from simplest to richest and keeps the best proven result (PLAN §4.5):
    /// factions and classes; plus races; plus faction+class AND pairs; keywords alone; and a keyword AND factions/classes/races.
    /// The first strategy that gives a clean, exact group filter wins, so simple targets keep their simple lines.
    /// </summary>
    private static FilterSet Search(FilterRequest request, NpcSpidWorld world, SpidOptions options, SpidTraits traits,
        SpidLevelFilters levels, List<SpidFilterClause<SpidFormRef>> negations)
    {
        var resolver = world.Resolver;
        var baseEntry = new SpidEntry(SpidKey.Outfit, SpidFormRef.EditorId("x"), SpidFilter<SpidStringAtom>.None,
            new SpidFilter<SpidFormRef>(negations.ToValueList()), levels, traits, null, SpidChance.Always);
        var eligible = world.Actors.Where(a => SpidFilterEvaluator.Matches(baseEntry, a, resolver, options)).ToList();
        var targets = request.Targets;

        var singles = FormAtoms(eligible, resolver, targets, races: false);
        var withRaces = singles.Concat(FormAtoms(eligible, resolver, targets, races: true).Where(a => a.Sort.StartsWith("race:", StringComparison.Ordinal))).ToList();
        var keywords = KeywordAtoms(eligible, targets);

        FilterSet? best = null;
        bool Consider(FilterSet? set)
        {
            if (set is null) return false;
            if (best is null || Better(set, best)) best = set;
            return IsClean(best);
        }
        if (Consider(FormCover(request, world, options, traits, levels, negations, eligible, singles, SpidFilter<SpidStringAtom>.None))) return best!;
        if (Consider(FormCover(request, world, options, traits, levels, negations, eligible, withRaces, SpidFilter<SpidStringAtom>.None))) return best!;
        if (Consider(FormCover(request, world, options, traits, levels, negations, eligible, withRaces.Concat(Pairs(singles, targets)).ToList(), SpidFilter<SpidStringAtom>.None))) return best!;
        if (Consider(KeywordCover(request, world, options, traits, levels, negations, eligible, keywords))) return best!;
        // A keyword shared by (nearly) all targets narrows the people first; factions, classes or races then pick them out.
        foreach (var keyword in keywords.OrderByDescending(k => k.Members.Count(targets.Contains)).ThenBy(k => k.Sort, StringComparer.Ordinal).Take(MaxRestrictingKeywords))
        {
            var strings = new SpidFilter<SpidStringAtom>(ValueList.Of(SpidFilterClause<SpidStringAtom>.One(keyword.Keyword!)));
            var narrowed = eligible.Where(a => keyword.Members.Contains(a.Record.Key)).ToList();
            if (narrowed.Count(a => targets.Contains(a.Record.Key)) < targets.Count) continue;
            var atoms = FormAtoms(narrowed, resolver, targets, races: true);
            if (Consider(FormCover(request, world, options, traits, levels, negations, narrowed, atoms, strings))) return best!;
        }
        return best!;
    }

    /// <summary>Factions and classes (and races) that at least two target people share, among <paramref name="eligible"/>.</summary>
    private static List<Atom> FormAtoms(IReadOnlyList<NpcSpidActor> eligible, IFormResolver resolver, IReadOnlySet<NpcKey> targets, bool races)
    {
        var atoms = new Dictionary<string, Atom>(StringComparer.Ordinal);
        void Index(SpidFormRef? atom, NpcSpidActor actor, string kind)
        {
            if (atom is null || atom.Kind != SpidFormRefKind.FormIdPlugin) return;
            var id = kind + ":" + atom.IdentityKey;
            if (!atoms.TryGetValue(id, out var entry))
                atoms[id] = entry = new Atom(ValueList.Of(atom), null, kind + ":" + (resolver.Resolve(atom)?.EditorId ?? atom.Text), []);
            entry.Members.Add(actor.Record.Key);
        }
        foreach (var actor in eligible)
        {
            foreach (var faction in actor.Factions) Index(faction.Faction, actor, "faction");
            Index(actor.Class, actor, "class");
            if (races) Index(actor.Race, actor, "race");
        }
        return atoms.Values.Where(a => a.Members.Count(targets.Contains) >= 2).OrderBy(a => a.Sort, StringComparer.Ordinal).ToList();
    }

    /// <summary>faction+class AND clauses (<c>Faction+Class</c>) for the factions and classes that cover the most targets.</summary>
    private static IEnumerable<Atom> Pairs(IReadOnlyList<Atom> singles, IReadOnlySet<NpcKey> targets)
    {
        var top = singles.OrderByDescending(a => a.Members.Count(targets.Contains)).ThenBy(a => a.Sort, StringComparer.Ordinal).Take(MaxPairAtoms).ToList();
        var factions = top.Where(a => a.Sort.StartsWith("faction:", StringComparison.Ordinal)).ToList();
        var classes = top.Where(a => a.Sort.StartsWith("class:", StringComparison.Ordinal)).ToList();
        foreach (var faction in factions)
            foreach (var cls in classes)
            {
                var both = faction.Members.Where(cls.Members.Contains).ToHashSet();
                if (both.Count(targets.Contains) < 2 || both.Count == faction.Members.Count || both.Count == cls.Members.Count) continue;
                yield return new Atom(ValueList.Of(faction.Forms[0], cls.Forms[0]), null, "pair:" + faction.Sort + "+" + cls.Sort, both);
            }
    }

    /// <summary>NPC and race keywords (by EditorID) that at least two target people share. Members follow SPID's string match.</summary>
    private static List<Atom> KeywordAtoms(IReadOnlyList<NpcSpidActor> eligible, IReadOnlySet<NpcKey> targets)
    {
        var wanted = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var actor in eligible.Where(a => targets.Contains(a.Record.Key)))
            foreach (var keyword in actor.Keywords) wanted.TryAdd(keyword, keyword);
        if (wanted.Count == 0) return [];
        // SPID's exact string atom also matches names, EditorIDs and template EditorIDs.
        var members = wanted.Keys.ToDictionary(k => k, _ => new HashSet<NpcKey>(), StringComparer.OrdinalIgnoreCase);
        foreach (var actor in eligible)
            foreach (var text in actor.Keywords.Append(actor.Name).Append(actor.EditorId).Concat(actor.TemplateEditorIds))
                if (members.TryGetValue(text, out var set)) set.Add(actor.Record.Key);
        return members.Where(m => m.Value.Count(targets.Contains) >= 2)
            .Select(m => new Atom(ValueList<SpidFormRef>.Empty, new SpidStringAtom(wanted[m.Key]), "keyword:" + wanted[m.Key], m.Value))
            .OrderBy(a => a.Sort, StringComparer.Ordinal).ToList();
    }

    /// <summary>Greedy cover: repeatedly takes the atom with the fewest new non-targets, then the most new targets.</summary>
    private static (List<Atom> Chosen, HashSet<NpcKey> Uncovered, HashSet<NpcKey> Extras) Greedy(IReadOnlyList<NpcSpidActor> eligible, List<Atom> atoms, IReadOnlySet<NpcKey> targets)
    {
        var candidates = atoms.ToList();
        var uncovered = eligible.Select(a => a.Record.Key).Where(targets.Contains).ToHashSet();
        var chosen = new List<Atom>();
        var extras = new HashSet<NpcKey>();
        while (uncovered.Count > 0)
        {
            Atom? pick = null;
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
            if (pick is null) break;
            chosen.Add(pick);
            uncovered.ExceptWith(pick.Members);
            extras.UnionWith(pick.Members.Where(k => !targets.Contains(k)));
            candidates.Remove(pick);
        }
        return (chosen, uncovered, extras);
    }

    private static FilterSet FormCover(FilterRequest request, NpcSpidWorld world, SpidOptions options, SpidTraits traits, SpidLevelFilters levels,
        List<SpidFilterClause<SpidFormRef>> negations, IReadOnlyList<NpcSpidActor> eligible, List<Atom> atoms, SpidFilter<SpidStringAtom> strings)
    {
        var (chosen, uncovered, extras) = Greedy(eligible, atoms, request.Targets);
        var named = uncovered.OrderBy(k => k).ToList();
        var positives = chosen.Select(a => new SpidFilterClause<SpidFormRef>(a.Forms))
            .Concat(named.Select(k => SpidFilterClause<SpidFormRef>.One(SpidFormRef.FormId(k.LocalId, k.Plugin))));
        var excluded = extras.OrderBy(k => k).Select(k => SpidFilterClause<SpidFormRef>.One(SpidFormRef.FormId(k.LocalId, k.Plugin), true));
        var forms = new SpidFilter<SpidFormRef>(positives.Concat(negations).Concat(excluded).ToValueList());
        var method = chosen.Count == 0 && strings.IsEmpty ? FilterMethod.ExplicitList : named.Count > 0 || extras.Count > 0 ? FilterMethod.Mixed : FilterMethod.Filters;
        var stale = named.Count(k => !request.HandPicked.Contains(k)) + extras.Count;
        return Prove(request, world, options, strings, forms, levels, traits, method, stale);
    }

    /// <summary>Keywords only (string section). Needs a full cover: people can't be named in the string section.</summary>
    private static FilterSet? KeywordCover(FilterRequest request, NpcSpidWorld world, SpidOptions options, SpidTraits traits, SpidLevelFilters levels,
        List<SpidFilterClause<SpidFormRef>> negations, IReadOnlyList<NpcSpidActor> eligible, List<Atom> keywords)
    {
        if (keywords.Count == 0) return null;
        var (chosen, uncovered, extras) = Greedy(eligible, keywords, request.Targets);
        if (chosen.Count == 0 || uncovered.Count > 0) return null;
        var strings = new SpidFilter<SpidStringAtom>(chosen.Select(a => SpidFilterClause<SpidStringAtom>.One(a.Keyword!)).ToValueList());
        var excluded = extras.OrderBy(k => k).Select(k => SpidFilterClause<SpidFormRef>.One(SpidFormRef.FormId(k.LocalId, k.Plugin), true));
        var forms = new SpidFilter<SpidFormRef>(negations.Concat(excluded).ToValueList());
        return Prove(request, world, options, strings, forms, levels, traits, extras.Count > 0 ? FilterMethod.Mixed : FilterMethod.Filters, extras.Count);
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
