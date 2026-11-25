namespace WearableDistributor;

/// <summary>Where a signal is looked for on an NPC.</summary>
public enum SignalSource
{
    Faction, Class, Keyword, Race, Voice, CombatStyle, Outfit,
    /// <summary>Leveled lists in the template chain (<c>LCharBanditMissile</c>).</summary>
    LeveledList,
    /// <summary>The NPC's own EditorID or any EditorID in its template chain (SPID string filters see both).</summary>
    EditorIdOrTemplate,
    /// <summary>A camel-case word of the own or template EditorID (lower case pattern).</summary>
    EditorIdToken,
    /// <summary>A word of the display name (lower case pattern).</summary>
    NameToken,
    Package,
    /// <summary>A word in the origin plugin's file name (mods only).</summary>
    PluginToken,
    /// <summary>A faction with vendor data whose EditorID matches.</summary>
    VendorFaction
}

/// <summary>
/// Group = counts for the group only; Role = picks the leaf and names the group only when nothing else does (×0.5);
/// Both = names the leaf and the group; Hint = picks the leaf only.
/// </summary>
public enum SignalStage { Group, Role, Both, Hint }

/// <param name="Pattern">EditorID, or a glob with <c>*</c>; lower-case word for token sources. Case-insensitive.</param>
/// <param name="Target">Group id (<c>bandits</c>) for Group signals, otherwise a leaf id (<c>bandits.archers</c>).</param>
/// <param name="Because">Plain English shown in the details panel ("In the Bandits group").</param>
/// <param name="Family">Signals sharing a family count once per NPC (the strongest one).</param>
/// <param name="ModTarget">Leaf used instead when the NPC comes from a mod (vanilla follower faction → Modded Followers).</param>
public sealed record TaxonomySignal(SignalSource Source, string Pattern, string Target, double Weight, SignalStage Stage, string Because,
    string? Family = null, string? ModTarget = null);

/// <summary>Multiplies the scores of <paramref name="Group"/> by (1 − P) when the NPC has the signal.</summary>
public sealed record TaxonomyPenalty(SignalSource Source, string Pattern, string Group, double P, string Because);

/// <summary>
/// The evidence tables of docs/research/04-npc-taxonomy.md §1.2 and §3.3, keyed by EditorID so that modded
/// masters and the demo game match too. Add modded factions here (or construct a table with extra rows).
/// </summary>
public sealed class TaxonomySignalTable
{
    public IReadOnlyList<TaxonomySignal> Signals { get; }
    public IReadOnlyList<TaxonomyPenalty> Penalties { get; }
    /// <summary>Hold crime faction EditorID → hold tag id.</summary>
    public IReadOnlyDictionary<string, string> HoldCrimeFactions { get; }

    public TaxonomySignalTable(IEnumerable<TaxonomySignal> signals, IEnumerable<TaxonomyPenalty> penalties, IReadOnlyDictionary<string, string>? holds = null)
    {
        Signals = signals.ToList(); Penalties = penalties.ToList(); HoldCrimeFactions = holds ?? Holds;
    }

    private static TaxonomySignalTable? defaultTable;
    public static TaxonomySignalTable Default => defaultTable ??= new(BuildSignals(), BuildPenalties());

    /// <summary>A copy of this table with extra rows (e.g. learned or modded factions).</summary>
    public TaxonomySignalTable With(IEnumerable<TaxonomySignal> extra) => new(Signals.Concat(extra), Penalties, HoldCrimeFactions);

    // Defaults from 04 §3.3.
    private const double Defining = 0.85, Secondary = 0.45, SpecificClass = 0.75, GenericClass = 0.10, Lvln = 0.80, Outfit = 0.50,
        Prefix = 0.60, Token = 0.35, NameWord = 0.30, Package = 0.15, PluginWord = 0.20;

