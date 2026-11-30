using System.Globalization;

namespace WearableDistributor.Spid;

/// <summary>A <c>_DISTR.ini</c> to simulate: its path (used for SPID's file order) and its text.</summary>
public sealed record SpidSourceFile(string Path, string Content);

/// <summary>"Can this actor wear this outfit?" (race has a matching ArmorAddon for every piece; 01 §2.1).</summary>
public delegate bool SpidCanWear(ISpidActor actor, SpidFormRef outfit);

/// <summary>One outfit line whose filters fit the actor, in SPID's order.</summary>
public sealed record SpidOutfitCandidate(
    SpidLine Line,
    /// <summary>0-based position in SPID's outfit order.</summary>
    int Order,
    /// <summary>Probability that the filters fit (1 unless they depend on a random keyword).</summary>
    double FilterProbability,
    bool CanWear,
    /// <summary>The line's own chance c_i (0..1): the conditional probability once SPID reaches it.</summary>
    double Chance,
    /// <summary>Probability that no earlier line already applied.</summary>
    double ReachProbability,
    /// <summary>Probability that this line is the one applied.</summary>
    double WinProbability,
    string Explanation);

/// <summary>A possible final outfit and its probability. <see cref="IsOriginal"/> = no SPID line applied.</summary>
public sealed record SpidOutfitOutcome(SpidFormRef? Outfit, string DisplayName, double Probability, bool IsOriginal, IReadOnlyList<SpidLine> FromLines, bool IsFinal = false);

/// <summary>An independent item line and the probability it is given.</summary>
public sealed record SpidItemOutcome(SpidLine Line, string DisplayName, double Probability, SpidCount Count, bool OnDeath);

/// <summary>Everything the simulator found for one actor.</summary>
public sealed record SpidActorResult(
    ISpidActor Actor,
    IReadOnlyList<SpidOutfitCandidate> OutfitLines,
    IReadOnlyList<SpidOutfitOutcome> Outcomes,
    SpidOutfitOutcome MostLikely,
    IReadOnlyList<SpidOutfitOutcome> SleepOutcomes,
    IReadOnlyList<SpidItemOutcome> Items,
    IReadOnlyList<string> DistributedKeywords,
    IReadOnlyList<string> Explanations,
    bool Approximate)
{
    public double KeepOriginalProbability => Outcomes.FirstOrDefault(o => o.IsOriginal)?.Probability ?? 0;
    /// <summary>Probability that a SPID line gives this outfit (the "keeps original" outcome is not counted).</summary>
    public double ProbabilityOf(SpidFormRef outfit) => Outcomes.Where(o => !o.IsOriginal && o.Outfit is not null && o.Outfit.IdentityKey == outfit.IdentityKey).Sum(o => o.Probability);
}

/// <summary>The whole simulation: files in SPID order, the outfit line order and per-actor results.</summary>
public sealed record SpidSimulation(IReadOnlyList<SpidFile> Files, IReadOnlyList<SpidLine> OutfitOrder, IReadOnlyList<SpidActorResult> Actors, IReadOnlyList<SpidDiagnostic> Diagnostics);

/// <summary>
/// Reproduces SPID's distribution pass analytically (01 §2.1, §3.2):
/// outfit lines are checked file by file (path order per <see cref="SpidOptions"/>), line by line; explicit <c>Outfit</c>
/// lines first, then <c>Form</c> lines inferred as outfits. The first line whose chance passes, whose filters fit and whose
/// outfit the actor can wear is applied: P(i) = c_i·e_i·q_i·∏_{j&lt;i}(1 − c_j·e_j·q_j). Item lines are independent.
/// 100 % keyword lines are applied before outfits; random keyword lines that later filters depend on are enumerated exactly.
/// </summary>
public sealed class SpidSimulator(SpidOptions? options = null, IFormResolver? resolver = null, SpidCanWear? canWear = null)
{
    public SpidOptions Options { get; } = options ?? SpidOptions.Default;
    public IFormResolver Resolver { get; } = resolver ?? new DictionaryFormResolver();
    private readonly SpidCanWear canWear = canWear ?? ((_, _) => true);

    public SpidSimulation Simulate(IEnumerable<SpidSourceFile> files, IEnumerable<ISpidActor> actors) =>
        Simulate(files.Select(file => SpidParser.ParseFile(file.Path, file.Content, Options)), actors);

