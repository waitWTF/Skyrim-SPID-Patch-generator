namespace WearableDistributor.Spid;

/// <summary>What a suggested fix would do. The UI turns it into a [Fix] button; nothing is changed here.</summary>
public enum SpidFixKind { None, RemoveLine, AddTrait, AddExclusion, MoveLine, MergeGroups, RemoveLevelFilter }

/// <summary>A suggested fix. <see cref="Argument"/> carries the trait (<c>-C</c>) or the exclusions (<c>-EditorID,…</c>).</summary>
public sealed record SpidFix(SpidFixKind Kind, string Description, string? Argument = null)
{
    public static readonly SpidFix NoFix = new(SpidFixKind.None, "Nothing to change automatically.");
}

public static class SpidFindingKinds
{
    public const string Unreachable = "unreachable";
    public const string Duplicate = "duplicate";
    public const string ChanceNeverApplies = "chance-never-applies";
    public const string NoMatches = "no-matches";
    public const string Overlap = "overlap";
    public const string HitsChildren = "hits-children";
    public const string HitsFollowers = "hits-followers";
    public const string HitsEssential = "hits-essential";
    public const string LevelFilterOnRandom = "level-filter-on-random";
}

/// <summary>One optimizer result: what is wrong, in plain words, and how to fix it.</summary>
public sealed record SpidFinding(
    string Id,
    string Kind,
    SpidSeverity Severity,
    string PlainMessage,
    IReadOnlyList<SpidLine> Lines,
    SpidFix Fix,
    IReadOnlyList<ISpidActor> Actors)
{
    public override string ToString() => $"{Severity}: {PlainMessage} Fix: {Fix.Description}";
}

/// <summary>
/// Analysis only (PLAN §8): finds lines that never apply, duplicates, chances that can't apply, overlapping groups and
/// lines that reach children, followers or essential NPCs. Structural checks run on the text alone; the rest need actors.
/// </summary>
public static class SpidOptimizer
{
    public static IReadOnlyList<SpidFinding> Analyze(IEnumerable<SpidFile> files, SpidOptions? options = null, IFormResolver? resolver = null,
        IEnumerable<ISpidActor>? actors = null, SpidCanWear? canWear = null)
    {
        options ??= SpidOptions.Default;
        var simulator = new SpidSimulator(options, resolver, canWear);
        var ordered = SpidSimulator.OrderFiles(files, options);
        var actorList = actors?.ToList();
        var findings = new List<SpidFinding>();
        var outfits = simulator.OutfitOrder(ordered).ToList();

        Duplicates(ordered, findings);
        ZeroChances(ordered, findings);
        StructuralShadowing(outfits, findings);
        foreach (var line in outfits.Where(l => !l.LevelFilters.IsEmpty && l.Chance.Probability < 1))
            findings.Add(Finding(SpidFindingKinds.LevelFilterOnRandom, SpidSeverity.Info,
                $"{Name(line)} has a chance and a level filter. SPID re-checks level filters for NPCs whose level follows the player, which can re-roll this random pick.",
                [line], new SpidFix(SpidFixKind.RemoveLevelFilter, "Remove the level filter from this random line, or split by level into separate rules.")));

        if (actorList is null || actorList.Count == 0)
        {
            foreach (var line in outfits.Where(l => l.Traits.Child is null))
                findings.Add(Finding(SpidFindingKinds.HitsChildren, SpidSeverity.Info,
                    $"{Name(line)} does not exclude children. Adult clothes usually can't be worn by child races.",
                    [line], new SpidFix(SpidFixKind.AddTrait, "Add '-C' (no children) to the traits.", "-C")));
            return Sort(findings);
        }

        var simulation = simulator.Simulate(ordered, actorList);
        ActorFindings(outfits, simulation, simulator.Resolver, findings);
        Overlaps(outfits, simulation, findings);
        return Sort(findings);
    }

    private static List<SpidFinding> Sort(List<SpidFinding> findings) =>
        findings.DistinctBy(f => f.Id).OrderByDescending(f => f.Severity).ThenBy(f => f.Lines.FirstOrDefault()?.SourceFile, StringComparer.Ordinal)
            .ThenBy(f => f.Lines.FirstOrDefault()?.LineNumber ?? 0).ToList();

    private static void Duplicates(IReadOnlyList<SpidFile> files, List<SpidFinding> findings)
    {
        var lines = files.SelectMany(f => f.Lines).Where(l => !l.IsRejected && l.Type is not (SpidLineType.Linked or SpidLineType.ExclusiveGroup));
        foreach (var group in lines.GroupBy(l => l.Entry).Where(g => g.Count() > 1))
        {
            var list = group.ToList();
            var first = list[0];
            var message = first.Type == SpidLineType.Outfit && first.Chance.Probability < 1
                ? $"{Name(list[1])} is an exact copy of {Name(first)}. For a random outfit this acts as a second roll and raises the real chance."
                : $"{Name(list[1])} is an exact copy of {Name(first)} and adds nothing.";
            foreach (var copy in list.Skip(1))
                findings.Add(Finding(SpidFindingKinds.Duplicate, SpidSeverity.Warning, message.Replace(Name(list[1]), Name(copy)), [first, copy],
                    new SpidFix(SpidFixKind.RemoveLine, "Delete the copy.")));
        }
    }

