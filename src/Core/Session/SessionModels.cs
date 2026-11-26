using WearableDistributor.Safety;

namespace WearableDistributor.Session;

/// <summary>What <see cref="GameSession.OpenAsync"/> is doing right now.</summary>
public enum SessionStage { Preparing, Reading, Sorting, Rules, Outfits, Done }

/// <summary>
/// Progress of opening a setup. During <see cref="SessionStage.Reading"/>, <see cref="Done"/> of <see cref="Total"/>
/// counts the mods (plugins) read so far ("Reading your mods… 312 of 948").
/// </summary>
public sealed record SessionProgress(SessionStage Stage, int Done, int Total, string Current = "");

/// <summary>A mod that could not be read and was left out ("We couldn't read 2 mods").</summary>
/// <param name="Mod">The mod (MO2 folder, Vortex mod) or the plugin name when unknown.</param>
/// <param name="Plugin">The plugin file.</param>
/// <param name="Reason">Technical reason, for "Technical details" only.</param>
public sealed record SkippedMod(string Mod, string Plugin, string Reason);

/// <summary>Outcome of opening a setup.</summary>
public sealed record SessionOpenResult(int ModsRead, int People, int Outfits, IReadOnlyList<SkippedMod> Skipped, bool FromCache);

/// <summary>One node of the People tree: a group, a leaf, or a virtual "Uncategorized (from <i>Mod</i>)" folder.</summary>
public sealed record CategoryCount(string Id, string Name, int Count, IReadOnlyList<CategoryCount> Children)
{
    /// <summary>True for "Uncategorized (from <i>Mod</i>)" nodes, whose rows show a suggestion to confirm.</summary>
    public bool IsUncategorizedFromMod => Id.StartsWith(TaxonomyTree.UncategorizedFromPrefix, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// One outfit line (a "rule" in the UI) that reaches an NPC: what it gives, its own chance, how often it really
/// applies, and which mod's distribution file it comes from.
/// </summary>
/// <param name="OutfitName">Plain name of the outfit the rule gives.</param>
/// <param name="OutfitId">Catalog id (<see cref="OutfitEntry.Id"/>) when the outfit is in the catalog.</param>
/// <param name="Chance">The rule's own chance (0..1).</param>
/// <param name="WinProbability">How often this rule is the one that dresses the NPC (0..1).</param>
/// <param name="ProvidingMod">The mod that ships the distribution file.</param>
/// <param name="CanWear">False when the NPC's race has no model for the outfit (SPID then skips the rule).</param>
/// <param name="FileName">Distribution file name (Technical details only).</param>
public sealed record DressRule(string OutfitName, string? OutfitId, double Chance, double WinProbability, string ProvidingMod, bool CanWear,
    string FileName, int LineNumber, string RawLine)
{
    /// <summary>The rule really dresses the NPC some of the time.</summary>
    public bool Applies => WinProbability > 0;
}

/// <summary>A possible result: an outfit, or keeping the everyday clothes.</summary>
public sealed record DressOutcome(string Name, double Probability, bool KeepsOwn, string? OutfitId);

/// <summary>What an NPC wears now and what the distribution files in the load order would change (01 §2–3).</summary>
/// <param name="EverydayOutfit">Plain name of the default outfit, or null when the NPC has none.</param>
/// <param name="EverydayOutfitEditorId">Technical details only.</param>
/// <param name="Rules">Every outfit rule whose filters fit, in the order SPID checks them.</param>
/// <param name="Explanations">Plain sentences, no jargon.</param>
/// <param name="TechnicalExplanations">The simulator's own explanations (with file and line), for "Technical details".</param>
public sealed record CurrentDress(string? EverydayOutfit, string? EverydayOutfitEditorId, IReadOnlyList<DressRule> Rules, DressOutcome MostLikely,
    IReadOnlyList<DressOutcome> Outcomes, IReadOnlyList<string> Explanations, IReadOnlyList<string> TechnicalExplanations)
{
    public bool HasEverydayOutfit => EverydayOutfit is not null;
    /// <summary>"Already dressed by a rule": at least one rule really applies some of the time.</summary>
    public bool IsDressedByRule => Rules.Any(rule => rule.Applies);
    public static CurrentDress None { get; } = new(null, null, [], new DressOutcome("", 1, true, null), [], [], []);
}

/// <summary>One person in the People list: the database record plus their current dress.</summary>
public sealed class SessionNpc(NpcRecord record, CurrentDress dress)
{
    public NpcRecord Record { get; } = record;
    public CurrentDress Dress { get; internal set; } = dress;
    public NpcKey Key => Record.Key;
    public string Name => Record.DisplayName;
    public override string ToString() => Name;
}

public enum OutfitKind { Outfit, ArmorSet }

/// <summary>
/// Who an outfit fits. The fixed rule (PLAN §7): a piece with only a men's model is still worn by women
/// (they use the men's version), so it counts as both; a piece with only a women's model makes the outfit women only.
/// </summary>
public enum SexSupport { Both, WomenOnly }

/// <summary>"Who gets it": the people a rule gives this outfit to, grouped by their category and the rule's mod.</summary>
/// <param name="CategoryId">Their category leaf.</param>
/// <param name="People">How many people can get it from these rules.</param>
/// <param name="AverageChance">Average chance they get it (0..1).</param>
public sealed record OutfitGiver(string CategoryId, string GroupName, int People, double AverageChance, string ProvidingMod);

/// <summary>One outfit (or loose armour set) from a non-official mod, with who gets it and its safety findings.</summary>
public sealed class OutfitEntry
{
    /// <summary>Form id for outfits (<c>0x000801~Mod.esp</c>), <c>set:&lt;plugin&gt;</c> for loose armour sets.</summary>
    public required string Id { get; init; }
    public required OutfitKind Kind { get; init; }
    public required string Name { get; init; }
    public string EditorId { get; init; } = "";
    public required string Plugin { get; init; }
    /// <summary>The mod that provides the plugin.</summary>
    public required string Mod { get; init; }
    public SexSupport Sex { get; init; }
    public IReadOnlyList<string> PieceNames { get; init; } = [];
    public OutfitChain? Chain { get; init; }
    public IReadOnlyList<OutfitGiver> GivenBy { get; internal set; } = [];
    /// <summary>NPCs a rule gives this outfit to (some of the time).</summary>
    public IReadOnlyList<NpcKey> Wearers { get; internal set; } = [];
    /// <summary>Checked against everyone in the game who has an everyday outfit (adults, grouped by race and sex).</summary>
    public SafetyReport Safety { get; internal set; } = new([], []);
    public bool IsGivenOut => Wearers.Count > 0;
    public bool HasWarnings => Safety.Findings.Any(finding => finding.Severity != SafetySeverity.FYI);
    public override string ToString() => Name;
}

/// <summary>Who to show after "Give these people an outfit… ▸" or "Give this outfit to people… ▸".</summary>
public sealed record AssignTargets(IReadOnlyList<NpcKey> People, IReadOnlyList<string> CategoryIds, IReadOnlyList<string> OutfitIds);

/// <summary>
/// The People view with a build's (possibly unsaved) rules in place: what each person would most likely wear.
/// <see cref="FileName"/> is the build's <c>_DISTR.ini</c> name; rules from it carry the build's name as their mod.
/// </summary>
public sealed record BuildSimulation(WearableDistributor.Builds.Build Build, string FileName, WearableDistributor.Spid.SpidSimulation Simulation,
    IReadOnlyDictionary<NpcKey, CurrentDress> Dress)
{
    public CurrentDress DressOf(NpcKey key) => Dress.GetValueOrDefault(key) ?? CurrentDress.None;

    /// <summary>True when one of the build's rules dresses this person some of the time.</summary>
    public bool IsDressedByBuild(NpcKey key) => DressOf(key).Rules.Any(r => r.Applies && r.FileName == FileName);
}
