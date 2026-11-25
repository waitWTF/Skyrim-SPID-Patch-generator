using Mutagen.Bethesda;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Plugins.Cache;
using Mutagen.Bethesda.Skyrim;

namespace WearableDistributor.Safety;

/// <summary>
/// Resolves outfits into <see cref="OutfitChain"/>s against a load order (winning overrides), and races into
/// <see cref="RaceNode"/>s. Read-only; never changes records.
/// </summary>
public sealed class OutfitChainResolver : IRaceLookup
{
    private const int MaxDepth = 16;
    private readonly ILinkCache<ISkyrimMod, ISkyrimModGetter> cache;
    private readonly HashSet<ModKey> loaded;
    private readonly Dictionary<ModKey, IReadOnlyList<string>> missingMasters = new();
    private readonly Func<string, string> providingMod;
    private readonly Dictionary<FormKey, ArmorNode?> armorCache = new();
    private readonly Dictionary<FormKey, RaceNode?> raceCache = new();

    /// <param name="loadOrder">Active plugins in load order (first = lowest priority).</param>
    /// <param name="providingMod">Maps a plugin file name to the mod that installs it (for example the MO2 mod folder name).</param>
    public OutfitChainResolver(IReadOnlyList<ISkyrimModGetter> loadOrder, Func<string, string>? providingMod = null)
    {
        cache = loadOrder.ToImmutableLinkCache();
        loaded = loadOrder.Select(mod => mod.ModKey).ToHashSet();
        this.providingMod = providingMod ?? (_ => "");
        foreach (var mod in loadOrder)
        {
            var absent = mod.ModHeader.MasterReferences.Select(master => master.Master).Where(master => !loaded.Contains(master)).Select(master => master.FileName.String).ToList();
            if (absent.Count > 0) missingMasters[mod.ModKey] = absent;
        }
    }

    public bool IsLoaded(ModKey plugin) => loaded.Contains(plugin);

