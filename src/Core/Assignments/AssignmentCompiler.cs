using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using WearableDistributor.Builds;
using WearableDistributor.Safety;
using WearableDistributor.Spid;

namespace WearableDistributor.Assignments;

public enum CompiledLineRole { Sometimes, Always, Extra, Sleep }

/// <summary>One SPID line with the plain-English comment written above it.</summary>
public sealed record CompiledLine(SpidEntry Entry, string Comment, CompiledLineRole Role, FormRefData? Outfit)
{
    public string Text => SpidWriter.Write(Entry);
}

/// <summary>A random pick list record ("may change over time") the build's plugin must contain.</summary>
public sealed record PoolRecord(string EditorId, uint LocalId, IReadOnlyList<(FormRefData Outfit, int Weight)> Members);

/// <summary>People of one assignment who can wear the same set of its outfits, with one filter.</summary>
public sealed record CompiledSegment(IReadOnlyList<NpcKey> People, FilterSet Filter, IReadOnlyList<string> AllowedOutfits, IReadOnlyList<CompiledLine> Lines,
    IReadOnlyList<(FormRefData Outfit, decimal Share)> Shares, decimal KeepShare);

public sealed record CompiledAssignment(
    Assignment Assignment,
    TargetSpec EffectiveWho,
    ResolvedTarget Target,
    IReadOnlyList<CompiledSegment> Segments,
    /// <summary>All lines in file order (sometimes lines, always line, then extras and sleep).</summary>
    IReadOnlyList<CompiledLine> Lines,
    IReadOnlyList<PoolRecord> Pools,
    /// <summary>Plain-language notes ("12 people are listed by name…", version gating).</summary>
    IReadOnlyList<string> Notes,
    string Summary)
{
    /// <summary>The canonical text of this assignment's lines (for the manifest hash).</summary>
    public string Hash => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", Lines.Select(l => l.Text)))))[..16];
}

public sealed record CompiledBuild(Build Build, IReadOnlyList<CompiledAssignment> Assignments, IReadOnlyList<string> Notes, string Summary)
{
    public IReadOnlyList<PoolRecord> Pools => Assignments.SelectMany(a => a.Pools).ToList();
    /// <summary>The plugin is only needed for records: random pick lists or the reset tool.</summary>
    public bool NeedsPlugin => Pools.Count > 0 || Build.IncludeResetTool;
    public IEnumerable<FormRefData> Outfits => Assignments.SelectMany(a => a.Assignment.Outfits()).DistinctBy(o => o.Key);
}

/// <summary>Where the INI text of each assignment ended up (1-based, inclusive).</summary>
public sealed record IniLayout(string Text, IReadOnlyDictionary<string, (int First, int Last)> AssignmentLines);

/// <summary>Allocates stable local FormIDs for records in the build's plugin by EditorID.</summary>
public delegate uint RecordIdAllocator(string editorId);

/// <summary>
/// Turns a build into SPID lines (PLAN §4, docs/SPID_METHOD.md): "sometimes" lines first with conditional chances,
/// then the "always" line at 100 %, then independent extras. Targets become filters proven equal to the resolved
/// people; stored safety fixes adjust who is targeted or split the people by what they can wear.
/// </summary>
public static partial class AssignmentCompiler
{
    public const string ManagedMarker = "; ---- SSPG managed: do not edit below ----";

    // ------------------------------------------------------------------ compile

    public static CompiledBuild Compile(Build build, BuildEnvironment environment, RecordIdAllocator? allocate = null)
    {
        allocate ??= SequentialAllocator();
        var options = build.SpidTarget.ToOptions();
        var compiled = build.ActiveAssignments.Where(a => a.Legacy is null || !build.IsLegacy)
            .Select(a => CompileAssignment(build, a, environment, options, allocate)).ToList();
        var notes = new List<string>();
        if (build.IsLegacy) notes.Add(Loc.T("This build was moved from an earlier version. It keeps its old file names and is saved by the earlier patch writer."));
        var summary = string.Join(" ", compiled.Select(c => c.Summary).Where(s => s.Length > 0));
        if (build.IsLegacy) summary = string.Join(" ", build.ActiveAssignments.Select(a => Summary(a, null, null, true)));
        return new CompiledBuild(build, compiled, notes, summary);
    }

