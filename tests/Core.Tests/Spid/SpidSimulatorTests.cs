using WearableDistributor.Spid;
using static WearableDistributor.Core.Tests.Spid.SpidFixtures;

namespace WearableDistributor.Core.Tests.Spid;

public sealed class SpidSimulatorTests
{
    private readonly DictionaryFormResolver resolver = Resolver();

    private SpidActorResult One(ISpidActor actor, SpidOptions? options = null, SpidCanWear? canWear = null, params SpidSourceFile[] files) =>
        new SpidSimulator(options, resolver, canWear).Simulate(files, [actor]).Actors.Single();

    private static readonly SpidSourceFile PickOne = File("SSPG_10_Bandits_DISTR.ini",
        "; group \"Bandit looks\"",
        "Outfit = 0x801~Test.esp|NONE|BanditFaction|NONE|-C|NONE|40",
        "Outfit = 0x802~Test.esp|NONE|BanditFaction|NONE|-C|NONE|58.3333");

    [Fact]
    public void WorkedExampleGivesFortyThirtyFiveTwentyFive()
    {
        var result = One(Bandit(), files: PickOne);
        Assert.Equal(0.40, result.ProbabilityOf(SpidFormRef.FormId(0x801, "Test.esp")), 6);
        Assert.Equal(0.35, result.ProbabilityOf(SpidFormRef.FormId(0x802, "Test.esp")), 5);
        Assert.Equal(0.25, result.KeepOriginalProbability, 5);
        Assert.Equal("Outfit A", result.MostLikely.DisplayName);
        Assert.Equal(2, result.OutfitLines.Count);
        Assert.Equal(0.6, result.OutfitLines[1].ReachProbability, 9);
        Assert.Equal(0.583333, result.OutfitLines[1].Chance, 6);
        Assert.StartsWith("Bandit most likely wears Outfit A (40 %) from the rule in SSPG_10_Bandits_DISTR.ini line 2", result.Explanations[0]);
        Assert.Contains(result.Explanations, e => e.StartsWith("Keeps the original outfit: 25 %"));
    }

    [Fact]
    public void ProbabilitiesSumToOne()
    {
        var result = One(Bandit(), files: PickOne);
        Assert.Equal(1.0, result.Outcomes.Sum(o => o.Probability), 9);
    }

    [Fact]
    public void LinesAfterACertainLineAreNeverReached()
    {
        var result = One(Bandit(), files: File("x_DISTR.ini", "Outfit = OutfitC||BanditFaction", "Outfit = OutfitA||BanditFaction||||50"));
        Assert.Equal(1.0, result.MostLikely.Probability);
        Assert.Equal(0, result.OutfitLines[1].WinProbability);
        Assert.Contains("never reached because the rule in x_DISTR.ini line 1 always applies first", result.OutfitLines[1].Explanation);
    }

    [Fact]
    public void FilesAreCheckedInCaseSensitiveAsciiOrder()
    {
        var lower = File("a_DISTR.ini", "Outfit = OutfitA");
        var upper = File("B_DISTR.ini", "Outfit = OutfitB");
        Assert.Equal("Outfit B", One(Bandit(), null, null, lower, upper).MostLikely.DisplayName);          // 'B' (0x42) < 'a' (0x61)
        Assert.Equal("Outfit A", One(Bandit(), new SpidOptions { PathOrder = SpidPathOrder.OrdinalIgnoreCase }, null, lower, upper).MostLikely.DisplayName);
        Assert.Equal("Outfit A", One(Bandit(), new SpidOptions { CrossFileOrder = SpidCrossFileOrder.ZtoA }, null, lower, upper).MostLikely.DisplayName);
        Assert.Equal("Outfit A", One(Bandit(), SpidOptions.For(SpidVersion.V6), null, lower, upper).MostLikely.DisplayName);
        Assert.Equal(["B_DISTR.ini", "ZZ_DISTR.ini", "_x_DISTR.ini", "a_DISTR.ini"],
            SpidSimulator.OrderPaths(["a_DISTR.ini", "_x_DISTR.ini", "ZZ_DISTR.ini", "B_DISTR.ini"], SpidOptions.Default));
    }