    private static readonly Dictionary<string, string> Holds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["CrimeFactionWhiterun"] = "whiterun", ["CrimeFactionHaafingar"] = "haafingar", ["CrimeFactionReach"] = "reach",
        ["CrimeFactionEastmarch"] = "eastmarch", ["CrimeFactionRift"] = "rift", ["CrimeFactionFalkreath"] = "falkreath",
        ["CrimeFactionPale"] = "pale", ["CrimeFactionHjaalmarch"] = "hjaalmarch", ["CrimeFactionWinterhold"] = "winterhold",
        ["CrimeFactionOrcs"] = "orc-strongholds", ["DLC2CrimeRavenRockFaction"] = "raven-rock"
    };

    private static List<TaxonomySignal> BuildSignals()
    {
        var s = new List<TaxonomySignal>();
        void Add(SignalSource source, string pattern, string target, double weight, SignalStage stage, string because, string? family = null, string? modTarget = null) =>
            s.Add(new TaxonomySignal(source, pattern, target, weight, stage, because, family, modTarget));
        void Fac(string p, string t, double w, SignalStage st, string b, string? fam = null, string? mod = null) => Add(SignalSource.Faction, p, t, w, st, b, fam, mod);
        void Cls(string p, string t, double w, SignalStage st, string b) => Add(SignalSource.Class, p, t, w, st, b);
        void Out(string p, string t, SignalStage st, string b, double w = Outfit) => Add(SignalSource.Outfit, p, t, w, st, b, "outfit:" + t);
        void Lvl(string p, string t, SignalStage st, string b, double w = Lvln) => Add(SignalSource.LeveledList, p, t, w, st, b, "lvln:" + t);
        void Edid(string p, string t, SignalStage st, string b, double w = Prefix) => Add(SignalSource.EditorIdOrTemplate, p, t, w, st, b, "edid:" + t);
        void Tok(string p, string t, SignalStage st, string b, double w = Token) => Add(SignalSource.EditorIdToken, p, t, w, st, b, "edid:" + t);
        void Name(string p, string t, SignalStage st, string b, double w = NameWord) => Add(SignalSource.NameToken, p, t, w, st, b, "name:" + t);
        void Voice(string p, string t, double w, SignalStage st, string b) => Add(SignalSource.Voice, p, t, w, st, b, "voice:" + t);
        void Cs(string p, string t, double w, SignalStage st, string b) => Add(SignalSource.CombatStyle, p, t, w, st, b, "cs:" + t);
        void Pkg(string p, string t, string b) => Add(SignalSource.Package, p, t, Package, SignalStage.Both, b, "pkg:" + t);
        const SignalStage G = SignalStage.Group, R = SignalStage.Role, B = SignalStage.Both, H = SignalStage.Hint;

        // A. Townsfolk: roles name the group (no group-wide faction exists).
        Fac("Town*Faction", "townsfolk", Secondary, G, "Lives in a town or village");
        Cls("Citizen", "townsfolk.commoners", GenericClass * 3, B, "Has the citizen class");
        Voice("MaleCommoner", "townsfolk.commoners", 0.2, B, "Speaks like a commoner"); Voice("FemaleCommoner", "townsfolk.commoners", 0.2, B, "Speaks like a commoner");
        Fac("JobFarmerFaction", "townsfolk.farmers", Defining, B, "Works as a farmer");
        Cls("Farmer", "townsfolk.farmers", SpecificClass, B, "Has the farmer class");
        Fac("FavorJobsGatherWheatFaction", "townsfolk.farmers", Secondary, B, "Buys harvested crops");
        Fac("*FarmFaction", "townsfolk.farmers", Secondary, R, "Belongs to a farm household");
        Out("FarmClothes*", "townsfolk.farmers", R, "Wears farm clothes");
        Pkg("*FarmWork*", "townsfolk.farmers", "Spends the day working the fields"); Pkg("*Farming*", "townsfolk.farmers", "Spends the day working the fields");
        Tok("farmer", "townsfolk.farmers", B, "Its record name says farmer"); Tok("farmhand", "townsfolk.farmers", B, "Its record name says farmhand");
        Fac("HunterFaction", "townsfolk.hunters", Defining, B, "Works as a hunter");
        Lvl("LCharHunter*", "townsfolk.hunters", B, "Spawned from the hunter list");
        Out("Hunter*Outfit*", "townsfolk.hunters", R, "Wears hunting clothes"); Out("HunterClothes*", "townsfolk.hunters", R, "Wears hunting clothes");
        Fac("WEServicesHunterFaction", "townsfolk.hunters", Secondary, B, "Trades as a hunter on the road");
        Tok("hunter", "townsfolk.hunters", B, "Its record name says hunter"); Name("hunter", "townsfolk.hunters", B, "Called a hunter");
        Fac("JobMinerFaction", "townsfolk.miners", Defining, B, "Works as a miner"); Cls("Miner", "townsfolk.miners", SpecificClass, B, "Has the miner class");
        Fac("FavorJobsMineOreFaction", "townsfolk.miners", Secondary, B, "Buys mined ore"); Fac("*Miner*Faction", "townsfolk.miners", Secondary, R, "Belongs to a mine crew");
        Out("MinerClothes*", "townsfolk.miners", R, "Wears mining clothes"); Pkg("*MineWork*", "townsfolk.miners", "Spends the day mining");
        Tok("miner", "townsfolk.miners", B, "Its record name says miner");
        Fac("JobLumberjackFaction", "townsfolk.lumberjacks", Defining, B, "Works as a lumberjack"); Cls("Lumberjack", "townsfolk.lumberjacks", SpecificClass, B, "Has the lumberjack class");
        Fac("FavorJobsChopWoodFaction", "townsfolk.lumberjacks", 0.2, H, "Buys firewood"); Fac("Town*MillFaction", "townsfolk.lumberjacks", Secondary, R, "Works at a mill");
        Pkg("*ChopWood*", "townsfolk.lumberjacks", "Spends the day chopping wood"); Tok("lumberjack", "townsfolk.lumberjacks", B, "Its record name says lumberjack");
        Fac("FishermanFaction", "townsfolk.fishers", Defining, B, "Works as a fisher"); Fac("RiftenFisheryFaction", "townsfolk.fishers", 0.9, B, "Works at the fishery");
        Pkg("*Fishery*", "townsfolk.fishers", "Spends the day at the fishery"); Tok("fisherman", "townsfolk.fishers", B, "Its record name says fisherman");
        Fac("JobMerchantFaction", "townsfolk.merchants", Defining, B, "Works as a merchant"); Fac("JobStreetVendorFaction", "townsfolk.merchants", Defining, B, "Runs a market stall");
        Cls("VendorFood", "townsfolk.merchants", SpecificClass, B, "Sells food"); Cls("VendorPawnbroker", "townsfolk.merchants", 0.6, B, "Runs a general store");
        Fac("CaravanMerchant", "townsfolk.merchants", Defining, B, "Travels with a merchant caravan");
        Add(SignalSource.VendorFaction, "Services*", "townsfolk.merchants", Secondary, B, "Sells goods to the player", "vendor:merchants");
        Out("MerchantClothes*", "townsfolk.merchants", R, "Wears merchant clothes");
        Tok("merchant", "townsfolk.merchants", B, "Its record name says merchant"); Tok("trader", "townsfolk.merchants", B, "Its record name says trader"); Tok("vendor", "townsfolk.merchants", B, "Its record name says vendor");
        Name("merchant", "townsfolk.merchants", B, "Called a merchant"); Name("trader", "townsfolk.merchants", B, "Called a trader");
        Fac("JobBlacksmithFaction", "townsfolk.smiths", Defining, B, "Works as a blacksmith"); Fac("JobFletcherFaction", "townsfolk.smiths", Defining, B, "Makes bows and arrows");
        Fac("JobTailorFaction", "townsfolk.smiths", Defining, B, "Works as a tailor"); Fac("JobJewelerFaction", "townsfolk.smiths", Defining, B, "Works as a jeweller");
        Cls("VendorBlacksmith", "townsfolk.smiths", SpecificClass, B, "Has the blacksmith class"); Cls("VendorFletcher", "townsfolk.smiths", SpecificClass, B, "Has the fletcher class");
        Cls("VendorTailor", "townsfolk.smiths", SpecificClass, B, "Has the tailor class"); Out("BlacksmithOutfit*", "townsfolk.smiths", R, "Wears a smith's apron");
        Tok("blacksmith", "townsfolk.smiths", B, "Its record name says blacksmith"); Tok("smith", "townsfolk.smiths", B, "Its record name says smith");
        Fac("JobApothecaryFaction", "townsfolk.alchemists", Defining, B, "Works as an apothecary"); Cls("VendorApothecary", "townsfolk.alchemists", SpecificClass, B, "Has the apothecary class");
        Fac("JobSpellFaction", "townsfolk.alchemists", 0.6, B, "Sells spells"); Cls("VendorSpells", "townsfolk.alchemists", 0.6, B, "Sells spells");
        Tok("alchemist", "townsfolk.alchemists", B, "Its record name says alchemist"); Tok("healer", "townsfolk.alchemists", B, "Its record name says healer");
        Fac("JobInnkeeperFaction", "townsfolk.innkeepers", Defining, B, "Runs an inn"); Fac("JobInnServer", "townsfolk.innkeepers", Defining, B, "Serves at an inn");
        Add(SignalSource.VendorFaction, "*Inn*", "townsfolk.innkeepers", 0.6, B, "Sells food and rooms at an inn", "vendor:inn");
        Add(SignalSource.VendorFaction, "*BanneredMare*", "townsfolk.innkeepers", 0.6, B, "Sells food and rooms at an inn", "vendor:inn");
        Fac("*InnFaction", "townsfolk.innkeepers", Secondary, R, "Belongs to an inn household"); Fac("JobRentRoomFaction", "townsfolk.innkeepers", Secondary, B, "Rents out rooms");
        Out("BarkeepClothes*", "townsfolk.innkeepers", R, "Wears barkeep clothes"); Tok("innkeeper", "townsfolk.innkeepers", B, "Its record name says innkeeper");
        Tok("barkeep", "townsfolk.innkeepers", B, "Its record name says barkeep"); Tok("barmaid", "townsfolk.innkeepers", B, "Its record name says barmaid");
        Fac("JobBardFaction", "townsfolk.bards", Defining, B, "Works as a bard"); Cls("Bard", "townsfolk.bards", SpecificClass, B, "Has the bard class");
        Fac("BardSingerFaction", "townsfolk.bards", Secondary, B, "Sings in taverns"); Tok("bard", "townsfolk.bards", B, "Its record name says bard");
        Fac("JobCarriageFaction", "townsfolk.stablehands", Defining, B, "Drives a carriage"); Fac("JobHostlerFaction", "townsfolk.stablehands", Defining, B, "Works at the stables");
        Fac("JobAnimalTrainerFaction", "townsfolk.stablehands", Secondary, B, "Trains animals"); Tok("stablehand", "townsfolk.stablehands", B, "Its record name says stablehand");
        Fac("FavorJobsBeggarsFaction", "townsfolk.beggars", Defining, B, "Begs on the street"); Cls("Beggar", "townsfolk.beggars", SpecificClass, B, "Has the beggar class");
        Fac("DLC2RRBeggarFaction", "townsfolk.beggars", Defining, B, "Begs on the street"); Out("Beggar*Outfit*", "townsfolk.beggars", R, "Wears rags");
        Pkg("*Beg*", "townsfolk.beggars", "Spends the day begging"); Tok("beggar", "townsfolk.beggars", B, "Its record name says beggar");
        Fac("FavorJobsDrunksFaction", "townsfolk.drunks", Defining, B, "Drinks too much"); Voice("MaleDrunk", "townsfolk.drunks", 0.4, B, "Speaks like a drunk");
        Fac("JobMiscFaction", "townsfolk.labourers", 0.6, B, "Does odd jobs"); Tok("servant", "townsfolk.labourers", B, "Its record name says servant");
        Tok("dockworker", "townsfolk.labourers", B, "Its record name says dockworker"); Pkg("*CarryFirewood*", "townsfolk.labourers", "Carries firewood");

        // B. Nobility & Court
        Fac("JobJarlFaction", "nobility.jarls", Defining, B, "Rules a hold as Jarl"); Fac("*JarlFaction", "nobility.jarls", Secondary, R, "Belongs to a Jarl's court");
        Out("JarlClothes*", "nobility.jarls", R, "Wears a Jarl's clothes");
        Fac("JobStewardFaction", "nobility.stewards", Defining, B, "Serves as a steward"); Fac("*Steward", "nobility.stewards", Secondary, R, "Serves as a steward");
        Fac("JobCourtWizardFaction", "nobility.court-wizards", Defining, B, "Serves as a court wizard"); Add(SignalSource.Keyword, "JobCourtWizard", "nobility.court-wizards", 0.6, B, "Serves as a court wizard");
        Out("FineClothes*", "nobility.nobles", B, "Wears fine clothes"); Fac("WERoad02NobleFaction", "nobility.nobles", Secondary, B, "Travels as a noble");
        Voice("MaleCondescending", "nobility.nobles", 0.3, B, "Speaks in a haughty voice"); Voice("FemaleCondescending", "nobility.nobles", 0.3, B, "Speaks in a haughty voice");
        Voice("*ElfHaughty", "nobility.nobles", 0.2, B, "Speaks in a haughty voice");
        Tok("noble", "nobility.nobles", B, "Its record name says noble"); Tok("nobleman", "nobility.nobles", B, "Its record name says noble"); Tok("noblewoman", "nobility.nobles", B, "Its record name says noble");
        Name("nobleman", "nobility.nobles", B, "Called a noble"); Name("noblewoman", "nobility.nobles", B, "Called a noble");

        // C. Clergy & Scholars
        Fac("JobPriestFaction", "clergy.priests", Defining, B, "Works as a priest"); Cls("Priest", "clergy.priests", SpecificClass, B, "Has the priest class");
        Fac("*Temple*Faction", "clergy.priests", Secondary, R, "Belongs to a temple"); Fac("*PriestsFaction", "clergy.priests", Secondary, R, "Belongs to a temple");
        Out("MonkOutfit*", "clergy.priests", R, "Wears temple robes"); Add(SignalSource.Keyword, "JobPriest", "clergy.priests", 0.6, B, "Serves as a priest");
        Tok("priest", "clergy.priests", B, "Its record name says priest"); Tok("priestess", "clergy.priests", B, "Its record name says priestess");
        Fac("VigilantOfStendarrFaction", "clergy.vigilants", Defining, B, "Is a Vigilant of Stendarr"); Lvl("LCharVigilantOfStendarr*", "clergy.vigilants", B, "Spawned from the Vigilant list");
        Cls("Vigilant*Class", "clergy.vigilants", SpecificClass, B, "Fights as a Vigilant"); Out("VigilantOfStendarrOutfit*", "clergy.vigilants", R, "Wears Vigilant robes");
        Fac("CollegeofWinterholdFaction", "clergy.college-mages", Defining, B, "Studies at the College of Winterhold"); Out("College*Outfit*", "clergy.college-mages", R, "Wears College robes");

        // D. Children & Elders (child races are scored in code: decisive)
        Cls("Child", "children.children", SpecificClass, B, "Has the child class");
        Voice("MaleChild", "children.children", 0.8, B, "Has a child's voice"); Voice("FemaleChild", "children.children", 0.8, B, "Has a child's voice");
        Out("ChildOutfit*", "children.children", R, "Wears children's clothes");
        Fac("RiftenHonorhallOrphanageFaction", "children.orphans", Defining, H, "Lives in an orphanage"); Fac("BYOHRelationshipAdoptionChildOwnedFaction", "children.orphans", Defining, H, "Can be adopted");
        Fac("BYOHUrchin_*JobFaction", "children.orphans", Defining, H, "Lives on the street and can be adopted"); Fac("HonorhallKidsIgnoreCrimeFaction", "children.orphans", Secondary, H, "Lives in an orphanage");
        Add(SignalSource.Race, "ElderRace", "children.elders", 0.70, B, "Is an elder");
        Voice("MaleOldKindly", "children.elders", 0.3, B, "Has an old person's voice"); Voice("MaleOldGrumpy", "children.elders", 0.3, B, "Has an old person's voice");
        Voice("FemaleOldKindly", "children.elders", 0.3, B, "Has an old person's voice"); Voice("FemaleOldGrumpy", "children.elders", 0.3, B, "Has an old person's voice");

        // E. Guards: group signals + hold chosen by crime faction / city guard faction.
        Fac("IsGuardFaction", "guards", Defining, G, "Is a guard");
        Fac("GuardDialogueFaction", "guards", Secondary, G, "Talks like a guard");
        Cls("GuardImperial", "guards", SpecificClass, G, "Has the guard class"); Cls("GuardSonsSkyrim", "guards", SpecificClass, G, "Has the guard class");
        Voice("MaleGuard", "guards", 0.35, G, "Has a guard's voice"); Voice("FemaleGuard", "guards", 0.35, G, "Has a guard's voice");
        Lvl("LCharGuard*", "guards", G, "Spawned from the guard list");
        Edid("Guard*", "guards", G, "Its record is a guard record"); Edid("EncGuard*", "guards", G, "Its record is a guard record");
        Tok("guard", "guards", G, "Its record name says guard"); Name("guard", "guards", G, "Called a guard");
        Fac("JobGuardCaptainFaction", "guards", Secondary, G, "Is a guard captain");
        var holdGuards = new (string Hold, string Crime, string[] Factions, string[] Outfits, string[] Cities)[]
        {
            ("whiterun", "CrimeFactionWhiterun", ["GuardFactionWhiterun"], ["GuardWhiterunOutfit*"], ["Whiterun", "Riverwood", "Rorikstead"]),
            ("haafingar", "CrimeFactionHaafingar", ["GuardFactionSolitude", "GuardFactionHaafingar", "GuardFactionDragonbridge"], ["GuardImperialOutfit*", "GuardSolitudeOutfit*"], ["Solitude", "Dragonbridge"]),
            ("reach", "CrimeFactionReach", ["GuardFactionMarkarth", "GuardFactionKarthwasten", "GuardFactionSoljund", "GuardFactionKolskeggr", "GuardFactionCidhnaMine"], ["ReachHoldGuardOutfit*"], ["Markarth", "Reach"]),
            ("eastmarch", "CrimeFactionEastmarch", ["GuardFactionWindhelm"], ["GuardWindhelm*", "GuardSonsOutfit*"], ["Windhelm", "Eastmarch"]),
            ("rift", "CrimeFactionRift", ["GuardFactionRiften"], ["GuardOutfitRift*"], ["Riften", "Rift", "Ivarstead", "Shors"]),
            ("falkreath", "CrimeFactionFalkreath", ["GuardFactionFalkreath"], ["GuardFalkreathOutfit*"], ["Falkreath"]),
            ("pale", "CrimeFactionPale", ["GuardFactionDawnstar"], ["GuardPaleOutfit*"], ["Dawnstar", "Pale"]),
            ("hjaalmarch", "CrimeFactionHjaalmarch", [], ["GuardOutfitHjaalmarch*"], ["Morthal", "Hjaalmarch"]),
            ("winterhold", "CrimeFactionWinterhold", [], ["GuardWinterholdOutfit*"], ["Winterhold"]),
            ("orc-strongholds", "CrimeFactionOrcs", ["OrcGuardFaction"], [], ["Orc"]),
            ("raven-rock", "DLC2CrimeRavenRockFaction", ["DLC2RavenRockGuardFaction"], [], ["RavenRock"])
        };
        foreach (var (hold, crime, factions, outfits, cities) in holdGuards)
        {
            var leaf = "guards." + hold;
            Fac(crime, leaf, Secondary, H, "Answers to this hold's law", "crime:" + leaf);
            foreach (var faction in factions) Fac(faction, leaf, Defining, R, "Belongs to this hold's guard", "guardfaction:" + leaf);
            foreach (var outfit in outfits) Out(outfit, leaf, R, "Wears this hold's guard uniform");
            foreach (var city in cities) Add(SignalSource.EditorIdOrTemplate, "Guard" + city + "*", leaf, Prefix, R, "Its record is a guard record for this hold", "edid:" + leaf);
        }
        Cls("GuardOrc1H", "guards.orc-strongholds", SpecificClass, R, "Guards an orc stronghold"); Cls("GuardOrc2H", "guards.orc-strongholds", SpecificClass, R, "Guards an orc stronghold");
        Cls("Jailor", "guards.jailers", SpecificClass, B, "Guards a prison"); Fac("CWJobFortJailorFaction", "guards.jailers", Defining, B, "Guards a prison");
        Edid("*KeepPrison*", "guards.jailers", R, "Its record is a prison guard record"); Edid("*Jail*", "guards.jailers", R, "Its record is a prison guard record");
        Fac("CaravanGuard", "guards.caravan", Defining, B, "Guards a caravan"); Fac("CrimeFactionKhajiitCaravans", "guards.caravan", Secondary, H, "Travels with a caravan");
        Fac("WERoad02BodyguardFaction", "guards.caravan", Defining, B, "Works as a bodyguard"); Tok("bodyguard", "guards.caravan", B, "Its record name says bodyguard");

        // F. Soldiers
        Fac("CWImperialFactionNPC", "soldiers.imperial", Defining, B, "Serves in the Imperial Legion"); Fac("CWImperialFaction", "soldiers.imperial", Secondary, B, "Sides with the Empire");
        Cls("SoldierImperialNotGuard", "soldiers.imperial", SpecificClass, B, "Has the Imperial soldier class"); Lvl("LCharSoldierImperial*", "soldiers.imperial", B, "Spawned from the Imperial soldier list");
        Out("CWSoldierImperial*Outfit*", "soldiers.imperial", R, "Wears Legion armour"); Out("ArmorImperial*Outfit*", "soldiers.imperial", R, "Wears Legion armour");
        Fac("CrimeFactionImperial", "soldiers.imperial", Secondary, H, "Answers to Imperial law");
        Fac("CWSonsFactionNPC", "soldiers.stormcloaks", Defining, B, "Fights for the Stormcloaks"); Fac("CWSonsFaction", "soldiers.stormcloaks", Secondary, B, "Sides with the Stormcloaks");
        Cls("SoldierSonsSkyrimNotGuard", "soldiers.stormcloaks", SpecificClass, B, "Has the Stormcloak soldier class"); Lvl("LCharSoldierSons*", "soldiers.stormcloaks", B, "Spawned from the Stormcloak soldier list");
        Out("ArmorStormcloak*Outfit*", "soldiers.stormcloaks", R, "Wears Stormcloak armour"); Fac("CrimeFactionSons", "soldiers.stormcloaks", Secondary, H, "Answers to Stormcloak law");
        Fac("CWDialogueSoldierFaction", "soldiers", Secondary, G, "Talks like a soldier"); Cls("CWSoldierClass", "soldiers", SpecificClass, G, "Has the soldier class");
        Voice("MaleSoldier", "soldiers", 0.3, G, "Has a soldier's voice"); Voice("FemaleSoldier", "soldiers", 0.3, G, "Has a soldier's voice");
        Cs("csCWSoldier*", "soldiers", 0.3, G, "Fights like a soldier"); Tok("soldier", "soldiers", G, "Its record name says soldier");
        Fac("CWJobFortCommanderFaction", "soldiers.officers", Defining, R, "Commands a fort"); Fac("CW*FieldCO*Faction", "soldiers.officers", Defining, R, "Commands troops in the field");
        Out("CWSoldierImperialOfficerOutfit*", "soldiers.officers", R, "Wears an officer's armour", 0.6); Out("CWFieldCO*", "soldiers.officers", R, "Wears an officer's armour", 0.6);
        Voice("*Commander", "soldiers.officers", 0.4, R, "Has a commander's voice");
        Fac("PenitusOculatusFaction", "soldiers.penitus-oculatus", Defining, B, "Serves the Penitus Oculatus"); Fac("DBPenitusOculatusFaction", "soldiers.penitus-oculatus", Defining, B, "Serves the Penitus Oculatus");
        Cls("EncClassPenitusOculatus", "soldiers.penitus-oculatus", SpecificClass, B, "Fights as a Penitus Oculatus agent"); Out("PenitusOculatusOutfit*", "soldiers.penitus-oculatus", R, "Wears Penitus Oculatus armour");

        // G. Bandits: the group comes from group evidence, the role from class / leveled list / outfit / combat style.
        Fac("BanditFaction", "bandits", Defining, G, "In the Bandits group"); Fac("BanditAllyFaction", "bandits", Secondary, G, "Allied with bandits");
        Fac("dun*BanditFaction", "bandits", Defining, G, "In a dungeon bandit gang"); Fac("WE*BanditFaction", "bandits", Defining, G, "In a roadside bandit gang");
        Voice("MaleBandit", "bandits", 0.35, G, "Has a bandit's voice"); Voice("FemaleBandit", "bandits", 0.35, G, "Has a bandit's voice");
        Edid("EncBandit*", "bandits", G, "Its record is a bandit record"); Edid("LvlBandit*", "bandits", G, "Its record is a bandit record");
        Edid("LCharBandit*", "bandits", G, "Its record is a bandit record"); Edid("SubCharBandit*", "bandits", G, "Its record is a bandit record");
        Tok("bandit", "bandits", G, "Its record name says bandit"); Tok("brigand", "bandits", G, "Its record name says brigand"); Tok("outlaw", "bandits", G, "Its record name says outlaw"); Tok("raider", "bandits", G, "Its record name says raider");
        Name("bandit", "bandits", G, "Called a bandit"); Name("brigand", "bandits", G, "Called a brigand"); Name("outlaw", "bandits", G, "Called an outlaw");
        Cls("EncClassBanditMelee", "bandits.warriors", SpecificClass, R, "Fights up close");
        Lvl("LCharBanditMelee*", "bandits.warriors", R, "Spawned from the bandit fighter list"); Lvl("SubCharBandit*Melee*", "bandits.warriors", R, "Spawned from the bandit fighter list");
        Out("BanditArmorMelee*", "bandits.warriors", R, "Wears bandit fighter armour"); Cs("csHumanMelee*", "bandits.warriors", 0.3, R, "Prefers close combat");
        Cs("csHumanTank*", "bandits.warriors", 0.3, R, "Prefers close combat"); Cs("csHumanBerserker*", "bandits.warriors", 0.3, R, "Prefers close combat");
        Tok("melee", "bandits.warriors", R, "Its record name says melee");
        Cls("EncClassBanditMissile", "bandits.archers", SpecificClass, R, "Fights with a bow");
        Lvl("LCharBanditMissile*", "bandits.archers", R, "Spawned from the bandit archer list"); Lvl("SubCharBandit*Missile*", "bandits.archers", R, "Spawned from the bandit archer list");
        Out("BanditArmorMissile*", "bandits.archers", R, "Wears bandit archer gear"); Cs("csHumanMissile*", "bandits.archers", 0.3, R, "Prefers ranged combat");
        Tok("missile", "bandits.archers", R, "Its record name says archer"); Tok("archer", "bandits.archers", R, "Its record name says archer");
        Cls("EncClassBanditWizard", "bandits.mages", SpecificClass, R, "Fights with spells");
        Lvl("LCharBanditWizard*", "bandits.mages", R, "Spawned from the bandit mage list"); Lvl("SubCharBandit*Wizard*", "bandits.mages", R, "Spawned from the bandit mage list");
        Out("BanditMageOutfit*", "bandits.mages", R, "Wears bandit mage robes"); Cs("csHumanMagic*", "bandits.mages", 0.3, R, "Prefers magic");
        Tok("wizard", "bandits.mages", R, "Its record name says wizard"); Tok("mage", "bandits.mages", R, "Its record name says mage");
        Lvl("LCharBanditBoss*", "bandits.bosses", R, "Spawned from the bandit chief list"); Lvl("SubCharBandit*Boss*", "bandits.bosses", R, "Spawned from the bandit chief list");
        Edid("EncBandit*Boss*", "bandits.bosses", R, "Its record is a bandit chief record"); Edid("LvlBanditBoss*", "bandits.bosses", R, "Its record is a bandit chief record");
        Cls("DLC2EncClassBanditBoss", "bandits.bosses", SpecificClass, R, "Leads a bandit camp");
        Cs("csHumanBoss*", "bandits.bosses", 0.4, R, "Fights like a boss"); Out("BanditArmorHeavyBoss*", "bandits.bosses", R, "Wears a bandit chief's armour");
        Tok("boss", "bandits.bosses", R, "Its record name says boss"); Tok("chief", "bandits.bosses", R, "Its record name says chief"); Name("chief", "bandits.bosses", R, "Called a chief");
        Lvl("DLC2LCharBandit*", "bandits.reavers", R, "Spawned from the Solstheim reaver list"); Fac("DLC2BanditDialogueFaction", "bandits.reavers", Defining, Both(), "Is a Solstheim reaver");
        Edid("DLC2EncBandit*", "bandits.reavers", R, "Its record is a Solstheim reaver record", 0.7); Edid("DLC2LvlBandit*", "bandits.reavers", R, "Its record is a Solstheim reaver record", 0.7);

        // H. Forsworn
        Fac("ForswornFaction", "forsworn", Defining, G, "In the Forsworn group"); Fac("MS02ForswornFaction", "forsworn", Defining, G, "In the Forsworn group");
        Voice("MaleForsworn", "forsworn", 0.35, G, "Has a Forsworn voice"); Voice("FemaleForsworn", "forsworn", 0.35, G, "Has a Forsworn voice");
        Edid("EncForsworn*", "forsworn", G, "Its record is a Forsworn record"); Edid("LvlForsworn*", "forsworn", G, "Its record is a Forsworn record"); Edid("LCharForsworn*", "forsworn", G, "Its record is a Forsworn record");
        Tok("forsworn", "forsworn", G, "Its record name says Forsworn");
        Cls("EncClassForsworn", "forsworn.warriors", SpecificClass, R, "Fights up close"); Lvl("LCharForswornMelee*", "forsworn.warriors", R, "Spawned from the Forsworn fighter list");
        Cs("csForswornMelee*", "forsworn.warriors", 0.3, R, "Prefers close combat"); Cs("csForswornBerserker*", "forsworn.warriors", 0.3, R, "Prefers close combat");
        Out("ForswornArmorMelee*", "forsworn.warriors", R, "Wears Forsworn fighter armour");
        Cls("EncClassForswornMissile", "forsworn.archers", SpecificClass, R, "Fights with a bow"); Lvl("LCharForswornMissile*", "forsworn.archers", R, "Spawned from the Forsworn archer list");
        Cs("csForswornMissile*", "forsworn.archers", 0.3, R, "Prefers ranged combat"); Out("ForswornArmorMissile*", "forsworn.archers", R, "Wears Forsworn archer gear");
        Cls("EncClassForswornShaman", "forsworn.shamans", SpecificClass, R, "Fights with spells"); Lvl("LCharForswornShaman*", "forsworn.shamans", R, "Spawned from the Forsworn shaman list");
        Cs("csForswornMagic*", "forsworn.shamans", 0.3, R, "Prefers magic"); Out("ForswornArmorMagic*", "forsworn.shamans", R, "Wears Forsworn shaman gear");
        Lvl("LCharForswornBoss*", "forsworn.briarhearts", R, "Spawned from the Forsworn leader list"); Cs("csForswornBoss*", "forsworn.briarhearts", 0.4, R, "Fights like a boss");
        Out("ForswornArmorBoss*", "forsworn.briarhearts", R, "Wears a Forsworn leader's armour"); Tok("briarheart", "forsworn.briarhearts", R, "Its record name says Briarheart"); Name("briarheart", "forsworn.briarhearts", R, "Called a Briarheart");

        // I. Vampires
        Fac("VampireFaction", "vampires", Defining, G, "In the Vampires group"); Add(SignalSource.Keyword, "Vampire", "vampires", 0.80, G, "Is a vampire");
        Add(SignalSource.Race, "*RaceVampire", "vampires", 0.70, G, "Belongs to a vampire race"); Edid("*Vampire*", "vampires", G, "Its record is a vampire record");
        Name("vampire", "vampires", G, "Called a vampire");
        Cls("EncClassVampire", "vampires.common", SpecificClass, Both(), "Has the vampire class"); Lvl("LCharVampire0*", "vampires.common", R, "Spawned from the vampire list");
        Cs("csVampireMelee*", "vampires.common", 0.3, R, "Fights like a vampire"); Cs("csVampireMissile*", "vampires.common", 0.3, R, "Fights like a vampire"); Cs("csVampireMagic*", "vampires.common", 0.3, R, "Fights like a vampire");
        Out("vampireOutfit*", "vampires.common", R, "Wears vampire clothes");
        Lvl("LCharVampireBoss*", "vampires.masters", R, "Spawned from the vampire master list"); Cs("csVampireBoss*", "vampires.masters", 0.4, R, "Fights like a boss"); Out("VampireArmorBoss*", "vampires.masters", R, "Wears a vampire master's armour");
        Fac("DLC1VampireFaction", "vampires.volkihar", Defining, B, "Belongs to the Volkihar clan"); Fac("DLC1VampireCrimeFaction", "vampires.volkihar", Secondary, B, "Answers to the Volkihar clan");
        Edid("DLC1LvlVampire*", "vampires.volkihar", R, "Its record is a Volkihar record");
        Fac("VampireThrallFaction", "vampires.thralls", Defining, B, "Serves a vampire as a thrall"); Fac("DLC1ThrallFaction", "vampires.thralls", Defining, B, "Serves a vampire as a thrall");
        Edid("LvlVampireThrall*", "vampires.thralls", R, "Its record is a thrall record"); Name("thrall", "vampires.thralls", R, "Called a thrall");

        // J. Mages & Cultists
        Fac("NecromancerFaction", "mages.necromancers", Defining, B, "In the Necromancers group"); Cls("CombatMageNecro", "mages.necromancers", SpecificClass, B, "Practises necromancy");
        Lvl("LCharWarlock*Necro*", "mages.necromancers", B, "Spawned from the necromancer list"); Out("NecromancerOutfit*", "mages.necromancers", R, "Wears necromancer robes");
        Edid("LvlWarlockNecromancer*", "mages.necromancers", B, "Its record is a necromancer record"); Tok("necromancer", "mages.necromancers", B, "Its record name says necromancer"); Name("necromancer", "mages.necromancers", B, "Called a necromancer");
        Fac("WarlockFaction", "mages.hostile-mages", Defining, B, "In a hostile mage group"); Lvl("LCharWarlock*", "mages.hostile-mages", R, "Spawned from the hostile mage list", 0.7);
        Cls("CombatMageConjurer", "mages.hostile-mages", 0.4, R, "Fights with conjured allies"); Cls("CombatMageElemental", "mages.hostile-mages", 0.4, R, "Fights with elemental magic");
        Cls("CombatMageDestruction", "mages.hostile-mages", 0.4, R, "Fights with destruction magic");
        Cls("CombatSpellsword", "mages.hostile-mages", GenericClass, R, "Fights with sword and spell"); Cls("CombatSorcerer", "mages.hostile-mages", GenericClass, R, "Fights with spells");
        Cls("CombatMage*", "mages.hostile-mages", GenericClass, R, "Fights with spells");
        Cs("csWarlock*", "mages.hostile-mages", 0.3, R, "Fights like a warlock"); Voice("MaleWarlock", "mages.hostile-mages", 0.3, R, "Has a warlock's voice");
        Out("WarlockOutfit*", "mages.hostile-mages", R, "Wears warlock robes"); Tok("warlock", "mages.hostile-mages", B, "Its record name says warlock"); Tok("conjurer", "mages.hostile-mages", B, "Its record name says conjurer");
        Fac("DLC2CultistFaction", "mages.miraak-cultists", Defining, B, "Serves Miraak"); Lvl("DLC2LCharCultist*", "mages.miraak-cultists", B, "Spawned from the cultist list");
        Fac("MS06CultistFaction", "mages.cultists", Defining, B, "Belongs to a Daedric cult"); Fac("DA14CultistFaction", "mages.cultists", Defining, B, "Belongs to a Daedric cult");
        Fac("DA02CultistsAreEnemies", "mages.cultists", Secondary, B, "Belongs to a Daedric cult"); Out("MythicDawnOutfit*", "mages.cultists", B, "Wears cultist robes"); Tok("cultist", "mages.cultists", B, "Its record name says cultist");
        Fac("HagravenFaction", "mages.hagravens", Defining, B, "Is a hagraven"); Cls("EncClassHagraven", "mages.hagravens", SpecificClass, B, "Is a hagraven");

        // K. Other hostile groups
        Fac("ThalmorFaction", "hostile.thalmor", Defining, B, "Serves the Thalmor"); Fac("WEThalmorFaction", "hostile.thalmor", Defining, B, "Serves the Thalmor"); Fac("MGThalmorFaction", "hostile.thalmor", Secondary, B, "Serves the Thalmor");
        Cls("EncClassThalmor*", "hostile.thalmor", SpecificClass, B, "Fights as a Thalmor agent"); Lvl("LCharThalmor*", "hostile.thalmor", B, "Spawned from the Thalmor list");
        Out("Thalmor*Outfit*", "hostile.thalmor", R, "Wears Thalmor robes"); Cs("csThalmor*", "hostile.thalmor", 0.3, R, "Fights like a Thalmor agent"); Tok("thalmor", "hostile.thalmor", B, "Its record name says Thalmor");
        Fac("SilverHandFaction", "hostile.silver-hand", Defining, B, "Belongs to the Silver Hand"); Edid("LvlSilverhand*", "hostile.silver-hand", B, "Its record is a Silver Hand record", 0.7);
        Fac("MS08AlikrFaction", "hostile.alikr", Defining, B, "Is an Alik'r warrior"); Cls("EncClassAlikr*", "hostile.alikr", SpecificClass, B, "Fights as an Alik'r warrior");
        Fac("DialogueOrcHuntersFaction", "hostile.orc-raiders", Defining, B, "Hunts with an orc band"); Fac("WE05OrcFaction", "hostile.orc-raiders", Defining, B, "Raids with an orc band");
        Edid("LvlOrc*", "hostile.orc-raiders", B, "Its record is an orc raider record");
        Fac("WEBountyHunter", "hostile.assassins", Defining, B, "Hunts bounties"); Cs("csWEAssassin*", "hostile.assassins", 0.4, B, "Fights like an assassin");
        Out("DBArmor*Outfit*", "hostile.assassins", R, "Wears assassin armour"); Tok("assassin", "hostile.assassins", B, "Its record name says assassin"); Tok("mercenary", "hostile.assassins", B, "Its record name says mercenary");
        Fac("DA05HuntersOfHircineFaction", "hostile.hircine-hunters", Defining, B, "Hunts for Hircine"); Out("DA05HunterOutfit*", "hostile.hircine-hunters", R, "Wears Hircine's hunting gear");

        // L. Dawnguard
        Fac("DLC1DawnguardFaction", "dawnguard.members", Defining, B, "Belongs to the Dawnguard"); Edid("DLC1LvlDawnguard*", "dawnguard.members", B, "Its record is a Dawnguard record");
        Fac("DLC1DawnguardExteriorGuardFaction", "dawnguard.members", Secondary, B, "Guards the Dawnguard fort");
        Fac("DLC1HunterFaction", "dawnguard.vampire-hunters", Defining, B, "Hunts vampires"); Fac("DLC1RadiantDisguisedHunterFaction*", "dawnguard.vampire-hunters", Defining, B, "Hunts vampires in disguise");

        // M. Guilds
        Fac("CompanionsFaction", "guilds.companions", Defining, B, "Belongs to the Companions"); Fac("CompanionsCircle", "guilds.companions", Defining, B, "Sits in the Companions' Circle");
        Fac("ThievesGuildFaction", "guilds.thieves-guild", Defining, B, "Belongs to the Thieves Guild"); Fac("CrimeFactionThievesGuild", "guilds.thieves-guild", Secondary, B, "Answers to the Thieves Guild");
        Fac("DarkBrotherhoodFaction", "guilds.dark-brotherhood", Defining, B, "Belongs to the Dark Brotherhood");
        Fac("SolitudeBardsCollegeFaction", "guilds.bards-college", Defining, B, "Belongs to the Bards College");
        Fac("BladesFaction", "guilds.blades", Defining, B, "Belongs to the Blades"); Cls("Blade", "guilds.blades", SpecificClass, B, "Fights as a Blade");
        Fac("CrimeFactionGreybeard", "guilds.greybeards", Defining, B, "Lives with the Greybeards"); Fac("GreybeardFaction", "guilds.greybeards", Defining, B, "Is a Greybeard");

        // N. Solstheim
        Fac("DLC2SkaalVillageCitizenFaction", "solstheim.skaal", Defining, B, "Lives in the Skaal village"); Fac("DLC2SkaalShamanFaction", "solstheim.skaal", Defining, B, "Is the Skaal shaman");
        Fac("DLC2SkaalDialogueFaction", "solstheim.skaal", Secondary, B, "Talks like the Skaal");
        Fac("DLC2CrimeRavenRockFaction", "solstheim.raven-rock", Secondary, B, "Lives under Raven Rock's law"); Fac("DLC2RR*HouseFaction", "solstheim.raven-rock", Secondary, B, "Lives in Raven Rock");
        Fac("DLC2TelMithrynFaction", "solstheim.tel-mithryn", Defining, B, "Lives at Tel Mithryn");
        Fac("DLC2MoragTongFaction", "solstheim.morag-tong", Defining, B, "Belongs to the Morag Tong"); Fac("DLC2ThirskNordFaction", "solstheim.morag-tong", Defining, B, "Lives at Thirsk mead hall");

        // O. Followers (vanilla factions from a mod → Modded Followers)
        Fac("PotentialFollowerFaction", "followers.vanilla", Defining, B, "Can be recruited as a follower", "follower", "followers.modded");
        Fac("CurrentFollowerFaction", "followers.vanilla", 0.6, B, "Set up to follow the player", "follower", "followers.modded");
        Fac("PotentialHireling", "followers.hirelings", Defining, B, "Can be hired as a follower"); Fac("Hireling*CrimeFaction", "followers.hirelings", Secondary, B, "Can be hired as a follower");
        Fac("JobHousecarlFaction", "followers.housecarls", 0.9, B, "Serves as a housecarl", "housecarl"); Fac("PlayerHousecarlFaction", "followers.housecarls", 0.9, B, "Serves the player as a housecarl", "housecarl");
        Fac("Housecarl*CrimeFaction", "followers.housecarls", Secondary, B, "Serves as a housecarl"); Fac("BYOHHousecarlFaction", "followers.housecarls", 0.9, B, "Serves as a housecarl", "housecarl");
        Fac("BYOHHouseStewardFaction", "followers.housecarls", 0.9, B, "Serves as a house steward", "housecarl"); Edid("Housecarl*", "followers.housecarls", B, "Its record is a housecarl record");
        Tok("follower", "followers.modded", B, "Its record name mentions a follower"); Tok("companion", "followers.modded", B, "Its record name mentions a companion");
        Add(SignalSource.PluginToken, "follower", "followers.modded", PluginWord, B, "Comes from a follower mod", "plugin:followers");

        // P. Unique & Story NPCs (flags are scored in code)
        Add(SignalSource.Keyword, "ActorTypeGhost", "unique.ghosts", 0.8, B, "Is a ghost"); Voice("*UniqueGhost", "unique.ghosts", 0.6, B, "Has a ghost's voice");
        Edid("LvlBanditGhost*", "unique.ghosts", B, "Its record is a ghost record");

        // Q. Special
        Add(SignalSource.Race, "ManakinRace", "special.mannequins", 0.95, B, "Is a mannequin"); Tok("mannequin", "special.mannequins", B, "Its record name says mannequin", 0.8);
        Tok("preset", "special.presets", B, "Its record is a character-creation preset", 0.8);
        Tok("corpse", "special.corpses", B, "Its record name says corpse", 0.6); Name("corpse", "special.corpses", B, "Called a corpse", 0.6);
        Tok("test", "special.templates", B, "Its record is a test record", 0.7); Tok("duplicate", "special.templates", B, "Its record is a duplicate", 0.7);
        return s;

        static SignalStage Both() => SignalStage.Both;
    }

    private static List<TaxonomyPenalty> BuildPenalties() =>
    [
        new(SignalSource.Faction, "IsGuardFaction", "soldiers", 0.6, "Guards are not counted as soldiers"),
        new(SignalSource.Faction, "CWDialogueSoldierFaction", "guards", 0.6, "Soldiers are not counted as guards"),
        new(SignalSource.Faction, "CWSoldierNoGuardDialogueFaction", "guards", 0.6, "Soldiers are not counted as guards"),
        new(SignalSource.Faction, "SilverHandFaction", "bandits", 0.8, "The Silver Hand only borrows bandit records"),
        new(SignalSource.Faction, "VigilantOfStendarrFaction", "bandits", 0.8, "Vigilants only borrow bandit records"),
        new(SignalSource.Faction, "DLC1DawnguardExteriorGuardFaction", "guards", 0.8, "Dawnguard sentries are not hold guards"),
        new(SignalSource.Faction, "DLC1VampireFaction", "dawnguard", 0.6, "Volkihar vampires are not Dawnguard"),
        new(SignalSource.Faction, "MarriageExcludedFaction", "followers", 0.0, "Cannot marry")
    ];
}