    /// <summary>Allocates 0x800, 0x801… in request order (deterministic for one compile).</summary>
    public static RecordIdAllocator SequentialAllocator(uint start = 0x800)
    {
        var map = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
        var next = start;
        return id => map.TryGetValue(id, out var existing) ? existing : map[id] = next++;
    }

    /// <summary>The target spec after the assignment's stored fixes (sex limit, race and people exclusions).</summary>
    public static TargetSpec EffectiveTarget(Assignment assignment)
    {
        var who = Clone(assignment.Who);
        foreach (var fix in assignment.Fixes.Where(f => f.OutfitKey.Length == 0 || f.Kind is AutoFixKind.LimitToSex or AutoFixKind.ExcludeRaces or AutoFixKind.ExcludeTargets))
        {
            switch (fix.Kind)
            {
                case AutoFixKind.LimitToSex when fix.Sex is { } sex: who.Sex = sex == TargetSex.Female ? SexChoice.Women : SexChoice.Men; break;
                case AutoFixKind.ExcludeRaces:
                    foreach (var race in fix.Races.Where(r => !who.ExcludedRaces.Contains(r, StringComparer.OrdinalIgnoreCase))) who.ExcludedRaces.Add(race);
                    break;
                case AutoFixKind.ExcludeTargets:
                    switch (fix.Group)
                    {
                        case TargetGroup.Children: who.Exclude.Children = true; break;
                        case TargetGroup.Followers: who.Exclude.Followers = true; break;
                        case TargetGroup.Essential: who.Exclude.Essential = true; break;
                        default:
                            foreach (var id in fix.TargetIds)
                                if (NpcKey.TryParse(id, out var key) && !who.Exclude.Custom.Contains(key)) who.Exclude.Custom.Add(key);
                            break;
                    }
                    break;
            }
        }
        return who;
    }

    private static TargetSpec Clone(TargetSpec spec) => System.Text.Json.JsonSerializer.Deserialize<TargetSpec>(System.Text.Json.JsonSerializer.Serialize(spec))!;

    private sealed record Restriction(string OutfitKey, Func<NpcRecord, bool> Allows, TargetSex? Sex, IReadOnlyList<string> Races);

    private static List<Restriction> Restrictions(Assignment assignment) => assignment.Fixes
        .Where(f => f.OutfitKey.Length > 0 && f.Kind is AutoFixKind.SplitBySex or AutoFixKind.SplitByRace)
        .Select(f =>
        {
            if (f.Kind == AutoFixKind.SplitBySex)
            {
                var sex = f.Sex ?? TargetSex.Female;
                return new Restriction(f.OutfitKey, npc => (npc.Sex == NpcSex.Female) == (sex == TargetSex.Female), sex, []);
            }
            var races = f.Races.Select(r => NpcKey.TryParse(r, out var k) ? k : default).Where(k => !k.IsEmpty).ToHashSet();
            return new Restriction(f.OutfitKey, npc => !(npc.Race is { } race && NpcKey.TryParse(race.Form, out var key) && races.Contains(key)), null, f.Races);
        }).ToList();

    private static CompiledAssignment CompileAssignment(Build build, Assignment assignment, BuildEnvironment environment, SpidOptions options, RecordIdAllocator allocate)
    {
        var who = EffectiveTarget(assignment);
        var target = TargetResolver.Resolve(who, environment.Npcs);
        var notes = new List<string>();
        var world = environment.World;
        var restrictions = Restrictions(assignment);
        var sometimes = assignment.Sometimes is { } s ? s.Entries.Where(e => e.Share > 0).ToList() : [];
        var outfitKeys = sometimes.Select(e => e.Outfit.Key).Concat(assignment.Always is null ? [] : [assignment.Always.Key]).ToList();

        // Segment the people by which of the assignment's outfits they may get (split fixes).
        var groups = target.Npcs.GroupBy(npc => string.Join(",", outfitKeys.Select(key => restrictions.Where(r => r.OutfitKey == key).All(r => r.Allows(npc)) ? "1" : "0")))
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).ToList();
        var segments = new List<CompiledSegment>();
        var pools = new List<PoolRecord>();
        var lines = new List<CompiledLine>();
        var stableWanted = assignment.Sometimes?.Stability is Stability.StablePerCharacter or Stability.MayChangeOverTime;
        var lockWanted = assignment.Sometimes?.Stability == Stability.LockIntoSave;
        if (sometimes.Count > 0 && stableWanted && !options.SupportsStableChance && assignment.Sometimes!.Stability == Stability.StablePerCharacter)
            notes.Add(Loc.T("Your SPID version can't keep the random pick the same per character, so it is picked again each time the game starts."));
        if (sometimes.Count > 0 && lockWanted && !options.SupportsFinal)
            notes.Add(Loc.T("Your SPID version can't lock outfits into the save, so it is picked again each time the game starts."));
        var whoText = WhoText(who, target, ui: false);

