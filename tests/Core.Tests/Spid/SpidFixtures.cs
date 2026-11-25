using WearableDistributor.Spid;

namespace WearableDistributor.Core.Tests.Spid;

/// <summary>Synthetic forms and actors (no game data).</summary>
internal static class SpidFixtures
{
    public static DictionaryFormResolver Resolver() => new DictionaryFormResolver()
        .Add(SpidFormKind.Faction, "BanditFaction", SpidFormRef.FormId(0x1BCC0, "Skyrim.esm"), "Bandits")
        .Add(SpidFormKind.Faction, "ForswornFaction", SpidFormRef.FormId(0x43599, "Skyrim.esm"), "Forsworn")
        .Add(SpidFormKind.Faction, "JobFarmerFaction", SpidFormRef.FormId(0x51596, "Skyrim.esm"), "Farmers")
        .Add(SpidFormKind.Faction, "PotentialFollowerFaction", SpidFormRef.FormId(0x5C84D, "Skyrim.esm"))
        .Add(SpidFormKind.Race, "NordRace", SpidFormRef.FormId(0x13746, "Skyrim.esm"), "Nord")
        .Add(SpidFormKind.Race, "KhajiitRace", SpidFormRef.FormId(0x13745, "Skyrim.esm"), "Khajiit")
        .Add(SpidFormKind.Race, "NordRaceChild", SpidFormRef.FormId(0x2C659, "Skyrim.esm"))
        .Add(SpidFormKind.Class, "CombatArcher", SpidFormRef.FormId(0x1CE15, "Skyrim.esm"))
        .Add(SpidFormKind.Outfit, "BanditOutfit", SpidFormRef.FormId(0xD3E06, "Skyrim.esm"), "Bandit armor")
        .Add(SpidFormKind.Outfit, "FarmClothesOutfit", SpidFormRef.FormId(0x1C580, "Skyrim.esm"), "Farm clothes")
        .Add(SpidFormKind.Outfit, "OutfitA", SpidFormRef.FormId(0x801, "Test.esp"), "Outfit A")
        .Add(SpidFormKind.Outfit, "OutfitB", SpidFormRef.FormId(0x802, "Test.esp"), "Outfit B")
        .Add(SpidFormKind.Outfit, "OutfitC", SpidFormRef.FormId(0x803, "Test.esp"), "Outfit C")
        .Add(SpidFormKind.Npc, "BanditTemplate", SpidFormRef.FormId(0x39CFC, "Skyrim.esm"))
        .Add(SpidFormKind.FormList, "OutlawFactions", SpidFormRef.FormId(0x900, "Test.esp"), null,
            [SpidFormRef.EditorId("BanditFaction"), SpidFormRef.EditorId("ForswornFaction")])
        .Add(SpidFormKind.Item, "Torch01", SpidFormRef.FormId(0x1D4EC, "Skyrim.esm"), "Torch")
        .Add(SpidFormKind.Item, "Gold001", SpidFormRef.FormId(0xF, "Skyrim.esm"), "Gold");

    public static SpidActor Bandit(string name = "Bandit", SpidSex sex = SpidSex.Male, string race = "NordRace") => new()
    {
        FormRef = SpidFormRef.FormId(0x123, "Skyrim.esm"),
        EditorId = "EncBandit01" + name.Replace(" ", ""),
        Name = name,
        Plugin = "Skyrim.esm",
        Keywords = ["ActorTypeNPC"],
        Factions = [new(SpidFormRef.EditorId("BanditFaction"))],
        Race = SpidFormRef.EditorId(race),
        Class = SpidFormRef.EditorId("CombatArcher"),
        Outfit = SpidFormRef.EditorId("BanditOutfit"),
        TemplateEditorIds = ["BanditTemplate"],
        TemplateForms = [SpidFormRef.EditorId("BanditTemplate")],
        Sex = sex,
        Level = 12,
        Skills = new Dictionary<SpidSkill, int> { [SpidSkill.Archery] = 40 },
    };

    public static SpidActor Farmer(string name = "Farmer") => new()
    {
        FormRef = SpidFormRef.FormId(0x456, "Farmers.esp"),
        EditorId = "Farmer" + name.Replace(" ", ""),
        Name = name,
        Plugin = "Farmers.esp",
        Keywords = ["ActorTypeNPC"],
        Factions = [new(SpidFormRef.EditorId("JobFarmerFaction"), 1)],
        Race = SpidFormRef.EditorId("NordRace"),
        Outfit = SpidFormRef.EditorId("FarmClothesOutfit"),
        Sex = SpidSex.Female,
        Level = 3,
    };

    public static SpidLine Line(string text, SpidOptions? options = null) => SpidParserTests.Parse(text, options);

    public static SpidSourceFile File(string path, params string[] lines) => new(path, string.Join("\r\n", lines));
}
