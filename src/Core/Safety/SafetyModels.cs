using Mutagen.Bethesda.Plugins;

namespace WearableDistributor.Safety;

public enum TargetSex { Male, Female }

/// <summary>
/// Who will wear an outfit, abstracted from the NPC database: one group of identical-for-safety NPCs.
/// The integration layer maps NPCs (after template resolution) to these.
/// </summary>
/// <param name="Id">Stable id for click-through (an NPC key or a group key).</param>
/// <param name="Label">Display label for lists ("Farmer", "Lydia"); never used in sentences.</param>
/// <param name="Race">Effective race.</param>
/// <param name="Sex">Effective sex.</param>
/// <param name="Count">How many NPCs this entry stands for.</param>
public sealed record SafetyTarget(string Id, string Label, FormKey Race, TargetSex Sex, int Count = 1)
{
    /// <summary>Child NPC. A race with the child flag also counts.</summary>
    public bool IsChild { get; init; }
    /// <summary>The NPC has a default outfit (DOFT) after template resolution. SPID can't dress NPCs without one.</summary>
    public bool HasDefaultOutfit { get; init; } = true;
    /// <summary>Template flag "Use Inventory": outfit and inventory come from the template.</summary>
    public bool UsesTemplateInventory { get; init; }
    /// <summary>Base inventory (CNTO) holds armour that overlaps the outfit.</summary>
    public bool CarriesOutfitItemsInInventory { get; init; }
    public bool IsEssential { get; init; }
    public bool IsFollower { get; init; }
    /// <summary>NPC level; null is treated as level 1 (worst case for level-gated lists).</summary>
    public short? Level { get; init; }
}

public enum SafetySeverity { Blocking = 0, ShouldFix = 1, FYI = 2 }

public enum AutoFixKind { LimitToSex, ExcludeRaces, SplitBySex, SplitByRace, DropPiece, PickAnotherOutfit, ExcludeTargets }

/// <summary>Named groups an <see cref="AutoFixKind.ExcludeTargets"/> fix can leave out.</summary>
public enum TargetGroup { Children, Followers, Essential, NoDefaultOutfit, TemplateInventory, InventoryItems }

/// <summary>A machine-readable fix. The assignments compiler applies it; the planner previews it.</summary>
public sealed record AutoFix(AutoFixKind Kind)
{
    /// <summary>For <see cref="AutoFixKind.LimitToSex"/>: the sex to keep.</summary>
    public TargetSex? Sex { get; init; }
    /// <summary>For ExcludeRaces / SplitByRace.</summary>
    public IReadOnlyList<FormKey> Races { get; init; } = [];
    /// <summary>For DropPiece: armour pieces or lists to remove from the outfit.</summary>
    public IReadOnlyList<FormKey> Pieces { get; init; } = [];
    /// <summary>For ExcludeTargets: the target ids concerned.</summary>
    public IReadOnlyList<string> TargetIds { get; init; } = [];
    /// <summary>For ExcludeTargets: the named group to leave out.</summary>
    public TargetGroup? Group { get; init; }
}

/// <summary>One step of the explanation chain (outfit → list → armour → model → file) for click-through.</summary>
public sealed record CauseStep(string Kind, string Label, RecordSource? Source = null, string? Path = null);

/// <summary>A safety problem with a plain-language message and machine-readable fixes.</summary>
/// <param name="Id">Stable id ("rule:subject"); used by the ignore list.</param>
/// <param name="Rule">Rule id from <see cref="SafetyRules"/>.</param>
/// <param name="PlainMessage">Translated novice wording without modding jargon.</param>
/// <param name="TechnicalDetail">Record ids, plugins, paths: for "Details" only.</param>
public sealed record SafetyFinding(
    string Id,
    string Rule,
    SafetySeverity Severity,
    string PlainMessage,
    string TechnicalDetail,
    int AffectedCount,
    IReadOnlyList<SafetyTarget> AffectedTargets,
    IReadOnlyList<CauseStep> Cause,
    IReadOnlyList<AutoFix> AutoFixes);

/// <summary>Validation result. Ignored findings are kept apart so the UI can show how many are hidden.</summary>
public sealed record SafetyReport(IReadOnlyList<SafetyFinding> Findings, IReadOnlyList<SafetyFinding> Ignored)
{
    public int IgnoredCount => Ignored.Count;
    public bool HasBlocking => Findings.Any(finding => finding.Severity == SafetySeverity.Blocking);
    /// <summary>Only Blocking findings disable Save.</summary>
    public bool CanSave => !HasBlocking;
}

/// <summary>Inputs that are not part of the outfit or the targets.</summary>
public sealed record SafetyContext(IRaceLookup Races)
{
    /// <summary>The assignment being checked; scopes the ignore list.</summary>
    public string AssignmentId { get; init; } = "";
    /// <summary>Mesh lookup (loose files and loaded archives). Null skips the missing-mesh rule.</summary>
    public IMeshStatusSource? Meshes { get; init; }
    public SafetyIgnoreList? Ignored { get; init; }
}

/// <summary>Rule ids (the prefix of every finding id).</summary>
public static class SafetyRules
{
    public const string FemaleOnlyModel = "sex.female-only";
    public const string MaleOnlyModel = "sex.male-only";
    public const string NoModel = "model.none";
    public const string RaceNotCovered = "race.not-covered";
    public const string RaceSkin = "race.skin";
    public const string SlotConflict = "slots.conflict";
    public const string EmptyOutfit = "outfit.empty";
    public const string NoBody = "body.uncovered";
    public const string BodyMaySkip = "body.may-skip";
    public const string BodyLevelGated = "body.level-gated";
    public const string ListMaySkip = "list.may-skip";
    public const string NoDefaultOutfit = "target.no-default-outfit";
    public const string TemplateInventory = "target.template-inventory";
    public const string InventoryItems = "target.inventory-items";
    public const string MissingMesh = "mesh.missing";
    public const string BrokenReference = "reference.broken";
    public const string MissingMod = "reference.missing-mod";
    public const string Children = "target.children";
    public const string Followers = "target.followers";
    public const string Essential = "target.essential";
}
