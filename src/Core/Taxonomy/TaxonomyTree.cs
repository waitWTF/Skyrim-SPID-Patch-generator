namespace WearableDistributor;

public enum TaxonomyNodeKind { Group, Leaf, Virtual }

public sealed class TaxonomyNode
{
    /// <summary>Stable id: <c>bandits</c> for a group, <c>bandits.archers</c> for a leaf.</summary>
    public string Id { get; init; } = "";
    /// <summary>English name (the Loc key); show <see cref="DisplayName"/>.</summary>
    public string Name { get; init; } = "";
    public string? ParentId { get; init; }
    public TaxonomyNodeKind Kind { get; init; }
    /// <summary>Hidden from broad selections unless the user picks it explicitly (children, guards, soldiers, special records).</summary>
    public bool ExcludedFromBroadSelections { get; init; }
    public List<TaxonomyNode> Children { get; } = [];
    public string DisplayName => Kind == TaxonomyNodeKind.Virtual ? Name : Loc.T(Name);
    public override string ToString() => Id;
}

/// <summary>
/// The two-level NPC category tree from docs/research/04-npc-taxonomy.md §1 (18 groups, 92 leaves).
/// Race, hold, side, follower, spouse and named are tags, not categories.
/// </summary>
public sealed class TaxonomyTree
{
    public const string UncategorizedId = "uncategorized.uncategorized";
    public const string UncategorizedGroupId = "uncategorized";
    public const string UncategorizedFromPrefix = "uncategorized.from:";

    private readonly Dictionary<string, TaxonomyNode> nodes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> defaultLeaves = new(StringComparer.OrdinalIgnoreCase);
    public IReadOnlyList<TaxonomyNode> Groups { get; }
    public IReadOnlyList<TaxonomyNode> Leaves => Groups.SelectMany(group => group.Children).ToList();

    public static TaxonomyTree Default { get; } = new();

