using WearableDistributor.Assignments;
using WearableDistributor.Builds;
using WearableDistributor.Migration;

namespace WearableDistributor.Core.Tests.Migration;

/// <summary>Synthetic settings files shaped like every schema the 0.4.x apps wrote (1–7) migrate to schema 8.</summary>
public sealed class SettingsMigrationTests
{
    public SettingsMigrationTests() => Loc.Initialize("en");

    private const string Rule = "{\"Collection\":\"Skyrim + official DLC\",\"Group\":\"Farmers\",\"Filters\":[]}";
    private const string FactionRule = "{\"Collection\":\"Skyrim + official DLC\",\"Group\":\"Raiders\",\"Filters\":[{\"EditorId\":\"BanditFaction\",\"Plugin\":\"Skyrim.esm\",\"Category\":\"Faction\",\"TargetKind\":\"Faction\",\"LocalId\":124}]}";

    public static TheoryData<int, string> Fixtures => new()
    {
        // 1: no schema field at all, plain chance and sex.
        { 1, "{\"OutputPath\":\"OUT\",\"DistributionSettings\":{\"Farm Clothes.esp\":{\"Chance\":\"25\",\"Gender\":\"Female\",\"TargetRules\":[" + Rule + "]}}}" },
        // 2: 100 % chance → "always".
        { 2, "{\"SchemaVersion\":2,\"OutputPath\":\"OUT\",\"DistributionSettings\":{\"Farm Clothes.esp\":{\"Chance\":\"100\",\"TargetRules\":[" + Rule + "]}}}" },
        // 3: trader stock.
        { 3, "{\"SchemaVersion\":3,\"OutputPath\":\"OUT\",\"DistributionSettings\":{\"Farm Clothes.esp\":{\"Chance\":\"30\",\"MerchantCategories\":[\"Clothing traders\"],\"TargetRules\":[" + Rule + "]}}}" },
        // 4: traders only.
        { 4, "{\"SchemaVersion\":4,\"OutputPath\":\"OUT\",\"DistributionSettings\":{\"Farm Clothes.esp\":{\"DistributeToNpcs\":false,\"MerchantCategories\":[\"Clothing traders\"]}}}" },
        // 5: parts, excluded pieces, a named outfit variant.
        { 5, "{\"SchemaVersion\":5,\"OutputPath\":\"OUT\",\"DistributionSettings\":{\"Farm Clothes.esp|outfit|Red\":{\"OutfitName\":\"Red\",\"Chance\":\"50\",\"PartPreset\":\"Custom\",\"PartChoices\":[{\"FormId\":\"0x000801~Farm Clothes.esp\",\"Mode\":\"Optional\",\"Chance\":60}],\"ExcludedPieceFormIds\":[\"0x000802~Farm Clothes.esp\"],\"TargetRules\":[" + FactionRule + "]}}}" },
        // 6: matching variants.
        { 6, "{\"SchemaVersion\":6,\"OutputPath\":\"OUT\",\"DistributionSettings\":{\"Farm Clothes.esp\":{\"Chance\":\"40\",\"MatchVariants\":true,\"PreferredColor\":\"Red\",\"TargetRules\":[" + Rule + "]}}}" },
        // 7: a weighted wardrobe pool of two outfits.
        { 7, "{\"SchemaVersion\":7,\"OutputPath\":\"OUT\",\"DistributionSettings\":{" +
             "\"Bandit A.esp\":{\"WardrobeName\":\"Bandit looks\",\"WardrobeWeight\":1,\"Chance\":\"40\",\"TargetRules\":[" + FactionRule + "]}," +
             "\"Bandit B.esp\":{\"WardrobeName\":\"Bandit looks\",\"WardrobeWeight\":3,\"Chance\":\"40\",\"TargetRules\":[" + FactionRule + "]}," +
             "\"Farm Clothes.esp\":{\"Chance\":\"25\",\"TargetRules\":[" + Rule + "]}}}" },
    };

    private static string Fixture(int schema) => Fixtures.Select(row => ((ITheoryDataRow)row).GetData()).Single(data => (int)data[0]! == schema)[1]!.ToString()!;

