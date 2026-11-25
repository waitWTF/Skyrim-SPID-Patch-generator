using System.Text;
using System.Text.Json;
using Mutagen.Bethesda;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Plugins.Records;
using Mutagen.Bethesda.Skyrim;
using Noggog;

namespace WearableDistributor;

/// <summary>What the classifier should make of one demo NPC (used by tests and the walkthrough).</summary>
public sealed record DemoExpectation(string CategoryId, CategoryStatus Status);

/// <summary>A generated demo game: an MO2-like instance with a synthetic load order.</summary>
public sealed class DemoGame
{
    public string Root { get; init; } = "";
    public string GameRoot => Path.Combine(Root, "Game");
    public string DataPath => Path.Combine(GameRoot, "Data");
    public string ModsPath => Path.Combine(Root, "mods");
    public string OverwritePath => Path.Combine(Root, "overwrite");
    public string ProfilePath => Path.Combine(Root, "profiles", "Default");
    public string PluginsTxt => Path.Combine(ProfilePath, "plugins.txt");
    public string ModlistTxt => Path.Combine(ProfilePath, "modlist.txt");
    public string ModOrganizerIni => Path.Combine(Root, "ModOrganizer.ini");
    public string ManifestPath => Path.Combine(Root, DemoGameGenerator.ManifestName);
    /// <summary>Load order (masters first).</summary>
    public IReadOnlyList<string> Plugins { get; init; } = [];
    /// <summary>Plugin file → MO2 mod folder name ("Base game" for the masters).</summary>
    public IReadOnlyDictionary<string, string> PluginMods { get; init; } = new Dictionary<string, string>();
    /// <summary>Expected category per demo NPC (humanoids only).</summary>
    public IReadOnlyDictionary<NpcKey, DemoExpectation> Expected { get; init; } = new Dictionary<NpcKey, DemoExpectation>();
    public int NpcCount { get; init; }
    public IReadOnlyList<string> DistributionFiles { get; init; } = [];

    /// <summary>Preferences that let <see cref="WearableScanService"/> scan the demo without a virtual file system.</summary>
    public AppPreferences ScanPreferences() => new() { DataPath = ModsPath, BaseGameDataPath = DataPath, PluginListPath = PluginsTxt };

    public string? ModOf(string plugin) => PluginMods.GetValueOrDefault(plugin);
}

/// <summary>
/// Writes a deterministic, fully synthetic Skyrim SE load order with Mutagen. Masters mimic the vanilla
/// structure by EditorID only (own FormIDs, own names, no game text); about 300 NPCs across the taxonomy;
/// three outfit mods with deliberately broken cases; two third-party _DISTR.ini files; MO2 folder layout.
/// </summary>
public static class DemoGameGenerator
{
    public const string ManifestName = "sspg-demo.json";
    public const string FolkPlugin = "DemoFollowersAndFolk.esp", RangerPlugin = "DemoRangerOutfits.esp", NoblePlugin = "DemoNobleWardrobe.esp", BanditPlugin = "DemoBanditArmors.esp";
    public const string FolkMod = "Demo Followers and Folk", RangerMod = "Demo Ranger Outfits", NobleMod = "Demo Noble Wardrobe", BanditMod = "Demo Bandit Armors";
    private const int Seed = 20261125;

    /// <summary>
    /// Creates the demo in <paramref name="targetDir"/>. An existing demo there is replaced; any other
    /// non-empty folder is refused so user files are never deleted.
    /// </summary>
    public static DemoGame Create(string targetDir)
    {
        var root = Path.GetFullPath(targetDir);
        if (Directory.Exists(root) && Directory.EnumerateFileSystemEntries(root).Any())
        {
            if (!File.Exists(Path.Combine(root, ManifestName)))
                throw new InvalidOperationException("The demo folder is not empty and is not an earlier demo game: " + root);
            Directory.Delete(root, true);
        }
        Directory.CreateDirectory(root);
        return new Builder(root).Build();
    }

    private sealed class Builder(string root)
    {
        private readonly Random random = new(Seed);
        private readonly Dictionary<NpcKey, DemoExpectation> expected = [];
        private readonly Dictionary<string, string> pluginMods = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> distributionFiles = [];
        private int npcCount;
        private SkyrimMod skyrim = null!;
        private readonly Dictionary<string, Keyword> keywords = [];
        private readonly Dictionary<string, Race> races = [];
        private readonly Dictionary<string, Faction> factions = [];
        private readonly Dictionary<string, Class> classes = [];
        private readonly Dictionary<string, CombatStyle> styles = [];
        private readonly Dictionary<string, VoiceType> voices = [];
        private readonly Dictionary<string, Outfit> outfits = [];
        private readonly Dictionary<string, Cell> cells = [];

        private static readonly string[] Starts = ["Al", "Bren", "Cor", "Dag", "Ei", "Fen", "Gar", "Hal", "Ing", "Jor", "Kel", "Lor", "Mar", "Nor", "Os", "Pel", "Ran", "Sig", "Tor", "Ul", "Val", "Wyn", "Ys", "Thal"];
        private static readonly string[] Ends = ["a", "ric", "wen", "dis", "mund", "lin", "eth", "ard", "ia", "or", "ulf", "ra", "iel", "ane"];

        public DemoGame Build()
        {
            var game = new DemoGame { Root = root };
            Directory.CreateDirectory(game.DataPath); Directory.CreateDirectory(game.OverwritePath); Directory.CreateDirectory(game.ProfilePath);
            BuildSkyrim(game);
            BuildDawnguard(game);
            BuildFolk(game);
            BuildRanger(game); BuildNoble(game); BuildBandit(game);
            pluginMods["Skyrim.esm"] = "Base game"; pluginMods["Dawnguard.esm"] = "Base game";
            var plugins = new List<string> { "Skyrim.esm", "Dawnguard.esm", RangerPlugin, NoblePlugin, BanditPlugin, FolkPlugin };
            WriteMo2(game, plugins);
            var result = new DemoGame
            {
                Root = root, Plugins = plugins, PluginMods = pluginMods, Expected = expected, NpcCount = npcCount, DistributionFiles = distributionFiles
            };
            WriteManifest(result);
            return result;
        }

        // ------------------------------------------------------------- helpers

