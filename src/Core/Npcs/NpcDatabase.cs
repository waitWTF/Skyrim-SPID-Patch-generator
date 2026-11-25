using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Mutagen.Bethesda.Skyrim;

namespace WearableDistributor;

public sealed class NpcDatabaseOptions
{
    /// <summary>Maps a plugin file name to the mod that provides it (MO2 folder, Vortex mod). Null = plugin name.</summary>
    public Func<string, string?>? ModOfPlugin { get; set; }
}

/// <summary>Filter for <see cref="NpcDatabase.Query"/>. Empty fields do not filter.</summary>
public sealed class NpcFilter
{
    public string? Text { get; set; }
    /// <summary>Leaf id (<c>bandits.archers</c>), group id (<c>bandits</c>) or a virtual <c>uncategorized.from:&lt;Mod&gt;</c> node.</summary>
    public string? CategoryId { get; set; }
    /// <summary>Also match NPCs whose suggestion is in <see cref="CategoryId"/>.</summary>
    public bool IncludeSuggestions { get; set; }
    public string? Plugin { get; set; }
    public string? SourceMod { get; set; }
    public NpcSex? Sex { get; set; }
    public string? Tag { get; set; }
    public CategoryStatus? Status { get; set; }
    public bool IncludeChildren { get; set; } = true;
    public bool IncludeNonHumanoid { get; set; }
    public bool OnlyEncountered { get; set; }
    public int? MinLevel { get; set; }
    public int? MaxLevel { get; set; }
}

/// <summary>Serializable form of the database (scan cache).</summary>
public sealed class NpcDatabaseSnapshot
{
    public int SchemaVersion { get; set; } = NpcDatabase.SchemaVersion;
    public string LoadOrderFingerprint { get; set; } = "";
    public List<NpcRecord> Records { get; set; } = [];
}

[JsonSourceGenerationOptions(WriteIndented = false, UseStringEnumConverter = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(NpcDatabaseSnapshot))]
[JsonSerializable(typeof(CategoryCorrectionsFile))]
internal sealed partial class NpcJsonContext : JsonSerializerContext;

/// <summary>
/// One <see cref="NpcRecord"/> per NPC base in the load order: template-resolved (per template flag,
/// with leveled-list consensus), searchable, filterable and serializable.
/// </summary>
public sealed class NpcDatabase
{
    public const int SchemaVersion = 1;
    private static readonly string[] OfficialPlugins = ["Skyrim.esm", "Update.esm", "Dawnguard.esm", "HearthFires.esm", "Dragonborn.esm"];
    private readonly List<NpcRecord> records;
    private readonly Dictionary<NpcKey, NpcRecord> byKey;
    private string[] haystack;

    public NpcDatabase(IEnumerable<NpcRecord> records)
    {
        this.records = records.ToList();
        byKey = new Dictionary<NpcKey, NpcRecord>();
        foreach (var record in this.records) byKey[record.Key] = record;
        haystack = BuildHaystack(this.records);
    }

    public IReadOnlyList<NpcRecord> Records => records;
    public int Count => records.Count;
    public string LoadOrderFingerprint { get; set; } = "";
    public NpcRecord? Find(NpcKey key) => byKey.GetValueOrDefault(key);
    public NpcRecord? Find(string key) => NpcKey.TryParse(key, out var parsed) ? Find(parsed) : null;

    public static bool IsOfficialPlugin(string plugin) => OfficialPlugins.Contains(plugin, StringComparer.OrdinalIgnoreCase) ||
        plugin.StartsWith("cc", StringComparison.OrdinalIgnoreCase) && (plugin.EndsWith(".esm", StringComparison.OrdinalIgnoreCase) || plugin.EndsWith(".esl", StringComparison.OrdinalIgnoreCase));

    // ---------------------------------------------------------------- search

