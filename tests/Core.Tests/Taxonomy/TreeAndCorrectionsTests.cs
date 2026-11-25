namespace WearableDistributor.Core.Tests.Taxonomy;

public sealed class TreeAndCorrectionsTests
{
    [Fact]
    public void TreeHas92LeavesWithUniqueStableIds()
    {
        var tree = TaxonomyTree.Default;
        Assert.Equal(92, tree.Leaves.Count);
        Assert.Equal(18, tree.Groups.Count);
        var ids = tree.Groups.Select(g => g.Id).Concat(tree.Leaves.Select(l => l.Id)).ToList();
        Assert.Equal(ids.Count, ids.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(tree.Leaves, leaf => Assert.Equal(leaf.ParentId + "." + leaf.Id.Split('.')[1], leaf.Id));
        Assert.True(tree.IsLeaf("bandits.archers"));
        Assert.All(tree.Groups, group => Assert.True(tree.IsLeaf(tree.DefaultLeafOf(group.Id))));
        Assert.Equal("Uncategorized (from My Mod)", TaxonomyTree.UncategorizedFrom("My Mod").DisplayName);
    }

    [Fact]
    public void EverySignalTargetsAKnownCategory()
    {
        _ = new NpcClassifier(); // throws on unknown targets
        Assert.All(TaxonomySignalTable.Default.Signals, s => Assert.True(TaxonomyTree.Default.Contains(s.Target), s.Target));
    }

    [Fact]
    public void CorrectionOverridesRuleAndClassifier()
    {
        var classifier = new NpcClassifier();
        var corrections = new CategoryCorrections();
        var npc = ClassifierTests.ModdedFollower();
        npc.RecordHash = "aaaa";
        classifier.Apply(npc, corrections);
        Assert.Equal(CategoryStatus.Suggested, npc.Status);

        corrections.AddRule(new CategoryRule { Plugin = "SeraphineFollower.esp", EditorIdGlob = "SFL_*", CategoryId = "unique.named" });
        classifier.Apply(npc, corrections);
        Assert.Equal(("unique.named", CategoryStatus.Rule), (npc.CategoryId, npc.Status));

        corrections.Set(npc, "followers.modded");
        classifier.Apply(npc, corrections);
        Assert.Equal(("followers.modded", CategoryStatus.Corrected, 1.0), (npc.CategoryId, npc.Status, npc.Confidence));
        Assert.Contains("follower", npc.Tags);
        Assert.Equal("You chose this category", npc.Primary!.Evidence[0].Text);
        Assert.False(corrections.IsStale(npc));
        npc.RecordHash = "bbbb";
        Assert.True(corrections.IsStale(npc));

        var archer = ClassifierTests.BanditArcher();
        corrections.AddRule(new CategoryRule { Template = "Skyrim.esm|01E770", CategoryId = "bandits.bosses" });
        classifier.Apply(archer, corrections);
        Assert.Equal("bandits.bosses", archer.CategoryId);
    }

    [Fact]
    public void CorrectionsPersistWithSchemaVersion()
    {
        var path = Path.Combine(TestEnvironment.NewFolder(), CategoryCorrections.FileName);
        var corrections = new CategoryCorrections();
        var npc = ClassifierTests.Farmer(); npc.RecordHash = "1234";
        corrections.Set(npc, "townsfolk.hunters", tagsAdd: ["follower"]);
        corrections.AddRule(new CategoryRule { Plugin = "X.esp", CategoryId = "bandits.archers" });
        corrections.Save(path);
        Assert.Contains("\"SchemaVersion\": 1", File.ReadAllText(path));
        var loaded = CategoryCorrections.Load(path);
        Assert.Equal("townsfolk.hunters", loaded.Resolve(npc)!.CategoryId);
        Assert.Single(loaded.Rules);
        Assert.False(loaded.IsReadOnly);
        Assert.StartsWith(PlatformPaths.SettingsRoot, CategoryCorrections.DefaultPath);

        File.WriteAllText(path, File.ReadAllText(path).Replace("\"SchemaVersion\": 1", "\"SchemaVersion\": 99"));
        var newer = CategoryCorrections.Load(path);
        Assert.True(newer.IsReadOnly);
        Assert.Throws<InvalidOperationException>(() => newer.Save(path));
    }

    [Fact]
    public void RekeyFollowsTheEditorIdWhenTheLocalIdChanges()
    {
        var corrections = new CategoryCorrections();
        var old = ClassifierTests.ModdedFollower();
        corrections.Set(old, "followers.modded");
        var moved = ClassifierTests.ModdedFollower(); moved.Key = new NpcKey("SeraphineFollower.esp", 0x000802);
        var result = corrections.Rekey(new NpcDatabase([moved]));
        Assert.Single(result);
        Assert.Equal("followers.modded", corrections.Resolve(moved)!.CategoryId);
    }
}
