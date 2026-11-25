namespace WearableDistributor.Spid;

/// <summary>Faction membership with rank (rank is kept for display; SPID's faction filter ignores it).</summary>
public sealed record SpidFactionRank(SpidFormRef Faction, int Rank = 0);

/// <summary>
/// What SPID can see about one actor (01 §1.5–1.8). Form references may be EditorIDs or <c>0xID~Plugin</c>;
/// the <see cref="IFormResolver"/> maps both to one identity. Optional members have defaults so simple callers
/// only fill what they know.
/// </summary>
public interface ISpidActor
{
    SpidFormRef FormRef { get; }
    string EditorId { get; }
    string Name { get; }
    /// <summary>Plugin that defines the NPC (for plugin-name form filters).</summary>
    string Plugin { get; }
    /// <summary>NPC keywords and race keywords, by EditorID.</summary>
    IReadOnlyList<string> Keywords { get; }
    IReadOnlyList<SpidFactionRank> Factions { get; }
    SpidFormRef? Race { get; }
    SpidFormRef? Class { get; }
    SpidFormRef? CombatStyle { get; }
    /// <summary>The plugin-defined default outfit (DOFT). Null = no default outfit, so SPID can never give one (01 §2.3).</summary>
    SpidFormRef? Outfit { get; }
    /// <summary>EditorIDs of the original NPC, nearest leveled list and picked template (01 §2.3).</summary>
    IReadOnlyList<string> TemplateEditorIds { get; }
    SpidSex Sex { get; }
    int Level { get; }
    /// <summary>PC-level-mult actor (trait <c>L</c>).</summary>
    bool IsPCLevelMult { get; }
    IReadOnlyDictionary<SpidSkill, int> Skills { get; }
    bool IsUnique { get; }
    bool IsSummonable { get; }
    bool IsChild { get; }
    bool IsTeammate { get; }
    bool IsDead { get; }

    // Optional extras with defaults.
    bool IsEssential => false;
    bool IsProtected => false;
    bool IsFollower => IsTeammate;
    IReadOnlyList<SpidFormRef> TemplateForms => [];
    IReadOnlyList<SpidFormRef> ActorRefs => [];
    SpidFormRef? VoiceType => null;
    IReadOnlyList<SpidFormRef> Spells => [];
    IReadOnlyList<SpidFormRef> Perks => [];
    SpidFormRef? Skin => null;
    SpidFormRef? EditorLocation => null;
    IReadOnlyDictionary<SpidSkill, double> SkillWeights => new Dictionary<SpidSkill, double>();
}

/// <summary>A plain, settable <see cref="ISpidActor"/> for tests, the CLI and the UI.</summary>
public sealed class SpidActor : ISpidActor
{
    public SpidFormRef FormRef { get; init; } = SpidFormRef.EditorId("");
    public string EditorId { get; init; } = "";
    public string Name { get; init; } = "";
    public string Plugin { get; init; } = "";
    public IReadOnlyList<string> Keywords { get; init; } = [];
    public IReadOnlyList<SpidFactionRank> Factions { get; init; } = [];
    public SpidFormRef? Race { get; init; }
    public SpidFormRef? Class { get; init; }
    public SpidFormRef? CombatStyle { get; init; }
    public SpidFormRef? Outfit { get; init; }
    public IReadOnlyList<string> TemplateEditorIds { get; init; } = [];
    public SpidSex Sex { get; init; } = SpidSex.Male;
    public int Level { get; init; } = 1;
    public bool IsPCLevelMult { get; init; }
    public IReadOnlyDictionary<SpidSkill, int> Skills { get; init; } = new Dictionary<SpidSkill, int>();
    public bool IsUnique { get; init; }
    public bool IsSummonable { get; init; }
    public bool IsChild { get; init; }
    public bool IsTeammate { get; init; }
    public bool IsDead { get; init; }
    public bool IsEssential { get; init; }
    public bool IsProtected { get; init; }
    private readonly bool? isFollower;
    /// <summary>Defaults to <see cref="IsTeammate"/> when not set.</summary>
    public bool IsFollower { get => isFollower ?? IsTeammate; init => isFollower = value; }
    public IReadOnlyList<SpidFormRef> TemplateForms { get; init; } = [];
    public IReadOnlyList<SpidFormRef> ActorRefs { get; init; } = [];
    public SpidFormRef? VoiceType { get; init; }
    public IReadOnlyList<SpidFormRef> Spells { get; init; } = [];
    public IReadOnlyList<SpidFormRef> Perks { get; init; } = [];
    public SpidFormRef? Skin { get; init; }
    public SpidFormRef? EditorLocation { get; init; }
    public IReadOnlyDictionary<SpidSkill, double> SkillWeights { get; init; } = new Dictionary<SpidSkill, double>();
    public override string ToString() => Name.Length > 0 ? Name : EditorId.Length > 0 ? EditorId : FormRef.Text;
}

/// <summary>The record type behind a form reference.</summary>
public enum SpidFormKind
{
    Unknown, Npc, ActorRef, Faction, Race, Class, CombatStyle, Outfit, VoiceType, Spell, Perk, Armor, Location, FormList,
    Keyword, Item, LeveledItem, Package, Plugin,
}

/// <summary>What a reference points to. <see cref="Identity"/> is the canonical reference both sides are compared by.</summary>
public sealed record SpidResolvedForm(SpidFormKind Kind, SpidFormRef Identity, string? EditorId = null, string? DisplayName = null, ValueList<SpidFormRef>? Members = null);

/// <summary>Maps EditorIDs and form references to record kinds (Mutagen-backed in the app, a dictionary in tests).</summary>
public interface IFormResolver
{
    /// <summary>Null when the form does not exist in the load order.</summary>
    SpidResolvedForm? Resolve(SpidFormRef reference);
}

/// <summary>An in-memory <see cref="IFormResolver"/>. Lookups are case-insensitive.</summary>
public sealed class DictionaryFormResolver : IFormResolver
{
    private readonly Dictionary<string, SpidResolvedForm> forms = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Registers a form under its FormID and/or EditorID. Returns the resolver for chaining.</summary>
    public DictionaryFormResolver Add(SpidFormKind kind, string? editorId = null, SpidFormRef? formId = null, string? displayName = null, IEnumerable<SpidFormRef>? members = null)
    {
        var identity = formId ?? SpidFormRef.EditorId(editorId ?? throw new ArgumentException("Give an EditorID or a FormID."));
        var resolved = new SpidResolvedForm(kind, identity, editorId, displayName ?? editorId, members?.ToValueList());
        forms[identity.IdentityKey] = resolved;
        if (editorId is not null) forms[SpidFormRef.EditorId(editorId).IdentityKey] = resolved;
        return this;
    }

    public DictionaryFormResolver Add(SpidFormKind kind, string editorId, string displayName) => Add(kind, editorId, null, displayName);

    public SpidResolvedForm? Resolve(SpidFormRef reference)
    {
        if (reference.Kind == SpidFormRefKind.PluginName) return new SpidResolvedForm(SpidFormKind.Plugin, reference, DisplayName: reference.Plugin);
        return forms.GetValueOrDefault(reference.IdentityKey);
    }

    public IEnumerable<SpidResolvedForm> All => forms.Values.Distinct();
}