    /// <summary>Case-insensitive substring search over name, EditorID and key, then <paramref name="filter"/>.</summary>
    public IReadOnlyList<NpcRecord> Search(string? text, NpcFilter? filter = null, int limit = int.MaxValue)
    {
        filter ??= new NpcFilter();
        var query = (text ?? filter.Text ?? "").Trim().ToLowerInvariant();
        var result = new List<NpcRecord>();
        for (var i = 0; i < records.Count && result.Count < limit; i++)
        {
            if (query.Length > 0 && !haystack[i].Contains(query, StringComparison.Ordinal)) continue;
            if (Matches(records[i], filter)) result.Add(records[i]);
        }
        return result;
    }

    public IReadOnlyList<NpcRecord> Query(NpcFilter filter, int limit = int.MaxValue) => Search(filter.Text, filter, limit);

    public static bool Matches(NpcRecord npc, NpcFilter filter)
    {
        if (!filter.IncludeChildren && npc.IsChild) return false;
        if (!filter.IncludeNonHumanoid && !npc.IsHumanoid) return false;
        if (filter.OnlyEncountered && !npc.IsEncountered) return false;
        if (filter.Sex is { } sex && npc.Sex != sex) return false;
        if (filter.Status is { } status && npc.Status != status) return false;
        if (!string.IsNullOrEmpty(filter.Plugin) && !npc.OriginPlugin.Equals(filter.Plugin, StringComparison.OrdinalIgnoreCase)) return false;
        if (!string.IsNullOrEmpty(filter.SourceMod) && !npc.SourceMod.Equals(filter.SourceMod, StringComparison.OrdinalIgnoreCase)) return false;
        if (!string.IsNullOrEmpty(filter.Tag) && !npc.HasTag(filter.Tag)) return false;
        var level = npc.Level;
        if (filter.MinLevel is { } min && level < min) return false;
        if (filter.MaxLevel is { } max && level > max) return false;
        if (!string.IsNullOrEmpty(filter.CategoryId) && !InCategory(npc, filter.CategoryId, filter.IncludeSuggestions)) return false;
        return true;
    }

