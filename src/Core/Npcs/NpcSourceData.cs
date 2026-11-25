using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Skyrim;

namespace WearableDistributor;

/// <summary>
/// Raw, unresolved NPC-related records collected by <see cref="WearableScanService"/> (winning overrides only).
/// <see cref="NpcDatabase.Build"/> resolves templates and leveled lists from this snapshot.
/// Every form is written in the scanner's format <c>0x0136B8~Skyrim.esm</c>.
/// </summary>
public sealed class NpcSourceData
{
    public List<string> LoadOrder { get; set; } = [];
    public Dictionary<string, RawNpc> Npcs { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, RawLeveledNpc> LeveledNpcs { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, RawRace> Races { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>EditorIDs of factions, classes, keywords, combat styles, voice types, outfits and packages.</summary>
    public Dictionary<string, RawForm> Forms { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Factions that carry vendor data (FACT vendor flag).</summary>
    public HashSet<string> VendorFactions { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>NPC base → number of placed references (ACHR) of it.</summary>
    public Dictionary<string, int> PlacedCounts { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Forms referenced by any quest (aliases, conditions, scripts properties).</summary>
    public HashSet<string> QuestReferenced { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public string EditorId(string form) => string.IsNullOrEmpty(form) ? "" :
        Forms.TryGetValue(form, out var known) ? known.EditorId :
        Races.TryGetValue(form, out var race) ? race.EditorId :
        LeveledNpcs.TryGetValue(form, out var list) ? list.EditorId :
        Npcs.TryGetValue(form, out var npc) ? npc.EditorId : "";

    internal static string Form(FormKey key) => key.IsNull ? "" : $"0x{key.ID:X6}~{key.ModKey.FileName}";
}

public sealed record RawForm(string EditorId, string Kind);

public sealed record RawRank(string Faction, int Rank);

public sealed record RawLeveledEntry(string Form, short Level, short Count);

public sealed class RawNpc
{
    public string Form { get; set; } = "";
    public uint LocalId { get; set; }
    public string OriginPlugin { get; set; } = "";
    public string WinningPlugin { get; set; } = "";
    public string EditorId { get; set; } = "";
    public string Name { get; set; } = "";
    public bool Female { get; set; }
    public string Race { get; set; } = "";
    public string Class { get; set; } = "";
    public string CombatStyle { get; set; } = "";
    public string Voice { get; set; } = "";
    public string Template { get; set; } = "";
    public int TemplateFlags { get; set; }
    public uint ConfigFlags { get; set; }
    public short Level { get; set; }
    public float? PcLevelMult { get; set; }
    public short CalcMinLevel { get; set; }
    public short CalcMaxLevel { get; set; }
    public List<RawRank> Factions { get; set; } = [];
    public string CrimeFaction { get; set; } = "";
    public List<string> Keywords { get; set; } = [];
    public List<string> Packages { get; set; } = [];
    public string DefaultOutfit { get; set; } = "";
    public string SleepOutfit { get; set; } = "";

    public static RawNpc From(INpcGetter npc, string winningPlugin)
    {
        var level = npc.Configuration.Level;
        return new RawNpc
        {
            Form = NpcSourceData.Form(npc.FormKey), LocalId = npc.FormKey.ID, OriginPlugin = npc.FormKey.ModKey.FileName, WinningPlugin = winningPlugin,
            EditorId = npc.EditorID ?? "", Name = npc.Name?.String ?? "",
            Female = npc.Configuration.Flags.HasFlag(NpcConfiguration.Flag.Female),
            Race = NpcSourceData.Form(npc.Race.FormKey), Class = NpcSourceData.Form(npc.Class.FormKey),
            CombatStyle = NpcSourceData.Form(npc.CombatStyle.FormKeyNullable ?? FormKey.Null), Voice = NpcSourceData.Form(npc.Voice.FormKeyNullable ?? FormKey.Null),
            Template = NpcSourceData.Form(npc.Template.FormKeyNullable ?? FormKey.Null), TemplateFlags = (int)npc.Configuration.TemplateFlags,
            ConfigFlags = (uint)npc.Configuration.Flags,
            Level = level is INpcLevelGetter fixedLevel ? fixedLevel.Level : (short)0,
            PcLevelMult = level is IPcLevelMultGetter mult ? mult.LevelMult : null,
            CalcMinLevel = npc.Configuration.CalcMinLevel, CalcMaxLevel = npc.Configuration.CalcMaxLevel,
            Factions = (npc.Factions ?? []).Where(rank => !rank.Faction.IsNull).Select(rank => new RawRank(NpcSourceData.Form(rank.Faction.FormKey), rank.Rank)).ToList(),
            CrimeFaction = NpcSourceData.Form(npc.CrimeFaction.FormKeyNullable ?? FormKey.Null),
            Keywords = (npc.Keywords ?? []).Where(link => !link.IsNull).Select(link => NpcSourceData.Form(link.FormKey)).ToList(),
            Packages = (npc.Packages ?? []).Where(link => !link.IsNull).Select(link => NpcSourceData.Form(link.FormKey)).ToList(),
            DefaultOutfit = NpcSourceData.Form(npc.DefaultOutfit.FormKeyNullable ?? FormKey.Null),
            SleepOutfit = NpcSourceData.Form(npc.SleepingOutfit.FormKeyNullable ?? FormKey.Null)
        };
    }
}

public sealed class RawLeveledNpc
{
    public string Form { get; set; } = "";
    public string EditorId { get; set; } = "";
    public int Flags { get; set; }
    public List<RawLeveledEntry> Entries { get; set; } = [];

    public static RawLeveledNpc From(ILeveledNpcGetter list) => new()
    {
        Form = NpcSourceData.Form(list.FormKey), EditorId = list.EditorID ?? "", Flags = (int)list.Flags,
        Entries = (list.Entries ?? []).Where(entry => entry.Data is not null && !entry.Data.Reference.IsNull)
            .Select(entry => new RawLeveledEntry(NpcSourceData.Form(entry.Data!.Reference.FormKey), entry.Data.Level, entry.Data.Count)).ToList()
    };
}

public sealed class RawRace
{
    public string Form { get; set; } = "";
    public string EditorId { get; set; } = "";
    public bool Child { get; set; }
    public bool Playable { get; set; }
    public List<string> Keywords { get; set; } = [];

    public static RawRace From(IRaceGetter race) => new()
    {
        Form = NpcSourceData.Form(race.FormKey), EditorId = race.EditorID ?? "",
        Child = race.Flags.HasFlag(Race.Flag.Child), Playable = race.Flags.HasFlag(Race.Flag.Playable),
        Keywords = (race.Keywords ?? []).Where(link => !link.IsNull).Select(link => NpcSourceData.Form(link.FormKey)).ToList()
    };
}

/// <summary>Per-plugin staging so a parser failure never leaves half an override in <see cref="NpcSourceData"/>.</summary>
internal sealed class NpcSourceStage
{
    public Dictionary<string, RawNpc?> Npcs { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, RawLeveledNpc?> Leveled { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, RawRace?> Races { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, RawForm?> Forms { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, bool> Vendors { get; } = new(StringComparer.OrdinalIgnoreCase);

    public void Remember(ISkyrimMajorRecordGetter record, string kind) =>
        Forms[NpcSourceData.Form(record.FormKey)] = record.IsDeleted ? null : new RawForm(record.EditorID ?? "", kind);

    public void CommitTo(NpcSourceData target)
    {
        Commit(target.Npcs, Npcs); Commit(target.LeveledNpcs, Leveled); Commit(target.Races, Races); Commit(target.Forms, Forms);
        foreach (var (form, vendor) in Vendors) { if (vendor) target.VendorFactions.Add(form); else target.VendorFactions.Remove(form); }
    }

    private static void Commit<T>(Dictionary<string, T> destination, Dictionary<string, T?> staged) where T : class
    { foreach (var pair in staged) if (pair.Value is null) destination.Remove(pair.Key); else destination[pair.Key] = pair.Value; }
}
