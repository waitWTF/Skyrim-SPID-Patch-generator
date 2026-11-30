using Mutagen.Bethesda.Plugins;
using WearableDistributor.Builds;
using WearableDistributor.Safety;
using WearableDistributor.Spid;

namespace WearableDistributor.Assignments;

public enum CheckGroup { Blocking, ShouldFix, FYI, Ignored }

/// <summary>One finding for the "Check &amp; save" step, with the fixes the user can click.</summary>
public sealed record BuildCheckItem(
    CheckGroup Group,
    string AssignmentId,
    string AssignmentName,
    /// <summary>The outfit concerned (<see cref="FormRefData.Key"/>), empty for rule-level notes.</summary>
    string OutfitKey,
    string OutfitName,
    string Message,
    SafetyFinding? Safety,
    IReadOnlyList<ProposedChange> Fixes,
    SpidFinding? Optimizer = null)
{
    /// <summary>One-click overlap resolutions (ours vs another mod, or ours vs ours). Apply with <see cref="AssignmentCompiler.ApplyOverlapChoice"/>.</summary>
    public IReadOnlyList<OverlapChoice> Choices { get; init; } = [];
    public OverlapFinding? Overlap { get; init; }
}

public sealed record BuildCheckReport(CompiledBuild Compiled, IReadOnlyList<BuildCheckItem> Items, IReadOnlyList<SpidFinding> OptimizerFindings)
{
    /// <summary>Overlaps that involve this build, each with its choices.</summary>
    public IReadOnlyList<OverlapFinding> Overlaps { get; init; } = [];
    public IReadOnlyList<BuildCheckItem> Blocking => Items.Where(i => i.Group == CheckGroup.Blocking).ToList();
    public IReadOnlyList<BuildCheckItem> ShouldFix => Items.Where(i => i.Group == CheckGroup.ShouldFix).ToList();
    public IReadOnlyList<BuildCheckItem> Fyi => Items.Where(i => i.Group == CheckGroup.FYI).ToList();
    public IReadOnlyList<BuildCheckItem> Ignored => Items.Where(i => i.Group == CheckGroup.Ignored).ToList();
    /// <summary>Only Blocking findings disable Save.</summary>
    public bool CanSave => Blocking.Count == 0;
}

public static partial class AssignmentCompiler
{
    /// <summary>
    /// Compiles the build and checks it: outfit safety per assignment and outfit (with click-able fixes), compile
    /// notes, and the optimizer over every other mod's <c>_DISTR.ini</c> plus this build's lines.
    /// </summary>
    public static BuildCheckReport CheckBuild(Build build, BuildEnvironment environment)
    {
        var compiled = Compile(build, environment);
        var items = new List<BuildCheckItem>();
        if (!environment.HasRecords && compiled.Assignments.Count > 0)
            items.Add(new BuildCheckItem(CheckGroup.FYI, "", "", "", "", Loc.T("The outfits could not be checked for invisible or unsupported pieces because your mods' plugins were not loaded."), null, []));
        foreach (var assignment in compiled.Assignments)
        {
            var a = assignment.Assignment;
            foreach (var note in assignment.Notes)
                items.Add(new BuildCheckItem(CheckGroup.FYI, a.Id, a.Name, "", "", note, null, []));
            if (!environment.HasRecords) continue;
            var descriptor = Descriptor(assignment.EffectiveWho);
            var ignore = new SafetyIgnoreList(a.IgnoredWarnings.Select(id => new IgnoredFinding(id, a.Id)));
            foreach (var outfit in a.Outfits().Concat(a.Sleep is null ? [] : [a.Sleep]).DistinctBy(o => o.Key))
            {
                var people = assignment.Segments.Where(s => s.AllowedOutfits.Contains(outfit.Key) || outfit == a.Sleep).SelectMany(s => s.People).ToHashSet();
                var targets = SafetyTargets(assignment.Target.Npcs.Where(n => people.Contains(n.Key)));
                var name = environment.DisplayName(outfit);
                var chain = environment.Chain(outfit);
                if (chain is null)
                {
                    items.Add(new BuildCheckItem(CheckGroup.Blocking, a.Id, a.Name, outfit.Key, name,
                        Loc.F($"The outfit {name} can't be found in your mods. Pick another outfit, or turn its mod back on."), null, []));
                    continue;
                }
                var report = SafetyValidator.Check(chain, targets, new SafetyContext(environment.Outfits!) { AssignmentId = a.Id, Meshes = environment.Meshes, Ignored = ignore });
                foreach (var finding in report.Findings)
                {
                    var fixes = SexSplits(finding, AutoFixPlanner.Plan([finding], targets, descriptor, environment.Outfits), targets, a.Outfits().Count(o => o.Key != outfit.Key) > 0);
                    items.Add(new BuildCheckItem(finding.Severity switch { SafetySeverity.Blocking => CheckGroup.Blocking, SafetySeverity.ShouldFix => CheckGroup.ShouldFix, _ => CheckGroup.FYI },
                        a.Id, a.Name, outfit.Key, name, finding.PlainMessage, finding, fixes));
                }
                foreach (var finding in report.Ignored)
                    items.Add(new BuildCheckItem(CheckGroup.Ignored, a.Id, a.Name, outfit.Key, name, finding.PlainMessage, finding, []));
            }
        }
        var optimizer = Optimize(compiled, environment);
        var overlaps = OverlapResolution.Find(compiled, optimizer, environment);
        foreach (var finding in optimizer.Where(f => f.Lines.Any(l => IsOurs(l, build))))
        {
            if (overlaps.FirstOrDefault(o => ReferenceEquals(o.Finding, finding)) is { } overlap)
                items.Add(new BuildCheckItem(overlap.Decided ? CheckGroup.Ignored : CheckGroup.FYI, overlap.AssignmentId, overlap.AssignmentName, "", "", finding.PlainMessage, null,
                    overlap.Choices.Select(c => c.AsProposedChange).OfType<ProposedChange>().ToList(), finding) { Choices = overlap.Choices, Overlap = overlap });
            else items.Add(new BuildCheckItem(CheckGroup.FYI, "", "", "", "", finding.PlainMessage, null, [], finding));
        }
        return new BuildCheckReport(compiled, items, optimizer) { Overlaps = overlaps };
    }