    [Fact]
    public void RaceFallThroughSkewsTheShares()
    {
        // A Khajiit can't wear Outfit A: its 40 % falls through, so B applies with its own 58.33 %.
        SpidCanWear canWear = (actor, outfit) => !(SpidFilterEvaluator.Same(actor.Race!, SpidFormRef.EditorId("KhajiitRace"), resolver) &&
                                                   SpidFilterEvaluator.Same(outfit, SpidFormRef.EditorId("OutfitA"), resolver));
        var result = One(Bandit("Khajiit bandit", race: "KhajiitRace"), null, canWear, PickOne);
        Assert.Equal(0, result.ProbabilityOf(SpidFormRef.FormId(0x801, "Test.esp")));
        Assert.Equal(0.583333, result.ProbabilityOf(SpidFormRef.FormId(0x802, "Test.esp")), 6);
        Assert.Equal(0.416667, result.KeepOriginalProbability, 6);
        Assert.False(result.OutfitLines[0].CanWear);
        Assert.Contains("can't wear Outfit A", result.OutfitLines[0].Explanation);
        Assert.Equal(1.0, result.OutfitLines[1].ReachProbability);
    }

    [Fact]
    public void ActorsWithoutDefaultOutfitNeverGetOne()
    {
        var naked = new SpidActor { Name = "Ghost", Factions = [new(SpidFormRef.EditorId("BanditFaction"))], Outfit = null };
        var result = One(naked, files: PickOne);
        Assert.True(result.MostLikely.IsOriginal);
        Assert.Equal(1.0, result.KeepOriginalProbability);
        Assert.Contains(result.Explanations, e => e.Contains("no default outfit"));
    }

    [Fact]
    public void InferredFormOutfitsComeAfterEveryOutfitLine()
    {
        var result = One(Bandit(), null, null, File("a_DISTR.ini", "Form = OutfitA"), File("z_DISTR.ini", "Outfit = OutfitB"));
        Assert.Equal("Outfit B", result.MostLikely.DisplayName);
        Assert.Equal(["Outfit", "Form"], result.OutfitLines.Select(c => c.Line.Type.ToString()));
    }

    [Fact]
    public void ItemsAreIndependent()
    {
        var result = One(Bandit(), files: File("x_DISTR.ini",
            "Item = Torch01||BanditFaction|||1|30", "Item = Gold001||BanditFaction|||10-20|30", "DeathItem = Gold001||||||50", "Item = Torch01||ForswornFaction"));
        Assert.Equal(3, result.Items.Count);
        Assert.All(result.Items.Take(2), i => Assert.Equal(0.3, i.Probability, 9));
        Assert.Equal(new SpidCount(10, 20), result.Items[1].Count);
        Assert.True(result.Items[2].OnDeath);
        Assert.Equal(9m, ChanceMath.Independent([30m, 30m]).All);
    }

    [Fact]
    public void DistributedKeywordsFeedLaterFilters()
    {
        var result = One(Bandit(), files: File("x_DISTR.ini",
            "Outfit = OutfitA|App_Group2",
            "Keyword = App_Group2|App_Group1",
            "Keyword = App_Group1||BanditFaction"));
        Assert.Equal(1.0, result.ProbabilityOf(SpidFormRef.EditorId("OutfitA")), 9);
        Assert.Contains("App_Group2", result.DistributedKeywords);
    }

    [Fact]
    public void RandomKeywordsAreEnumeratedExactly()
    {
        var result = One(Bandit(), files: File("x_DISTR.ini",
            "Keyword = App_Lucky||BanditFaction||||30",
            "Outfit = OutfitC|App_Lucky",
            "Outfit = OutfitA||BanditFaction||||50"));
        Assert.Equal(0.30, result.ProbabilityOf(SpidFormRef.EditorId("OutfitC")), 9);
        Assert.Equal(0.35, result.ProbabilityOf(SpidFormRef.EditorId("OutfitA")), 9);
        Assert.Equal(0.35, result.KeepOriginalProbability, 9);
        Assert.False(result.Approximate);
    }

