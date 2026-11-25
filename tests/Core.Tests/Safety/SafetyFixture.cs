using Mutagen.Bethesda;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Skyrim;
using Mutagen.Bethesda.Plugins.Records;
using Mutagen.Bethesda.Strings;
using Noggog;
using WearableDistributor.Safety;

namespace WearableDistributor.Core.Tests.Safety;

/// <summary>
/// Synthetic plugins written by Mutagen into a temp folder: a base master with races and a gear plugin.
/// Nothing here comes from the real game.
/// </summary>
internal sealed class SafetyFixture
{
    public string Folder { get; } = TestEnvironment.NewFolder("safety");
    public SkyrimMod Base { get; } = new(ModKey.FromNameAndExtension("SafetyBase.esm"), SkyrimRelease.SkyrimSE);
    public SkyrimMod Gear { get; } = new(ModKey.FromNameAndExtension("SafetyGear.esp"), SkyrimRelease.SkyrimSE);
    public List<SkyrimMod> Extra { get; } = [];

    public Race Nord { get; }
    public Race NordVampire { get; }
    public Race Khajiit { get; }
    public Race Argonian { get; }
    public Race ChildRace { get; }

    public SafetyFixture()
    {
        Nord = NewRace("NordRace", "Nord");
        NordVampire = NewRace("NordRaceVampire", "Nord Vampire");
        NordVampire.ArmorRace.SetTo(Nord);
        Khajiit = NewRace("KhajiitRace", "Khajiit");
        Argonian = NewRace("ArgonianRace", "Argonian");
        ChildRace = NewRace("NordRaceChild", "Nord Child");
        ChildRace.Flags |= Race.Flag.Child;
    }

    private Race NewRace(string editorId, string name)
    {
        var race = Base.Races.AddNew(editorId);
        race.Name = name;
        race.Flags = Race.Flag.Playable;
        return race;
    }

    public ArmorAddon Addon(string editorId, string? male, string? female, Race race, BipedObjectFlag slots = BipedObjectFlag.Body, params Race[] additional)
    {
        var addon = Gear.ArmorAddons.AddNew(editorId);
        addon.Race.SetTo(race);
        foreach (var extra in additional) addon.AdditionalRaces.Add(extra.ToLink());
        addon.BodyTemplate = new BodyTemplate { FirstPersonFlags = slots };
        addon.WorldModel = new GenderedItem<Model?>(male is null ? null : new Model { File = male }, female is null ? null : new Model { File = female });
        return addon;
    }

    public Armor Armor(string name, BipedObjectFlag slots, params ArmorAddon[] addons)
    {
        var armor = Gear.Armors.AddNew(name.Replace(" ", ""));
        armor.Name = name;
        armor.BodyTemplate = new BodyTemplate { FirstPersonFlags = slots };
        armor.Race.SetTo(Nord);
        foreach (var addon in addons) armor.Armature.Add(addon.ToLink());
        return armor;
    }

    /// <summary>A body armour with one addon for Nord with both models.</summary>
    public Armor Simple(string name, BipedObjectFlag slots = BipedObjectFlag.Body, params Race[] additional) =>
        Armor(name, slots, Addon(name.Replace(" ", "") + "AA", $"armor\\{name}\\m.nif", $"armor\\{name}\\f.nif", Nord, slots, additional));

    public LeveledItem List(string editorId, byte chanceNone, bool useAll, params (short Level, IItemGetter Item)[] entries)
    {
        var list = Gear.LeveledItems.AddNew(editorId);
        list.ChanceNone = SetChance(chanceNone);
        if (useAll) list.Flags |= LeveledItem.Flag.UseAll;
        list.Flags |= LeveledItem.Flag.CalculateFromAllLevelsLessThanOrEqualPlayer;
        list.Entries = [];
        foreach (var (level, item) in entries)
            list.Entries.Add(new LeveledItemEntry { Data = new LeveledItemEntryData { Level = level, Count = 1, Reference = item.ToLink<IItemGetter>() } });
        return list;
    }

    private static dynamic SetChance(byte value)
    {
        var type = typeof(LeveledItem).GetProperty(nameof(LeveledItem.ChanceNone))!.PropertyType;
        return type == typeof(Percent) ? new Percent(value / 100.0) : value;
    }

    public Outfit Outfit(string editorId, params IOutfitTargetGetter[] items) => Outfit(editorId, items.Select(item => item.FormKey).ToArray());

    public Outfit Outfit(string editorId, params FormKey[] items)
    {
        var outfit = Gear.Outfits.AddNew(editorId);
        outfit.Items = [];
        foreach (var key in items) outfit.Items.Add(new FormLink<IOutfitTargetGetter>(key));
        return outfit;
    }

    /// <summary>Writes every plugin, reads them back from disk and builds a resolver over them.</summary>
    public OutfitChainResolver Build(params string[] skip)
    {
        var mods = new[] { Base, Gear }.Concat(Extra).ToList();
        var loaded = new List<ISkyrimModGetter>();
        foreach (var mod in mods)
        {
            var path = Path.Combine(Folder, mod.ModKey.FileName);
            mod.WriteToBinary(path);
            if (!skip.Contains(mod.ModKey.FileName.String)) loaded.Add(SkyrimMod.CreateFromBinaryOverlay(path, SkyrimRelease.SkyrimSE));
        }
        return new OutfitChainResolver(loaded, plugin => plugin == Gear.ModKey.FileName ? "Ranger Gear Mod" : "");
    }

    public static SafetyTarget Target(string id, Race race, TargetSex sex, int count = 1) => new(id, id, race.FormKey, sex, count);
}

/// <summary>A fake mesh lookup: listed paths exist, everything else is missing.</summary>
internal sealed class FakeMeshes(params string[] present) : IMeshStatusSource
{
    private readonly HashSet<string> files = present.Select(path => MeshAssetIndex.Normalize(path)!).ToHashSet(StringComparer.OrdinalIgnoreCase);
    public string Status(string path) => MeshAssetIndex.Normalize(path) is not { } key ? "Invalid" : files.Contains(key) ? "Loose" : "Missing";
}

/// <summary>A fake archive lister: maps archive file names to the files inside.</summary>
internal sealed class FakeArchiveLister(Dictionary<string, string[]> contents) : IArchiveFileLister
{
    public IEnumerable<(string Path, long Size)> ListFiles(string archivePath) =>
        contents.TryGetValue(Path.GetFileName(archivePath), out var files) ? files.Select(file => (file, 10L)) : [];
}
