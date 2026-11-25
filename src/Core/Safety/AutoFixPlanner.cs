using Mutagen.Bethesda.Plugins;

namespace WearableDistributor.Safety;

public enum SexFilter { Any, Men, Women }

/// <summary>The parts of an assignment's "who" that fixes can change (a view of TargetSpec, PLAN §3.1).</summary>
public sealed record TargetSpecDescriptor
{
    public SexFilter Sex { get; init; } = SexFilter.Any;
    public bool ExcludeChildren { get; init; }
    public bool ExcludeFollowers { get; init; }
    public bool ExcludeEssential { get; init; }
    public IReadOnlyCollection<FormKey> ExcludedRaces { get; init; } = [];
    public IReadOnlyCollection<string> ExcludedTargetIds { get; init; } = [];
}

/// <summary>A concrete change with a preview. Data only: the assignments compiler applies it.</summary>
/// <param name="Fix">What to change (merged across findings, for example all races to leave out).</param>
/// <param name="PlainLabel">Button text, translated and jargon-free ("Leave out these races: Khajiit, Argonian").</param>
/// <param name="FindingIds">Findings this change resolves.</param>
/// <param name="PeopleFixed">People no longer affected by those findings after the change.</param>
/// <param name="PeopleRemaining">People the assignment still reaches after the change.</param>
public sealed record ProposedChange(AutoFix Fix, string PlainLabel, IReadOnlyList<string> FindingIds, int PeopleFixed, int PeopleRemaining);

/// <summary>Turns findings into concrete, previewed changes to the target spec or the outfit.</summary>
public static class AutoFixPlanner
{
    public static IReadOnlyList<ProposedChange> Plan(IEnumerable<SafetyFinding> findings, IReadOnlyList<SafetyTarget> targets,
        TargetSpecDescriptor spec, IRaceLookup? races = null)
    {
        var list = findings.ToList();
        var all = targets.Sum(target => target.Count);
        var proposals = new List<ProposedChange>();

        // Merge equal fixes across findings. ExcludeRaces / SplitByRace merge their race lists.
        var groups = list.SelectMany(finding => finding.AutoFixes.Select(fix => (finding, fix)))
            .GroupBy(item => GroupKey(item.fix));
        foreach (var group in groups)
        {
            var fix = group.First().fix;
            var related = group.Select(item => item.finding).DistinctBy(finding => finding.Id).ToList();
            if (fix.Kind is AutoFixKind.ExcludeRaces or AutoFixKind.SplitByRace)
                fix = fix with { Races = group.SelectMany(item => item.fix.Races).Distinct().Where(race => !spec.ExcludedRaces.Contains(race)).ToList() };
            if (fix.Kind is AutoFixKind.ExcludeTargets)
                fix = fix with { TargetIds = group.SelectMany(item => item.fix.TargetIds).Distinct(StringComparer.Ordinal).ToList() };
            if (AlreadyApplied(fix, spec)) continue;

            var affected = related.SelectMany(finding => finding.AffectedTargets).DistinctBy(target => target.Id).ToList();
            var remaining = targets.Where(target => Keeps(fix, target, races)).ToList();
            var fixedCount = fix.Kind switch
            {
                // Changes to who is targeted fix exactly the affected people they remove.
                AutoFixKind.LimitToSex or AutoFixKind.ExcludeRaces or AutoFixKind.ExcludeTargets =>
                    affected.Where(target => !Keeps(fix, target, races)).Sum(target => target.Count),
                // Splitting, dropping or replacing fixes everyone affected.
                _ => affected.Sum(target => target.Count)
            };
            var peopleRemaining = fix.Kind is AutoFixKind.LimitToSex or AutoFixKind.ExcludeRaces or AutoFixKind.ExcludeTargets ? remaining.Sum(target => target.Count) : all;
            proposals.Add(new ProposedChange(fix, Label(fix, list, races), related.Select(finding => finding.Id).ToList(), fixedCount, peopleRemaining));
        }
        return proposals.Where(proposal => proposal.PeopleFixed > 0 || proposal.Fix.Kind is AutoFixKind.PickAnotherOutfit or AutoFixKind.DropPiece)
            .OrderByDescending(proposal => proposal.PeopleFixed).ThenByDescending(proposal => proposal.PeopleRemaining)
            .ThenBy(proposal => proposal.Fix.Kind).ToList();
    }

