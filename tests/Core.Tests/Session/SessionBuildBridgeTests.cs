using WearableDistributor.Assignments;
using WearableDistributor.Builds;
using WearableDistributor.Session;

namespace WearableDistributor.Core.Tests.Session;

/// <summary>GameSession ↔ builds: a BuildEnvironment from the open session, and "will most likely wear" with unsaved rules.</summary>
public sealed class SessionBuildBridgeTests
{
    public SessionBuildBridgeTests() => Loc.Initialize("en");

    private static readonly Lazy<GameSession> Shared = new(() =>
    {
        Loc.Initialize("en");
        var root = TestEnvironment.NewFolder("bridge-session");
        var session = new GameSession(new GameSessionOptions
        {
            DemoFolder = Path.Combine(root, "demo"), CorrectionsPath = Path.Combine(root, "corrections.json"), Cache = new ScanCache(Path.Combine(root, "cache")),
        });
        session.OpenAsync(session.DemoCandidate).GetAwaiter().GetResult();
        return session;
    });

    [Fact]
    public void BuildEnvironmentComesFromTheOpenSessionWithoutScanningAgain()
    {
        Assert.Throws<InvalidOperationException>(() => new GameSession().BuildEnvironment());
        var session = Shared.Value;
        var environment = session.BuildEnvironment();
        Assert.Same(environment, session.BuildEnvironment());
        Assert.Same(session.Database, environment.Npcs);
        Assert.True(environment.HasRecords);
        Assert.Equal(session.DistributionFiles.Count, environment.OtherDistrFiles.Count);
        Assert.Equal("Demo Bandit Armors", environment.ModOfDistr("DemoBanditArmors_DISTR.ini"));
        Assert.False(BuildGenerator.NeedsRepatch(new Build { LastPatch = new LastPatchInfo { LoadOrderFingerprint = environment.LoadOrderFingerprint } }, environment.LoadOrderFingerprint));

        var build = DemoBuildFactory.Create(environment, Path.Combine(TestEnvironment.NewFolder("bridge-out"), "out"));
        Assert.True(AssignmentCompiler.CheckBuild(build, environment).CanSave);
    }

    [Fact]
    public void SimulateShowsWhatPeopleWillMostLikelyWearWithUnsavedRules()
    {
        var session = Shared.Value;
        var build = DemoBuildFactory.Create(session.BuildEnvironment());
        var archers = TargetResolver.Resolve(AssignmentCompiler.EffectiveTarget(build.Assignments[1]), session.Database!).Npcs
            .Where(n => n.DefaultOutfit is not null && session.Find(n.Key) is not null).Select(n => n.Key).ToList();
        Assert.NotEmpty(archers);
        var plate = build.Assignments[1].Sometimes!.Entries[0].Outfit;

        var result = session.Simulate(build);
        Assert.StartsWith("!SSPG_10_DemoBuild", result.FileName);
        foreach (var key in archers)
        {
            Assert.True(result.IsDressedByBuild(key));
            var rule = result.DressOf(key).Rules.First(r => r.FileName == result.FileName);
            Assert.Equal("Demo Build", rule.ProvidingMod);
            Assert.InRange(rule.WinProbability, 0.3999, 0.4001);
            // 35 % Patched Leathers from the build plus 6.25 % from the Bandit mod's own line for the same outfit: 41.25 % beats 40 %.
            Assert.Equal("Demo Bandit Leather Outfit", result.DressOf(key).MostLikely.Name);
            // The open session is unchanged: nothing is saved yet.
            Assert.DoesNotContain(session.Find(key)!.Dress.Rules, r => r.FileName == result.FileName);
        }

        // An unsaved edit shows up at once.
        build.Assignments[1].Sometimes!.Entries[0].Share = 10;
        build.Assignments[1].Sometimes!.Entries[1].Share = 80;
        build.Assignments[1].Sometimes!.KeepOriginalShare = 10;
        var edited = session.Simulate(build);
        Assert.All(archers, key => Assert.Equal("Demo Bandit Leather Outfit", edited.DressOf(key).MostLikely.Name));
        Assert.Contains(plate.Key, build.Assignments[1].Outfits().Select(o => o.Key));
    }
}