    /// <summary>The optimizer over the user's whole <c>_DISTR.ini</c> set plus this build's compiled file.</summary>
    public static IReadOnlyList<SpidFinding> Optimize(CompiledBuild compiled, BuildEnvironment environment)
    {
        var options = compiled.Build.SpidTarget.ToOptions();
        var ini = WriteIni(compiled).Text;
        var files = environment.OtherDistrFiles.Where(f => !BuildFileNames.IsOwnIni(compiled.Build, f.Path))
            .Append(new SpidSourceFile(compiled.Build.Files.Ini, ini))
            .Select(f => SpidParser.ParseFile(f.Path, f.Content, options)).ToList();
        return SpidOptimizer.Analyze(files, options, environment.World.Resolver, environment.World.Actors, environment.CanWear());
    }

    /// <summary>
    /// Split by sex in both directions: a women-only piece gives "this outfit for women only" (men keep the rule's other
    /// outfits), a men-only piece (women would wear the men's mesh) offers "this outfit for men only".
    /// </summary>
    /// <param name="hasOtherOutfits">The rule gives other outfits too; otherwise the left-out people keep their own clothes.</param>
    public static IReadOnlyList<ProposedChange> SexSplits(SafetyFinding finding, IReadOnlyList<ProposedChange> planned, IReadOnlyList<SafetyTarget> targets, bool hasOtherOutfits = true)
    {
        var fixes = planned.Select(p => p.Fix.Kind == AutoFixKind.SplitBySex && p.Fix.Sex is null
            ? p with { Fix = p.Fix with { Sex = TargetSex.Female }, PlainLabel = hasOtherOutfits
                ? Loc.T("Give this outfit to women only; men get the rule's other outfits")
                : Loc.T("Give this outfit to women only; men keep their own clothes") }
            : p).ToList();
        if (finding.Rule == SafetyRules.MaleOnlyModel && fixes.All(p => p.Fix.Kind != AutoFixKind.SplitBySex))
        {
            var women = targets.Where(t => t.Sex == TargetSex.Female).Sum(t => t.Count);
            fixes.Add(new ProposedChange(new AutoFix(AutoFixKind.SplitBySex) { Sex = TargetSex.Male },
                hasOtherOutfits ? Loc.T("Give this outfit to men only; women get the rule's other outfits") : Loc.T("Give this outfit to men only; women keep their own clothes"),
                [finding.Id], women, 0));
        }
        return fixes;
    }

