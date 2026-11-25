using WearableDistributor.Spid;
using static WearableDistributor.Core.Tests.Spid.SpidFixtures;

namespace WearableDistributor.Core.Tests.Spid;

public sealed class SpidFilterEvaluatorTests
{
    private readonly DictionaryFormResolver resolver = Resolver();

    private bool Matches(string line, ISpidActor actor, SpidOptions? options = null) =>
        SpidFilterEvaluator.Matches(Line(line, options), actor, resolver, options);

    [Theory]
    [InlineData("Outfit = OutfitA|Bandit", true)]               // exact name, case-insensitive
    [InlineData("Outfit = OutfitA|bandit", true)]
    [InlineData("Outfit = OutfitA|EncBandit01Bandit", true)]    // EditorID
    [InlineData("Outfit = OutfitA|BanditTemplate", true)]       // template EditorID
    [InlineData("Outfit = OutfitA|ActorTypeNPC", true)]         // keyword
    [InlineData("Outfit = OutfitA|Band", false)]                // no partial without *
    [InlineData("Outfit = OutfitA|*band", true)]
    [InlineData("Outfit = OutfitA|*Guard", false)]
    [InlineData("Outfit = OutfitA|Guard,Bandit", true)]         // OR
    [InlineData("Outfit = OutfitA|Bandit+ActorTypeNPC", true)]  // AND
    [InlineData("Outfit = OutfitA|Bandit+Guard", false)]
    [InlineData("Outfit = OutfitA|Bandit,-ActorTypeNPC", false)] // exclusions are ANDed
    [InlineData("Outfit = OutfitA|-Guard", true)]
    [InlineData("Outfit = OutfitA|-Bandit+ActorTypeNPC", false)] // '-' inside '+' is literal and never matches
    public void StringFilters(string line, bool expected) => Assert.Equal(expected, Matches(line, Bandit()));

    [Theory]
    [InlineData("Outfit = OutfitA||BanditFaction", true)]
    [InlineData("Outfit = OutfitA||0x1BCC0~Skyrim.esm", true)]  // FormID and EditorID meet in the resolver
    [InlineData("Outfit = OutfitA||ForswornFaction", false)]
    [InlineData("Outfit = OutfitA||NordRace+BanditFaction", true)]
    [InlineData("Outfit = OutfitA||KhajiitRace+BanditFaction", false)]
    [InlineData("Outfit = OutfitA||-NordRace", false)]
    [InlineData("Outfit = OutfitA||CombatArcher", true)]        // class
    [InlineData("Outfit = OutfitA||BanditOutfit", true)]        // initial default outfit
    [InlineData("Outfit = OutfitA||BanditTemplate", true)]      // NPC template
    [InlineData("Outfit = OutfitA||OutlawFactions", true)]      // form list, recursive
    [InlineData("Outfit = OutfitA||Skyrim.esm", true)]          // plugin of origin
    [InlineData("Outfit = OutfitA||-Skyrim.esm", false)]
    [InlineData("Outfit = OutfitA||Dawnguard.esm", false)]
    public void FormFilters(string line, bool expected) => Assert.Equal(expected, Matches(line, Bandit()));

    [Fact]
    public void UnknownFilterFormDropsTheLineByDefault()
    {
        var match = SpidFilterEvaluator.Evaluate(Line("Outfit = OutfitA||MissingFaction,BanditFaction").Entry, Bandit(), resolver);
        Assert.False(match.Matches);
        Assert.Equal(SpidFilterSection.Line, match.FailedSection);
        Assert.True(Matches("Outfit = OutfitA||MissingFaction,BanditFaction", Bandit(), new SpidOptions { UnresolvedFilter = SpidUnresolvedFilter.AtomNeverMatches }));
    }

    [Theory]
    [InlineData("Outfit = OutfitA|||10/20", true)]
    [InlineData("Outfit = OutfitA|||12/12", true)]
    [InlineData("Outfit = OutfitA|||13", false)]
    [InlineData("Outfit = OutfitA|||12", true)]
    [InlineData("Outfit = OutfitA|||2(40/100)", true)]
    [InlineData("Outfit = OutfitA|||2(41/100)", false)]
    [InlineData("Outfit = OutfitA|||14(0/10)", true)]          // missing skill = 0
    [InlineData("Outfit = OutfitA|||w2(1/2)", false)]          // no weights known
    public void LevelFilters(string line, bool expected) => Assert.Equal(expected, Matches(line, Bandit()));

    [Theory]
    [InlineData("M", true)]
    [InlineData("F", false)]
    [InlineData("-F", true)]
    [InlineData("-U", true)]
    [InlineData("U", false)]
    [InlineData("-C", true)]
    [InlineData("C", false)]
    [InlineData("-T", true)]
    [InlineData("-D", true)]
    [InlineData("-L", true)]
    [InlineData("M/-U/-C/-S", true)]
    public void Traits(string traits, bool expected) => Assert.Equal(expected, Matches("Outfit = OutfitA||||" + traits, Bandit()));

    [Fact]
    public void ChildByRaceNameAndTeammateByFaction()
    {
        var child = new SpidActor { Name = "Kid", Race = SpidFormRef.EditorId("NordRaceChild"), Outfit = SpidFormRef.EditorId("FarmClothesOutfit") };
        Assert.False(Matches("Outfit = OutfitA||||-C", child));
        var follower = new SpidActor { Name = "Lydia", Factions = [new(SpidFormRef.FormId(0x5C84D, "Skyrim.esm"))] };
        Assert.False(Matches("Outfit = OutfitA||||-T", follower));
        Assert.True(Matches("Outfit = OutfitA||||T", follower));
    }

    [Fact]
    public void ExtraKeywordsCountAsKeywords() =>
        Assert.True(SpidFilterEvaluator.Matches(Line("Outfit = OutfitA|MyGroup"), Bandit(), resolver, null, ["MyGroup"]));

    [Fact]
    public void LegacyBucketsRequireEveryKindOfClause()
    {
        var legacy = new SpidOptions { FilterCombination = SpidFilterCombination.LegacyBuckets };
        Assert.True(Matches("Outfit = OutfitA|Bandit+ActorTypeNPC,Guard", Bandit()));
        Assert.False(Matches("Outfit = OutfitA|Bandit+ActorTypeNPC,Guard", Bandit(), legacy));
        Assert.True(Matches("Outfit = OutfitA|Guard,*band", Bandit()));
        Assert.False(Matches("Outfit = OutfitA|Guard,*band", Bandit(), legacy));
    }

    [Fact]
    public void ExplainsFailures()
    {
        var result = SpidFilterEvaluator.Evaluate(Line("Outfit = OutfitA||||F").Entry, Bandit(), resolver);
        Assert.Equal(SpidFilterSection.Traits, result.FailedSection);
        Assert.Equal("the line is for women only", result.Reason);
    }
}