        private static SkyrimMod NewMod(string fileName)
        {
            var mod = new SkyrimMod(ModKey.FromNameAndExtension(fileName), SkyrimRelease.SkyrimSE);
            if (fileName.EndsWith(".esm", StringComparison.OrdinalIgnoreCase)) mod.ModHeader.Flags |= SkyrimModHeader.HeaderFlag.Master;
            mod.ModHeader.Author = "SSPG demo generator";
            mod.ModHeader.Description = "Synthetic demo data generated by Skyrim SPID Patch Generator. Not game data.";
            return mod;
        }

        private string ProperName() => Starts[random.Next(Starts.Length)] + Ends[random.Next(Ends.Length)];
        private bool Coin(double p = 0.5) => random.NextDouble() < p;
        private T Pick<T>(IReadOnlyList<T> items) => items[random.Next(items.Count)];

        private bool skyrimWritten;
        private void Open(string id) { if (skyrimWritten) throw new InvalidOperationException("Demo master record created after Skyrim.esm was written: " + id); }
        private Keyword Kw(string id) { if (keywords.TryGetValue(id, out var k)) return k; Open(id); return keywords[id] = skyrim.Keywords.AddNew(id); }
        private Faction Fac(string id, bool vendor = false)
        {
            if (factions.TryGetValue(id, out var f)) return f;
            Open(id);
            f = skyrim.Factions.AddNew(id);
            if (vendor) f.Flags |= Faction.FactionFlag.Vendor;
            return factions[id] = f;
        }
        private Class Cls(string id) { if (classes.TryGetValue(id, out var c)) return c; Open(id); return classes[id] = skyrim.Classes.AddNew(id); }
        private CombatStyle Cs(string id) { if (styles.TryGetValue(id, out var c)) return c; Open(id); return styles[id] = skyrim.CombatStyles.AddNew(id); }
        private VoiceType Vt(string id) { if (voices.TryGetValue(id, out var v)) return v; Open(id); return voices[id] = skyrim.VoiceTypes.AddNew(id); }

        private Race NewRace(string id, bool playable, bool child = false, params string[] keywordIds)
        {
            var race = skyrim.Races.AddNew(id);
            race.Flags = (playable ? Race.Flag.Playable : 0) | (child ? Race.Flag.Child : 0);
            race.Keywords = keywordIds.Select(k => (IFormLinkGetter<IKeywordGetter>)Kw(k).ToLink()).ToExtendedList();
            return races[id] = race;
        }

        /// <summary>A vanilla-like outfit with one placeholder body piece (both sexes, all races).</summary>
        private Outfit VanillaOutfit(string id)
        {
            if (outfits.TryGetValue(id, out var existing)) return existing;
            Open(id);
            var addon = skyrim.ArmorAddons.AddNew(id + "AA");
            addon.BodyTemplate = new BodyTemplate { FirstPersonFlags = BipedObjectFlag.Body };
            addon.WorldModel = new GenderedItem<Model?>(new Model { File = $"demo\\base\\{id}_m.nif" }, new Model { File = $"demo\\base\\{id}_f.nif" });
            addon.Race.SetTo(races["DefaultRace"]);
            foreach (var race in races.Values.Where(r => r.Flags.HasFlag(Race.Flag.Playable))) addon.AdditionalRaces.Add(race.ToLink());
            var armor = skyrim.Armors.AddNew(id + "Body");
            armor.Name = "Demo clothes"; armor.BodyTemplate = new BodyTemplate { FirstPersonFlags = BipedObjectFlag.Body }; armor.Armature.Add(addon.ToLink());
            Placeholder(Path.Combine(root, "Game", "Data", "meshes", "demo", "base", id + "_m.nif"));
            Placeholder(Path.Combine(root, "Game", "Data", "meshes", "demo", "base", id + "_f.nif"));
            var outfit = skyrim.Outfits.AddNew(id);
            outfit.Items = new ExtendedList<IFormLinkGetter<IOutfitTargetGetter>> { new FormLink<IOutfitTargetGetter>(armor.FormKey) };
            return outfits[id] = outfit;
        }

        private sealed class Spec
        {
            public string EditorId = "", Name = "";
            public bool? Female;
            public string Race = "NordRace";
            public string? Class, Style, Voice, Outfit, Crime;
            public string[] Factions = [];
            public (string Id, sbyte Rank)[] Ranked = [];
            public NpcConfiguration.Flag Flags;
            public bool PcLevel; public short Level = 5;
            public IMajorRecordGetter? Template; public NpcConfiguration.TemplateFlag TemplateFlags;
            public string? Place;
            public int Copies = 1;
            public string? Expect; public CategoryStatus Status = CategoryStatus.Auto;
        }

        private Npc AddNpc(SkyrimMod mod, Spec spec, Func<string, IRaceGetter>? raceOf = null)
        {
            var npc = mod.Npcs.AddNew(spec.EditorId);
            if (spec.Name.Length > 0) npc.Name = spec.Name;
            var female = spec.Female ?? Coin(0.4);
            npc.Configuration.Flags = spec.Flags | (female ? NpcConfiguration.Flag.Female : 0);
            npc.Configuration.Level = spec.PcLevel ? new PcLevelMult { LevelMult = 1 } : new NpcLevel { Level = spec.Level };
            npc.Race.SetTo(raceOf?.Invoke(spec.Race) ?? races[spec.Race]);
            if (spec.Class is not null) npc.Class.SetTo(Cls(spec.Class));
            if (spec.Style is not null) npc.CombatStyle.SetTo(Cs(spec.Style));
            if (spec.Voice is not null) npc.Voice.SetTo(Vt(spec.Voice.Replace("{Sex}", female ? "Female" : "Male")));
            if (spec.Outfit is not null) npc.DefaultOutfit.SetTo(VanillaOutfit(spec.Outfit));
            foreach (var id in spec.Factions) npc.Factions.Add(new RankPlacement { Faction = Fac(id).ToLink(), Rank = 0 });
            foreach (var (id, rank) in spec.Ranked) npc.Factions.Add(new RankPlacement { Faction = Fac(id).ToLink(), Rank = rank });
            if (spec.Crime is not null) npc.CrimeFaction.SetTo(Fac(spec.Crime));
            if (spec.Template is not null) { npc.Template.SetTo(spec.Template.FormKey); npc.Configuration.TemplateFlags = spec.TemplateFlags; }
            if (spec.Place is not null) for (var i = 0; i < spec.Copies; i++) Place(mod, spec.Place, npc);
            npcCount++;
            if (spec.Expect is not null) expected[new NpcKey(mod.ModKey.FileName, npc.FormKey.ID)] = new DemoExpectation(spec.Expect, spec.Status);
            return npc;
        }