    private TaxonomyTree()
    {
        var groups = new List<TaxonomyNode>();
        Group("townsfolk", "Townsfolk", "commoners", false,
            ("farmers", "Farmers"), ("hunters", "Hunters"), ("miners", "Miners"), ("lumberjacks", "Lumberjacks & Millworkers"),
            ("fishers", "Fishers"), ("merchants", "Merchants & Shopkeepers"), ("smiths", "Smiths & Craftspeople"),
            ("alchemists", "Alchemists & Healers"), ("innkeepers", "Innkeepers & Tavern Staff"), ("bards", "Bards & Performers"),
            ("stablehands", "Carriage Drivers & Stablehands"), ("beggars", "Beggars"), ("drunks", "Drunks & Vagrants"),
            ("labourers", "Labourers & Servants"), ("commoners", "Commoners"));
        Group("nobility", "Nobility & Court", "nobles", false,
            ("jarls", "Jarls"), ("stewards", "Stewards & Advisors"), ("court-wizards", "Court Wizards"), ("nobles", "Nobles & Wealthy"));
        Group("clergy", "Clergy & Scholars", "priests", false,
            ("priests", "Priests & Temple Staff"), ("vigilants", "Vigilants of Stendarr"), ("college-mages", "College Mages"));
        Group("children", "Children & Elders", "children", true,
            ("children", "Children"), ("orphans", "Orphans & Adoptable Children"), ("elders", "Elders"));
        Group("guards", "Guards", "caravan", true,
            ("whiterun", "Whiterun Guards"), ("haafingar", "Haafingar (Solitude) Guards"), ("reach", "The Reach (Markarth) Guards"),
            ("eastmarch", "Eastmarch (Windhelm) Guards"), ("rift", "The Rift (Riften) Guards"), ("falkreath", "Falkreath Guards"),
            ("pale", "The Pale (Dawnstar) Guards"), ("hjaalmarch", "Hjaalmarch (Morthal) Guards"), ("winterhold", "Winterhold Guards"),
            ("orc-strongholds", "Orc Stronghold Guards"), ("raven-rock", "Raven Rock Guards"), ("jailers", "Jailers & Prison Guards"),
            ("caravan", "Caravan & Private Guards"));
        Group("soldiers", "Soldiers", "imperial", true,
            ("imperial", "Imperial Legion"), ("stormcloaks", "Stormcloaks"), ("officers", "Officers & Field Commanders"), ("penitus-oculatus", "Penitus Oculatus"));
        Group("bandits", "Bandits", "warriors", false,
            ("warriors", "Bandit Warriors"), ("archers", "Bandit Archers"), ("mages", "Bandit Mages"), ("bosses", "Bandit Chiefs"), ("reavers", "Solstheim Reavers"));
        Group("forsworn", "Forsworn", "warriors", false,
            ("warriors", "Forsworn Warriors"), ("archers", "Forsworn Archers"), ("shamans", "Forsworn Shamans"), ("briarhearts", "Forsworn Briarhearts & Bosses"));
        Group("vampires", "Vampires", "common", false,
            ("common", "Vampires"), ("masters", "Vampire Masters"), ("volkihar", "Volkihar Clan"), ("thralls", "Vampire Thralls"));
        Group("mages", "Mages & Cultists", "hostile-mages", false,
            ("necromancers", "Necromancers"), ("hostile-mages", "Hostile Mages"), ("miraak-cultists", "Miraak Cultists"),
            ("cultists", "Daedric & Other Cultists"), ("hagravens", "Hagravens"));
        Group("hostile", "Other Hostile Groups", "assassins", false,
            ("thalmor", "Thalmor"), ("silver-hand", "Silver Hand"), ("alikr", "Alik'r Warriors"), ("orc-raiders", "Orc Hunters & Raiders"),
            ("assassins", "Assassins & Mercenaries"), ("hircine-hunters", "Hunters of Hircine"));
        Group("dawnguard", "Dawnguard", "members", false,
            ("members", "Dawnguard Members"), ("vampire-hunters", "Vampire Hunters"));
        Group("guilds", "Guilds", "companions", false,
            ("companions", "Companions"), ("thieves-guild", "Thieves Guild"), ("dark-brotherhood", "Dark Brotherhood"),
            ("bards-college", "Bards College"), ("blades", "Blades"), ("greybeards", "Greybeards"));
        Group("solstheim", "Solstheim", "raven-rock", false,
            ("skaal", "Skaal Villagers"), ("raven-rock", "Raven Rock Citizens"), ("tel-mithryn", "Tel Mithryn"), ("morag-tong", "Morag Tong & Thirsk"));
        Group("followers", "Followers & Companions", "vanilla", false,
            ("vanilla", "Followers"), ("hirelings", "Hirelings"), ("housecarls", "Housecarls & Stewards"), ("spouses", "Spouse Candidates"), ("modded", "Modded Followers"));
        Group("unique", "Unique & Story NPCs", "named", false,
            ("story", "Named Story NPCs"), ("named", "Named Unique NPCs"), ("ghosts", "Ghosts & Spirits"));
        Group("special", "Special (not distributed)", "templates", true,
            ("presets", "Character-creation presets"), ("mannequins", "Mannequins"), ("summoned", "Summoned & Conjured"),
            ("corpses", "Corpses & Start-dead"), ("templates", "Templates & Test actors"));
        Group(UncategorizedGroupId, "Uncategorized", "uncategorized", false, ("uncategorized", "Uncategorized"));
        Groups = groups;

        void Group(string id, string name, string defaultLeaf, bool excluded, params (string Id, string Name)[] leaves)
        {
            var group = new TaxonomyNode { Id = id, Name = name, Kind = TaxonomyNodeKind.Group, ExcludedFromBroadSelections = excluded };
            foreach (var (leafId, leafName) in leaves)
            {
                var leaf = new TaxonomyNode { Id = id + "." + leafId, Name = leafName, ParentId = id, Kind = TaxonomyNodeKind.Leaf, ExcludedFromBroadSelections = excluded };
                group.Children.Add(leaf); nodes.Add(leaf.Id, leaf);
            }
            nodes.Add(id, group); groups.Add(group);
            defaultLeaves[id] = id + "." + defaultLeaf;
        }
    }

