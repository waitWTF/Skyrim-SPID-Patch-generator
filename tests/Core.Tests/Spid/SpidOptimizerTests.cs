using WearableDistributor.Spid;
using static WearableDistributor.Core.Tests.Spid.SpidFixtures;

namespace WearableDistributor.Core.Tests.Spid;

public sealed class SpidOptimizerTests
{
    private readonly DictionaryFormResolver resolver = Resolver();

    private static SpidFile Parse(string path, params string[] lines) => SpidParser.ParseFile(path, string.Join("\n", lines));

    private IReadOnlyList<SpidFinding> Analyze(IEnumerable<ISpidActor>? actors, params SpidFile[] files) =>
        SpidOptimizer.Analyze(files, null, resolver, actors);

    [Fact]
    public void FindsLinesShadowedByAnEarlierCertainLine()
    {
        var findings = Analyze(null, Parse("x_DISTR.ini", "Outfit = OutfitA||BanditFaction||-C", "Outfit = OutfitB|Bandit|BanditFaction||M/-C|NONE|50"));
        var finding = Assert.Single(findings, f => f.Kind == SpidFindingKinds.Unreachable);
        Assert.Equal(2, finding.Lines[0].LineNumber);
        Assert.Contains("never applies", finding.PlainMessage);
        Assert.Equal(SpidFixKind.MoveLine, finding.Fix.Kind);
    }

    [Fact]
    public void ANarrowerEarlierLineDoesNotShadow()
    {
        var findings = Analyze(null, Parse("x_DISTR.ini", "Outfit = OutfitA||BanditFaction||F", "Outfit = OutfitB||BanditFaction"));
        Assert.DoesNotContain(findings, f => f.Kind == SpidFindingKinds.Unreachable);
    }

    [Fact]
    public void FindsDuplicatesAndZeroChances()
    {
        var findings = Analyze(null, Parse("x_DISTR.ini", "Outfit = OutfitA||BanditFaction||-C||40", "Outfit = OutfitA|NONE|BanditFaction|NONE|-C|NONE|40", "Item = Torch01||||||0"));
        var duplicate = Assert.Single(findings, f => f.Kind == SpidFindingKinds.Duplicate);
        Assert.Contains("second roll", duplicate.PlainMessage);
        Assert.Single(findings, f => f.Kind == SpidFindingKinds.ChanceNeverApplies);
    }

    [Fact]
    public void WithoutActorsSuggestsExcludingChildren()
    {
        var finding = Assert.Single(Analyze(null, Parse("x_DISTR.ini", "Outfit = OutfitA||BanditFaction")), f => f.Kind == SpidFindingKinds.HitsChildren);
        Assert.Equal("-C", finding.Fix.Argument);
        Assert.Equal(SpidSeverity.Info, finding.Severity);
    }

    [Fact]
    public void WithActorsReportsChildrenFollowersAndEssentials()
    {
        var kid = new SpidActor { Name = "Kid", EditorId = "Kid01", Race = SpidFormRef.EditorId("NordRaceChild"), Factions = [new(SpidFormRef.EditorId("BanditFaction"))], Outfit = SpidFormRef.EditorId("BanditOutfit") };
        var follower = new SpidActor { Name = "Lydia", EditorId = "HousecarlWhiterun", IsTeammate = true, IsEssential = true, Factions = [new(SpidFormRef.EditorId("BanditFaction"))], Outfit = SpidFormRef.EditorId("BanditOutfit") };
        var findings = Analyze([Bandit(), kid, follower], Parse("x_DISTR.ini", "Outfit = OutfitA||BanditFaction"));
        Assert.Equal("Kid", SpidSimulator.ActorName(Assert.Single(Assert.Single(findings, f => f.Kind == SpidFindingKinds.HitsChildren).Actors)));
        Assert.Equal("-T", Assert.Single(findings, f => f.Kind == SpidFindingKinds.HitsFollowers).Fix.Argument);
        Assert.Equal("-HousecarlWhiterun", Assert.Single(findings, f => f.Kind == SpidFindingKinds.HitsEssential).Fix.Argument);
    }

    [Fact]
    public void WithActorsReportsUnreachableNoMatchAndUnwearable()
    {
        SpidCanWear canWear = (_, outfit) => !SpidFilterEvaluator.Same(outfit, SpidFormRef.EditorId("OutfitC"), resolver);
        var findings = SpidOptimizer.Analyze([Parse("x_DISTR.ini",
            "Outfit = OutfitA|Bandit||||NONE|100",
            "Outfit = OutfitB|EncBandit01Bandit",
            "Outfit = OutfitC||ForswornFaction",
            "Outfit = OutfitC||BanditFaction|||NONE|50")], null, resolver, [Bandit()], canWear);
        Assert.Contains(findings, f => f.Kind == SpidFindingKinds.Unreachable && f.Lines[0].LineNumber == 2);
        Assert.Contains(findings, f => f.Kind == SpidFindingKinds.NoMatches && f.Lines[0].LineNumber == 3);
    }

    [Fact]
    public void ReportsOverlapsBetweenGroupsAcrossFiles()
    {
        var mine = Parse("SSPG_10_Mine_DISTR.ini", "Outfit = OutfitA||BanditFaction||-C||40", "Outfit = OutfitB||BanditFaction||-C||58.3333");
        var other = Parse("OtherMod_DISTR.ini", "Outfit = OutfitC|ActorTypeNPC||||NONE|30");
        var findings = Analyze([Bandit(), Farmer()], mine, other);
        var overlap = Assert.Single(findings, f => f.Kind == SpidFindingKinds.Overlap);
        Assert.Equal(SpidSeverity.Warning, overlap.Severity);
        Assert.Contains("OtherMod_DISTR.ini is checked before SSPG_10_Mine_DISTR.ini", overlap.PlainMessage);
        Assert.Single(overlap.Actors);
    }

    [Fact]
    public void GroupsAreConsecutiveLinesWithIdenticalFilters()
    {
        var file = Parse("x_DISTR.ini", "Outfit = OutfitA||BanditFaction||-C||40", "Outfit = OutfitB||BanditFaction||-C||58.3333", "Outfit = OutfitC||ForswornFaction");
        Assert.Equal([2, 1], SpidOptimizer.Groups(file.Lines).Select(g => g.Count));
    }

    [Fact]
    public void LevelFiltersOnRandomLinesAreFlagged() =>
        Assert.Contains(Analyze(null, Parse("x_DISTR.ini", "Outfit = OutfitA|||5/20|-C||40")), f => f.Kind == SpidFindingKinds.LevelFilterOnRandom);

    [Fact]
    public void FindingsHaveStableIds()
    {
        var a = Analyze(null, Parse("x_DISTR.ini", "Outfit = OutfitA", "Outfit = OutfitB")).Select(f => f.Id).ToList();
        var b = Analyze(null, Parse("x_DISTR.ini", "Outfit = OutfitA", "Outfit = OutfitB")).Select(f => f.Id).ToList();
        Assert.Equal(a, b);
        Assert.Equal(a.Count, a.Distinct().Count());
    }
}