        private void Place(SkyrimMod mod, string location, INpcGetter npc)
        {
            var key = mod.ModKey.FileName + "|" + location;
            if (!cells.TryGetValue(key, out var cell))
            {
                cell = new Cell(mod.GetNextFormKey(), SkyrimRelease.SkyrimSE) { EditorID = "DemoCell" + location };
                var block = mod.Cells.Records.FirstOrDefault();
                if (block is null) { block = new CellBlock { BlockNumber = 0, GroupType = GroupTypeEnum.InteriorCellBlock }; mod.Cells.Records.Add(block); }
                var sub = block.SubBlocks.FirstOrDefault();
                if (sub is null) { sub = new CellSubBlock { BlockNumber = 0, GroupType = GroupTypeEnum.InteriorCellSubBlock }; block.SubBlocks.Add(sub); }
                sub.Cells.Add(cell); cells[key] = cell;
            }
            var placed = new PlacedNpc(mod.GetNextFormKey(), SkyrimRelease.SkyrimSE); placed.Base.SetTo(npc);
            cell.Persistent.Add(placed);
        }

        private LeveledNpc Lvln(SkyrimMod mod, string id, IEnumerable<IMajorRecordGetter> entries)
        {
            var list = mod.LeveledNpcs.AddNew(id);
            list.Entries = entries.Select(entry => new LeveledNpcEntry { Data = new LeveledNpcEntryData { Level = 1, Count = 1, Reference = new FormLink<INpcSpawnGetter>(entry.FormKey) } }).ToExtendedList();
            return list;
        }

        private static void Placeholder(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "SSPG demo placeholder mesh (not a real model)\n");
        }

        // ------------------------------------------------------------- Skyrim.esm (synthetic)