    private static void ZeroChances(IReadOnlyList<SpidFile> files, List<SpidFinding> findings)
    {
        foreach (var line in files.SelectMany(f => f.Lines).Where(l => !l.IsRejected && l.Chance.Percent <= 0 && l.Type is not (SpidLineType.Linked or SpidLineType.ExclusiveGroup)))
            findings.Add(Finding(SpidFindingKinds.ChanceNeverApplies, SpidSeverity.Warning, $"{Name(line)} has a chance of 0, so it never applies.",
                [line], new SpidFix(SpidFixKind.RemoveLine, "Delete the line or give it a chance above 0.")));
    }

    /// <summary>A later line is shadowed when an earlier 100 % line is at most as strict in every filter section.</summary>
    private static void StructuralShadowing(List<SpidLine> outfits, List<SpidFinding> findings)
    {
        for (var j = 0; j < outfits.Count; j++)
        {
            var blocker = outfits.Take(j).FirstOrDefault(i => i.Chance.Probability >= 1 && Covers(i.Entry, outfits[j].Entry));
            if (blocker is null) continue;
            var line = outfits[j];
            var message = line.Chance.Probability < 1
                ? $"{Name(line)} never applies: {Name(blocker)} comes first, fits everyone this line fits and always applies, so this line's chance of {line.Chance} % is never used. (Only NPCs whose race can't wear the first outfit would get here.)"
                : $"{Name(line)} never applies: {Name(blocker)} comes first, fits everyone this line fits and always applies. (Only NPCs whose race can't wear the first outfit would get here.)";
            findings.Add(Finding(SpidFindingKinds.Unreachable, SpidSeverity.Warning, message, [line, blocker],
                new SpidFix(SpidFixKind.MoveLine, "Move this line above the other one, or narrow the other line's filters.")));
        }
    }

    /// <summary>True when every actor that fits <paramref name="later"/> also fits <paramref name="earlier"/> (sufficient, not necessary).</summary>
    public static bool Covers(SpidEntry earlier, SpidEntry later)
    {
        static bool Section<T>(T a, T b, bool emptyA) => emptyA || Equals(a, b);
        var t = earlier.Traits;
        var u = later.Traits;
        static bool Trait(bool? a, bool? b) => a is null || a == b;
        return Section(earlier.StringFilters, later.StringFilters, earlier.StringFilters.IsEmpty)
            && Section(earlier.FormFilters, later.FormFilters, earlier.FormFilters.IsEmpty)
            && Section(earlier.LevelFilters, later.LevelFilters, earlier.LevelFilters.IsEmpty)
            && (t.Sex == SpidSex.Any || t.Sex == u.Sex)
            && Trait(t.Unique, u.Unique) && Trait(t.Summonable, u.Summonable) && Trait(t.Child, u.Child)
            && Trait(t.Leveled, u.Leveled) && Trait(t.Teammate, u.Teammate) && Trait(t.Dead, u.Dead);
    }

    private static void ActorFindings(List<SpidLine> outfits, SpidSimulation simulation, IFormResolver resolver, List<SpidFinding> findings)
    {
        foreach (var line in outfits)
        {
            var hits = simulation.Actors.Select(r => (r, c: r.OutfitLines.FirstOrDefault(c => ReferenceEquals(c.Line, line)))).Where(x => x.c is not null).ToList();
            if (hits.Count == 0)
            {
                findings.Add(Finding(SpidFindingKinds.NoMatches, SpidSeverity.Info, $"{Name(line)} fits none of the {simulation.Actors.Count} NPCs checked.", [line],
                    new SpidFix(SpidFixKind.RemoveLine, "Check the filters, or delete the line if it is no longer needed.")));
                continue;
            }
            var withOutfit = hits.Where(x => x.r.Actor.Outfit is not null).ToList();
            if (withOutfit.Count > 0 && withOutfit.All(x => x.c!.ReachProbability <= 1e-12) && !findings.Any(f => f.Kind == SpidFindingKinds.Unreachable && f.Lines[0] == line))
                findings.Add(Finding(SpidFindingKinds.Unreachable, SpidSeverity.Warning,
                    $"{Name(line)} never applies: for all {withOutfit.Count} NPCs it fits, an earlier line always applies first.", [line],
                    new SpidFix(SpidFixKind.MoveLine, "Move this line above the earlier one, or narrow the earlier line."), withOutfit.Select(x => x.r.Actor).ToList()));
            else if (withOutfit.Count > 0 && withOutfit.All(x => !x.c!.CanWear))
                findings.Add(Finding(SpidFindingKinds.ChanceNeverApplies, SpidSeverity.Warning,
                    $"{Name(line)} never applies: none of the {withOutfit.Count} NPCs it fits can wear {line.Target} (race not supported).", [line],
                    new SpidFix(SpidFixKind.AddExclusion, "Limit the line to races that can wear the outfit."), withOutfit.Select(x => x.r.Actor).ToList()));

            Hits(line, hits.Where(x => SpidFilterEvaluator.IsChild(x.r.Actor, resolver)).Select(x => x.r.Actor).ToList(), SpidFindingKinds.HitsChildren,
                "children", new SpidFix(SpidFixKind.AddTrait, "Add '-C' (no children) to the traits.", "-C"), findings);
            Hits(line, hits.Where(x => x.r.Actor.IsFollower || SpidFilterEvaluator.IsTeammate(x.r.Actor, resolver)).Select(x => x.r.Actor).ToList(), SpidFindingKinds.HitsFollowers,
                "followers", new SpidFix(SpidFixKind.AddTrait, "Add '-T' (no followers) to the traits.", "-T"), findings);
            var essential = hits.Where(x => x.r.Actor.IsEssential || x.r.Actor.IsProtected).Select(x => x.r.Actor).ToList();
            Hits(line, essential, SpidFindingKinds.HitsEssential, "essential or protected NPCs",
                new SpidFix(SpidFixKind.AddExclusion, "Exclude them by name (SPID has no 'essential' trait).",
                    string.Join(',', essential.Select(a => "-" + (a.EditorId.Length > 0 ? a.EditorId : a.Name)).Distinct())), findings);
        }
    }