    private static bool IsOurs(SpidLine line, Build build) => Path.GetFileName(line.SourceFile).Equals(build.Files.Ini, StringComparison.OrdinalIgnoreCase);

    /// <summary>Stores a fix the user accepted on the assignment (applied on the next compile). Returns false when it can't be applied automatically.</summary>
    public static bool ApplyFix(Assignment assignment, AutoFix fix, string outfitKey = "")
    {
        var stored = new StoredFix
        {
            Kind = fix.Kind, Sex = fix.Sex, Group = fix.Group,
            Races = fix.Races.Select(r => "0x" + r.ID.ToString("X6") + "~" + r.ModKey.FileName).ToList(),
            TargetIds = fix.TargetIds.ToList(),
        };
        switch (fix.Kind)
        {
            case AutoFixKind.LimitToSex or AutoFixKind.ExcludeRaces or AutoFixKind.ExcludeTargets: break;
            case AutoFixKind.SplitBySex:
                if (outfitKey.Length == 0) return false;
                stored.OutfitKey = outfitKey; stored.Sex ??= TargetSex.Female; break;
            case AutoFixKind.SplitByRace:
                if (outfitKey.Length == 0) return false;
                stored.OutfitKey = outfitKey; break;
            default: return false; // dropping pieces or picking another outfit needs the user
        }
        if (assignment.Fixes.Any(f => f.Kind == stored.Kind && f.OutfitKey == stored.OutfitKey && f.Sex == stored.Sex && f.Group == stored.Group &&
            f.Races.SequenceEqual(stored.Races) && f.TargetIds.SequenceEqual(stored.TargetIds))) return true;
        assignment.Fixes.Add(stored);
        return true;
    }

    /// <summary>Maps NPCs to the safety validator's view (race, sex, child, default outfit, template inventory, essential, follower).</summary>
    public static IReadOnlyList<SafetyTarget> SafetyTargets(IEnumerable<NpcRecord> npcs) => npcs.Select(npc =>
        new SafetyTarget(npc.Key.ToString(), npc.DisplayName, BuildEnvironment.FormKeyOf(npc.Race?.Form) ?? FormKey.Null,
            npc.Sex == NpcSex.Female ? TargetSex.Female : TargetSex.Male)
        {
            IsChild = TargetResolver.IsChild(npc),
            HasDefaultOutfit = npc.DefaultOutfits.Count > 0,
            UsesTemplateInventory = npc.Template is { } t && (t.TemplateFlags & 0x100) != 0,
            IsEssential = npc.Flags.HasFlag(NpcFlags.Essential),
            IsFollower = TargetResolver.IsFollower(npc),
            Level = (short)NpcSpidActor.EffectiveLevel(npc),
        }).ToList();

    public static TargetSpecDescriptor Descriptor(TargetSpec who) => new()
    {
        Sex = who.Sex switch { SexChoice.Men => SexFilter.Men, SexChoice.Women => SexFilter.Women, _ => SexFilter.Any },
        ExcludeChildren = who.Exclude.Children,
        ExcludeFollowers = who.Exclude.Followers,
        ExcludeEssential = who.Exclude.Essential,
        ExcludedRaces = who.ExcludedRaces.Select(BuildEnvironment.FormKeyOf).OfType<FormKey>().ToList(),
        ExcludedTargetIds = who.Exclude.Custom.Select(k => k.ToString()).ToList(),
    };

    /// <summary>Armour/race pairs that are known to show nothing (for the reset tool's report).</summary>
    public static IReadOnlyList<WearableDistributor.ResetTool.RaceInvalidArmorEntry> RaceInvalidArmor(BuildCheckReport report) => report.Items
        .Where(i => i.Safety?.Rule == SafetyRules.RaceNotCovered)
        .Select(i => (Armor: FormKey.TryFactory(i.Safety!.Id.AsSpan(i.Safety.Id.IndexOf(':') + 1), out var key) ? key : FormKey.Null,
            Races: i.Safety.AutoFixes.Where(f => f.Kind == AutoFixKind.ExcludeRaces).SelectMany(f => f.Races).ToList()))
        .Where(x => !x.Armor.IsNull && x.Races.Count > 0)
        .GroupBy(x => x.Armor).Select(g => new WearableDistributor.ResetTool.RaceInvalidArmorEntry(g.Key, g.SelectMany(x => x.Races).Distinct().ToList()))
        .ToList();
}
