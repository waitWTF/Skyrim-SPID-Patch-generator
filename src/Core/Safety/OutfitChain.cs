using Mutagen.Bethesda.Plugins;

namespace WearableDistributor.Safety;

/// <summary>Where a record came from, for the "Details" view: the winning plugin and the mod that ships it.</summary>
/// <param name="Key">The record's identity (origin plugin + local id).</param>
/// <param name="EditorId">Editor ID, or "" when the record has none.</param>
/// <param name="Plugin">Plugin holding the winning version of the record.</param>
/// <param name="ProvidingMod">Mod (manager entry) that installs <paramref name="Plugin"/>, as supplied by the caller; "" when unknown.</param>
public sealed record RecordSource(FormKey Key, string EditorId, string Plugin, string ProvidingMod)
{
    public override string ToString() => (EditorId.Length > 0 ? EditorId + " " : "") + "[" + Key + "] in " + Plugin + (ProvidingMod.Length > 0 ? " (" + ProvidingMod + ")" : "");
}

/// <summary>Biped slots as a 32-bit mask: bit n is slot 30 + n (BOD2/BODT first-person flags).</summary>
public static class BipedSlots
{
    public const uint Head = 1u << 0, Hair = 1u << 1, Body = 1u << 2, Hands = 1u << 3, Feet = 1u << 7;

    public static IEnumerable<int> Numbers(uint mask)
    {
        for (var bit = 0; bit < 32; bit++) if ((mask & (1u << bit)) != 0) yield return bit + 30;
    }

    public static int Count(uint mask) => System.Numerics.BitOperations.PopCount(mask);

    /// <summary>A plain, translated name for a slot number (no slot numbers in novice text).</summary>
    public static string PlainName(int slot) => slot switch
    {
        30 => Loc.T("the head"), 31 => Loc.T("the hair"), 32 => Loc.T("the body"), 33 => Loc.T("the hands"),
        34 => Loc.T("the forearms"), 35 => Loc.T("the neck"), 36 => Loc.T("the fingers"), 37 => Loc.T("the feet"),
        38 => Loc.T("the calves"), 39 => Loc.T("the shield arm"), 40 => Loc.T("the tail"), 41 => Loc.T("the long hair"),
        42 => Loc.T("the brow"), 43 => Loc.T("the ears"),
        _ => Loc.T("an extra spot")
    };
}

/// <summary>One step of an outfit's content: an armour piece, a random list, or something that could not be used.</summary>
public abstract record ChainNode(RecordSource Source);

/// <summary>An armour addon: the model that actually draws for a race and sex.</summary>
public sealed record ArmorAddonNode(
    RecordSource Source,
    FormKey? PrimaryRace,
    IReadOnlyList<FormKey> AdditionalRaces,
    WornModelPaths Models,
    uint SlotMask) : ChainNode(Source)
{
    public bool HasMaleModel => !string.IsNullOrWhiteSpace(Models.Male);
    public bool HasFemaleModel => !string.IsNullOrWhiteSpace(Models.Female);
    public bool ListsRace(FormKey race) => PrimaryRace == race || AdditionalRaces.Contains(race);
}

/// <summary>An armour piece (ARMO) and its addons. <see cref="Addons"/> come from the template armour when the piece has none.</summary>
public sealed record ArmorNode(
    RecordSource Source,
    string Name,
    uint SlotMask,
    FormKey? Race,
    bool Playable,
    FormKey? TemplateArmor,
    IReadOnlyList<ArmorAddonNode> Addons,
    IReadOnlyList<BrokenNode> BrokenAddons) : ChainNode(Source)
{
    public string DisplayName => Name.Length > 0 ? Name : Source.EditorId.Length > 0 ? Source.EditorId : Source.Key.ToString();
}

/// <summary>One entry of a random list.</summary>
public sealed record LeveledEntry(short Level, short Count, ChainNode Item);

/// <summary>A random (leveled) item list.</summary>
public sealed record LeveledNode(
    RecordSource Source,
    byte ChanceNone,
    FormKey? ChanceNoneGlobal,
    bool UseAll,
    bool CalculateFromAllLevels,
    IReadOnlyList<LeveledEntry> Entries) : ChainNode(Source)
{
    public string DisplayName => Source.EditorId.Length > 0 ? Source.EditorId : Source.Key.ToString();
    public bool MaySkip => ChanceNone > 0 || ChanceNoneGlobal is not null;
}

/// <summary>A reference that does not resolve: the record is gone, or its plugin is not active.</summary>
/// <param name="MissingPlugin">True when the plugin the reference points into is not in the load order.</param>
public sealed record BrokenNode(RecordSource Source, string ReferencedFrom, bool MissingPlugin) : ChainNode(Source);

/// <summary>An outfit entry that is neither armour nor a list (weapons, misc items): ignored by the game for clothing.</summary>
public sealed record OtherItemNode(RecordSource Source, string RecordType) : ChainNode(Source);

/// <summary>Race data needed for coverage: armour race (RNAM) chain, child flag and skin (WNAM).</summary>
public sealed record RaceNode(RecordSource Source, string Name, FormKey? ArmorRace, bool IsChild, bool IsPlayable, FormKey? Skin)
{
    public string DisplayName => Name.Length > 0 ? Name : Source.EditorId.Length > 0 ? Source.EditorId : Source.Key.ToString();
}

/// <summary>Looks races and armour up by key (implemented by <see cref="OutfitChainResolver"/>; fakeable in tests).</summary>
public interface IRaceLookup
{
    RaceNode? Race(FormKey key);
    /// <summary>The skin armour of a race (WNAM), resolved with its addons.</summary>
    ArmorNode? Armor(FormKey key);
}

/// <summary>An outfit resolved down to meshes: OTFT → items (ARMO or LVLI, recursive) → ARMO → ARMA.</summary>
/// <param name="Plugins">Plugins whose records appear in the chain, with masters that are not active (empty list when fine).</param>
public sealed record OutfitChain(
    RecordSource Outfit,
    string Name,
    IReadOnlyList<ChainNode> Items,
    IReadOnlyDictionary<string, IReadOnlyList<string>> MissingMasters)
{
    public string DisplayName => Name.Length > 0 ? Name : Outfit.EditorId.Length > 0 ? Outfit.EditorId : Outfit.Key.ToString();

    /// <summary>Every armour piece anywhere in the chain, de-duplicated.</summary>
    public IEnumerable<ArmorNode> AllArmor() => Walk(Items).OfType<ArmorNode>().DistinctBy(node => node.Source.Key);

    /// <summary>Every broken reference anywhere in the chain, including broken armour addons.</summary>
    public IEnumerable<BrokenNode> AllBroken() => Walk(Items).SelectMany(node => node switch
    {
        BrokenNode broken => [broken],
        ArmorNode armor => armor.BrokenAddons,
        _ => Array.Empty<BrokenNode>()
    }).DistinctBy(node => (node.Source.Key, node.ReferencedFrom));

    public IEnumerable<LeveledNode> AllLists() => Walk(Items).OfType<LeveledNode>().DistinctBy(node => node.Source.Key);

    public static IEnumerable<ChainNode> Walk(IEnumerable<ChainNode> nodes)
    {
        foreach (var node in nodes)
        {
            yield return node;
            if (node is LeveledNode list)
                foreach (var inner in Walk(list.Entries.Select(entry => entry.Item))) yield return inner;
        }
    }
}