        private void BuildSkyrim(DemoGame game)
        {
            skyrim = NewMod("Skyrim.esm");
            foreach (var k in new[] { "ActorTypeNPC", "ActorTypeCreature", "ActorTypeAnimal", "Vampire", "ActorTypeUndead" }) Kw(k);
            NewRace("DefaultRace", false);
            string[] adults = ["NordRace", "ImperialRace", "BretonRace", "RedguardRace", "DarkElfRace", "HighElfRace", "WoodElfRace", "OrcRace", "KhajiitRace", "ArgonianRace"];
            foreach (var race in adults) NewRace(race, true, false, "ActorTypeNPC");
            NewRace("ElderRace", false, false, "ActorTypeNPC");
            NewRace("NordRaceVampire", false, false, "ActorTypeNPC", "Vampire", "ActorTypeUndead");
            NewRace("DarkElfRaceVampire", false, false, "ActorTypeNPC", "Vampire", "ActorTypeUndead");
            NewRace("ElderRaceVampire", false, false, "ActorTypeNPC", "Vampire", "ActorTypeUndead");
            NewRace("NordRaceChild", true, true, "ActorTypeNPC");
            NewRace("ImperialRaceChild", true, true, "ActorTypeNPC");
            NewRace("WolfRace", false, false, "ActorTypeCreature", "ActorTypeAnimal");
            Fac("ServicesWhiterunDemoGoods", true); Fac("ServicesRiftenDemoGoods", true); Fac("ServicesWindhelmDemoGoods", true);
            Fac("ServicesWhiterunDemoInn", true); Fac("ServicesRiftenDemoInn", true);

            var holds = new (string Town, string Crime, string GuardFaction, string Outfit, string Side, string City)[]
            {
                ("TownWhiterunFaction", "CrimeFactionWhiterun", "GuardFactionWhiterun", "GuardWhiterunOutfit", "Imperial", "Whiterun"),
                ("TownRiftenFaction", "CrimeFactionRift", "GuardFactionRiften", "GuardOutfitRift", "Imperial", "Riften"),
                ("TownWindhelmFaction", "CrimeFactionEastmarch", "GuardFactionWindhelm", "GuardWindhelmOutfit", "Sons", "Windhelm")
            };
            string[] humans = ["NordRace", "NordRace", "NordRace", "ImperialRace", "BretonRace", "RedguardRace", "DarkElfRace", "WoodElfRace", "KhajiitRace", "ArgonianRace", "OrcRace"];
            var townIndex = 0;
            (string Town, string Crime, string GuardFaction, string Outfit, string Side, string City) Hold() => holds[townIndex++ % holds.Length];
            var s = skyrim;

            // Townsfolk
            for (var i = 1; i <= 16; i++)
            {
                var h = Hold();
                AddNpc(s, new Spec { EditorId = $"Demo{h.City}Farmer{i:00}", Name = "Farmer", Race = Pick(humans), Class = "Farmer", Voice = "{Sex}Commoner",
                    Outfit = i % 2 == 0 ? "FarmClothesOutfit01" : "FarmClothesOutfit02", Factions = i % 3 == 0 ? ["JobFarmerFaction", h.Town, $"{h.City}DemoFarmFaction"] : ["JobFarmerFaction", h.Town],
                    Crime = h.Crime, Place = h.City, Expect = "townsfolk.farmers" });
            }
            for (var i = 1; i <= 8; i++)
            {
                var h = Hold();
                AddNpc(s, new Spec { EditorId = $"DemoHunter{i:00}", Name = "Hunter", Race = Pick(humans), Class = "CombatRanger", Outfit = "HunterOutfit01",
                    Factions = ["HunterFaction"], Place = "Wilderness", Expect = "townsfolk.hunters" });
            }
            for (var i = 1; i <= 8; i++)
            {
                var h = Hold();
                AddNpc(s, new Spec { EditorId = $"Demo{h.City}Miner{i:00}", Name = "Miner", Race = Pick(humans), Class = "Miner", Outfit = "MinerClothesOutfit01",
                    Factions = ["JobMinerFaction", h.Town, "DemoQuarryMinersFaction"], Crime = h.Crime, Place = h.City + "Mine", Expect = "townsfolk.miners" });
            }
            for (var i = 1; i <= 8; i++)
            {
                var h = Hold();
                AddNpc(s, new Spec { EditorId = $"Demo{h.City}Merchant{i:00}", Name = ProperName(), Race = Pick(humans), Class = i % 2 == 0 ? "VendorFood" : "VendorPawnbroker",
                    Outfit = "MerchantClothesOutfit01", Factions = ["JobMerchantFaction", h.Town, $"Services{h.City}DemoGoods"], Crime = h.Crime, Place = h.City, Expect = "townsfolk.merchants" });
            }
            for (var i = 1; i <= 4; i++)
            {
                var h = Hold();
                AddNpc(s, new Spec { EditorId = $"Demo{h.City}Smith{i:00}", Name = ProperName(), Race = Pick(humans), Class = "VendorBlacksmith",
                    Outfit = "BlacksmithOutfit01", Factions = ["JobBlacksmithFaction", h.Town], Crime = h.Crime, Place = h.City, Expect = "townsfolk.smiths" });
            }
            for (var i = 1; i <= 6; i++)
            {
                var city = i % 2 == 0 ? "Whiterun" : "Riften";
                AddNpc(s, new Spec { EditorId = $"Demo{city}Innkeeper{i:00}", Name = ProperName(), Race = Pick(humans), Class = "Citizen", Outfit = "BarkeepClothes01",
                    Factions = [i <= 2 ? "JobInnkeeperFaction" : "JobInnServer", $"Town{city}Faction", $"Services{city}DemoInn"], Crime = city == "Whiterun" ? "CrimeFactionWhiterun" : "CrimeFactionRift",
                    Place = city + "Inn", Expect = "townsfolk.innkeepers" });
            }
            for (var i = 1; i <= 4; i++)
                AddNpc(s, new Spec { EditorId = $"DemoBeggar{i:00}", Name = "Beggar", Race = Pick(humans), Class = "Beggar", Outfit = "BeggarOutfit",
                    Factions = ["FavorJobsBeggarsFaction", Hold().Town], Place = "Streets", Expect = "townsfolk.beggars" });
            for (var i = 1; i <= 10; i++)
            {
                var h = Hold();
                AddNpc(s, new Spec { EditorId = $"Demo{h.City}Citizen{i:00}", Name = "Citizen", Race = Pick(humans), Class = "Citizen", Voice = "{Sex}Commoner",
                    Outfit = "CommonerClothesDemoOutfit", Factions = [h.Town], Crime = h.Crime, Place = h.City, Expect = "townsfolk.commoners" });
            }
            // Clergy, nobility
            for (var i = 1; i <= 6; i++)
                AddNpc(s, new Spec { EditorId = $"DemoTemplePriest{i:00}", Name = "Priest", Race = Pick(humans), Class = "Priest", Outfit = "MonkOutfit",
                    Factions = ["JobPriestFaction", Hold().Town], Place = "Temple", Expect = "clergy.priests" });
            for (var i = 1; i <= 2; i++)
            {
                var h = holds[i - 1];
                AddNpc(s, new Spec { EditorId = $"Demo{h.City}Jarl", Name = "Jarl " + ProperName(), Race = "NordRace", Class = "Citizen", Outfit = "JarlClothesDemo",
                    Factions = ["JobJarlFaction", h.Town], Crime = h.Crime, Flags = NpcConfiguration.Flag.Unique | NpcConfiguration.Flag.Essential, Place = h.City + "Keep", Expect = "nobility.jarls" });
            }
            for (var i = 1; i <= 6; i++)
            {
                var female = i % 2 == 0;
                AddNpc(s, new Spec { EditorId = $"DemoNoble{(female ? "woman" : "man")}{i:00}", Name = female ? "Noblewoman" : "Nobleman", Female = female, Race = Pick(["NordRace", "ImperialRace", "BretonRace"]),
                    Voice = "{Sex}Condescending", Outfit = "FineClothesOutfit01", Place = "Manor", Expect = "nobility.nobles" });
            }
            // Children and elders
            for (var i = 1; i <= 8; i++)
                AddNpc(s, new Spec { EditorId = $"DemoChild{i:00}", Name = ProperName(), Race = i % 3 == 0 ? "ImperialRaceChild" : "NordRaceChild", Class = "Child", Voice = "{Sex}Child",
                    Outfit = "ChildOutfit01", Factions = [Hold().Town], Place = "Streets", Expect = "children.children" });
            for (var i = 1; i <= 2; i++)
                AddNpc(s, new Spec { EditorId = $"DemoElder{i:00}", Name = "Old " + ProperName(), Race = "ElderRace", Voice = "{Sex}OldKindly", Outfit = "TravelClothesDemoOutfit", Place = "Streets", Expect = "children.elders" });

            // Guards: 12 per hold
            foreach (var h in holds)
                for (var i = 1; i <= 12; i++)
                    AddNpc(s, new Spec { EditorId = $"Guard{h.City}{h.Side}{i:00}", Name = h.City + " Guard", Race = Pick(humans), Female = i % 5 == 0,
                        Class = h.Side == "Sons" ? "GuardSonsSkyrim" : "GuardImperial", Voice = "{Sex}Guard", Outfit = h.Outfit,
                        Factions = ["IsGuardFaction", "GuardDialogueFaction", h.GuardFaction, h.Side == "Sons" ? "CWSonsFaction" : "CWImperialFaction"], Crime = h.Crime,
                        Place = h.City, Expect = "guards." + (h.City switch { "Whiterun" => "whiterun", "Riften" => "rift", _ => "eastmarch" }) });
            // Soldiers
            for (var i = 1; i <= 10; i++)
                AddNpc(s, new Spec { EditorId = $"DemoCWSoldierImperial{i:00}", Name = "Imperial Soldier", Race = Pick(["NordRace", "ImperialRace", "BretonRace", "RedguardRace"]), Class = "SoldierImperialNotGuard",
                    Voice = "{Sex}Soldier", Outfit = "ArmorImperialLightOutfit", Factions = ["CWImperialFactionNPC", "CWImperialFaction", "CWDialogueSoldierFaction"], Crime = "CrimeFactionImperial",
                    Style = "csCWSoldierMelee", Place = "ImperialCamp", Expect = "soldiers.imperial" });
            for (var i = 1; i <= 10; i++)
                AddNpc(s, new Spec { EditorId = $"DemoCWSoldierSons{i:00}", Name = "Stormcloak Soldier", Race = "NordRace", Class = "SoldierSonsSkyrimNotGuard",
                    Voice = "{Sex}Soldier", Outfit = "ArmorStormcloakOutfit", Factions = ["CWSonsFactionNPC", "CWSonsFaction", "CWDialogueSoldierFaction"], Crime = "CrimeFactionSons",
                    Style = "csCWSoldierMelee", Place = "StormcloakCamp", Expect = "soldiers.stormcloaks" });

            // Bandits: leaves → SubChar lists → LChar list → placed Lvl templates (the vanilla chain shape).
            var banditRoles = new (string Role, string Leaf, string Class, string Style, string Outfit, string Name)[]
            {
                ("Melee1H", "warriors", "EncClassBanditMelee", "csHumanMeleeLvl1", "BanditArmorMeleeNoShieldOutfit", "Bandit"),
                ("Missile", "archers", "EncClassBanditMissile", "csHumanMissile", "BanditArmorMissileOutfit", "Bandit"),
                ("Wizard", "mages", "EncClassBanditWizard", "csHumanMagic", "BanditMageOutfit", "Bandit"),
                ("Boss", "bosses", "CombatWarrior2H", "csHumanBoss2H", "BanditArmorHeavyBossOutfit", "Bandit Chief")
            };
            var leveledTemplate = NpcConfiguration.TemplateFlag.Traits | NpcConfiguration.TemplateFlag.Stats | NpcConfiguration.TemplateFlag.Factions |
                NpcConfiguration.TemplateFlag.AIData | NpcConfiguration.TemplateFlag.BaseData | NpcConfiguration.TemplateFlag.Inventory | NpcConfiguration.TemplateFlag.Keywords;
            foreach (var role in banditRoles)
            {
                var subs = new List<IMajorRecordGetter>();
                for (var tier = 1; tier <= 2; tier++)
                {
                    var leaves = new List<IMajorRecordGetter>();
                    foreach (var race in new[] { "NordRace", "RedguardRace", "WoodElfRace" })
                    {
                        var female = Coin(0.3);
                        leaves.Add(AddNpc(s, new Spec { EditorId = $"EncBandit0{tier}{role.Role}{race.Replace("Race", "")}{(female ? "F" : "M")}", Name = role.Name, Female = female, Race = race,
                            Class = role.Class, Style = role.Style, Voice = female ? null : "MaleBandit", Outfit = role.Outfit, Factions = ["BanditFaction"], Level = (short)(tier * 6),
                            Expect = "bandits." + role.Leaf }));
                    }
                    subs.Add(Lvln(s, $"SubCharBandit0{tier}{role.Role}", leaves));
                }
                var lchar = Lvln(s, $"LCharBandit{role.Role}", subs);
                AddNpc(s, new Spec { EditorId = $"LvlBandit{role.Role}", Template = lchar, TemplateFlags = leveledTemplate,
                    Place = "BanditCamp", Copies = role.Leaf == "bosses" ? 1 : 4, Expect = "bandits." + role.Leaf });
                AddNpc(s, new Spec { EditorId = $"LvlBandit{role.Role}Ambush", Template = lchar, TemplateFlags = leveledTemplate,
                    Place = "RoadAmbush", Expect = "bandits." + role.Leaf });
            }
            // Forsworn
            var forswornRoles = new (string Role, string Leaf, string Class, string Style, string Outfit)[]
            {
                ("Melee1H", "warriors", "EncClassForsworn", "csForswornMelee1H", "ForswornArmorMeleeOutfit"),
                ("Missile", "archers", "EncClassForswornMissile", "csForswornMissile", "ForswornArmorMissileOutfit"),
                ("Shaman", "shamans", "EncClassForswornShaman", "csForswornMagic", "ForswornArmorMagicOutfit")
            };
            foreach (var role in forswornRoles)
            {
                var leaves = new List<IMajorRecordGetter>();
                foreach (var race in new[] { "BretonRace", "BretonRace", "NordRace", "RedguardRace" })
                    leaves.Add(AddNpc(s, new Spec { EditorId = $"EncForsworn{role.Role}{race.Replace("Race", "")}{leaves.Count + 1:00}", Name = "Forsworn", Race = race, Class = role.Class,
                        Style = role.Style, Voice = "{Sex}Forsworn", Outfit = role.Outfit, Factions = ["ForswornFaction"], Expect = "forsworn." + role.Leaf }));
                var list = Lvln(s, $"LCharForsworn{role.Role}", leaves);
                AddNpc(s, new Spec { EditorId = $"LvlForsworn{role.Role}", Template = list, TemplateFlags = leveledTemplate, Place = "ForswornCamp", Copies = 3,
                    Expect = "forsworn." + role.Leaf });
            }
            // Vampires
            var vampireLeaves = new List<IMajorRecordGetter>();
            for (var i = 1; i <= 6; i++)
                vampireLeaves.Add(AddNpc(s, new Spec { EditorId = $"EncVampire0{i}{(i % 2 == 0 ? "DarkElf" : "Nord")}", Name = "Vampire", Race = i % 2 == 0 ? "DarkElfRaceVampire" : "NordRaceVampire",
                    Class = "EncClassVampire", Style = "csVampireMelee1H", Outfit = "vampireOutfit", Factions = ["VampireFaction"], Expect = "vampires.common" }));
            AddNpc(s, new Spec { EditorId = "LvlVampire", Template = Lvln(s, "LCharVampire01", vampireLeaves), TemplateFlags = leveledTemplate, Place = "VampireLair", Copies = 3, Expect = "vampires.common" });
            AddNpc(s, new Spec { EditorId = "EncVampireElder01", Name = "Vampire", Race = "ElderRaceVampire", Class = "EncClassVampire", Outfit = "vampireOutfit", Factions = ["VampireFaction"], Place = "VampireLair", Expect = "vampires.common" });
            var bosses = new List<IMajorRecordGetter>();
            for (var i = 1; i <= 2; i++)
                bosses.Add(AddNpc(s, new Spec { EditorId = $"EncVampireBoss0{i}", Name = "Master Vampire", Race = "NordRaceVampire", Class = "CombatWarrior2H", Style = "csVampireBoss",
                    Outfit = "VampireArmorBossOutfit", Factions = ["VampireFaction"], Expect = "vampires.masters" }));
            AddNpc(s, new Spec { EditorId = "LvlVampireBoss", Template = Lvln(s, "LCharVampireBoss", bosses), TemplateFlags = leveledTemplate, Place = "VampireLair", Expect = "vampires.masters" });
            // Mages, Thalmor
            for (var i = 1; i <= 6; i++)
                AddNpc(s, new Spec { EditorId = $"EncWarlockNecromancer{i:00}", Name = "Necromancer", Race = Pick(humans), Class = "CombatMageNecro", Outfit = "NecromancerOutfit",
                    Factions = ["NecromancerFaction"], Place = "Crypt", Expect = "mages.necromancers" });
            for (var i = 1; i <= 6; i++)
                AddNpc(s, new Spec { EditorId = $"EncThalmor{(i % 2 == 0 ? "Wizard" : "Melee")}{i:00}", Name = "Thalmor Justiciar", Race = "HighElfRace",
                    Class = i % 2 == 0 ? "EncClassThalmorWizard" : "EncClassThalmorMelee", Outfit = "ThalmorOutfit01", Factions = ["ThalmorFaction"], Place = "Embassy", Expect = "hostile.thalmor" });
            // Followers, housecarls, uniques
            for (var i = 1; i <= 4; i++)
                AddNpc(s, new Spec { EditorId = $"DemoFollower{ProperName()}", Name = ProperName(), Race = Pick(humans), Class = "CombatWarrior1H", PcLevel = true,
                    Flags = NpcConfiguration.Flag.Unique | NpcConfiguration.Flag.Essential, Outfit = "FarmClothesOutfit01",
                    Ranked = [("PotentialFollowerFaction", 0), ("CurrentFollowerFaction", -1), ("PotentialMarriageFaction", 0)], Place = "Tavern", Expect = "followers.vanilla" });
            for (var i = 1; i <= 2; i++)
                AddNpc(s, new Spec { EditorId = $"Housecarl{holds[i - 1].City}Demo", Name = ProperName(), Race = "NordRace", Class = "CombatWarrior1H",
                    Flags = NpcConfiguration.Flag.Unique | NpcConfiguration.Flag.Protected, Outfit = "ArmorSteelHousecarlOutfit",
                    Ranked = [("JobHousecarlFaction", 0), ("PlayerHousecarlFaction", 0), ($"Housecarl{holds[i - 1].City}CrimeFaction", 0), ("PotentialFollowerFaction", 0), ("PotentialMarriageFaction", 0)],
                    Place = holds[i - 1].City + "Keep", Expect = "followers.housecarls" });
            for (var i = 1; i <= 6; i++)
                AddNpc(s, new Spec { EditorId = $"DemoUnique{ProperName()}{i}", Name = ProperName(), Race = Pick(humans), Class = "CombatWarrior1H",
                    Flags = NpcConfiguration.Flag.Unique | (i <= 3 ? NpcConfiguration.Flag.Essential : 0), Crime = Hold().Crime, Outfit = "TravelClothesDemoOutfit",
                    Place = "Streets", Expect = i <= 3 ? "unique.story" : "unique.named" });
            // Special and non-humanoid records
            AddNpc(s, new Spec { EditorId = "NordMalePreset01", Female = false, Flags = NpcConfiguration.Flag.IsCharGenFacePreset, Expect = "special.presets" });
            AddNpc(s, new Spec { EditorId = "DemoConjuredSpirit", Name = "Spirit Warrior", Flags = NpcConfiguration.Flag.Summonable, Class = "CombatWarrior1H", Expect = "special.summoned" });
            AddNpc(s, new Spec { EditorId = "DemoWolf", Name = "Wolf", Race = "WolfRace", Place = "Wilderness" });

            // Records the later demo plugins link to must exist before the master is written.
            Cls("CombatSpellsword"); Cls("CombatRanger"); Cls("CombatWarrior1H"); Vt("FemaleYoungEager"); Vt("FemaleChild");
            skyrim.WriteToBinary(Path.Combine(game.DataPath, "Skyrim.esm"));
            skyrimWritten = true;
        }

