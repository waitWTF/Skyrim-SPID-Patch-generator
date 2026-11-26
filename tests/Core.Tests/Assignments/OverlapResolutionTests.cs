using WearableDistributor.Assignments;
using WearableDistributor.Builds;
using WearableDistributor.Safety;

namespace WearableDistributor.Core.Tests.Assignments;

/// <summary>One-click overlap resolutions: ours vs another mod's lines, and ours vs ours.</summary>
public sealed class OverlapResolutionTests
{
    public OverlapResolutionTests() => Loc.Initialize("en");

    private static BuildEnvironment Env => DemoBuildFixture.Environment;

    private static OverlapFinding BanditOverlap(Build build) =>
        AssignmentCompiler.CheckBuild(build, Env).Overlaps.Single(o => o.OtherFile == "DemoBanditArmors_DISTR.ini");

    [Fact]
    public void OverlapWithAnotherModOffersUseMyRuleAndLetTheModDressThem()
    {
        var build = DemoBuildFixture.NewBuild();
        var report = AssignmentCompiler.CheckBuild(build, Env);
        var overlap = report.Overlaps.Single(o => o.OtherFile == "DemoBanditArmors_DISTR.ini");
        Assert.Equal(build.Assignments[1].Id, overlap.AssignmentId);
        Assert.Equal("Demo Bandit Armors", overlap.OtherMod);
        Assert.True(overlap.OursFirst);
        Assert.False(overlap.Decided);
        Assert.NotEmpty(overlap.People);
        Assert.Equal([OverlapChoiceKind.UseMyRule, OverlapChoiceKind.LetOtherModDress], overlap.Choices.Select(c => c.Kind));
        Assert.Contains("Let Demo Bandit Armors dress them", overlap.Choices.Select(c => c.PlainLabel));

        var item = report.Items.Single(i => ReferenceEquals(i.Overlap, overlap));
        Assert.Equal(CheckGroup.FYI, item.Group);
        Assert.Equal(build.Assignments[1].Id, item.AssignmentId);
        Assert.Equal(2, item.Choices.Count);
        Assert.Equal(AutoFixKind.ExcludeTargets, item.Fixes.Single().Fix.Kind);
    }

    [Fact]
    public void UseMyRuleTurnsOnWinningOverOtherModsAndMarksTheOverlapDecided()
    {
        var build = DemoBuildFixture.NewBuild();
        build.WinsOverOtherMods = false;
        var overlap = BanditOverlap(build);
        Assert.False(overlap.OursFirst);
        var use = overlap.Choices.Single(c => c.Kind == OverlapChoiceKind.UseMyRule);
        Assert.Contains("before other mods", use.PlainLabel);
        Assert.True(AssignmentCompiler.ApplyOverlapChoice(build, use));
        Assert.True(build.WinsOverOtherMods);

        var after = AssignmentCompiler.CheckBuild(build, Env);
        var again = after.Overlaps.Single(o => o.OtherFile == "DemoBanditArmors_DISTR.ini");
        Assert.True(again.OursFirst);
        Assert.True(again.Decided);
        Assert.Equal(CheckGroup.Ignored, after.Items.Single(i => ReferenceEquals(i.Overlap, again)).Group);
    }

    [Fact]
    public void LetTheOtherModDressThemLeavesThosePeopleOut()
    {
        var build = DemoBuildFixture.NewBuild();
        var overlap = BanditOverlap(build);
        var before = AssignmentCompiler.Compile(build, Env).Assignments[1].Target.Count;
        Assert.True(AssignmentCompiler.ApplyOverlapChoice(build, overlap.Choices.Single(c => c.Kind == OverlapChoiceKind.LetOtherModDress)));
        Assert.All(overlap.People, k => Assert.Contains(k, build.Assignments[1].Who.Exclude.Custom));
        var compiled = AssignmentCompiler.Compile(build, Env).Assignments[1];
        Assert.Equal(before - overlap.People.Count, compiled.Target.Count);
        Assert.DoesNotContain(AssignmentCompiler.CheckBuild(build, Env).Overlaps, o => o.OtherFile == "DemoBanditArmors_DISTR.ini" && !o.Decided);
    }

    private static Build WithAllBandits()
    {
        var build = DemoBuildFixture.NewBuild();
        build.Assignments.Add(new Assignment
        {
            Name = "All bandits", Order = 2, Who = new TargetSpec { Categories = [new CategoryPick("bandits")] },
            Always = build.Assignments[1].Sometimes!.Entries[1].Outfit.Clone(),
        });
        return build;
    }

    [Fact]
    public void TwoOfOurRulesOfferUseEitherOrMix()
    {
        var build = WithAllBandits();
        var overlap = AssignmentCompiler.CheckBuild(build, Env).Overlaps.Single(o => o.OtherAssignmentId is not null);
        Assert.Equal(build.Assignments[1].Id, overlap.AssignmentId);
        Assert.Equal(build.Assignments[2].Id, overlap.OtherAssignmentId);
        Assert.Equal([OverlapChoiceKind.UseRule, OverlapChoiceKind.UseRule, OverlapChoiceKind.MixRandomly], overlap.Choices.Select(c => c.Kind));
        Assert.Equal(["Use Bandit archers - mixed gear", "Use All bandits", "Mix them randomly"], overlap.Choices.Select(c => c.PlainLabel));

        // "Use All bandits" moves it in front of the archers' rule.
        Assert.True(AssignmentCompiler.ApplyOverlapChoice(build, overlap.Choices[1]));
        Assert.Equal(["Farmers & Hunters - everyday", "All bandits", "Bandit archers - mixed gear"], build.ActiveAssignments.Select(a => a.Name));
        var decided = AssignmentCompiler.CheckBuild(build, Env).Overlaps.Single(o => o.OtherAssignmentId is not null);
        Assert.Equal(build.Assignments[2].Id, decided.AssignmentId);
        Assert.True(decided.Decided);
    }

    [Fact]
    public void MixRandomlyMergesBothRulesIntoOnePickOne()
    {
        var build = WithAllBandits();
        var overlap = AssignmentCompiler.CheckBuild(build, Env).Overlaps.Single(o => o.OtherAssignmentId is not null);
        var settings = Path.Combine(TestEnvironment.NewFolder("overlap"), "settings.json");
        var store = BuildStore.For(settings, new AppPreferences { Builds = [build], ActiveBuildId = build.Id });
        Assert.True(store.ApplyOverlapChoice(build.Id, overlap.Choices.Single(c => c.Kind == OverlapChoiceKind.MixRandomly)));
        Assert.True(File.Exists(settings));

        Assert.Equal(2, build.Assignments.Count);
        var merged = build.Assignments[1];
        Assert.Equal("Bandit archers - mixed gear + All bandits", merged.Name);
        Assert.Null(merged.Always);
        Assert.Equal([20m, 67.5m], merged.Sometimes!.Entries.Select(e => e.Share));
        Assert.Equal(12.5m, merged.Sometimes.KeepOriginalShare);
        Assert.Contains(merged.Who.Categories, c => c.Id == "bandits");
        Assert.DoesNotContain(AssignmentCompiler.CheckBuild(build, Env).Overlaps, o => o.OtherAssignmentId is not null);
        // A choice for a rule that is gone does nothing.
        Assert.False(AssignmentCompiler.ApplyOverlapChoice(build, overlap.Choices[1]));
    }
}