    public TaxonomyNode? Find(string id) => nodes.GetValueOrDefault(id) ??
        (id.StartsWith(UncategorizedFromPrefix, StringComparison.OrdinalIgnoreCase) ? UncategorizedFrom(id[UncategorizedFromPrefix.Length..]) : null);
    public bool Contains(string id) => nodes.ContainsKey(id);
    public bool IsLeaf(string id) => nodes.TryGetValue(id, out var node) && node.Kind == TaxonomyNodeKind.Leaf;
    public bool IsGroup(string id) => nodes.TryGetValue(id, out var node) && node.Kind == TaxonomyNodeKind.Group;
    public IEnumerable<TaxonomyNode> AllNodes => nodes.Values;
    /// <summary>The leaf an NPC lands in when its group is known but no role evidence exists.</summary>
    public string DefaultLeafOf(string groupId) => defaultLeaves[groupId];
    public IReadOnlyList<TaxonomyNode> LeavesOf(string groupId) => nodes.TryGetValue(groupId, out var group) ? group.Children : [];

    public static string GroupIdOf(string id)
    {
        if (id.StartsWith(UncategorizedFromPrefix, StringComparison.OrdinalIgnoreCase)) return UncategorizedGroupId;
        var dot = id.IndexOf('.');
        return dot < 0 ? id : id[..dot];
    }

    /// <summary>Virtual folder under Uncategorized for one mod: "Uncategorized (from <i>Mod</i>)".</summary>
    public static TaxonomyNode UncategorizedFrom(string mod) => new()
    {
        Id = UncategorizedFromPrefix + mod, Name = Loc.F($"Uncategorized (from {mod})"), ParentId = UncategorizedGroupId, Kind = TaxonomyNodeKind.Virtual
    };

    /// <summary>Virtual nodes for every mod that has uncategorized NPCs in <paramref name="database"/>.</summary>
    public static IReadOnlyList<TaxonomyNode> UncategorizedNodes(NpcDatabase database) => database.Records
        .Where(npc => npc.IsHumanoid && npc.CategoryId == UncategorizedId).Select(npc => npc.SourceMod)
        .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).Select(UncategorizedFrom).ToList();

    /// <summary>Friendly English name for an overlay tag such as <c>race.nord</c>, <c>hold.whiterun</c>, <c>side.imperial</c>.</summary>
    public static string TagName(string tag) => tag switch
    {
        "follower" => Loc.T("Follower"), "spouse" => Loc.T("Can marry"), "named" => Loc.T("Named character"),
        "unique" => Loc.T("Unique"), "essential" => Loc.T("Cannot die"), "protected" => Loc.T("Protected"),
        "child" => Loc.T("Child"), "leveled" => Loc.T("Leveled (varies)"), "template" => Loc.T("Template"), "mixed" => Loc.T("Mixed groups"),
        _ when tag.StartsWith("race.", StringComparison.Ordinal) => Loc.T(TaggedNames.Race(tag[5..])),
        _ when tag.StartsWith("hold.", StringComparison.Ordinal) => Loc.T(TaggedNames.Hold(tag[5..])),
        "side.imperial" => Loc.T("Imperial"), "side.stormcloak" => Loc.T("Stormcloak"),
        _ => tag
    };

    private static class TaggedNames
    {
        public static string Race(string id) => id switch
        {
            "nord" => "Nord", "imperial" => "Imperial", "breton" => "Breton", "redguard" => "Redguard", "dark-elf" => "Dark Elf",
            "high-elf" => "High Elf", "wood-elf" => "Wood Elf", "orc" => "Orc", "khajiit" => "Khajiit", "argonian" => "Argonian",
            "elder" => "Elder", "snow-elf" => "Snow Elf", "varies" => "Race varies", _ => id
        };
        public static string Hold(string id) => id switch
        {
            "whiterun" => "Whiterun", "haafingar" => "Haafingar", "reach" => "The Reach", "eastmarch" => "Eastmarch", "rift" => "The Rift",
            "falkreath" => "Falkreath", "pale" => "The Pale", "hjaalmarch" => "Hjaalmarch", "winterhold" => "Winterhold",
            "orc-strongholds" => "Orc strongholds", "raven-rock" => "Raven Rock", _ => id
        };
    }
}