        // ------------------------------------------------------------- Dawnguard.esm (synthetic)

        private void BuildDawnguard(DemoGame game)
        {
            var dg = NewMod("Dawnguard.esm");
            var volkihar = dg.Factions.AddNew("DLC1VampireFaction"); var dawnguard = dg.Factions.AddNew("DLC1DawnguardFaction"); var thralls = dg.Factions.AddNew("DLC1ThrallFaction");
            void Add(string edid, string name, string race, Faction faction, string? cls, string expect)
            {
                var npc = dg.Npcs.AddNew(edid); npc.Name = name; npc.Race.SetTo(races[race]);
                npc.Configuration.Flags = Coin(0.4) ? NpcConfiguration.Flag.Female : 0;
                npc.Factions.Add(new RankPlacement { Faction = faction.ToLink(), Rank = 0 });
                if (cls is not null) npc.Class.SetTo(Cls(cls));
                Place(dg, "Castle", npc); npcCount++;
                expected[new NpcKey(dg.ModKey.FileName, npc.FormKey.ID)] = new DemoExpectation(expect, CategoryStatus.Auto);
            }
            for (var i = 1; i <= 6; i++) Add($"DLC1LvlVampireDemo{i:00}", "Volkihar Vampire", i % 2 == 0 ? "DarkElfRaceVampire" : "NordRaceVampire", volkihar, "CombatSpellsword", "vampires.volkihar");
            for (var i = 1; i <= 6; i++) Add($"DLC1LvlDawnguardDemo{i:00}", "Dawnguard", Pick(["NordRace", "RedguardRace", "ImperialRace"]), dawnguard, "CombatWarrior1H", "dawnguard.members");
            for (var i = 1; i <= 2; i++) Add($"DLC1DemoThrall{i:00}", "Vampire's Thrall", "BretonRace", thralls, null, "vampires.thralls");
            dg.WriteToBinary(Path.Combine(game.DataPath, "Dawnguard.esm"));
        }

