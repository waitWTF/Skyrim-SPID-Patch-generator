using System.Globalization;
using System.Text.Json.Serialization;
using WearableDistributor.Safety;
using WearableDistributor.Spid;

namespace WearableDistributor.Assignments;

// Settings schema 8 entities (PLAN §3.1). Plain mutable classes so System.Text.Json round-trips them
// inside settings.json and .sspgbuild.json files.

public enum SexChoice { Any, Men, Women }

/// <summary>Level bands: Weak 1–15, Medium 16–35, Strong 36+, or a custom range.</summary>
public enum LevelBand { Any, Weak, Medium, Strong, Custom }

/// <summary>How a "pick one" result behaves over time (PLAN §4.2/4.3).</summary>
public enum Stability
{
    /// <summary>Same result per character: chance with <c>!</c> (SPID 7.3+). Default.</summary>
    StablePerCharacter,
    /// <summary>Plain chance: re-rolled each game launch.</summary>
    ReRollEachLaunch,
    /// <summary><c>FinalOutfit</c>: locked into the save once given (SPID 7.2+).</summary>
    LockIntoSave,
    /// <summary>Random pick list in the build's plugin (the existing wardrobe pools). Engine re-roll behaviour unverified.</summary>
    MayChangeOverTime,
}

/// <summary>A record in some plugin: plugin file + local FormID (load-order byte stripped), with display caches.</summary>
public sealed class FormRefData
{
    public string Plugin { get; set; } = "";
    public uint LocalId { get; set; }
    /// <summary>Used when the local id is unknown (legacy outfits generated into WearableDistributor.esp).</summary>
    public string EditorId { get; set; } = "";
    /// <summary>Display name cache ("Farm Clothes").</summary>
    public string Name { get; set; } = "";

    public FormRefData() { }
    public FormRefData(string plugin, uint localId, string editorId = "", string name = "")
    { Plugin = plugin; LocalId = localId & 0xFFFFFF; EditorId = editorId; Name = name; }

    [JsonIgnore] public bool HasFormId => LocalId != 0 && Plugin.Length > 0;
    [JsonIgnore] public string DisplayName => Name.Length > 0 ? Name : EditorId.Length > 0 ? EditorId : Key;
    /// <summary>Stable comparison key: <c>Plugin.esp|000801</c> or <c>edid:Name</c>.</summary>
    [JsonIgnore] public string Key => HasFormId ? Plugin.ToLowerInvariant() + "|" + LocalId.ToString("X6", CultureInfo.InvariantCulture) : "edid:" + EditorId.ToLowerInvariant();

    /// <summary>The canonical SPID reference (<c>0x801~Plugin.esp</c>, or the EditorID when no FormID is known).</summary>
    public SpidFormRef ToSpid() => HasFormId ? SpidFormRef.FormId(LocalId, Plugin) : SpidFormRef.EditorId(EditorId);
    public Mutagen.Bethesda.Plugins.FormKey ToFormKey() => new(Mutagen.Bethesda.Plugins.ModKey.FromFileName(Plugin), LocalId);
    public FormRefData Clone() => new(Plugin, LocalId, EditorId, Name);
    public override string ToString() => DisplayName;

    /// <summary>Parses <c>0x0136B8~Skyrim.esm</c> / <c>Skyrim.esm|0136B8</c>.</summary>
    public static FormRefData? Parse(string? text, string editorId = "", string name = "") =>
        NpcKey.TryParse(text, out var key) ? new FormRefData(key.Plugin, key.LocalId, editorId, name) : null;
}

/// <summary>A tri-state category selection: included (ticked) or explicitly excluded (crossed). Absent = not selected.</summary>
public sealed class CategoryPick
{
    /// <summary>Leaf id (<c>bandits.archers</c>), group id (<c>bandits</c>) or <c>uncategorized.from:Mod</c>.</summary>
    public string Id { get; set; } = "";
    public bool Excluded { get; set; }
    public CategoryPick() { }
    public CategoryPick(string id, bool excluded = false) { Id = id; Excluded = excluded; }
}

/// <summary>A legacy audience filter (faction / keyword / class / race / NPC) migrated from schema ≤ 7.</summary>
public sealed class FilterFormRef
{
    /// <summary>Faction, Keyword, Class, Race, Npc, Outfit, VoiceType or CombatStyle.</summary>
    public string Kind { get; set; } = "Keyword";
    public string Form { get; set; } = "";
    public string EditorId { get; set; } = "";
}

public sealed class ExclusionSpec
{
    public bool Children { get; set; } = true;
    public bool Followers { get; set; } = true;
    public bool Essential { get; set; } = true;
    /// <summary>Leave out unique (named) characters.</summary>
    public bool UniqueNamed { get; set; }
    public List<NpcKey> Custom { get; set; } = [];
}