    [Fact]
    public void FinalAndSleepOutfitsAreReported()
    {
        var result = One(Bandit(), files: File("x_DISTR.ini", "FinalOutfit = OutfitA", "SleepOutfit = OutfitB||||-C"));
        Assert.True(result.MostLikely.IsFinal);
        Assert.Contains(result.Explanations, e => e.Contains("locked"));
        Assert.Equal("Outfit B", Assert.Single(result.SleepOutcomes).DisplayName);
    }

    [Fact]
    public void RejectedLinesAreSkipped()
    {
        var result = One(Bandit(), files: File("x_DISTR.ini", "outfit = OutfitA", "Outfit = Test.esp|0x801", "Outfit = OutfitB"));
        Assert.Equal("Outfit B", result.MostLikely.DisplayName);
    }

    [Fact]
    public void MonteCarloAgreesWithTheAnalyticResult()
    {
        SpidSourceFile[] files =
        [
            File("b_DISTR.ini",
                "Keyword = App_Lucky||BanditFaction||||25",
                "Outfit = OutfitA|NONE|BanditFaction|NONE|-C|NONE|40",
                "Outfit = OutfitB|NONE|BanditFaction|NONE|-C|NONE|58.3333",
                "Outfit = FarmClothesOutfit||JobFarmerFaction||F||70"),
            File("A_DISTR.ini", "Outfit = OutfitC|App_Lucky|||||50"),
        ];
        SpidCanWear canWear = (actor, outfit) => !(actor.Name == "Khajiit bandit" && SpidFilterEvaluator.Same(outfit, SpidFormRef.EditorId("OutfitA"), resolver));
        ISpidActor[] actors = [Bandit(), Bandit("Khajiit bandit", race: "KhajiitRace"), Farmer()];
        var simulator = new SpidSimulator(null, resolver, canWear);
        var simulation = simulator.Simulate(files, actors);

        // Independent reference: roll every line like SPID does, in SPID's order.
        var order = simulation.OutfitOrder;
        var keywordLine = simulation.Files.SelectMany(f => f.Lines).Single(l => l.Type == SpidLineType.Keyword);
        var random = new Random(1234567);
        var counts = actors.ToDictionary(a => a, _ => new Dictionary<string, int>());
        var perActor = actors.ToDictionary(a => a, _ => 0);
        const int samples = 100_000;
        for (var n = 0; n < samples; n++)
        {
            var actor = actors[random.Next(actors.Length)];
            perActor[actor]++;
            var keywords = new List<string>();
            if (random.NextDouble() <= keywordLine.Chance.Probability && SpidFilterEvaluator.Matches(keywordLine, actor, resolver)) keywords.Add("App_Lucky");
            var outcome = "original";
            foreach (var line in order)
            {
                var roll = random.NextDouble();
                if (roll > line.Chance.Probability) continue;            // SPID: fails if rand > chance/100
                if (!SpidFilterEvaluator.Matches(line, actor, resolver, null, keywords)) continue;
                if (!canWear(actor, line.Target)) continue;
                outcome = line.Target.IdentityKey;
                break;
            }
            counts[actor][outcome] = counts[actor].GetValueOrDefault(outcome) + 1;
        }

        foreach (var result in simulation.Actors)
        {
            var total = perActor[result.Actor];
            foreach (var outcome in result.Outcomes)
            {
                var key = outcome.IsOriginal ? "original" : outcome.Outfit!.IdentityKey;
                var observed = counts[result.Actor].GetValueOrDefault(key) / (double)total;
                var standardError = Math.Sqrt(Math.Max(outcome.Probability * (1 - outcome.Probability), 1e-6) / total);
                Assert.True(Math.Abs(observed - outcome.Probability) < 5 * standardError + 1e-9,
                    $"{SpidSimulator.ActorName(result.Actor)} / {outcome.DisplayName}: analytic {outcome.Probability:0.0000}, observed {observed:0.0000}");
            }
            Assert.Equal(1.0, result.Outcomes.Sum(o => o.Probability), 9);
        }
        // Sanity: the farmer is only touched by the farm line, the plain bandit by the full chain.
        Assert.Equal(0.7, simulation.Actors[2].ProbabilityOf(SpidFormRef.EditorId("FarmClothesOutfit")), 9);
        Assert.Equal(0.125, simulation.Actors[0].ProbabilityOf(SpidFormRef.EditorId("OutfitC")), 9);
    }
}