    public static bool InCategory(NpcRecord npc, string categoryId, bool includeSuggestions = false)
    {
        if (categoryId.StartsWith(TaxonomyTree.UncategorizedFromPrefix, StringComparison.OrdinalIgnoreCase))
            return npc.CategoryId == TaxonomyTree.UncategorizedId &&
                npc.SourceMod.Equals(categoryId[TaxonomyTree.UncategorizedFromPrefix.Length..], StringComparison.OrdinalIgnoreCase);
        return Under(npc.CategoryId, categoryId) || includeSuggestions && npc.SuggestedCategoryId is { } suggested && Under(suggested, categoryId);
        static bool Under(string leaf, string node) => leaf.Equals(node, StringComparison.OrdinalIgnoreCase) ||
            leaf.StartsWith(node + ".", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>NPC count per leaf, group and "uncategorized.from:&lt;Mod&gt;" node (humanoids by default).</summary>
    public Dictionary<string, int> CountByCategory(bool includeNonHumanoid = false)
    {
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var npc in records)
        {
            if (!includeNonHumanoid && !npc.IsHumanoid) continue;
            Add(npc.CategoryId); Add(TaxonomyTree.GroupIdOf(npc.CategoryId));
            if (npc.CategoryId == TaxonomyTree.UncategorizedId) Add(TaxonomyTree.UncategorizedFromPrefix + npc.SourceMod);
        }
        return counts;
        void Add(string id) => counts[id] = counts.GetValueOrDefault(id) + 1;
    }

    // ---------------------------------------------------------------- classification

    /// <summary>Classifies every record; corrections win over rules, rules over the classifier.</summary>
    public void Classify(NpcClassifier? classifier = null, CategoryCorrections? corrections = null)
    {
        classifier ??= new NpcClassifier();
        foreach (var npc in records) classifier.Apply(npc, corrections);
    }

    // ---------------------------------------------------------------- persistence

    public NpcDatabaseSnapshot ToSnapshot() => new() { LoadOrderFingerprint = LoadOrderFingerprint, Records = records };

    public void Save(Stream stream) => JsonSerializer.Serialize(stream, ToSnapshot(), NpcJsonContext.Default.NpcDatabaseSnapshot);

    public static NpcDatabase Load(Stream stream)
    {
        var snapshot = JsonSerializer.Deserialize(stream, NpcJsonContext.Default.NpcDatabaseSnapshot) ?? throw new InvalidDataException("Empty NPC database cache.");
        if (snapshot.SchemaVersion != SchemaVersion) throw new InvalidDataException($"NPC database cache schema {snapshot.SchemaVersion} is not {SchemaVersion}; rescan.");
        return new NpcDatabase(snapshot.Records) { LoadOrderFingerprint = snapshot.LoadOrderFingerprint };
    }

    public void SaveFile(string path)
    {
        if (Path.GetDirectoryName(Path.GetFullPath(path)) is { Length: > 0 } folder) Directory.CreateDirectory(folder);
        var temp = path + ".tmp";
        using (var stream = File.Create(temp)) Save(stream);
        File.Move(temp, path, true);
    }

    public static NpcDatabase LoadFile(string path) { using var stream = File.OpenRead(path); return Load(stream); }

    private static string[] BuildHaystack(List<NpcRecord> list) =>
        list.Select(npc => (npc.Name + "\n" + npc.EditorId + "\n" + npc.Key).ToLowerInvariant()).ToArray();

    // ---------------------------------------------------------------- build

    public static NpcDatabase Build(NpcSourceData source, NpcDatabaseOptions? options = null)
    {
        var builder = new Builder(source, options ?? new NpcDatabaseOptions());
        return new NpcDatabase(builder.Run());
    }

    public static string ComputeRecordHash(NpcRecord npc)
    {
        var text = string.Join("\u001f", npc.EditorId, npc.Name, npc.Sex, npc.Flags,
            string.Join(",", npc.Races.Select(r => r.EditorId).Order(StringComparer.Ordinal)),
            string.Join(",", npc.Classes.Select(r => r.EditorId).Order(StringComparer.Ordinal)),
            string.Join(",", npc.Factions.Select(r => r.EditorId + ":" + r.Rank).Order(StringComparer.Ordinal)),
            string.Join(",", npc.Keywords.Select(r => r.EditorId).Order(StringComparer.Ordinal)),
            string.Join(",", npc.DefaultOutfits.Select(r => r.EditorId).Order(StringComparer.Ordinal)),
            npc.Template?.TemplateEditorId ?? "", npc.Template?.TemplateFlags ?? 0);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16].ToLowerInvariant();
    }

    private sealed class Builder(NpcSourceData source, NpcDatabaseOptions options)
    {
        private const int MaxDepth = 8;
        private readonly Dictionary<string, Effective> cache = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> visiting = new(StringComparer.OrdinalIgnoreCase);

        public List<NpcRecord> Run()
        {
            var membership = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var list in source.LeveledNpcs.Values)
                foreach (var entry in list.Entries.DistinctBy(entry => entry.Form, StringComparer.OrdinalIgnoreCase))
                    (membership.TryGetValue(entry.Form, out var lists) ? lists : membership[entry.Form] = []).Add(list.EditorId.Length > 0 ? list.EditorId : list.Form);
            var usedAsTemplate = source.Npcs.Values.Select(npc => npc.Template).Where(t => t.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var reachable = Reachable();
            var result = new List<NpcRecord>(source.Npcs.Count);
            foreach (var raw in source.Npcs.Values)
            {
                var eff = Resolve(raw.Form, 0);
                var record = ToRecord(raw, eff);
                record.InLeveledLists = membership.GetValueOrDefault(raw.Form) ?? [];
                record.PlacedCount = source.PlacedCounts.GetValueOrDefault(raw.Form);
                var quest = source.QuestReferenced.Contains(raw.Form);
                record.IsEncountered = reachable.Contains(raw.Form);
                record.EncounterEvidence = record.PlacedCount > 0 ? (record.PlacedCount == 1 ? "Placed in the world once" : $"Placed in the world {record.PlacedCount} times")
                    : record.IsEncountered && record.InLeveledLists.Count > 0 ? "Can appear through the leveled list " + record.InLeveledLists[0]
                    : quest ? "Used by a quest"
                    : usedAsTemplate.Contains(raw.Form) || record.InLeveledLists.Count > 0 ? "Only used as a template for other NPCs" : "Not placed in the world";
                if (!record.IsEncountered && (usedAsTemplate.Contains(raw.Form) || record.InLeveledLists.Count > 0)) record.Flags |= NpcFlags.TemplateOnly;
                record.FollowerEvidence = FollowerEvidence(record);
                record.RecordHash = ComputeRecordHash(record);
                result.Add(record);
            }
            result.Sort((a, b) => a.Key.CompareTo(b.Key));
            return result;
        }