        // ------------------------------------------------------------- modded NPC plugin

        private void BuildFolk(DemoGame game)
        {
            var mod = NewMod(FolkPlugin);
            Race R(string id) => races[id];
            var traderServices = mod.Factions.AddNew("ServicesMDFTraders"); traderServices.Flags |= Faction.FactionFlag.Vendor;
            var ownFaction = mod.Factions.AddNew("MDF_TravellersFaction");
            void Add(Spec spec, Faction? extra = null)
            {
                spec.Place = "Crossroads";
                var npc = AddNpc(mod, spec, R);
                if (extra is not null) npc.Factions.Add(new RankPlacement { Faction = extra.ToLink(), Rank = 0 });
            }
            // Ambiguous: custom-framework followers (no vanilla faction) → suggestion "Modded Followers".
            for (var i = 1; i <= 2; i++)
                Add(new Spec { EditorId = $"MDF_{ProperName()}Follower", Name = ProperName(), Female = true, Class = "CombatSpellsword", Voice = "FemaleYoungEager", PcLevel = true,
                    Flags = NpcConfiguration.Flag.Unique | NpcConfiguration.Flag.Essential, Expect = "followers.modded", Status = CategoryStatus.Suggested }, ownFaction);
            // Ambiguous: named like hunters only → suggestion "Hunters".
            for (var i = 1; i <= 2; i++)
                Add(new Spec { EditorId = $"MDF_WoodsHunter{i:00}", Name = ProperName() + " the Hunter", Race = "WoodElfRace", Class = "CombatRanger", Expect = "townsfolk.hunters", Status = CategoryStatus.Suggested });
            // Ambiguous: traders with a vendor faction from the mod → suggestion "Merchants".
            for (var i = 1; i <= 2; i++)
                Add(new Spec { EditorId = $"MDF_Trader{i:00}", Name = ProperName(), Race = "KhajiitRace", Class = "CombatWarrior1H", Expect = "townsfolk.merchants", Status = CategoryStatus.Suggested }, traderServices);
            // Ambiguous: brigands with a bow → suggestion "Bandit Archers".
            for (var i = 1; i <= 2; i++)
                Add(new Spec { EditorId = $"MDF_Brigand{i:00}", Name = "Brigand", Race = "RedguardRace", Class = "CombatWarrior1H", Style = "csHumanMissile", Expect = "bandits.archers", Status = CategoryStatus.Suggested });
            // No usable evidence → plain Uncategorized.
            for (var i = 1; i <= 2; i++)
                Add(new Spec { EditorId = $"MDF_Wanderer{i:00}", Name = "Wanderer", Race = "ImperialRace", Class = "CombatWarrior1H", Expect = TaxonomyTree.UncategorizedId, Status = CategoryStatus.Uncategorized });
            // Clear: modded NPCs using vanilla factions.
            for (var i = 1; i <= 2; i++)
                Add(new Spec { EditorId = $"MDF_Farmhand{i:00}", Name = "Farmhand", Class = "Farmer", Factions = ["JobFarmerFaction", "TownWhiterunFaction"], Crime = "CrimeFactionWhiterun", Expect = "townsfolk.farmers" });
            for (var i = 1; i <= 2; i++)
                Add(new Spec { EditorId = $"MDF_Sellsword{i:00}", Name = ProperName(), Class = "CombatWarrior1H", Flags = NpcConfiguration.Flag.Unique | NpcConfiguration.Flag.Protected,
                    Ranked = [("PotentialFollowerFaction", 0), ("CurrentFollowerFaction", -1)], Expect = "followers.modded" });
            Add(new Spec { EditorId = "MDF_StreetChild", Name = ProperName(), Race = "NordRaceChild", Class = "Child", Voice = "FemaleChild", Female = true, Expect = "children.children" });
            mod.WriteToBinary(Path.Combine(ModFolder(FolkMod, FolkPlugin), FolkPlugin));
        }