        for (var g = 0; g < groups.Count; g++)
        {
            var people = groups[g].Select(n => n.Key).ToList();
            var allowed = outfitKeys.Where((_, i) => groups[g].Key[i * 2] == '1').ToHashSet(StringComparer.Ordinal);
            var request = Request(who, people.ToHashSet(), groups[g].ToList(), restrictions, allowed);
            var filter = FilterSynthesizer.Synthesize(request, world, options);
            Note(filter, notes, people.Count);
            var segmentLines = new List<CompiledLine>();
            var segmentLabel = groups.Count == 1 ? whoText : whoText + FormattableString.Invariant($", group {g + 1} of {groups.Count} ({people.Count} people)");

            // Shares of outfits these people can't wear move to the outfits they can wear; the "keep" share stays.
            var allowedEntries = sometimes.Where(e => allowed.Contains(e.Outfit.Key)).ToList();
            var keep = assignment.Sometimes?.KeepOriginalShare ?? 0;
            var total = sometimes.Sum(e => e.Share);
            var allowedTotal = allowedEntries.Sum(e => e.Share);
            var shares = allowedEntries.Select(e => (e.Outfit, Share: allowedTotal <= 0 ? 0 : Math.Round(e.Share * total / allowedTotal, 4))).ToList();
            if (shares.Count > 0 && shares.Sum(x => x.Share) + keep > 100) shares[^1] = (shares[^1].Outfit, 100 - keep - shares.Take(shares.Count - 1).Sum(x => x.Share));

            if (shares.Count > 0 && assignment.Sometimes!.Stability == Stability.MayChangeOverTime && shares.Count > 1)
            {
                var poolId = PoolEditorId(build, assignment, g);
                var weights = Weights(shares.Select(x => x.Share).ToList());
                var pool = new PoolRecord(poolId, allocate(poolId), shares.Select((x, i) => (x.Outfit, weights[i])).ToList());
                pools.Add(pool);
                var pick = shares.Sum(x => x.Share);
                var chance = new SpidChance(pick, pick < 100 && options.SupportsStableChance);
                var poolRef = new FormRefData(build.Files.Plugin, pool.LocalId, poolId, "random outfit");
                segmentLines.Add(new CompiledLine(filter.ToEntry(SpidKey.Outfit, poolRef.ToSpid(), chance),
                    Inv($"{segmentLabel}: {Num(pick)} of 100 get one of {string.Join(", ", shares.Select(x => $"{environment.DisplayName(x.Outfit)} ({Num(x.Share)})"))}, picked from a list that may change over time."),
                    CompiledLineRole.Sometimes, poolRef));
            }
            else if (shares.Count > 0)
            {
                var plan = ChanceMath.Plan(shares.Select(x => x.Share).ToList());
                var key = lockWanted && options.SupportsFinal ? SpidKey.FinalOutfit : SpidKey.Outfit;
                var stable = stableWanted && options.SupportsStableChance;
                for (var k = 0; k < plan.Chances.Count; k++)
                {
                    var entry = shares[plan.SourceIndices[k]];
                    var chance = new SpidChance(plan.Chances[k], stable && plan.Chances[k] < 100);
                    var comment = k == 0
                        ? Inv($"{segmentLabel}: {Num(entry.Share)} of 100 wear {environment.DisplayName(entry.Outfit)}.")
                        : Inv($"{segmentLabel}: {Num(entry.Share)} of 100 wear {environment.DisplayName(entry.Outfit)} (written as {Num(plan.Chances[k])} % of those not dressed by the line above).");
                    segmentLines.Add(new CompiledLine(filter.ToEntry(key, entry.Outfit.ToSpid(), chance), comment, CompiledLineRole.Sometimes, entry.Outfit));
                }
            }
            if (assignment.Always is { } always && allowed.Contains(always.Key))
                segmentLines.Add(new CompiledLine(filter.ToEntry(SpidKey.Outfit, always.ToSpid(), SpidChance.Always),
                    shares.Count > 0 ? Inv($"{segmentLabel}: everyone else always wears {environment.DisplayName(always)}.") : Inv($"{segmentLabel}: always wear {environment.DisplayName(always)}."),
                    CompiledLineRole.Always, always));
            segments.Add(new CompiledSegment(people, filter, allowed.ToList(), segmentLines, shares, keep));
            lines.AddRange(segmentLines);
        }

