using WearableDistributor.Builds;
using WearableDistributor.Safety;
using WearableDistributor.Spid;

namespace WearableDistributor.Assignments;

/// <summary>What a one-click overlap resolution does (PLAN §4.6, §7 "Keep A / Keep B / Mix randomly").</summary>
public enum OverlapChoiceKind
{
    /// <summary>Ours vs another mod: our rule dresses these people. Turns on <see cref="Build.WinsOverOtherMods"/> if needed; otherwise changes nothing.</summary>
    UseMyRule,
    /// <summary>Ours vs another mod: the shared people are added to the rule's own exclusions, so the other mod dresses them.</summary>
    LetOtherModDress,
    /// <summary>Ours vs ours: <see cref="OverlapChoice.AssignmentId"/> is moved in front of <see cref="OverlapChoice.OtherAssignmentId"/>.</summary>
    UseRule,
    /// <summary>Ours vs ours: both rules become one "pick one at random" rule (each outfit at half its share).</summary>
    MixRandomly,
}

/// <summary>One button for an overlap finding. Apply it with <see cref="AssignmentCompiler.ApplyOverlapChoice"/> or <see cref="BuildStore.ApplyOverlapChoice"/>.</summary>
public sealed record OverlapChoice(
    OverlapChoiceKind Kind,
    string PlainLabel,
    /// <summary>The rule the choice favours or changes.</summary>
    string AssignmentId,
    /// <summary>For ours vs ours: the other rule.</summary>
    string? OtherAssignmentId,
    /// <summary>For ours vs another mod: its <c>_DISTR.ini</c> file name.</summary>
    string? OtherFile,
    /// <summary>For ours vs another mod: the mod's plain name.</summary>
    string? OtherMod,
    IReadOnlyList<NpcKey> People)
{
    /// <summary>The key stored in <see cref="Assignment.IgnoredWarnings"/> once the user decided this overlap.</summary>
    public string DecisionKey => OverlapResolution.DecisionKey(OtherFile, OtherAssignmentId);

    /// <summary>The same change as a safety-style <see cref="ProposedChange"/> where one exists ("Let mod dress them" = leave out these people).</summary>
    public ProposedChange? AsProposedChange => Kind == OverlapChoiceKind.LetOtherModDress
        ? new ProposedChange(new AutoFix(AutoFixKind.ExcludeTargets) { TargetIds = People.Select(p => p.ToString()).ToList() }, PlainLabel, [], People.Count, 0)
        : null;
}

/// <summary>An overlap between one of our rules and another mod's lines, or between two of our rules, with its choices.</summary>
public sealed record OverlapFinding(
    SpidFinding Finding,
    string AssignmentId,
    string AssignmentName,
    string? OtherAssignmentId,
    string? OtherFile,
    string? OtherMod,
    /// <summary>True when SPID checks our rule (or the first of our two rules) first.</summary>
    bool OursFirst,
    IReadOnlyList<NpcKey> People,
    IReadOnlyList<OverlapChoice> Choices,
    /// <summary>The user already picked a choice for this overlap.</summary>
    bool Decided);

public static class OverlapResolution
{
    public static string DecisionKey(string? otherFile, string? otherAssignmentId) =>
        "overlap:" + (otherFile is { Length: > 0 } ? "file:" + otherFile.ToLowerInvariant() : "rule:" + otherAssignmentId);