        private HashSet<string> Reachable()
        {
            var reachable = new HashSet<string>(source.PlacedCounts.Keys.Concat(source.QuestReferenced), StringComparer.OrdinalIgnoreCase);
            var pending = new Queue<string>(reachable);
            while (pending.TryDequeue(out var id))
                if (source.LeveledNpcs.TryGetValue(id, out var list))
                    foreach (var entry in list.Entries) if (reachable.Add(entry.Form)) pending.Enqueue(entry.Form);
            return reachable;
        }

        private NpcRecord ToRecord(RawNpc raw, Effective eff)
        {
            var key = new NpcKey(raw.OriginPlugin, raw.LocalId);
            var flags = (NpcConfiguration.Flag)eff.ConfigFlags;
            var record = new NpcRecord
            {
                Key = key, EditorId = raw.EditorId, Name = eff.Name, OriginPlugin = raw.OriginPlugin, WinningPlugin = raw.WinningPlugin,
                SourceMod = options.ModOfPlugin?.Invoke(raw.OriginPlugin) is { Length: > 0 } mod ? mod : raw.OriginPlugin,
                Races = Refs(eff.Race), Classes = Refs(eff.Class), CombatStyles = Refs(eff.CombatStyle), VoiceTypes = Refs(eff.Voice),
                Keywords = Refs(eff.Keywords), Packages = Refs(eff.Packages), DefaultOutfits = Refs(eff.DefaultOutfit), SleepOutfits = Refs(eff.SleepOutfit),
                Level = eff.Level, PcLevelMult = eff.PcLevelMult, CalcMinLevel = eff.CalcMin, CalcMaxLevel = eff.CalcMax
            };
            record.Race = record.Races.MaxBy(r => r.Share);
            var female = eff.Female.GetValueOrDefault("F"); var male = eff.Female.GetValueOrDefault("M");
            record.Sex = female > 0.999 ? NpcSex.Female : male > 0.999 || female <= 0 ? NpcSex.Male : NpcSex.Varies;
            record.Factions = eff.Factions.Select(pair => new NpcFactionRef(pair.Key, source.EditorId(pair.Key), eff.Ranks.GetValueOrDefault(pair.Key), Math.Round(pair.Value, 4))
            { IsCrimeFaction = eff.Crime.Contains(pair.Key), IsVendor = source.VendorFactions.Contains(pair.Key) }).OrderBy(f => f.EditorId, StringComparer.OrdinalIgnoreCase).ToList();
            var raceKeywords = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            var humanoid = 0.0; var child = false;
            foreach (var (raceForm, share) in eff.Race)
            {
                if (!source.Races.TryGetValue(raceForm, out var race)) continue;
                foreach (var keyword in race.Keywords) raceKeywords[keyword] = Math.Min(1, raceKeywords.GetValueOrDefault(keyword) + share);
                var keywordIds = race.Keywords.Select(source.EditorId).ToList();
                var creature = keywordIds.Any(id => id is "ActorTypeCreature" or "ActorTypeAnimal" or "ActorTypeDaedra" or "ActorTypeDragon" or "ActorTypeDwarven");
                if (!creature && (race.Playable || keywordIds.Contains("ActorTypeNPC", StringComparer.OrdinalIgnoreCase))) humanoid += share;
                if (race.Child || race.EditorId.Contains("RaceChild", StringComparison.OrdinalIgnoreCase)) child = true;
            }
            record.RaceKeywords = Refs(raceKeywords);
            record.IsHumanoid = eff.Race.Count == 0 || humanoid >= 0.5;
            record.IsChildRace = child;
            var result = NpcFlags.None;
            if (flags.HasFlag(NpcConfiguration.Flag.Unique)) result |= NpcFlags.Unique;
            if (flags.HasFlag(NpcConfiguration.Flag.Essential)) result |= NpcFlags.Essential;
            if (flags.HasFlag(NpcConfiguration.Flag.Protected)) result |= NpcFlags.Protected;
            if (flags.HasFlag(NpcConfiguration.Flag.Summonable)) result |= NpcFlags.Summonable;
            if (flags.HasFlag(NpcConfiguration.Flag.IsCharGenFacePreset)) result |= NpcFlags.CharGenPreset;
            if (flags.HasFlag(NpcConfiguration.Flag.SimpleActor)) result |= NpcFlags.SimpleActor;
            if (flags.HasFlag(NpcConfiguration.Flag.Respawn)) result |= NpcFlags.Respawn;
            if (flags.HasFlag(NpcConfiguration.Flag.IsGhost)) result |= NpcFlags.Ghost;
            if (flags.HasFlag(NpcConfiguration.Flag.Invulnerable)) result |= NpcFlags.Invulnerable;
            if (eff.PcLevelMult is not null) result |= NpcFlags.PcLevelMult;
            if (child) result |= NpcFlags.IsChild;
            if (eff.Ancestry.Count > 0) result |= NpcFlags.Leveled;
            record.Flags = result;
            if (raw.Template.Length > 0)
                record.Template = new NpcTemplateInfo
                {
                    TemplateForm = raw.Template, TemplateEditorId = source.EditorId(raw.Template), TemplateFlags = raw.TemplateFlags,
                    InheritedGroups = Enum.GetValues<NpcConfiguration.TemplateFlag>().Where(flag => (int)flag != 0 && ((NpcConfiguration.TemplateFlag)raw.TemplateFlags).HasFlag(flag)).Select(flag => flag.ToString()).ToList(),
                    ChainEditorIds = eff.Chain.Distinct(StringComparer.OrdinalIgnoreCase).ToList(), LeveledAncestry = Refs(eff.Ancestry),
                    Unresolved = eff.Unresolved, Outcomes = eff.Outcomes
                };
            return record;
        }