    private static string GroupKey(AutoFix fix) => fix.Kind switch
    {
        AutoFixKind.LimitToSex => "sex:" + fix.Sex,
        AutoFixKind.DropPiece => "drop:" + string.Join(",", fix.Pieces.Order()),
        AutoFixKind.ExcludeTargets => "exclude:" + (fix.Group?.ToString() ?? string.Join(",", fix.TargetIds.Order(StringComparer.Ordinal))),
        _ => fix.Kind.ToString()
    };

    private static bool AlreadyApplied(AutoFix fix, TargetSpecDescriptor spec) => fix.Kind switch
    {
        AutoFixKind.LimitToSex => (fix.Sex == TargetSex.Female && spec.Sex == SexFilter.Women) || (fix.Sex == TargetSex.Male && spec.Sex == SexFilter.Men),
        AutoFixKind.ExcludeRaces or AutoFixKind.SplitByRace => fix.Races.Count == 0,
        AutoFixKind.ExcludeTargets => fix.Group switch
        {
            TargetGroup.Children => spec.ExcludeChildren,
            TargetGroup.Followers => spec.ExcludeFollowers,
            TargetGroup.Essential => spec.ExcludeEssential,
            _ => fix.TargetIds.Count > 0 && fix.TargetIds.All(spec.ExcludedTargetIds.Contains)
        },
        _ => false
    };

    /// <summary>Whether a target stays in the assignment after the fix.</summary>
    private static bool Keeps(AutoFix fix, SafetyTarget target, IRaceLookup? races) => fix.Kind switch
    {
        AutoFixKind.LimitToSex => target.Sex == fix.Sex,
        AutoFixKind.ExcludeRaces => !fix.Races.Contains(target.Race),
        AutoFixKind.ExcludeTargets => fix.Group switch
        {
            TargetGroup.Children => !(target.IsChild || races?.Race(target.Race)?.IsChild == true),
            TargetGroup.Followers => !target.IsFollower,
            TargetGroup.Essential => !target.IsEssential,
            TargetGroup.NoDefaultOutfit => target.HasDefaultOutfit,
            TargetGroup.TemplateInventory => !target.UsesTemplateInventory,
            TargetGroup.InventoryItems => !target.CarriesOutfitItemsInInventory,
            _ => !fix.TargetIds.Contains(target.Id)
        },
        _ => true
    };

    private static string Label(AutoFix fix, IReadOnlyList<SafetyFinding> findings, IRaceLookup? races)
    {
        string RaceNames() => string.Join(", ", fix.Races.Select(race => races?.Race(race) is { } node ? node.DisplayName : Loc.T("an unknown race")).Distinct());
        string PieceNames() => string.Join(", ", fix.Pieces.Select(piece => findings.SelectMany(finding => finding.Cause)
            .FirstOrDefault(step => step.Source?.Key == piece)?.Label is { Length: > 0 } label ? label : Loc.T("an unnamed item")).Distinct());
        return fix.Kind switch
        {
            AutoFixKind.LimitToSex => fix.Sex == TargetSex.Female ? Loc.T("Only women") : Loc.T("Only men"),
            AutoFixKind.SplitBySex => Loc.T("Make separate rules for men and women"),
            AutoFixKind.ExcludeRaces => Loc.F($"Leave out these races: {RaceNames()}"),
            AutoFixKind.SplitByRace => Loc.F($"Make a separate rule for these races: {RaceNames()}"),
            AutoFixKind.DropPiece => Loc.F($"Remove {PieceNames()} from the outfit"),
            AutoFixKind.PickAnotherOutfit => Loc.T("Pick another outfit"),
            AutoFixKind.ExcludeTargets => fix.Group switch
            {
                TargetGroup.Children => Loc.T("Leave out children"),
                TargetGroup.Followers => Loc.T("Leave out companions"),
                TargetGroup.Essential => Loc.T("Leave out important story characters"),
                TargetGroup.NoDefaultOutfit => Loc.T("Leave out people without an everyday outfit"),
                TargetGroup.TemplateInventory => Loc.T("Leave out people who copy another character's clothes"),
                TargetGroup.InventoryItems => Loc.T("Leave out people who carry their own clothes"),
                _ => Loc.F($"Leave out these {fix.TargetIds.Count} people")
            },
            _ => fix.Kind.ToString()
        };
    }
}