    private static (string Path, string Out, string Original) Write(string json)
    {
        var folder = TestEnvironment.NewFolder("migration");
        var output = Path.Combine(folder, "WD Output");
        var path = Path.Combine(folder, "settings.json");
        var text = json.Replace("OUT", output.Replace("\\", "\\\\"));
        File.WriteAllText(path, text);
        return (path, output, text);
    }

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void EverySchemaMigratesToOneLegacyBuildWithTheOldFileNames(int schema, string json)
    {
        var (path, output, original) = Write(json);
        var result = SettingsMigration.LoadAndMigrate(path);
        Assert.True(result.Migrated);
        Assert.Equal(schema, result.FromSchema);
        var backup = Path.Combine(Path.GetDirectoryName(path)!, SettingsMigration.BackupFileName);
        Assert.Equal(original, File.ReadAllText(backup));

        var reopened = BuildStore.Open(path);
        Assert.False(reopened.Migration!.Migrated);
        Assert.Equal(8, reopened.Preferences.SchemaVersion);
        var build = Assert.Single(reopened.Builds);
        Assert.Equal(SettingsMigration.LegacyBuildName, build.Name);
        Assert.True(build.IsLegacy);
        Assert.Equal(output, build.OutputFolder);
        Assert.Equal(("WearableDistributor.esp", "WearableDistributor_DISTR.ini", "WearableDistributor.patch.json"), (build.Files.Plugin, build.Files.Ini, build.Files.Manifest));
        // The old settings stay in place for the earlier patch writer.
        Assert.Equal(reopened.Preferences.DistributionSettings.Count, build.Assignments.Sum(a => a.Legacy!.Members.Count));
        Assert.All(build.Assignments, a => Assert.NotNull(a.Legacy));

        var farm = build.Assignments.FirstOrDefault(a => a.Legacy!.Members.Any(m => m.SourcePlugin == "Farm Clothes.esp"));
        switch (schema)
        {
            case 1:
                Assert.Equal(SexChoice.Women, farm!.Who.Sex);
                Assert.Equal(25, farm.Sometimes!.Entries.Single().Share);
                Assert.Equal(75, farm.Sometimes.KeepOriginalShare);
                Assert.Equal("townsfolk.farmers", farm.Who.Categories.Single().Id);
                Assert.Equal(PatchGenerator.StableEditorIdFor("Farm Clothes.esp", "Farm Clothes"), farm.Sometimes.Entries[0].Outfit.EditorId);
                break;
            case 2:
                Assert.NotNull(farm!.Always);
                Assert.Null(farm.Sometimes);
                break;
            case 3:
                Assert.Equal(["Clothing traders"], farm!.Legacy!.Members[0].Options.MerchantCategories);
                break;
            case 4:
                Assert.Null(farm!.Always); Assert.Null(farm.Sometimes);
                Assert.False(farm.Legacy!.Members[0].Options.DistributeToNpcs);
                break;
            case 5:
                var member = farm!.Legacy!.Members.Single();
                Assert.Equal("Red", member.OutfitName);
                Assert.Equal("Optional", member.Options.PartChoices.Single().Mode);
                Assert.Equal(["0x000802~Farm Clothes.esp"], member.Options.ExcludedPieceFormIds);
                var audience = farm.Who.LegacyAudiences.Single().Single();
                Assert.Equal(("Faction", "BanditFaction", "0x00007C~Skyrim.esm"), (audience.Kind, audience.EditorId, audience.Form));
                break;
            case 6:
                Assert.True(farm!.Legacy!.Members[0].Options.MatchVariants);
                break;
            case 7:
                var pool = build.Assignments.Single(a => a.Name == "Bandit looks");
                Assert.Equal(Stability.MayChangeOverTime, pool.Sometimes!.Stability);
                Assert.Equal([10m, 30m], pool.Sometimes.Entries.Select(e => e.Share));
                Assert.Equal(60, pool.Sometimes.KeepOriginalShare);
                Assert.Equal(2, pool.Legacy!.Members.Count);
                Assert.Equal(2, build.Assignments.Count);
                break;
        }
    }

    [Fact]
    public void EmptySettingsNeedNoBuildAndAreNotMigratedTwice()
    {
        var (path, _, _) = Write("{\"SchemaVersion\":5,\"Language\":\"en\"}");
        var first = SettingsMigration.LoadAndMigrate(path);
        Assert.Empty(first.Preferences.Builds);
        Assert.True(File.Exists(Path.Combine(Path.GetDirectoryName(path)!, SettingsMigration.BackupFileName)));
        var second = SettingsMigration.LoadAndMigrate(path);
        Assert.False(second.Migrated);
    }

    [Fact]
    public void MigratedSettingsStillLoadInTheEarlierReader()
    {
        var (path, _, _) = Write(Fixture(7));
        SettingsMigration.LoadAndMigrate(path);
        var loaded = PreferencesService.Load(path);
        Assert.Equal(3, loaded.DistributionSettings.Count);
        Assert.Equal(3, loaded.DistributionSettings["Bandit B.esp"].WardrobeWeight);
    }

    [Fact]
    public void LegacyPayloadRebuildsTheEarlierConfiguration()
    {
        var (path, output, _) = Write(Fixture(5));
        var build = SettingsMigration.LoadAndMigrate(path).Preferences.Builds.Single();
        var plugin = new PluginEntry
        {
            Plugin = "Farm Clothes.esp",
            Pieces = [new WearableRecord { Plugin = "Farm Clothes.esp", LocalId = 0x801, Name = "Hat" }, new WearableRecord { Plugin = "Farm Clothes.esp", LocalId = 0x802, Name = "Shirt" }],
        };
        var scan = new WearableScanResult();
        scan.Plugins.Add(plugin);
        scan.Targets.Add(new KeywordChoice { EditorId = "BanditFaction", Plugin = "Skyrim.esm", LocalId = 124, TargetKind = "Faction", Category = "Faction" });
        var config = Assert.Single(LegacyBuildGenerator.Configurations(build, scan, out var problems));
        Assert.Empty(problems);
        Assert.Equal("Red", config.OutfitName);
        Assert.Equal("50", config.Chance);
        Assert.Equal("Optional", config.Pieces[0].PartMode);
        Assert.Equal(60, config.Pieces[0].OptionalChance);
        Assert.False(config.Pieces[1].Include);
        Assert.Equal("BanditFaction", config.TargetRules.Single().Filters.Single().EditorId);
        Assert.Equal(output, build.OutputFolder);
    }
}