    /// <summary>Resolves an outfit, or returns null when the outfit itself does not exist.</summary>
    public OutfitChain? Resolve(FormKey outfit)
    {
        if (!cache.TryResolveContext<IOutfit, IOutfitGetter>(outfit, out var context)) return null;
        var record = context.Record;
        var source = Source(record, context.ModKey);
        var items = new List<ChainNode>();
        foreach (var link in record.Items ?? [])
        {
            if (link.IsNull) continue;
            items.Add(Item(link.FormKey, source, [], 0));
        }
        // A plugin whose masters are not active cannot load safely; note it for every plugin the chain touches.
        var sources = OutfitChain.Walk(items).SelectMany(node => node is ArmorNode armor ? armor.Addons.Select(addon => addon.Source).Prepend(armor.Source) : [node.Source]).Prepend(source).ToList();
        var masters = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var plugin in sources.Select(item => item.Plugin).Concat(sources.Select(item => item.Key.ModKey.FileName.String)).Distinct(StringComparer.OrdinalIgnoreCase))
            if (missingMasters.TryGetValue(ModKey.FromFileName(plugin), out var absent)) masters[plugin] = absent;
        return new OutfitChain(source, record.EditorID ?? "", items, masters);
    }

    private ChainNode Item(FormKey key, RecordSource parent, HashSet<FormKey> visiting, int depth)
    {
        var referencedFrom = parent.ToString();
        if (depth > MaxDepth || !visiting.Add(key)) return Broken(key, referencedFrom);
        try
        {
            if (Armor(key) is { } armor) return armor;
            if (cache.TryResolveContext<ILeveledItem, ILeveledItemGetter>(key, out var listContext))
            {
                var list = listContext.Record;
                var source = Source(list, listContext.ModKey);
                var entries = new List<LeveledEntry>();
                foreach (var entry in list.Entries ?? [])
                {
                    if (entry.Data is not { } data || data.Reference.IsNull) continue;
                    entries.Add(new LeveledEntry(data.Level, data.Count, Item(data.Reference.FormKey, source, visiting, depth + 1)));
                }
                var flags = list.Flags;
                return new LeveledNode(source, ChanceNone(list), list.Global.IsNull ? null : list.Global.FormKey,
                    flags.HasFlag(LeveledItem.Flag.UseAll), flags.HasFlag(LeveledItem.Flag.CalculateFromAllLevelsLessThanOrEqualPlayer), entries);
            }
            if (cache.TryResolveContext(key, typeof(ISkyrimMajorRecordGetter), out var other))
                return new OtherItemNode(Source((ISkyrimMajorRecordGetter)other.Record, other.ModKey), other.Record.GetType().Name.Replace("BinaryOverlay", ""));
            return Broken(key, referencedFrom);
        }
        finally { visiting.Remove(key); }
    }

    private static byte ChanceNone(ILeveledItemGetter list)
    {
        object value = list.ChanceNone;
        return value switch
        {
            byte b => b,
            Noggog.Percent p => (byte)Math.Clamp(Math.Round(p.Value * 100), 0, 100),
            _ => Convert.ToByte(value)
        };
    }

    /// <summary>Resolves an armour piece with its addons (falling back to the template armour's addons).</summary>
    public ArmorNode? Armor(FormKey key)
    {
        if (armorCache.TryGetValue(key, out var known)) return known;
        armorCache[key] = null; // cycle guard
        if (!cache.TryResolveContext<IArmor, IArmorGetter>(key, out var context)) return null;
        var armor = context.Record;
        var source = Source(armor, context.ModKey);
        var addons = new List<ArmorAddonNode>(); var broken = new List<BrokenNode>();
        var links = armor.Armature.Where(link => !link.IsNull).Select(link => link.FormKey).ToList();
        FormKey? template = armor.TemplateArmor.IsNull ? null : armor.TemplateArmor.FormKey;
        if (links.Count == 0 && template is { } templateKey)
        {
            if (Armor(templateKey) is { } templateArmor) { addons.AddRange(templateArmor.Addons); broken.AddRange(templateArmor.BrokenAddons); }
            else broken.Add(Broken(templateKey, source.ToString()));
        }
        foreach (var link in links)
        {
            if (cache.TryResolveContext<IArmorAddon, IArmorAddonGetter>(link, out var addonContext)) addons.Add(Addon(addonContext.Record, addonContext.ModKey));
            else broken.Add(Broken(link, source.ToString()));
        }
        var node = new ArmorNode(source, armor.Name?.String ?? "", (uint)(armor.BodyTemplate?.FirstPersonFlags ?? 0),
            armor.Race.IsNull ? null : armor.Race.FormKey, !armor.MajorFlags.HasFlag(Mutagen.Bethesda.Skyrim.Armor.MajorFlag.NonPlayable), template, addons, broken);
        armorCache[key] = node;
        return node;
    }

    private ArmorAddonNode Addon(IArmorAddonGetter addon, ModKey winner) => new(
        Source(addon, winner),
        addon.Race.IsNull ? null : addon.Race.FormKey,
        addon.AdditionalRaces.Where(link => !link.IsNull).Select(link => link.FormKey).ToList(),
        new WornModelPaths(addon.WorldModel?.Male?.File.GivenPath ?? "", addon.WorldModel?.Female?.File.GivenPath ?? "",
            addon.WeightSliderEnabled?.Male == true, addon.WeightSliderEnabled?.Female == true),
        (uint)(addon.BodyTemplate?.FirstPersonFlags ?? 0));

    public RaceNode? Race(FormKey key)
    {
        if (raceCache.TryGetValue(key, out var known)) return known;
        RaceNode? node = null;
        if (cache.TryResolveContext<IRace, IRaceGetter>(key, out var context))
        {
            var race = context.Record;
            node = new RaceNode(Source(race, context.ModKey), race.Name?.String ?? "", race.ArmorRace.IsNull ? null : race.ArmorRace.FormKey,
                race.Flags.HasFlag(Mutagen.Bethesda.Skyrim.Race.Flag.Child), race.Flags.HasFlag(Mutagen.Bethesda.Skyrim.Race.Flag.Playable),
                race.Skin.IsNull ? null : race.Skin.FormKey);
        }
        raceCache[key] = node;
        return node;
    }

    private RecordSource Source(ISkyrimMajorRecordGetter record, ModKey winner) =>
        new(record.FormKey, record.EditorID ?? "", winner.FileName, providingMod(winner.FileName));

    private BrokenNode Broken(FormKey key, string referencedFrom) =>
        new(new RecordSource(key, "", key.ModKey.FileName, providingMod(key.ModKey.FileName)), referencedFrom, !loaded.Contains(key.ModKey));
}