    public SpidSimulation Simulate(IEnumerable<SpidFile> files, IEnumerable<ISpidActor> actors)
    {
        var ordered = OrderFiles(files, Options);
        var plan = BuildPlan(ordered);
        var results = actors.Select(actor => SimulateActor(plan, actor)).ToList();
        return new SpidSimulation(ordered, plan.Outfits, results, ordered.SelectMany(f => f.AllDiagnostics).ToList());
    }

    /// <summary>Sorts files as SPID does: by full path, byte-wise (default) or ignoring case, then A→Z or Z→A.</summary>
    public static IReadOnlyList<SpidFile> OrderFiles(IEnumerable<SpidFile> files, SpidOptions options)
    {
        var comparer = options.PathOrder == SpidPathOrder.Ordinal ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;
        var sorted = files.OrderBy(f => f.Path, comparer).ThenBy(f => f.Path, StringComparer.Ordinal).ToList();
        if (options.CrossFileOrder == SpidCrossFileOrder.ZtoA) sorted.Reverse();
        return sorted;
    }

    /// <summary>Sorts paths the same way as <see cref="OrderFiles"/>.</summary>
    public static IReadOnlyList<string> OrderPaths(IEnumerable<string> paths, SpidOptions options) =>
        OrderFiles(paths.Select(p => new SpidFile(p, ValueList<SpidLine>.Empty, ValueList<SpidDiagnostic>.Empty)), options).Select(f => f.Path).ToList();

    /// <summary>SPID's outfit order: explicit Outfit lines in file/line order, then inferred Form outfits.</summary>
    public IReadOnlyList<SpidLine> OutfitOrder(IEnumerable<SpidFile> files) => BuildPlan(OrderFiles(files, Options)).Outfits;

    private sealed record Plan(List<SpidLine> Outfits, List<SpidLine> Sleep, List<SpidLine> Items, List<SpidLine> Keywords);

    private Plan BuildPlan(IReadOnlyList<SpidFile> ordered)
    {
        var lines = ordered.SelectMany(f => f.Lines).Where(l => !l.IsRejected).ToList();
        SpidFormKind? Inferred(SpidLine l) => l.Type == SpidLineType.Form ? Resolver.Resolve(l.Target)?.Kind : null;
        var outfits = lines.Where(l => l.Type == SpidLineType.Outfit && !l.IsDeath).ToList();
        outfits.AddRange(lines.Where(l => !l.IsDeath && Inferred(l) == SpidFormKind.Outfit));
        var sleep = lines.Where(l => l.Type == SpidLineType.SleepOutfit && !l.IsDeath).ToList();
        var items = lines.Where(l => l.Type == SpidLineType.Item || Inferred(l) is SpidFormKind.Item or SpidFormKind.LeveledItem or SpidFormKind.Armor).ToList();
        var keywords = lines.Where(l => !l.IsDeath && (l.Type == SpidLineType.Keyword || Inferred(l) == SpidFormKind.Keyword)).ToList();
        return new Plan(outfits, sleep, items, keywords);
    }

    private string KeywordName(SpidLine line) =>
        line.Target.Kind == SpidFormRefKind.EditorId ? line.Target.Text : Resolver.Resolve(line.Target)?.EditorId ?? line.Target.Text;

    private string Display(SpidFormRef form) => Resolver.Resolve(form)?.DisplayName ?? form.Text;