    /// <summary>Turns the optimizer's overlap findings that touch this build into per-rule findings with choices.</summary>
    public static IReadOnlyList<OverlapFinding> Find(CompiledBuild compiled, IReadOnlyList<SpidFinding> optimizer, BuildEnvironment environment)
    {
        var build = compiled.Build;
        var layout = AssignmentCompiler.WriteIni(compiled);
        string? AssignmentOf(SpidLine line)
        {
            if (!Path.GetFileName(line.SourceFile).Equals(build.Files.Ini, StringComparison.OrdinalIgnoreCase)) return null;
            foreach (var (id, range) in layout.AssignmentLines)
                if (line.LineNumber >= range.First && line.LineNumber <= range.Last) return id;
            return null;
        }
        var result = new List<OverlapFinding>();
        foreach (var finding in optimizer.Where(f => f.Kind == SpidFindingKinds.Overlap))
        {
            // The optimizer lists the lines of the first-checked group, then the second.
            var owners = finding.Lines.Select(l => (Line: l, Id: AssignmentOf(l))).ToList();
            var first = owners[0];
            var second = owners.FirstOrDefault(o => o.Line.SourceFile != first.Line.SourceFile || o.Id != first.Id);
            if (second.Line is null) continue; // both groups belong to one rule (e.g. its segments)
            var ours = owners.Where(o => o.Id is not null).Select(o => o.Id!).Distinct().ToList();
            if (ours.Count == 0) continue;
            var people = finding.Actors.OfType<NpcSpidActor>().Select(a => a.Record.Key).Distinct().OrderBy(k => k).ToList();
            if (ours.Count == 1 && (first.Id is null || second.Id is null))
            {
                var id = ours[0];
                var assignment = build.Assignments.First(a => a.Id == id);
                var other = first.Id is null ? first.Line : second.Line;
                var file = Path.GetFileName(other.SourceFile);
                var mod = environment.ModOfDistr(file);
                var oursFirst = first.Id is not null;
                var mine = compiled.Assignments.First(a => a.Assignment.Id == id).Target.Keys.ToHashSet();
                var shared = people.Where(mine.Contains).ToList();
                var choices = new List<OverlapChoice>
                {
                    new(OverlapChoiceKind.UseMyRule, oursFirst
                        ? Loc.F($"Use my rule for these {shared.Count} people")
                        : Loc.F($"Use my rule for these {shared.Count} people (this build's rules then go before other mods')"), id, null, file, mod, shared),
                    new(OverlapChoiceKind.LetOtherModDress, Loc.F($"Let {mod} dress them"), id, null, file, mod, shared),
                };
                result.Add(new OverlapFinding(finding, id, assignment.Name, null, file, mod, oursFirst, shared, choices,
                    assignment.IgnoredWarnings.Contains(DecisionKey(file, null))));
            }
            else if (ours.Count == 2)
            {
                var a = build.Assignments.First(x => x.Id == first.Id);
                var b = build.Assignments.First(x => x.Id == second.Id);
                string Name(Assignment x) => x.Name.Length > 0 ? x.Name : x.Id;
                var choices = new List<OverlapChoice>
                {
                    new(OverlapChoiceKind.UseRule, Loc.F($"Use {Name(a)}"), a.Id, b.Id, null, null, people),
                    new(OverlapChoiceKind.UseRule, Loc.F($"Use {Name(b)}"), b.Id, a.Id, null, null, people),
                };
                if (CanMix(a, b)) choices.Add(new(OverlapChoiceKind.MixRandomly, Loc.T("Mix them randomly"), a.Id, b.Id, null, null, people));
                result.Add(new OverlapFinding(finding, a.Id, a.Name, b.Id, null, null, true, people, choices,
                    a.IgnoredWarnings.Contains(DecisionKey(null, b.Id)) || b.IgnoredWarnings.Contains(DecisionKey(null, a.Id))));
            }
        }
        return result;
    }

    /// <summary>Both rules give outfits and neither is a migrated legacy rule.</summary>
    public static bool CanMix(Assignment a, Assignment b) => a.Legacy is null && b.Legacy is null && a.Outfits().Any() && b.Outfits().Any();

    /// <summary>The outfit shares of a rule: its "sometimes" entries, and "always" taking whatever is left.</summary>
    internal static (List<(FormRefData Outfit, decimal Share)> Shares, decimal Keep) Distribution(Assignment a)
    {
        var shares = a.Sometimes?.Entries.Where(e => e.Share > 0).Select(e => (e.Outfit, e.Share)).ToList() ?? [];
        var keep = a.Sometimes is null ? 100 - shares.Sum(s => s.Share) : a.Sometimes.KeepOriginalShare;
        if (a.Always is { } always) { shares.Add((always, Math.Max(0, 100 - shares.Sum(s => s.Share)))); keep = 0; }
        return (shares, keep);
    }
}