        private List<NpcFormRef> Refs(Dictionary<string, double> values) => values
            .Select(pair => new NpcFormRef(pair.Key, source.EditorId(pair.Key), Math.Round(Math.Min(1, pair.Value), 4)))
            .OrderByDescending(r => r.Share).ThenBy(r => r.EditorId, StringComparer.OrdinalIgnoreCase).ToList();

        private static List<string> FollowerEvidence(NpcRecord npc)
        {
            var evidence = new List<string>();
            if (npc.InFaction("PotentialFollowerFaction")) evidence.Add("Can be recruited as a follower");
            if (npc.InFaction("CurrentFollowerFaction")) evidence.Add("Set up to follow the player");
            if (npc.InFaction("PotentialHireling")) evidence.Add("Can be hired");
            if (npc.InFaction("PlayerHousecarlFaction") || npc.InFaction("JobHousecarlFaction")) evidence.Add("Serves as a housecarl");
            if (NpcClassifier.Tokens(npc.EditorId).Any(t => t is "follower" or "companion")) evidence.Add("Its record name mentions a follower");
            if (!IsOfficialPlugin(npc.OriginPlugin) && npc.OriginPlugin.Contains("follower", StringComparison.OrdinalIgnoreCase)) evidence.Add("Comes from a follower mod");
            if (npc.IsUnique && npc.Flags.HasFlag(NpcFlags.Essential) && npc.Flags.HasFlag(NpcFlags.PcLevelMult)) evidence.Add("Levels with the player and cannot die, like most followers");
            return evidence;
        }

        // ---------------- template resolution (04 §3.2)