        private string ModFolder(string mod, string plugin)
        {
            var folder = Path.Combine(root, "mods", mod);
            Directory.CreateDirectory(folder);
            pluginMods[plugin] = mod;
            File.WriteAllText(Path.Combine(folder, "meta.ini"), "[General]\nmodid=0\nversion=1.0.0\ninstallationFile=\ncomments=SSPG synthetic demo mod\n");
            return folder;
        }

        // ------------------------------------------------------------- outfit mods

        private sealed record Piece(string EditorId, string Name, BipedObjectFlag Slots, bool Male = true, bool Female = true, bool BeastRaces = true);

        private Dictionary<string, Armor> Pieces(SkyrimMod mod, string modName, IEnumerable<Piece> pieces)
        {
            var folder = ModFolder(modName, mod.ModKey.FileName);
            var result = new Dictionary<string, Armor>();
            var human = races.Where(r => r.Value.Flags.HasFlag(Race.Flag.Playable) && !r.Value.Flags.HasFlag(Race.Flag.Child)).Select(r => r.Key).ToList();
            foreach (var piece in pieces)
            {
                var addon = mod.ArmorAddons.AddNew(piece.EditorId + "AA");
                addon.BodyTemplate = new BodyTemplate { FirstPersonFlags = piece.Slots };
                var stem = $"demo\\{mod.ModKey.Name}\\{piece.EditorId}";
                addon.WorldModel = new GenderedItem<Model?>(piece.Male ? new Model { File = stem + "_m.nif" } : null, piece.Female ? new Model { File = stem + "_f.nif" } : null);
                if (piece.Male) Placeholder(Path.Combine(folder, "meshes", "demo", mod.ModKey.Name, piece.EditorId + "_m.nif"));
                if (piece.Female) Placeholder(Path.Combine(folder, "meshes", "demo", mod.ModKey.Name, piece.EditorId + "_f.nif"));
                var covered = human.Where(r => piece.BeastRaces || r is not "KhajiitRace" and not "ArgonianRace").ToList();
                addon.Race.SetTo(races[covered[0]]);
                foreach (var race in covered.Skip(1)) addon.AdditionalRaces.Add(races[race].ToLink());
                var armor = mod.Armors.AddNew(piece.EditorId);
                armor.Name = piece.Name; armor.BodyTemplate = new BodyTemplate { FirstPersonFlags = piece.Slots, ArmorType = ArmorType.Clothing };
                armor.Armature.Add(addon.ToLink()); armor.Value = 25; armor.Weight = 2;
                result[piece.EditorId] = armor;
            }
            return result;
        }

        private static Outfit OutfitOf(SkyrimMod mod, string id, params Armor[] items)
        {
            var outfit = mod.Outfits.AddNew(id);
            outfit.Items = items.Select(item => (IFormLinkGetter<IOutfitTargetGetter>)new FormLink<IOutfitTargetGetter>(item.FormKey)).ToExtendedList();
            return outfit;
        }

        private void BuildRanger(DemoGame game)
        {
            var mod = NewMod(RangerPlugin);
            var p = Pieces(mod, RangerMod,
            [
                new("DemoRangerHood", "Ranger Hood", BipedObjectFlag.Hair | BipedObjectFlag.Head),
                new("DemoRangerJerkin", "Ranger Jerkin", BipedObjectFlag.Body),
                new("DemoRangerBoots", "Ranger Boots", BipedObjectFlag.Feet),
                new("DemoRangerGloves", "Ranger Gloves", BipedObjectFlag.Hands),
                // Broken on purpose: only a female model exists.
                new("DemoRangerHuntressCorset", "Huntress Corset", BipedObjectFlag.Body, Male: false)
            ]);
            var outfit = OutfitOf(mod, "DemoRangerOutfit", p["DemoRangerHood"], p["DemoRangerJerkin"], p["DemoRangerBoots"], p["DemoRangerGloves"]);
            OutfitOf(mod, "DemoRangerHuntressOutfit", p["DemoRangerHood"], p["DemoRangerHuntressCorset"], p["DemoRangerBoots"]);
            var folder = Path.Combine(root, "mods", RangerMod);
            mod.WriteToBinary(Path.Combine(folder, RangerPlugin));
            Distr(Path.Combine(folder, "DemoRangerOutfits_DISTR.ini"),
                "; Demo Ranger Outfits - third-party distribution (synthetic demo)\n" +
                $"Outfit = 0x{outfit.FormKey.ID:X}~{RangerPlugin}|NONE|HunterFaction|NONE|-U|NONE|60\n" +
                $"Item = 0x{p["DemoRangerGloves"].FormKey.ID:X}~{RangerPlugin}|NONE|JobFarmerFaction|NONE|NONE|1|10\n");
        }

