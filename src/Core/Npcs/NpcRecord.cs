using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WearableDistributor;

/// <summary>
/// Stable NPC identity: plugin file name + local form id (load-order byte stripped), e.g. <c>Skyrim.esm|0136B8</c>.
/// Survives load-order changes. Plugin comparison ignores case.
/// </summary>
[JsonConverter(typeof(NpcKeyJsonConverter))]
public readonly struct NpcKey : IEquatable<NpcKey>, IComparable<NpcKey>
{
    public NpcKey(string plugin, uint localId) { Plugin = plugin ?? ""; LocalId = localId & 0xFFFFFF; }
    public string Plugin { get; }
    public uint LocalId { get; }
    public bool IsEmpty => string.IsNullOrEmpty(Plugin);
    /// <summary>The scanner's form format: <c>0x0136B8~Skyrim.esm</c>.</summary>
    public string ScanFormId => $"0x{LocalId:X6}~{Plugin}";
    public override string ToString() => $"{Plugin}|{LocalId:X6}";

    /// <summary>Accepts <c>Plugin.esp|000801</c>, <c>0x000801~Plugin.esp</c> and <c>000801~Plugin.esp</c>.</summary>
    public static bool TryParse(string? text, out NpcKey key)
    {
        key = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        string plugin, id;
        if (text.Contains('|')) { var parts = text.Split('|', 2); plugin = parts[0]; id = parts[1]; }
        else if (text.Contains('~')) { var parts = text.Split('~', 2); id = parts[0]; plugin = parts[1]; }
        else return false;
        id = id.Trim(); if (id.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) id = id[2..];
        if (!uint.TryParse(id, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var local) || string.IsNullOrWhiteSpace(plugin)) return false;
        key = new NpcKey(plugin.Trim(), local);
        return true;
    }
    public static NpcKey Parse(string text) => TryParse(text, out var key) ? key : throw new FormatException("Not an NPC key: " + text);

    public bool Equals(NpcKey other) => LocalId == other.LocalId && string.Equals(Plugin, other.Plugin, StringComparison.OrdinalIgnoreCase);
    public override bool Equals(object? obj) => obj is NpcKey other && Equals(other);
    public override int GetHashCode() => HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(Plugin), LocalId);
    public int CompareTo(NpcKey other) { var c = StringComparer.OrdinalIgnoreCase.Compare(Plugin, other.Plugin); return c != 0 ? c : LocalId.CompareTo(other.LocalId); }
    public static bool operator ==(NpcKey left, NpcKey right) => left.Equals(right);
    public static bool operator !=(NpcKey left, NpcKey right) => !left.Equals(right);
}

public sealed class NpcKeyJsonConverter : JsonConverter<NpcKey>
{
    public override NpcKey Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => NpcKey.Parse(reader.GetString() ?? "");
    public override void Write(Utf8JsonWriter writer, NpcKey value, JsonSerializerOptions options) => writer.WriteStringValue(value.ToString());
    public override NpcKey ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => NpcKey.Parse(reader.GetString() ?? "");
    public override void WriteAsPropertyName(Utf8JsonWriter writer, NpcKey value, JsonSerializerOptions options) => writer.WritePropertyName(value.ToString());
}

public enum NpcSex { Male, Female, Varies }

[Flags]
public enum NpcFlags
{
    None = 0,
    Unique = 1 << 0,
    Essential = 1 << 1,
    Protected = 1 << 2,
    Summonable = 1 << 3,
    IsChild = 1 << 4,
    CharGenPreset = 1 << 5,
    SimpleActor = 1 << 6,
    Respawn = 1 << 7,
    Ghost = 1 << 8,
    PcLevelMult = 1 << 9,
    /// <summary>Gets traits from a leveled list (varies per spawn).</summary>
    Leveled = 1 << 10,
    /// <summary>Never placed: only used as a template or leveled-list entry.</summary>
    TemplateOnly = 1 << 11,
    Invulnerable = 1 << 12
}

/// <summary>A linked record (faction, class, keyword…) with the share of template outcomes that carry it (1 = always).</summary>
public sealed class NpcFormRef
{
    public string Form { get; set; } = "";
    public string EditorId { get; set; } = "";
    public double Share { get; set; } = 1;
    public NpcFormRef() { }
    public NpcFormRef(string form, string editorId, double share = 1) { Form = form; EditorId = editorId; Share = share; }
    public override string ToString() => Share >= 0.999 ? EditorId : $"{EditorId} ({Share:P0})";
}

public sealed class NpcFactionRef
{
    public string Form { get; set; } = "";
    public string EditorId { get; set; } = "";
    public int Rank { get; set; }
    public double Share { get; set; } = 1;
    public bool IsCrimeFaction { get; set; }
    public bool IsVendor { get; set; }
    public NpcFactionRef() { }
    public NpcFactionRef(string form, string editorId, int rank = 0, double share = 1) { Form = form; EditorId = editorId; Rank = rank; Share = share; }
}

public sealed class NpcTemplateInfo
{
    public string TemplateForm { get; set; } = "";
    public string TemplateEditorId { get; set; } = "";
    /// <summary>Raw TPLT "Use …" flags (Traits 0x01, Stats 0x02, Factions 0x04, AI Data 0x10, Base Data 0x80, Inventory 0x100, Keywords 0x1000…).</summary>
    public int TemplateFlags { get; set; }
    /// <summary>Plain names of the data groups taken from the template ("Traits", "Stats"…).</summary>
    public List<string> InheritedGroups { get; set; } = [];
    /// <summary>EditorIDs of every NPC and leveled list reached through the template chain (SPID string filters see these).</summary>
    public List<string> ChainEditorIds { get; set; } = [];
    /// <summary>Leveled lists in the chain with the share of outcomes coming through each.</summary>
    public List<NpcFormRef> LeveledAncestry { get; set; } = [];
    public bool Unresolved { get; set; }
    public int Outcomes { get; set; } = 1;
}