        private Effective Resolve(string form, int depth)
        {
            if (cache.TryGetValue(form, out var cached)) return cached;
            var raw = source.Npcs[form];
            var own = Effective.Own(raw, source);
            if (raw.Template.Length == 0 || raw.TemplateFlags == 0) return cache[form] = own;
            if (depth > MaxDepth || !visiting.Add(form)) { own.Unresolved = true; return own; }
            try
            {
                var parts = new List<(Effective Eff, double Share)>();
                if (source.Npcs.ContainsKey(raw.Template)) parts.Add((Resolve(raw.Template, depth + 1), 1.0));
                else if (source.LeveledNpcs.ContainsKey(raw.Template))
                {
                    var leaves = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                    Expand(raw.Template, 1.0, own.Ancestry, leaves, new HashSet<string>(StringComparer.OrdinalIgnoreCase), 0);
                    foreach (var (leaf, share) in leaves) parts.Add((Resolve(leaf, depth + 1), share));
                    own.Chain.AddRange(own.Ancestry.Keys.Select(source.EditorId));
                }
                own.Chain.Add(source.EditorId(raw.Template));
                if (parts.Count == 0) { own.Unresolved = true; return cache[form] = own; }
                foreach (var (part, _) in parts) { own.Chain.AddRange(part.Chain); own.Chain.Add(part.EditorId); if (part.Unresolved) own.Unresolved = true; }
                foreach (var (part, share) in parts) foreach (var (list, s) in part.Ancestry) own.Ancestry[list] = Math.Min(1, own.Ancestry.GetValueOrDefault(list) + s * share);
                own.Outcomes = parts.Sum(p => p.Eff.Outcomes);
                var flags = (NpcConfiguration.TemplateFlag)raw.TemplateFlags;
                var main = parts.MaxBy(p => p.Share).Eff;
                if (flags.HasFlag(NpcConfiguration.TemplateFlag.Traits)) { own.Race = Consensus(parts, e => e.Race); own.Female = Consensus(parts, e => e.Female); own.Voice = Consensus(parts, e => e.Voice); }
                if (flags.HasFlag(NpcConfiguration.TemplateFlag.Stats)) { own.Class = Consensus(parts, e => e.Class); own.Level = main.Level; own.PcLevelMult = main.PcLevelMult; own.CalcMin = main.CalcMin; own.CalcMax = main.CalcMax; }
                if (flags.HasFlag(NpcConfiguration.TemplateFlag.Factions))
                {
                    own.Factions = Consensus(parts, e => e.Factions); own.Crime = parts.SelectMany(p => p.Eff.Crime).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    own.Ranks = parts.SelectMany(p => p.Eff.Ranks).GroupBy(p => p.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Value, StringComparer.OrdinalIgnoreCase);
                }
                if (flags.HasFlag(NpcConfiguration.TemplateFlag.AIData)) own.CombatStyle = Consensus(parts, e => e.CombatStyle);
                if (flags.HasFlag(NpcConfiguration.TemplateFlag.AIPackages)) own.Packages = Consensus(parts, e => e.Packages);
                if (flags.HasFlag(NpcConfiguration.TemplateFlag.BaseData))
                {
                    own.Name = main.Name;
                    const uint baseDataFlags = (uint)(NpcConfiguration.Flag.Essential | NpcConfiguration.Flag.Protected | NpcConfiguration.Flag.Respawn | NpcConfiguration.Flag.Summonable | NpcConfiguration.Flag.SimpleActor | NpcConfiguration.Flag.Unique);
                    own.ConfigFlags = own.ConfigFlags & ~baseDataFlags | main.ConfigFlags & baseDataFlags;
                }
                if (flags.HasFlag(NpcConfiguration.TemplateFlag.Inventory)) { own.DefaultOutfit = Consensus(parts, e => e.DefaultOutfit); own.SleepOutfit = Consensus(parts, e => e.SleepOutfit); }
                if (flags.HasFlag(NpcConfiguration.TemplateFlag.Keywords)) own.Keywords = Consensus(parts, e => e.Keywords);
                return cache[form] = own;
            }
            finally { visiting.Remove(form); }
        }