public static partial class AssignmentCompiler
{
    /// <summary>
    /// Applies an overlap choice to the build: turn on "win over other mods", leave the shared people out, move a rule
    /// first, or merge two rules into one "pick one at random" rule. Records the decision so the overlap shows as handled.
    /// Returns false when the rules it names no longer exist (or can't be merged).
    /// </summary>
    public static bool ApplyOverlapChoice(Build build, OverlapChoice choice)
    {
        var assignment = build.Assignments.FirstOrDefault(a => a.Id == choice.AssignmentId);
        if (assignment is null) return false;
        void Decide(Assignment a, string key) { if (!a.IgnoredWarnings.Contains(key)) a.IgnoredWarnings.Add(key); }
        switch (choice.Kind)
        {
            case OverlapChoiceKind.UseMyRule:
                if (build.IsLegacy) return false;
                build.WinsOverOtherMods = true;
                Decide(assignment, choice.DecisionKey);
                return true;
            case OverlapChoiceKind.LetOtherModDress:
                foreach (var key in choice.People.Where(k => !assignment.Who.Exclude.Custom.Contains(k))) assignment.Who.Exclude.Custom.Add(key);
                Decide(assignment, choice.DecisionKey);
                return true;
            case OverlapChoiceKind.UseRule:
            {
                var other = build.Assignments.FirstOrDefault(a => a.Id == choice.OtherAssignmentId);
                if (other is null) return false;
                // Renumber in the current order, then put the chosen rule just before the other one.
                var ordered = build.ActiveAssignments.Concat(build.Assignments.Where(a => !a.Enabled)).ToList();
                if (ordered.IndexOf(assignment) > ordered.IndexOf(other))
                {
                    ordered.Remove(assignment);
                    ordered.Insert(ordered.IndexOf(other), assignment);
                }
                for (var i = 0; i < ordered.Count; i++) ordered[i].Order = i;
                Decide(assignment, OverlapResolution.DecisionKey(null, other.Id));
                return true;
            }
            case OverlapChoiceKind.MixRandomly:
            {
                var other = build.Assignments.FirstOrDefault(a => a.Id == choice.OtherAssignmentId);
                if (other is null || !OverlapResolution.CanMix(assignment, other)) return false;
                Merge(assignment, other);
                build.Assignments.Remove(other);
                return true;
            }
            default: return false;
        }
    }

    /// <summary>
    /// Merges <paramref name="b"/> into <paramref name="a"/>: everyone either rule targets, each outfit at half its share
    /// (an "always" outfit counts with the share it really gets), keep = the average keep.
    /// </summary>
    private static void Merge(Assignment a, Assignment b)
    {
        // Each rule keeps half its weight, so the merged "keep their own clothes" share is the average of both.
        var (sharesA, _) = OverlapResolution.Distribution(a);
        var (sharesB, _) = OverlapResolution.Distribution(b);
        var entries = sharesA.Concat(sharesB).Select(s => (s.Outfit, Share: Math.Round(s.Share / 2, 4)))
            .GroupBy(s => s.Outfit.Key).Select(g => new PickOneEntry { Outfit = g.First().Outfit.Clone(), Share = g.Sum(x => x.Share) }).ToList();
        var keep = 100 - entries.Sum(e => e.Share);
        var stability = a.Sometimes?.Stability ?? b.Sometimes?.Stability ?? Stability.StablePerCharacter;
        a.Sometimes = new SometimesSpec { Entries = entries, KeepOriginalShare = Math.Max(0, Math.Round(keep, 4)), Stability = stability };
        a.Always = null;
        a.Name = (a.Name.Length > 0 ? a.Name : a.Id) + " + " + (b.Name.Length > 0 ? b.Name : b.Id);
        foreach (var pick in b.Who.Categories.Where(p => !a.Who.Categories.Any(x => x.Id == p.Id))) a.Who.Categories.Add(pick);
        foreach (var npc in b.Who.UniqueNpcs.Where(k => !a.Who.UniqueNpcs.Contains(k))) a.Who.UniqueNpcs.Add(npc);
        foreach (var extra in b.Extras) a.Extras.Add(extra);
        foreach (var fix in b.Fixes.Where(f => f.OutfitKey.Length > 0)) a.Fixes.Add(fix);
        a.IgnoredWarnings.RemoveAll(w => w == OverlapResolution.DecisionKey(null, b.Id));
    }
}
