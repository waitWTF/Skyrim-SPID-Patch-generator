namespace WearableDistributor.Core.Tests.Taxonomy;

/// <summary>Worked examples from docs/research/04-npc-taxonomy.md §3.7.</summary>
public sealed class ClassifierTests
{
    private static NpcFormRef R(string editorId, double share = 1) => new("0x000800~X.esm", editorId, share);
    private static NpcFactionRef F(string editorId, int rank = 0) => new("0x000800~X.esm", editorId, rank);

    /// <summary>A placed <c>LvlBanditMissile</c> templating <c>LCharBanditMissile</c>.</summary>
    internal static NpcRecord BanditArcher() => new()
    {
        Key = new NpcKey("Skyrim.esm", 0x01E79E), EditorId = "LvlBanditMissile", Name = "Bandit", OriginPlugin = "Skyrim.esm", WinningPlugin = "Skyrim.esm",
        Factions = [F("BanditFaction")], Classes = [R("EncClassBanditMissile")], DefaultOutfits = [R("BanditArmorMissileOutfit")],
        CombatStyles = [R("csHumanMissile")], VoiceTypes = [R("MaleBandit", 0.4), R("MaleNord", 0.6)],
        Races = [R("NordRace", 0.25), R("WoodElfRace", 0.75)], Flags = NpcFlags.Leveled,
        Template = new NpcTemplateInfo
        {
            TemplateForm = "0x01E770~Skyrim.esm", TemplateEditorId = "LCharBanditMissile", TemplateFlags = 0x01 | 0x02 | 0x04 | 0x10 | 0x100,
            LeveledAncestry = [R("LCharBanditMissile")], ChainEditorIds = ["LCharBanditMissile", "EncBandit06MissileNordM"]
        }
    };

    /// <summary>A farmer like Lemkil: no template.</summary>
    internal static NpcRecord Farmer() => new()
    {
        Key = new NpcKey("Skyrim.esm", 0x0136B8), EditorId = "DemoFarmerLemkilLike", Name = "Farmer", OriginPlugin = "Skyrim.esm",
        Factions = [F("CrimeFactionWhiterun"), F("FavorJobsGatherWheatFaction"), F("JobFarmerFaction"), F("RoriksteadLemkilsFarmFaction"), F("TownRoriksteadFaction")],
        Classes = [R("Farmer")], DefaultOutfits = [R("FarmClothesOutfit01")], Races = [R("NordRace")], Race = R("NordRace"), Level = 4
    };

    /// <summary>Example 3: modded follower with a custom framework (no vanilla follower faction).</summary>
    internal static NpcRecord ModdedFollower() => new()
    {
        Key = new NpcKey("SeraphineFollower.esp", 0x000801), EditorId = "SFL_SeraphineFollower", Name = "Seraphine", OriginPlugin = "SeraphineFollower.esp",
        Classes = [R("CombatSpellsword")], VoiceTypes = [R("FemaleYoungEager")], Factions = [F("SFL_SeraphineFaction")], DefaultOutfits = [R("SFL_MageRobesOutfit")],
        Races = [R("NordRace")], Race = R("NordRace"), Sex = NpcSex.Female, PcLevelMult = 1,
        Flags = NpcFlags.Unique | NpcFlags.Essential | NpcFlags.PcLevelMult
    };

    private readonly NpcClassifier classifier = new();

    [Fact]
    public void BanditArcherIsAutoAssigned()
    {
        var result = classifier.Classify(BanditArcher());
        Assert.Equal("bandits.archers", result.CategoryId);
        Assert.Equal(CategoryStatus.Auto, result.Status);
        Assert.InRange(result.Confidence, 0.89, 0.99);
        Assert.Contains(result.Evidence, e => e.Text == "In the Bandits group");
        Assert.Contains(result.Evidence, e => e.Text == "Fights with a bow");
    }

    [Fact]
    public void TwoStageBeatsSingleStageForTheBanditArcher()
    {
        var single = classifier.ClassifySingleStage(BanditArcher());
        var twoStage = classifier.Classify(BanditArcher());
        Assert.Equal("bandits.archers", single.BestCategoryId);
        Assert.InRange(single.Confidence, 0.65, 0.75);
        Assert.True(twoStage.Confidence > single.Confidence + 0.15);
    }

    [Fact]
    public void FarmerIsAutoAssigned()
    {
        var npc = Farmer();
        var result = classifier.Classify(npc);
        Assert.Equal("townsfolk.farmers", result.CategoryId);
        Assert.Equal(CategoryStatus.Auto, result.Status);
        Assert.InRange(result.Confidence, 0.93, 1.0);
        Assert.Contains("hold.whiterun", result.Tags);
        Assert.Contains("race.nord", result.Tags);
    }

    [Fact]
    public void ModdedFollowerIsASuggestion()
    {
        var result = classifier.Classify(ModdedFollower());
        Assert.Equal(CategoryStatus.Suggested, result.Status);
        Assert.Equal(TaxonomyTree.UncategorizedId, result.CategoryId);
        Assert.Equal("followers.modded", result.SuggestedCategoryId);
        Assert.InRange(result.Confidence, 0.52, 0.62);
        Assert.Contains(result.Ranked.Skip(1), score => score.CategoryId.StartsWith("unique.", StringComparison.Ordinal));
    }

    [Fact]
    public void SilverHandOnBanditTemplatesIsNotABandit()
    {
        var npc = BanditArcher();
        npc.EditorId = "LvlSilverhandMissile"; npc.Factions.Add(F("SilverHandFaction"));
        Assert.Equal("hostile.silver-hand", classifier.Classify(npc).BestCategoryId);
    }

    [Fact]
    public void GuardsAreNotSoldiersAndGetTheirHold()
    {
        var npc = new NpcRecord
        {
            Key = new NpcKey("Skyrim.esm", 0x1000EC), EditorId = "GuardWhiterunImperialExterior", Name = "Whiterun Guard", OriginPlugin = "Skyrim.esm",
            Factions = [F("IsGuardFaction"), F("CrimeFactionWhiterun"), F("GuardFactionWhiterun"), F("CWImperialFaction")], Classes = [R("GuardImperial")],
            VoiceTypes = [R("MaleGuard")], DefaultOutfits = [R("GuardWhiterunOutfit")], Races = [R("NordRace")], Race = R("NordRace")
        };
        var result = classifier.Classify(npc);
        Assert.Equal("guards.whiterun", result.CategoryId);
        Assert.Contains("side.imperial", result.Tags);
    }

    [Fact]
    public void ChildRaceWinsOverEverything()
    {
        var npc = Farmer(); npc.Races = [R("NordRaceChild")]; npc.Race = npc.Races[0]; npc.Flags |= NpcFlags.IsChild;
        Assert.Equal("children.children", classifier.Classify(npc).CategoryId);
    }

    [Fact]
    public void UniqueWithoutEvidenceIsAStoryNpc()
    {
        var npc = new NpcRecord { Key = new NpcKey("Skyrim.esm", 0x900), EditorId = "DemoHeroine", Name = "Ysolde-like", OriginPlugin = "Skyrim.esm", Flags = NpcFlags.Unique | NpcFlags.Essential };
        var result = classifier.Classify(npc);
        Assert.Equal("unique.story", result.CategoryId);
        Assert.Equal(CategoryStatus.Auto, result.Status);
    }

    [Fact]
    public void TokensSplitCamelCaseAndDigits() =>
        Assert.Equal(["enc", "bandit", "06", "missile", "nord", "m"], NpcClassifier.Tokens("EncBandit06MissileNordM"));
}