        private void Expand(string list, double share, Dictionary<string, double> ancestry, Dictionary<string, double> leaves, HashSet<string> seen, int depth)
        {
            if (depth > MaxDepth || !seen.Add(list) || !source.LeveledNpcs.TryGetValue(list, out var lvln)) return;
            ancestry[list] = Math.Min(1, ancestry.GetValueOrDefault(list) + share);
            var entries = lvln.Entries.Where(e => source.Npcs.ContainsKey(e.Form) || source.LeveledNpcs.ContainsKey(e.Form)).ToList();
            foreach (var entry in entries)
            {
                var p = share / entries.Count;
                if (source.LeveledNpcs.ContainsKey(entry.Form)) Expand(entry.Form, p, ancestry, leaves, seen, depth + 1);
                else leaves[entry.Form] = leaves.GetValueOrDefault(entry.Form) + p;
            }
            seen.Remove(list);
        }

        private static Dictionary<string, double> Consensus(List<(Effective Eff, double Share)> parts, Func<Effective, Dictionary<string, double>> field)
        {
            var tally = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            foreach (var (eff, share) in parts) foreach (var (value, weight) in field(eff)) tally[value] = tally.GetValueOrDefault(value) + share * weight;
            foreach (var key in tally.Keys.ToList()) tally[key] = Math.Min(1, tally[key]);
            return tally;
        }
    }

    /// <summary>Effective NPC data: every field is value → share of outcomes.</summary>
    private sealed class Effective
    {
        public string EditorId = "", Name = "";
        public uint ConfigFlags; public short Level, CalcMin, CalcMax; public float? PcLevelMult;
        public Dictionary<string, double> Race = Map(), Female = Map(), Voice = Map(), Class = Map(), Factions = Map(), CombatStyle = Map(),
            Packages = Map(), DefaultOutfit = Map(), SleepOutfit = Map(), Keywords = Map(), Ancestry = Map();
        public Dictionary<string, int> Ranks = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> Crime = new(StringComparer.OrdinalIgnoreCase);
        public List<string> Chain = [];
        public bool Unresolved; public int Outcomes = 1;

        public static Effective Own(RawNpc raw, NpcSourceData source)
        {
            var eff = new Effective
            {
                EditorId = raw.EditorId, Name = raw.Name, ConfigFlags = raw.ConfigFlags, Level = raw.Level, PcLevelMult = raw.PcLevelMult, CalcMin = raw.CalcMinLevel, CalcMax = raw.CalcMaxLevel,
                Race = One(raw.Race), Female = One(raw.Female ? "F" : "M"), Voice = One(raw.Voice), Class = One(raw.Class), CombatStyle = One(raw.CombatStyle),
                DefaultOutfit = One(raw.DefaultOutfit), SleepOutfit = One(raw.SleepOutfit),
                Keywords = raw.Keywords.Distinct(StringComparer.OrdinalIgnoreCase).ToDictionary(k => k, _ => 1.0, StringComparer.OrdinalIgnoreCase),
                Packages = raw.Packages.Distinct(StringComparer.OrdinalIgnoreCase).ToDictionary(k => k, _ => 1.0, StringComparer.OrdinalIgnoreCase)
            };
            // Rank -1 in the CK means "listed but not a member yet" (CurrentFollowerFaction); keep it, the rank is stored.
            foreach (var rank in raw.Factions) { eff.Factions[rank.Faction] = 1; eff.Ranks[rank.Faction] = rank.Rank; }
            if (raw.CrimeFaction.Length > 0) { eff.Factions[raw.CrimeFaction] = 1; eff.Crime.Add(raw.CrimeFaction); }
            return eff;
        }
        private static Dictionary<string, double> Map() => new(StringComparer.OrdinalIgnoreCase);
        private static Dictionary<string, double> One(string value) { var map = Map(); if (!string.IsNullOrEmpty(value)) map[value] = 1; return map; }
    }
}
