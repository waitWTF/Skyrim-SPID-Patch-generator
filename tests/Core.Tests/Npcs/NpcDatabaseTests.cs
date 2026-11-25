using System.Diagnostics;

namespace WearableDistributor.Core.Tests.Npcs;

public sealed class NpcDatabaseTests
{
    private static NpcDatabase Synthetic(int count)
    {
        var random = new Random(7);
        string[] words = ["Bandit", "Farmer", "Guard", "Hunter", "Miner", "Priest", "Noble", "Vampire", "Thalmor", "Citizen"];
        string[] leaves = ["bandits.archers", "townsfolk.farmers", "guards.whiterun", "townsfolk.hunters", "townsfolk.miners"];
        var records = Enumerable.Range(0, count).Select(i =>
        {
            var word = words[random.Next(words.Length)];
            return new NpcRecord
            {
                Key = new NpcKey(i % 3 == 0 ? "Skyrim.esm" : $"Mod{i % 40}.esp", (uint)(0x800 + i)), EditorId = $"Enc{word}{i:00000}", Name = word + " " + i,
                OriginPlugin = i % 3 == 0 ? "Skyrim.esm" : $"Mod{i % 40}.esp", SourceMod = $"Mod {i % 40}", Sex = i % 2 == 0 ? NpcSex.Male : NpcSex.Female,
                CategoryId = leaves[random.Next(leaves.Length)], Status = CategoryStatus.Auto, Level = (short)random.Next(1, 60), Tags = i % 5 == 0 ? ["follower"] : []
            };
        });
        return new NpcDatabase(records);
    }

    [Fact]
    public void SearchOver50kRecordsIsUnder50Milliseconds()
    {
        var database = Synthetic(50_000);
        database.Search("warm-up");
        string[] queries = ["bandit", "farmer 12", "encguard", "skyrim.esm|0008", "zzz-no-match", "hunter"];
        var filters = new NpcFilter?[] { null, new() { CategoryId = "bandits" }, new() { Sex = NpcSex.Female, Tag = "follower" }, new() { MinLevel = 10, MaxLevel = 20, Plugin = "Mod7.esp" } };
        foreach (var query in queries)
            foreach (var filter in filters)
            {
                var watch = Stopwatch.StartNew();
                var result = database.Search(query, filter);
                watch.Stop();
                Assert.True(watch.Elapsed.TotalMilliseconds < 50, $"'{query}' took {watch.Elapsed.TotalMilliseconds:0.0} ms ({result.Count} hits)");
            }
        Assert.NotEmpty(database.Search("bandit", new NpcFilter { CategoryId = "bandits" }));
    }

    [Fact]
    public void FiltersAndCategoryNodesWork()
    {
        var database = Synthetic(2_000);
        Assert.All(database.Query(new NpcFilter { CategoryId = "townsfolk" }), npc => Assert.StartsWith("townsfolk.", npc.CategoryId));
        Assert.All(database.Query(new NpcFilter { Sex = NpcSex.Female }), npc => Assert.Equal(NpcSex.Female, npc.Sex));
        Assert.Equal(10, database.Search(null, null, limit: 10).Count);
        Assert.NotNull(database.Find("Skyrim.esm|000800"));
        Assert.NotNull(database.Find("0x000800~skyrim.esm"));
    }

    [Fact]
    public void NpcKeyParsesBothFormats()
    {
        Assert.Equal(new NpcKey("Skyrim.esm", 0x0136B8), NpcKey.Parse("Skyrim.esm|0136B8"));
        Assert.Equal(new NpcKey("skyrim.esm", 0x0136B8), NpcKey.Parse("0x0136B8~Skyrim.esm"));
        Assert.Equal("0x0136B8~Skyrim.esm", NpcKey.Parse("Skyrim.esm|0136B8").ScanFormId);
        Assert.False(NpcKey.TryParse("nonsense", out _));
    }
}