    private static void Hits(SpidLine line, List<ISpidActor> actors, string kind, string what, SpidFix fix, List<SpidFinding> findings)
    {
        if (actors.Count == 0) return;
        var names = string.Join(", ", actors.Take(5).Select(SpidSimulator.ActorName)) + (actors.Count > 5 ? $" and {actors.Count - 5} more" : "");
        findings.Add(Finding(kind, SpidSeverity.Warning, $"{Name(line)} also reaches {actors.Count} {what}: {names}.", [line], fix, actors));
    }

    /// <summary>Groups = runs of consecutive outfit lines in one file with identical filters (one "pick one" assignment).</summary>
    public static IReadOnlyList<IReadOnlyList<SpidLine>> Groups(IReadOnlyList<SpidLine> outfitOrder)
    {
        var groups = new List<List<SpidLine>>();
        foreach (var line in outfitOrder)
        {
            var last = groups.LastOrDefault()?.Last();
            if (last is not null && last.SourceFile == line.SourceFile && SameFilters(last.Entry, line.Entry)) groups[^1].Add(line);
            else groups.Add([line]);
        }
        return groups;
    }

    private static bool SameFilters(SpidEntry a, SpidEntry b) =>
        a.StringFilters == b.StringFilters && a.FormFilters == b.FormFilters && a.LevelFilters == b.LevelFilters && a.Traits == b.Traits;

    private static void Overlaps(List<SpidLine> outfits, SpidSimulation simulation, List<SpidFinding> findings)
    {
        var groups = Groups(outfits);
        var members = groups.Select(g => simulation.Actors.Where(r => r.OutfitLines.Any(c => g.Contains(c.Line))).Select(r => r.Actor).ToHashSet()).ToList();
        for (var a = 0; a < groups.Count; a++)
        for (var b = a + 1; b < groups.Count; b++)
        {
            var shared = members[a].Intersect(members[b]).ToList();
            if (shared.Count == 0) continue;
            var otherFile = groups[a][0].SourceFile != groups[b][0].SourceFile;
            findings.Add(Finding(SpidFindingKinds.Overlap, otherFile ? SpidSeverity.Warning : SpidSeverity.Info,
                $"{shared.Count} NPC(s) fit both {GroupName(groups[a])} and {GroupName(groups[b])}. SPID checks the first one first, so the second only gets what the first leaves" +
                (otherFile ? $" ({Path.GetFileName(groups[a][0].SourceFile)} is checked before {Path.GetFileName(groups[b][0].SourceFile)})." : "."),
                [.. groups[a], .. groups[b]],
                new SpidFix(SpidFixKind.AddExclusion, "Exclude the shared NPCs from one of the two, or merge them into one rule."), shared));
        }
    }

    private static string GroupName(IReadOnlyList<SpidLine> group) => group.Count == 1 ? Name(group[0])
        : $"the rules in {Path.GetFileName(group[0].SourceFile)} lines {group[0].LineNumber}–{group[^1].LineNumber}";

    private static string Name(SpidLine line) => "the rule in " + line.Location;

    private static SpidFinding Finding(string kind, SpidSeverity severity, string message, IReadOnlyList<SpidLine> lines, SpidFix fix, IReadOnlyList<ISpidActor>? actors = null) =>
        new($"{kind}:{string.Join(";", lines.Select(l => Path.GetFileName(l.SourceFile) + ":" + l.LineNumber))}", kind, severity, message, lines, fix, actors ?? []);
}