        private void BuildNoble(DemoGame game)
        {
            var mod = NewMod(NoblePlugin);
            var p = Pieces(mod, NobleMod,
            [
                new("DemoNobleDoublet", "Velvet Doublet", BipedObjectFlag.Body),
                new("DemoNobleGown", "Silk Gown", BipedObjectFlag.Body),
                new("DemoNobleCoat", "Fur-trimmed Coat", BipedObjectFlag.Body),
                new("DemoNobleShoes", "Fine Shoes", BipedObjectFlag.Feet),
                new("DemoNobleCirclet", "Silver Circlet", BipedObjectFlag.Circlet)
            ]);
            OutfitOf(mod, "DemoNobleOutfit", p["DemoNobleDoublet"], p["DemoNobleShoes"], p["DemoNobleCirclet"]);
            OutfitOf(mod, "DemoNobleGownOutfit", p["DemoNobleGown"], p["DemoNobleShoes"]);
            // Broken on purpose: two pieces on the body slot.
            OutfitOf(mod, "DemoNobleLayeredOutfit", p["DemoNobleDoublet"], p["DemoNobleCoat"], p["DemoNobleShoes"]);
            // Broken on purpose: no items at all.
            OutfitOf(mod, "DemoNobleEmptyOutfit");
            mod.WriteToBinary(Path.Combine(root, "mods", NobleMod, NoblePlugin));
        }

        private void BuildBandit(DemoGame game)
        {
            var mod = NewMod(BanditPlugin);
            var p = Pieces(mod, BanditMod,
            [
                // Broken on purpose: no Khajiit or Argonian coverage.
                new("DemoBanditPlate", "Scrap Plate", BipedObjectFlag.Body, BeastRaces: false),
                new("DemoBanditHelm", "Scrap Helm", BipedObjectFlag.Hair | BipedObjectFlag.Head, BeastRaces: false),
                new("DemoBanditLeather", "Patched Leathers", BipedObjectFlag.Body),
                new("DemoBanditBracers", "Patched Bracers", BipedObjectFlag.Hands)
            ]);
            OutfitOf(mod, "DemoBanditPlateOutfit", p["DemoBanditPlate"], p["DemoBanditHelm"]);
            OutfitOf(mod, "DemoBanditLeatherOutfit", p["DemoBanditLeather"], p["DemoBanditBracers"]);
            var folder = Path.Combine(root, "mods", BanditMod);
            mod.WriteToBinary(Path.Combine(folder, BanditPlugin));
            Distr(Path.Combine(folder, "DemoBanditArmors_DISTR.ini"),
                "; Demo Bandit Armors - third-party distribution (synthetic demo)\n" +
                "Outfit = DemoBanditPlateOutfit|NONE|EncClassBanditMelee|NONE|-U/-C|NONE|40\n" +
                "Outfit = DemoBanditLeatherOutfit|NONE|BanditFaction|NONE|-U/-C|NONE|25\n");
        }

        private void Distr(string path, string text) { File.WriteAllText(path, text); distributionFiles.Add(path); }

        // ------------------------------------------------------------- MO2 layout + manifest

        private void WriteMo2(DemoGame game, List<string> plugins)
        {
            File.WriteAllBytes(Path.Combine(game.GameRoot, "SkyrimSE.exe"), []);
            File.WriteAllText(Path.Combine(game.ModOrganizerIni),
                "[General]\n" +
                "gameName=Skyrim Special Edition\n" +
                $"gamePath=@ByteArray({game.GameRoot.Replace("\\", "\\\\")})\n" +
                "selected_profile=@ByteArray(Default)\n" +
                "version=2.5.2\n" +
                "first_start=false\n\n" +
                "[Settings]\n" +
                "; base_directory defaults to this folder: mods/, profiles/, overwrite/\n");
            var header = "# This file was automatically generated by Mod Organizer.\n";
            File.WriteAllText(game.ModlistTxt, header + string.Join("\n", new[] { FolkMod, BanditMod, NobleMod, RangerMod }.Select(m => "+" + m)) + "\n*DLC: Dawnguard\n");
            File.WriteAllText(game.PluginsTxt, header + string.Join("\n", plugins.Where(p => p.EndsWith(".esp", StringComparison.OrdinalIgnoreCase)).Select(p => "*" + p)) + "\n");
            File.WriteAllText(Path.Combine(game.ProfilePath, "loadorder.txt"), header + string.Join("\n", plugins) + "\n");
            File.WriteAllText(Path.Combine(game.ProfilePath, "settings.ini"), "[General]\nLocalSaves=false\nLocalSettings=false\nAutomaticArchiveInvalidation=false\n");
            File.WriteAllText(Path.Combine(root, "README.txt"),
                "Skyrim SPID Patch Generator - demo game\n\n" +
                "Everything here is synthetic and generated by the app (sspg demo). It contains no game data:\n" +
                "the masters only reuse a few record names (EditorIDs) so that the app recognises the structure.\n" +
                "It cannot be played. Delete this folder at any time.\n");
        }

        private void WriteManifest(DemoGame game)
        {
            var manifest = new Dictionary<string, object>
            {
                ["generator"] = "SSPG demo game", ["schemaVersion"] = 1, ["seed"] = Seed, ["npcCount"] = game.NpcCount,
                ["plugins"] = game.Plugins, ["pluginMods"] = game.PluginMods,
                ["expected"] = game.Expected.OrderBy(pair => pair.Key).ToDictionary(pair => pair.Key.ToString(), pair => pair.Value.CategoryId + " (" + pair.Value.Status + ")")
            };
            var json = JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(game.ManifestPath, json, new UTF8Encoding(false));
        }
    }
}
