using WearableDistributor.Spid;

namespace WearableDistributor.Assignments;

/// <summary>
/// What SPID sees of one NPC database record (template-resolved). Traits that vary across template outcomes
/// count when more than half of the outcomes carry them.
/// </summary>
public sealed class NpcSpidActor : ISpidActor
{
    private const double Majority = 0.5;

    public NpcSpidActor(NpcRecord record)
    {
        Record = record;
        FormRef = SpidFormRef.FormId(record.Key.LocalId, record.Key.Plugin);
        Keywords = record.Keywords.Concat(record.RaceKeywords).Where(k => k.Share > Majority && k.EditorId.Length > 0)
            .Select(k => k.EditorId).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        Factions = record.Factions.Where(f => f.Share > Majority)
            .Select(f => FormOf(f.Form, f.EditorId) is { } form ? new SpidFactionRank(form, f.Rank) : null).OfType<SpidFactionRank>().ToList();
        Race = FormOf(record.Race);
        Class = FormOf(record.Class);
        CombatStyle = FormOf(record.CombatStyle);
        Outfit = FormOf(record.DefaultOutfit);
        VoiceType = FormOf(record.VoiceType);
        TemplateEditorIds = record.Template?.ChainEditorIds ?? [];
        TemplateForms = record.Template is { TemplateForm.Length: > 0 } t && FormOf(t.TemplateForm, t.TemplateEditorId) is { } tf ? [tf] : [];
    }

    public NpcRecord Record { get; }
    public SpidFormRef FormRef { get; }
    public string EditorId => Record.EditorId;
    public string Name => Record.Name;
    public string Plugin => Record.OriginPlugin.Length > 0 ? Record.OriginPlugin : Record.Key.Plugin;
    public IReadOnlyList<string> Keywords { get; }
    public IReadOnlyList<SpidFactionRank> Factions { get; }
    public SpidFormRef? Race { get; }
    public SpidFormRef? Class { get; }
    public SpidFormRef? CombatStyle { get; }
    public SpidFormRef? Outfit { get; }
    public SpidFormRef? VoiceType { get; }
    public IReadOnlyList<string> TemplateEditorIds { get; }
    public IReadOnlyList<SpidFormRef> TemplateForms { get; }
    public SpidSex Sex => Record.Sex == NpcSex.Female ? SpidSex.Female : SpidSex.Male;
    public int Level => EffectiveLevel(Record);
    public bool IsPCLevelMult => Record.Flags.HasFlag(NpcFlags.PcLevelMult);
    public IReadOnlyDictionary<SpidSkill, int> Skills { get; } = new Dictionary<SpidSkill, int>();
    public bool IsUnique => Record.IsUnique;
    public bool IsSummonable => Record.Flags.HasFlag(NpcFlags.Summonable);
    public bool IsChild => Record.IsChild || Record.IsChildRace;
    public bool IsTeammate => false;
    public bool IsDead => false;
    public bool IsEssential => Record.Flags.HasFlag(NpcFlags.Essential);
    public bool IsProtected => Record.Flags.HasFlag(NpcFlags.Protected);
    public bool IsFollower => TargetResolver.IsFollower(Record);
    public override string ToString() => Record.DisplayName;

    /// <summary>The level SPID compares: the fixed level, or the minimum for NPCs whose level follows the player.</summary>
    public static int EffectiveLevel(NpcRecord npc) =>
        npc.Flags.HasFlag(NpcFlags.PcLevelMult) ? Math.Max(1, (int)npc.CalcMinLevel) : Math.Max(1, (int)npc.Level);

    public static SpidFormRef? FormOf(NpcFormRef? form) => form is null ? null : FormOf(form.Form, form.EditorId);
    public static SpidFormRef? FormOf(string form, string editorId = "")
    {
        if (NpcKey.TryParse(form, out var key)) return SpidFormRef.FormId(key.LocalId, key.Plugin);
        return editorId.Length > 0 ? SpidFormRef.EditorId(editorId) : null;
    }
}

/// <summary>Builds actors and a form resolver over a whole NPC database.</summary>
public sealed class NpcSpidWorld
{
    public NpcSpidWorld(NpcDatabase database, IEnumerable<(FormRefData Form, SpidFormKind Kind)>? extraForms = null)
    {
        Database = database;
        Actors = database.Records.Select(npc => new NpcSpidActor(npc)).ToList();
        ByKey = Actors.ToDictionary(actor => actor.Record.Key);
        var resolver = new DictionaryFormResolver();
        void Add(SpidFormKind kind, string form, string editorId)
        {
            if (NpcSpidActor.FormOf(form, editorId) is not { } reference) return;
            if (reference.Kind == SpidFormRefKind.FormIdPlugin)
                resolver.Add(kind, editorId.Length > 0 ? editorId : null, reference, editorId.Length > 0 ? editorId : null);
            else resolver.Add(kind, editorId);
        }
        foreach (var npc in database.Records)
        {
            Add(SpidFormKind.Npc, npc.Key.ScanFormId, npc.EditorId);
            foreach (var f in npc.Factions) Add(SpidFormKind.Faction, f.Form, f.EditorId);
            foreach (var r in npc.Races) Add(SpidFormKind.Race, r.Form, r.EditorId);
            if (npc.Race is { } race) Add(SpidFormKind.Race, race.Form, race.EditorId);
            foreach (var c in npc.Classes) Add(SpidFormKind.Class, c.Form, c.EditorId);
            foreach (var c in npc.CombatStyles) Add(SpidFormKind.CombatStyle, c.Form, c.EditorId);
            foreach (var v in npc.VoiceTypes) Add(SpidFormKind.VoiceType, v.Form, v.EditorId);
            foreach (var o in npc.DefaultOutfits.Concat(npc.SleepOutfits)) Add(SpidFormKind.Outfit, o.Form, o.EditorId);
            if (npc.Template is { TemplateForm.Length: > 0 } t) Add(SpidFormKind.Npc, t.TemplateForm, t.TemplateEditorId);
        }
        foreach (var (form, kind) in extraForms ?? [])
            if (form.HasFormId) resolver.Add(kind, form.EditorId.Length > 0 ? form.EditorId : null, form.ToSpid(), form.DisplayName);
            else if (form.EditorId.Length > 0) resolver.Add(kind, form.EditorId, form.DisplayName);
        Resolver = resolver;
    }

    public NpcDatabase Database { get; }
    public IReadOnlyList<NpcSpidActor> Actors { get; }
    public IReadOnlyDictionary<NpcKey, NpcSpidActor> ByKey { get; }
    public DictionaryFormResolver Resolver { get; }
}