/// <summary>Who an assignment targets (PLAN §3.1).</summary>
public sealed class TargetSpec
{
    public List<CategoryPick> Categories { get; set; } = [];
    public List<NpcKey> UniqueNpcs { get; set; } = [];
    public SexChoice Sex { get; set; } = SexChoice.Any;
    public LevelBand Level { get; set; } = LevelBand.Any;
    public int? MinLevel { get; set; }
    public int? MaxLevel { get; set; }
    public ExclusionSpec Exclude { get; set; } = new();
    /// <summary>Races left out (race form <c>0x…~Plugin</c>), usually added by a safety fix.</summary>
    public List<string> ExcludedRaces { get; set; } = [];
    /// <summary>Migrated audiences: alternatives (OR) of required filters (AND). Empty for new assignments.</summary>
    public List<List<FilterFormRef>> LegacyAudiences { get; set; } = [];

    public (int Min, int? Max)? LevelRange() => Level switch
    {
        LevelBand.Weak => (1, 15),
        LevelBand.Medium => (16, 35),
        LevelBand.Strong => (36, null),
        LevelBand.Custom => (Math.Max(1, MinLevel ?? 1), MaxLevel),
        _ => null
    };
}

public sealed class PickOneEntry
{
    public FormRefData Outfit { get; set; } = new();
    /// <summary>0–100. Shares + keep = 100.</summary>
    public decimal Share { get; set; }
    public bool Locked { get; set; }
}

/// <summary>"Sometimes": exactly one of N outfits, or keep the normal clothes.</summary>
public sealed class SometimesSpec
{
    public string Mode { get; set; } = "PickOne";
    public List<PickOneEntry> Entries { get; set; } = [];
    public decimal KeepOriginalShare { get; set; }
    public Stability Stability { get; set; } = Stability.StablePerCharacter;
}

/// <summary>An item with its own independent chance (an <c>Item</c> line).</summary>
public sealed class ExtraItem
{
    public FormRefData Item { get; set; } = new();
    public decimal Chance { get; set; } = 100;
    public int Count { get; set; } = 1;
}

/// <summary>An auto-fix the user accepted, stored on the assignment and applied by the compiler.</summary>
public sealed class StoredFix
{
    public AutoFixKind Kind { get; set; }
    public TargetSex? Sex { get; set; }
    /// <summary>Race forms (<c>0x…~Plugin</c>) for ExcludeRaces / SplitByRace.</summary>
    public List<string> Races { get; set; } = [];
    public List<string> TargetIds { get; set; } = [];
    public TargetGroup? Group { get; set; }
    /// <summary>For split fixes: the outfit (<see cref="FormRefData.Key"/>) the restriction applies to.</summary>
    public string OutfitKey { get; set; } = "";
}

/// <summary>One schema ≤ 7 outfit setup, kept verbatim for the existing compiler (parts, variants, wardrobes).</summary>
public sealed class LegacyMember
{
    /// <summary>The settings key: <c>Plugin.esp</c> or <c>Plugin.esp|outfit|Name</c>.</summary>
    public string SettingsKey { get; set; } = "";
    public string SourcePlugin { get; set; } = "";
    public string OutfitName { get; set; } = "";
    public SavedDistributionOptions Options { get; set; } = new();
}

public sealed class LegacyPayload
{
    public List<LegacyMember> Members { get; set; } = [];
}

/// <summary>One "who gets what" rule.</summary>
public sealed class Assignment
{
    public string Id { get; set; } = NewId();
    public string Name { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public int Order { get; set; }
    public TargetSpec Who { get; set; } = new();
    public FormRefData? Always { get; set; }
    public SometimesSpec? Sometimes { get; set; }
    public List<ExtraItem> Extras { get; set; } = [];
    public FormRefData? Sleep { get; set; }
    public List<string> IgnoredWarnings { get; set; } = [];
    public List<StoredFix> Fixes { get; set; } = [];
    /// <summary>Set for assignments migrated from schema ≤ 7; the legacy compiler uses it.</summary>
    public LegacyPayload? Legacy { get; set; }

    public static string NewId() => Guid.NewGuid().ToString("N")[..12];

    /// <summary>Every outfit this assignment can give, in line order (sometimes entries, then always).</summary>
    public IEnumerable<FormRefData> Outfits() =>
        (Sometimes?.Entries.Where(e => e.Share > 0).Select(e => e.Outfit) ?? []).Concat(Always is null ? [] : [Always]);
}

/// <summary>Which SPID build the output targets (01 §5).</summary>
public sealed class SpidTarget
{
    public string Version { get; set; } = "7.3";
    /// <summary>Null = the version's own order (6.x: Z→A, 7.2+: A→Z).</summary>
    public SpidCrossFileOrder? CrossFileOrder { get; set; }

    [JsonIgnore] public SpidVersion ParsedVersion => SpidOptions.TryParseVersion(Version, out var version) ? version : SpidVersion.V7_3;
    public SpidOptions ToOptions()
    {
        var options = SpidOptions.For(ParsedVersion);
        return CrossFileOrder is { } order ? options with { CrossFileOrder = order } : options;
    }
}