        if ((assignment.Extras.Count > 0 || assignment.Sleep is not null) && target.Count > 0)
        {
            var whole = segments.Count == 1 ? segments[0].Filter : FilterSynthesizer.Synthesize(Request(who, target.Keys.ToHashSet(), target.Npcs, [], new HashSet<string>()), world, options);
            if (segments.Count != 1) Note(whole, notes, target.Count);
            foreach (var extra in assignment.Extras.Where(e => e.Chance > 0))
            {
                var chance = new SpidChance(Math.Min(100, Math.Round(extra.Chance, ChanceMath.Decimals)), extra.Chance < 100 && options.SupportsStableChance);
                lines.Add(new CompiledLine(whole.ToEntry(SpidKey.Item, extra.Item.ToSpid(), chance, extra.Count > 1 ? new SpidCount(extra.Count) : null),
                    Inv($"{whoText}: {Num(Math.Min(100, extra.Chance))} of 100 also get {environment.DisplayName(extra.Item)}{(extra.Count > 1 ? $" x{extra.Count}" : "")} (rolled on its own)."),
                    CompiledLineRole.Extra, extra.Item));
            }
            if (assignment.Sleep is { } sleep)
                lines.Add(new CompiledLine(whole.ToEntry(SpidKey.SleepOutfit, sleep.ToSpid(), SpidChance.Always),
                    Inv($"{whoText}: sleep in {environment.DisplayName(sleep)}."), CompiledLineRole.Sleep, sleep));
        }
        if (target.Count == 0) notes.Add(Loc.T("Nobody matches these choices, so nothing is written for this rule."));
        var noOutfit = target.Npcs.Count(n => n.DefaultOutfits.Count == 0);
        if (noOutfit > 0 && lines.Any(l => l.Role is CompiledLineRole.Always or CompiledLineRole.Sometimes))
            notes.Add(Loc.F($"{noOutfit} of these people have no everyday outfit, so the game can't change their clothes."));
        var compiled = new CompiledAssignment(assignment, who, target, segments, lines, pools, notes, "");
        return compiled with { Summary = Summary(assignment, compiled, environment, false) };
    }

    private static FilterRequest Request(TargetSpec who, IReadOnlySet<NpcKey> people, IReadOnlyList<NpcRecord> records, List<Restriction> restrictions, IReadOnlySet<string> allowed)
    {
        var excludedRaces = who.ExcludedRaces.Select(r => NpcSpidActor.FormOf(r)).OfType<SpidFormRef>().ToList();
        var sex = who.Sex;
        foreach (var r in restrictions.Where(r => allowed.Contains(r.OutfitKey) && r.Sex is not null)) sex = r.Sex == TargetSex.Female ? SexChoice.Women : SexChoice.Men;
        // A split by sex makes two groups: the one left without the women-only (or men-only) outfit gets the other trait too,
        // so each line says M or F instead of listing people.
        if (sex == SexChoice.Any && restrictions.Any(r => r.Sex is not null) && records.Count > 0)
        {
            var women = records.All(n => n.Sex == NpcSex.Female);
            if (women || records.All(n => n.Sex != NpcSex.Female)) sex = women ? SexChoice.Women : SexChoice.Men;
        }
        foreach (var r in restrictions.Where(r => allowed.Contains(r.OutfitKey) && r.Races.Count > 0))
            excludedRaces.AddRange(r.Races.Select(x => NpcSpidActor.FormOf(x)).OfType<SpidFormRef>());
        return new FilterRequest(people)
        {
            Sex = sex,
            ExcludeChildren = who.Exclude.Children,
            ExcludeFollowers = who.Exclude.Followers,
            ExcludeUnique = who.Exclude.UniqueNamed,
            Level = who.LevelRange(),
            ExcludedRaces = excludedRaces.DistinctBy(r => r.IdentityKey).ToList(),
            ExcludedNpcs = who.Exclude.Custom,
            HandPicked = who.UniqueNpcs.ToHashSet(),
        };
    }

    private static void Note(FilterSet filter, List<string> notes, int people)
    {
        if (!filter.Exact)
            notes.Add(Loc.F($"The game's filters can't describe exactly these {people} people; the closest match differs for {filter.MismatchCount}."));
        else if (filter.StaleRiskCount > 0)
            notes.Add(Loc.F($"{filter.StaleRiskCount} people are listed by name. If you install or remove mods, check this rule again: new people won't be added on their own."));
    }

    /// <summary>Whole-number ticket weights for a pick list (≤ 255 entries), from shares.</summary>
    public static IReadOnlyList<int> Weights(IReadOnlyList<decimal> shares)
    {
        var raw = shares.Select(s => Math.Max(1, (int)Math.Round(s, MidpointRounding.AwayFromZero))).ToList();
        var gcd = raw.Aggregate(0, (a, b) => b == 0 ? a : Gcd(a, b));
        var weights = raw.Select(w => w / Math.Max(1, gcd)).ToList();
        var total = weights.Sum();
        if (total > 255) weights = weights.Select(w => Math.Max(1, (int)Math.Round(w * 255.0 / total))).ToList();
        while (weights.Sum() > 255) weights[weights.IndexOf(weights.Max())]--;
        return weights;
        static int Gcd(int a, int b) { while (b != 0) (a, b) = (b, a % b); return a; }
    }

    public static string PoolEditorId(Build build, Assignment assignment, int segment) =>
        $"SSPG_{build.Slug}_{assignment.Id[..Math.Min(8, assignment.Id.Length)]}_{segment + 1}_Pick";

    // ------------------------------------------------------------------ INI

    /// <summary>The build's <c>_DISTR.ini</c>: the managed marker, a header, then each assignment's block.</summary>
    public static IniLayout WriteIni(CompiledBuild compiled)
    {
        var build = compiled.Build;
        var items = new List<SpidWriterItem>
        {
            new SpidWriterItem.Comment(ManagedMarker[2..]),
            new SpidWriterItem.Comment(Inv($"Skyrim SPID Patch Generator - build \"{OneLine(build.Name)}\" (priority {build.Priority:D2}). Change it in the app, not here.")),
            new SpidWriterItem.Comment(Inv($"Written for SPID {build.SpidTarget.Version}. Rules are checked top to bottom; the first one that applies wins.")),
        };
        var ranges = new Dictionary<string, (int, int)>(StringComparer.Ordinal);
        var lineNumber = 3;
        foreach (var assignment in compiled.Assignments.Where(a => a.Lines.Count > 0))
        {
            items.Add(new SpidWriterItem.Blank()); lineNumber++;
            var first = lineNumber + 1;
            items.Add(new SpidWriterItem.Comment(Inv($"== {OneLine(assignment.Assignment.Name.Length > 0 ? assignment.Assignment.Name : assignment.Assignment.Id)} =="))); lineNumber++;
            foreach (var line in assignment.Lines)
            {
                items.Add(new SpidWriterItem.Entry(line.Entry, OneLine(line.Comment)));
                lineNumber += 2;
            }
            ranges[assignment.Assignment.Id] = (first, lineNumber);
        }
        return new IniLayout(SpidWriter.WriteFile(items), ranges);
    }

    private static string OneLine(string text) => text.Replace('\r', ' ').Replace('\n', ' ');

    // ------------------------------------------------------------------ summaries

    /// <summary>The plain-language summary of one assignment ("Farmers and Hunters (59 people, not children or followers) always wear Farm Clothes.").</summary>
    public static string Summarize(Assignment assignment, BuildEnvironment environment, Build? build = null)
    {
        var holder = build ?? new Build { Assignments = [assignment] };
        var compiled = CompileAssignment(holder, assignment, environment, holder.SpidTarget.ToOptions(), SequentialAllocator());
        return compiled.Summary;
    }

    private static string Summary(Assignment assignment, CompiledAssignment? compiled, BuildEnvironment? environment, bool legacy)
    {
        string Name(FormRefData form) => environment?.DisplayName(form) ?? form.DisplayName;
        var who = compiled is null ? WhoName(assignment.Who, ui: true) : WhoText(compiled.EffectiveWho, compiled.Target, ui: true);
        var parts = new List<string>();
        var sometimes = assignment.Sometimes?.Entries.Where(e => e.Share > 0).ToList() ?? [];
        if (sometimes.Count > 0)
        {
            var list = string.Join(", ", sometimes.Select(e => Loc.F($"{Num(e.Share)} of 100 wear {Name(e.Outfit)}")));
            var rest = assignment.Always is { } a ? Loc.F($"the rest wear {Name(a)}") : Loc.F($"{Num(assignment.Sometimes!.KeepOriginalShare)} of 100 keep their own clothes");
            parts.Add(Loc.F($"{who}: {list}, {rest}."));
        }
        else if (assignment.Always is { } always) parts.Add(Loc.F($"{who} always wear {Name(always)}."));
        else parts.Add(Loc.F($"{who}: no outfit chosen yet."));
        foreach (var extra in assignment.Extras.Where(e => e.Chance > 0))
            parts.Add(Loc.F($"Each also has a {Num(extra.Chance)} in 100 chance of getting {Name(extra.Item)}."));
        if (assignment.Extras.Count(e => e.Chance > 0) >= 2)
        {
            var odds = ChanceMath.Independent(assignment.Extras.Where(e => e.Chance > 0).Select(e => Math.Min(100, e.Chance)).ToList());
            parts.Add(Loc.F($"About {Math.Round(odds.All, 0)} of 100 get all of them."));
        }
        if (legacy && assignment.Legacy is not null) parts.Add(Loc.T("(kept from your earlier patch)"));
        return string.Join(" ", parts);
    }

    /// <summary>"Farmers and Hunters (59 people, not children or followers)".</summary>
    public static string WhoText(TargetSpec who, ResolvedTarget target, bool ui)
    {
        var exclusions = new List<string>();
        if (who.Exclude.Children) exclusions.Add(ui ? Loc.T("children") : "children");
        if (who.Exclude.Followers) exclusions.Add(ui ? Loc.T("followers") : "followers");
        if (who.Exclude.Essential) exclusions.Add(ui ? Loc.T("essential characters") : "essential characters");
        if (who.Exclude.UniqueNamed) exclusions.Add(ui ? Loc.T("named characters") : "named characters");
        var sex = who.Sex switch { SexChoice.Men => ui ? Loc.T("men only") : "men only", SexChoice.Women => ui ? Loc.T("women only") : "women only", _ => "" };
        var notText = exclusions.Count == 0 ? "" : (ui ? Loc.T("not") : "not") + " " + Join(exclusions, ui ? Loc.T("or") : "or");
        var detail = string.Join(", ", new[] { ui ? Loc.F($"{target.Count} people") : Inv($"{target.Count} people"), sex, notText }.Where(x => x.Length > 0));
        return $"{WhoName(who, ui)} ({detail})";
    }

    private static string WhoName(TargetSpec who, bool ui)
    {
        var names = who.Categories.Where(c => !c.Excluded).Select(c => TaxonomyTree.Default.Find(c.Id) is { } node ? (ui ? node.DisplayName : node.Name) : c.Id).ToList();
        if (who.UniqueNpcs.Count > 0) names.Add(ui ? Loc.F($"{who.UniqueNpcs.Count} hand-picked people") : Inv($"{who.UniqueNpcs.Count} hand-picked people"));
        if (who.LegacyAudiences.Count > 0) names.Add(ui ? Loc.T("your earlier NPC groups") : "your earlier NPC groups");
        return names.Count == 0 ? (ui ? Loc.T("Nobody yet") : "Nobody yet") : Join(names, ui ? Loc.T("and") : "and");
    }

    private static string Join(IReadOnlyList<string> items, string word) =>
        items.Count <= 1 ? string.Concat(items) : string.Join(", ", items.Take(items.Count - 1)) + " " + word + " " + items[^1];

    internal static string Num(decimal value) => Math.Round(value, 2).ToString("0.##", CultureInfo.InvariantCulture);
    private static string Inv(FormattableString text) => FormattableString.Invariant(text);
}
