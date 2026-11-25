using System.Security.Cryptography;

namespace WearableDistributor.Core.Tests.Demo;

public sealed class DemoGameTests
{
    private static (DemoGame Game, WearableScanResult Scan, NpcDatabase Database) Scanned()
    {
        var game = DemoGameGenerator.Create(Path.Combine(TestEnvironment.NewFolder(), "demo"));
        var scan = new WearableScanService().Scan(game.ModsPath, game.ScanPreferences(), game.DataPath, null, CancellationToken.None);
        var database = NpcDatabase.Build(scan.NpcSource, new NpcDatabaseOptions { ModOfPlugin = game.ModOf });
        database.Classify();
        return (game, scan, database);
    }

    [Fact]
    public void DemoHasTheMo2LayoutAndContent()
    {
        var game = DemoGameGenerator.Create(Path.Combine(TestEnvironment.NewFolder(), "demo"));
        Assert.True(File.Exists(game.ModOrganizerIni));
        Assert.True(File.Exists(Path.Combine(game.DataPath, "Skyrim.esm")));
        Assert.True(File.Exists(Path.Combine(game.DataPath, "Dawnguard.esm")));
        Assert.True(Directory.Exists(game.OverwritePath));
        Assert.Contains("+" + DemoGameGenerator.FolkMod, File.ReadAllText(game.ModlistTxt));
        Assert.Contains("*" + DemoGameGenerator.BanditPlugin, File.ReadAllText(game.PluginsTxt));
        Assert.Equal(2, game.DistributionFiles.Count);
        Assert.All(game.DistributionFiles, path => Assert.EndsWith("_DISTR.ini", path));
        Assert.InRange(game.NpcCount, 250, 350);
        Assert.Contains(game.Expected.Values, e => e.Status == CategoryStatus.Suggested);
    }

    [Fact]
    public void DemoIsDeterministic()
    {
        var a = DemoGameGenerator.Create(Path.Combine(TestEnvironment.NewFolder(), "a"));
        var b = DemoGameGenerator.Create(Path.Combine(TestEnvironment.NewFolder(), "b"));
        Assert.Equal(Hashes(a.Root, a.Root), Hashes(b.Root, b.Root));
        static Dictionary<string, string> Hashes(string root, string strip) => Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Where(path => !path.EndsWith("ModOrganizer.ini", StringComparison.Ordinal))
            .ToDictionary(path => Path.GetRelativePath(strip, path), path => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))));
    }

    [Fact]
    public void DemoRefusesToOverwriteAForeignFolder()
    {
        var folder = TestEnvironment.NewFolder();
        File.WriteAllText(Path.Combine(folder, "keep.txt"), "user file");
        Assert.Throws<InvalidOperationException>(() => DemoGameGenerator.Create(folder));
        Assert.True(File.Exists(Path.Combine(folder, "keep.txt")));
    }

    [Fact]
    public void DemoScansAndClassifiesAtLeast90Percent()
    {
        var (game, scan, database) = Scanned();
        Assert.Equal(6, scan.LoadOrder.Count);
        Assert.Equal(game.NpcCount, database.Count);
        var misses = new List<string>();
        foreach (var (key, expectation) in game.Expected)
        {
            var npc = database.Find(key);
            Assert.NotNull(npc);
            var ok = expectation.Status switch
            {
                CategoryStatus.Auto => npc.Status == CategoryStatus.Auto && npc.CategoryId == expectation.CategoryId,
                CategoryStatus.Suggested => npc.Status == CategoryStatus.Suggested && npc.SuggestedCategoryId == expectation.CategoryId,
                _ => npc.Status == CategoryStatus.Uncategorized
            };
            if (!ok) misses.Add($"{npc.EditorId}: expected {expectation.CategoryId} ({expectation.Status}), got {npc.CategoryId}/{npc.SuggestedCategoryId} {npc.Confidence:0.00} ({npc.Status})");
        }
        var accuracy = 1 - (double)misses.Count / game.Expected.Count;
        Assert.True(accuracy >= 0.9, $"Accuracy {accuracy:P1}. Misses:\n" + string.Join("\n", misses));
    }

    [Fact]
    public void DemoDatabaseResolvesTemplatesAndEvidence()
    {
        var (game, _, database) = Scanned();
        var archer = database.Records.Single(npc => npc.EditorId == "LvlBanditMissile");
        Assert.True(archer.Flags.HasFlag(NpcFlags.Leveled));
        Assert.Equal("LCharBanditMissile", archer.Template!.TemplateEditorId);
        Assert.Contains(archer.Template.LeveledAncestry, list => list.EditorId == "SubCharBandit01Missile" && Math.Abs(list.Share - 0.5) < 0.001);
        Assert.Contains(archer.Classes, c => c.EditorId == "EncClassBanditMissile" && c.Share > 0.999);
        Assert.Equal(NpcSex.Varies, archer.Sex);
        Assert.True(archer.IsEncountered && archer.PlacedCount == 4);
        Assert.Contains("race.varies", archer.Tags);

        var leaf = database.Records.First(npc => npc.EditorId.StartsWith("EncBandit01Missile", StringComparison.Ordinal));
        Assert.True(leaf.Flags.HasFlag(NpcFlags.TemplateOnly));
        Assert.Contains("SubCharBandit01Missile", leaf.InLeveledLists);

        var follower = database.Records.First(npc => npc.EditorId.StartsWith("DemoFollower", StringComparison.Ordinal));
        Assert.Contains(follower.Factions, f => f.EditorId == "CurrentFollowerFaction" && f.Rank == -1);
        Assert.Contains("follower", follower.Tags); Assert.Contains("spouse", follower.Tags);
        Assert.NotEmpty(follower.FollowerEvidence);

        var guard = database.Records.First(npc => npc.EditorId.StartsWith("GuardWhiterun", StringComparison.Ordinal));
        Assert.Contains("hold.whiterun", guard.Tags);
        Assert.Contains("side.imperial", guard.Tags);
        Assert.Equal("GuardWhiterunOutfit", guard.DefaultOutfit!.EditorId);

        var wolf = database.Records.Single(npc => npc.EditorId == "DemoWolf");
        Assert.False(wolf.IsHumanoid);
        Assert.Equal(DemoGameGenerator.FolkMod, database.Records.First(npc => npc.OriginPlugin == DemoGameGenerator.FolkPlugin).SourceMod);
        Assert.Contains(TaxonomyTree.UncategorizedNodes(database), node => node.Id == TaxonomyTree.UncategorizedFromPrefix + DemoGameGenerator.FolkMod);
        var counts = database.CountByCategory();
        Assert.True(counts["guards"] >= 36);
        Assert.True(counts[TaxonomyTree.UncategorizedFromPrefix + DemoGameGenerator.FolkMod] >= 8);
    }

    [Fact]
    public void DemoDatabaseRoundTripsThroughTheCache()
    {
        var (_, _, database) = Scanned();
        var path = Path.Combine(TestEnvironment.NewFolder(), "npcs.json");
        database.SaveFile(path);
        var loaded = NpcDatabase.LoadFile(path);
        Assert.Equal(database.Count, loaded.Count);
        var original = database.Records.Single(npc => npc.EditorId == "LvlBanditMissile");
        var copy = loaded.Find(original.Key)!;
        Assert.Equal(original.CategoryId, copy.CategoryId);
        Assert.Equal(original.RecordHash, copy.RecordHash);
        Assert.Equal(original.Template!.LeveledAncestry.Count, copy.Template!.LeveledAncestry.Count);
        Assert.Equal(original.Categories[0].Evidence.Count, copy.Categories[0].Evidence.Count);
    }
}