    private SpidActorResult SimulateActor(Plan plan, ISpidActor actor)
    {
        // Random keyword lines that some filter refers to are enumerated; others can't change anything we report.
        var referenced = plan.Outfits.Concat(plan.Sleep).Concat(plan.Items).Concat(plan.Keywords)
            .SelectMany(l => l.StringFilters.Clauses.SelectMany(c => c.AllOf)).ToList();
        bool IsReferenced(string keyword) => referenced.Any(atom => atom.Partial
            ? keyword.Contains(atom.Text, StringComparison.OrdinalIgnoreCase)
            : keyword.Equals(atom.Text, StringComparison.OrdinalIgnoreCase));
        var randomKeywords = Options.ApplyDistributedKeywords
            ? plan.Keywords.Where(l => l.Chance.Probability is > 0 and < 1 && IsReferenced(KeywordName(l))).ToList()
            : [];
        var approximate = randomKeywords.Count > Options.MaxEnumeratedKeywordRolls;
        if (approximate) randomKeywords = randomKeywords.Take(Options.MaxEnumeratedKeywordRolls).ToList();

        var outfitWin = new double[plan.Outfits.Count];
        var outfitReach = new double[plan.Outfits.Count];
        var outfitMatch = new double[plan.Outfits.Count];
        var outfitWear = new bool[plan.Outfits.Count];
        var sleepWin = new double[plan.Sleep.Count];
        var itemWin = new double[plan.Items.Count];
        var keywordProbability = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        var keepOriginal = 0.0;

        var scenarios = 1 << randomKeywords.Count;
        for (var mask = 0; mask < scenarios; mask++)
        {
            var weight = 1.0;
            var rolled = new HashSet<SpidLine>(ReferenceEqualityComparer.Instance);
            for (var k = 0; k < randomKeywords.Count; k++)
            {
                var c = randomKeywords[k].Chance.Probability;
                if ((mask & (1 << k)) != 0) { weight *= c; rolled.Add(randomKeywords[k]); }
                else weight *= 1 - c;
            }
            if (weight == 0) continue;
            var keywords = DistributeKeywords(plan.Keywords, actor, rolled);
            foreach (var keyword in keywords) keywordProbability[keyword] = keywordProbability.GetValueOrDefault(keyword) + weight;

            var reach = 1.0;
            for (var i = 0; i < plan.Outfits.Count; i++)
            {
                var line = plan.Outfits[i];
                var match = SpidFilterEvaluator.Evaluate(line.Entry, actor, Resolver, Options, keywords).Matches;
                var wear = actor.Outfit is not null && canWear(actor, line.Target);
                outfitWear[i] = wear;
                if (match) outfitMatch[i] += weight;
                outfitReach[i] += weight * reach;
                var effective = match && wear ? line.Chance.Probability : 0;
                outfitWin[i] += weight * reach * effective;
                reach *= 1 - effective;
            }
            keepOriginal += weight * reach;

            var sleepReach = 1.0;
            for (var i = 0; i < plan.Sleep.Count; i++)
            {
                var effective = SpidFilterEvaluator.Matches(plan.Sleep[i].Entry, actor, Resolver, Options, keywords) ? plan.Sleep[i].Chance.Probability : 0;
                sleepWin[i] += weight * sleepReach * effective;
                sleepReach *= 1 - effective;
            }
            for (var i = 0; i < plan.Items.Count; i++)
                if (SpidFilterEvaluator.Matches(plan.Items[i].Entry, actor, Resolver, Options, keywords))
                    itemWin[i] += weight * plan.Items[i].Chance.Probability;
        }

        var candidates = new List<SpidOutfitCandidate>();
        var explanations = new List<string>();
        var name = ActorName(actor);
        if (actor.Outfit is null)
            explanations.Add($"{name} has no default outfit, so SPID can never give them one. They keep what they have.");
        SpidLine? blocker = null;
        for (var i = 0; i < plan.Outfits.Count; i++)
        {
            if (outfitMatch[i] <= 0) continue;
            var line = plan.Outfits[i];
            var reach = outfitReach[i];
            string explanation;
            if (actor.Outfit is null)
                explanation = $"{Rule(line)} fits {name} but is skipped: there is no default outfit to replace.";
            else if (!outfitWear[i])
                explanation = $"{Rule(line)} is skipped: {name}'s race can't wear {Display(line.Target)}, so its share passes to later lines.";
            else if (reach <= 1e-12 && blocker is not null)
                explanation = $"{Rule(line)} is never reached because {Rule(blocker)} always applies first (100 %).";
            else if (line.Chance.Probability <= 0)
                explanation = $"{Rule(line)} never applies: its chance is 0.";
            else
                explanation = $"{Rule(line)} gives {Display(line.Target)} with {Percent(outfitWin[i])}" +
                              (reach < 1 - 1e-12 ? $" (its own chance is {line.Chance.Percent.ToString(CultureInfo.InvariantCulture)} %, and it is reached {Percent(reach)} of the time)." : ".");
            candidates.Add(new SpidOutfitCandidate(line, i, outfitMatch[i], outfitWear[i], line.Chance.Probability, reach, outfitWin[i], explanation));
            if (blocker is null && outfitWear[i] && actor.Outfit is not null && line.Chance.Probability >= 1 && outfitMatch[i] >= 1 - 1e-12) blocker = line;
        }

        var outcomes = candidates.Where(c => c.WinProbability > 0)
            // One outfit named two ways (FormID in one file, EditorID in another) is one outcome.
            .GroupBy(c => Resolver.Resolve(c.Line.Target)?.Identity.IdentityKey ?? c.Line.Target.IdentityKey)
            .Select(g => new SpidOutfitOutcome(g.First().Line.Target, Display(g.First().Line.Target), g.Sum(c => c.WinProbability), false,
                g.Select(c => c.Line).ToList(), g.Any(c => c.Line.IsFinal)))
            .ToList();
        outcomes.Add(new SpidOutfitOutcome(actor.Outfit, "their original outfit" + (actor.Outfit is null ? "" : $" ({Display(actor.Outfit)})"), keepOriginal, true, []));
        outcomes = outcomes.OrderByDescending(o => o.Probability).ThenBy(o => o.IsOriginal).ToList();
        var mostLikely = outcomes[0];

        explanations.Insert(0, mostLikely.IsOriginal
            ? $"{name} most likely keeps {mostLikely.DisplayName} ({Percent(mostLikely.Probability)})."
            : $"{name} most likely wears {mostLikely.DisplayName} ({Percent(mostLikely.Probability)}) from {string.Join(" or ", mostLikely.FromLines.Select(Rule))}.");
        explanations.AddRange(candidates.Select(c => c.Explanation));
        if (actor.Outfit is not null && candidates.Count > 0)
            explanations.Add($"Keeps the original outfit: {Percent(keepOriginal)}.");
        if (candidates.Count == 0 && actor.Outfit is not null)
            explanations.Add($"No outfit line fits {name}, so they keep their original outfit.");
        if (mostLikely.IsFinal)
            explanations.Add("The winning line is 'FinalOutfit': once given, it stays locked in that save.");
        if (actor.IsPCLevelMult && candidates.Any(c => !c.Line.LevelFilters.IsEmpty))
            explanations.Add($"{name}'s level follows the player, and a line here has a level filter, so SPID re-checks it as the player levels up.");
        if (approximate)
            explanations.Add("Many random keyword lines affect this NPC; only the first " + Options.MaxEnumeratedKeywordRolls + " were worked out exactly, so the numbers are approximate.");

        var sleep = plan.Sleep.Select((l, i) => (l, p: sleepWin[i])).Where(x => x.p > 0)
            .Select(x => new SpidOutfitOutcome(x.l.Target, Display(x.l.Target), x.p, false, [x.l])).ToList();
        var items = plan.Items.Select((l, i) => (l, p: itemWin[i])).Where(x => x.p > 0)
            .Select(x => new SpidItemOutcome(x.l, Display(x.l.Target), x.p, x.l.Count ?? SpidCount.Default, x.l.IsDeath)).ToList();
        var distributed = keywordProbability.Where(k => k.Value > 0).Select(k => k.Key).ToList();
        return new SpidActorResult(actor, candidates, outcomes, mostLikely, sleep, items, distributed, explanations, approximate);
    }

    /// <summary>Applies keyword lines to a fixed point (SPID sorts keywords by dependency so chains work).</summary>
    private HashSet<string> DistributeKeywords(List<SpidLine> keywordLines, ISpidActor actor, HashSet<SpidLine> rolledRandom)
    {
        var keywords = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!Options.ApplyDistributedKeywords) return keywords;
        bool changed;
        do
        {
            changed = false;
            foreach (var line in keywordLines)
            {
                var name = KeywordName(line);
                if (keywords.Contains(name)) continue;
                var passes = line.Chance.Probability >= 1 || rolledRandom.Contains(line);
                if (passes && SpidFilterEvaluator.Matches(line.Entry, actor, Resolver, Options, keywords))
                {
                    keywords.Add(name);
                    changed = true;
                }
            }
        } while (changed);
        return keywords;
    }

    public static string ActorName(ISpidActor actor) => actor.Name.Length > 0 ? actor.Name : actor.EditorId.Length > 0 ? actor.EditorId : actor.FormRef.Text;
    public static string Rule(SpidLine line) => "the rule in " + line.Location;
    public static string Percent(double probability) => (probability * 100).ToString("0.##", CultureInfo.InvariantCulture) + " %";
}