public enum CategoryStatus { Auto, Suggested, Uncategorized, Corrected, Rule }

/// <summary>One plain-English reason for a category ("In the Bandits group").</summary>
public sealed class CategoryEvidence
{
    public string CategoryId { get; set; } = "";
    /// <summary>English text; show <see cref="DisplayText"/>.</summary>
    public string Text { get; set; } = "";
    /// <summary>Technical detail for the advanced panel (EditorID that matched).</summary>
    public string Detail { get; set; } = "";
    public double Weight { get; set; }
    [JsonIgnore] public string DisplayText => Loc.T(Text);
    public override string ToString() => $"{Text} ({Weight:0.00})";
}

public sealed class NpcCategory
{
    public string CategoryId { get; set; } = "";
    public double Confidence { get; set; }
    public CategoryStatus Status { get; set; }
    public bool IsPrimary { get; set; }
    public List<CategoryEvidence> Evidence { get; set; } = [];
}

/// <summary>One NPC base record, template-resolved, with its categories and tags.</summary>
public sealed class NpcRecord
{
    public NpcKey Key { get; set; }
    [JsonIgnore] public string FormId => Key.ScanFormId;
    public string EditorId { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Mod (MO2 folder / Vortex mod) that provides the origin plugin; the plugin name when unknown.</summary>
    public string SourceMod { get; set; } = "";
    public string OriginPlugin { get; set; } = "";
    public string WinningPlugin { get; set; } = "";
    public NpcSex Sex { get; set; }
    public NpcFormRef? Race { get; set; }
    public List<NpcFormRef> Races { get; set; } = [];
    public bool IsChildRace { get; set; }
    public bool IsHumanoid { get; set; } = true;
    public List<NpcFormRef> Classes { get; set; } = [];
    public List<NpcFormRef> CombatStyles { get; set; } = [];
    public List<NpcFormRef> VoiceTypes { get; set; } = [];
    public List<NpcFactionRef> Factions { get; set; } = [];
    public List<NpcFormRef> Keywords { get; set; } = [];
    public List<NpcFormRef> RaceKeywords { get; set; } = [];
    public List<NpcFormRef> Packages { get; set; } = [];
    public List<NpcFormRef> DefaultOutfits { get; set; } = [];
    public List<NpcFormRef> SleepOutfits { get; set; } = [];
    public short Level { get; set; }
    public float? PcLevelMult { get; set; }
    public short CalcMinLevel { get; set; }
    public short CalcMaxLevel { get; set; }
    public NpcFlags Flags { get; set; }
    public NpcTemplateInfo? Template { get; set; }
    /// <summary>Leveled lists (EditorIDs) that contain this NPC directly.</summary>
    public List<string> InLeveledLists { get; set; } = [];
    public int PlacedCount { get; set; }
    public bool IsEncountered { get; set; }
    public string EncounterEvidence { get; set; } = "";
    public List<string> FollowerEvidence { get; set; } = [];
    /// <summary>Short hash of the classification-relevant data, for correction staleness.</summary>
    public string RecordHash { get; set; } = "";

    // Classification (filled by NpcDatabase.Classify)
    /// <summary>Primary leaf id, or <c>uncategorized.uncategorized</c>.</summary>
    public string CategoryId { get; set; } = TaxonomyTree.UncategorizedId;
    public string? SuggestedCategoryId { get; set; }
    public double Confidence { get; set; }
    public CategoryStatus Status { get; set; } = CategoryStatus.Uncategorized;
    public bool Mixed { get; set; }
    public List<NpcCategory> Categories { get; set; } = [];
    public List<string> Tags { get; set; } = [];

    [JsonIgnore] public NpcFormRef? Class => Top(Classes);
    [JsonIgnore] public NpcFormRef? CombatStyle => Top(CombatStyles);
    [JsonIgnore] public NpcFormRef? VoiceType => Top(VoiceTypes);
    [JsonIgnore] public NpcFormRef? DefaultOutfit => Top(DefaultOutfits);
    [JsonIgnore] public NpcFormRef? SleepOutfit => Top(SleepOutfits);
    [JsonIgnore] public bool IsUnique => Flags.HasFlag(NpcFlags.Unique);
    [JsonIgnore] public bool IsChild => Flags.HasFlag(NpcFlags.IsChild);
    [JsonIgnore] public string DisplayName => string.IsNullOrWhiteSpace(Name) ? EditorId : Name;
    [JsonIgnore] public NpcCategory? Primary => Categories.FirstOrDefault(category => category.IsPrimary);
    public bool HasTag(string tag) => Tags.Contains(tag, StringComparer.OrdinalIgnoreCase);
    public bool InFaction(string editorId) => Factions.Any(faction => faction.EditorId.Equals(editorId, StringComparison.OrdinalIgnoreCase));
    public override string ToString() => $"{DisplayName} [{Key}] → {CategoryId} ({Confidence:0.00} {Status})";

    private static NpcFormRef? Top(List<NpcFormRef> list) => list.Count == 0 ? null : list.MaxBy(item => item.Share);
}
