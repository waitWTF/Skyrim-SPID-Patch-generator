using WearableDistributor.Assignments;
using WearableDistributor.Builds;
using WearableDistributor.Safety;
using WearableDistributor.Spid;

namespace WearableDistributor.Core.Tests.Assignments;

public sealed class AssignmentCompilerTests
{
    public AssignmentCompilerTests() => Loc.Initialize("en");

    private static BuildEnvironment Env => DemoBuildFixture.Environment;

    private static FormRefData Outfit(string editorId)
    {
        foreach (var mod in Env.LoadOrder)
            if (mod.Outfits.FirstOrDefault(o => o.EditorID == editorId) is { } outfit)
                return new FormRefData(outfit.FormKey.ModKey.FileName, outfit.FormKey.ID, editorId, editorId);
        throw new InvalidOperationException(editorId);
    }

    private static FormRefData Armor(string editorId)
    {
        foreach (var mod in Env.LoadOrder)
            if (mod.Armors.FirstOrDefault(o => o.EditorID == editorId) is { } armor)
                return new FormRefData(armor.FormKey.ModKey.FileName, armor.FormKey.ID, editorId, armor.Name?.String ?? editorId);
        throw new InvalidOperationException(editorId);
    }

    private static Build One(Assignment assignment, string version = "7.3") =>
        new() { Name = "Test", Slug = "Test", Priority = 20, SpidTarget = new SpidTarget { Version = version }, Assignments = [assignment] };

    private static Assignment PickOne(string category, Stability stability, params (string Outfit, decimal Share)[] entries) => new()
    {
        Name = "Pick", Who = new TargetSpec { Categories = [new CategoryPick(category)] },
        Sometimes = new SometimesSpec
        {
            Entries = entries.Select(e => new PickOneEntry { Outfit = Outfit(e.Outfit), Share = e.Share }).ToList(),
            KeepOriginalShare = 100 - entries.Sum(e => e.Share), Stability = stability,
        },
    };

    [Fact]
    public void CompilerEmitsCanonicalLinesWithACommentAboveEach()
    {
        var build = DemoBuildFixture.NewBuild();
        build.Assignments[1].Extras.Add(new ExtraItem { Item = Armor("DemoRangerGloves"), Chance = 30 });
        var compiled = AssignmentCompiler.Compile(build, Env);
        var lines = compiled.Assignments.SelectMany(a => a.Lines).ToList();
        Assert.NotEmpty(lines);
        foreach (var line in lines)
        {
            var parsed = SpidParser.ParseLine(line.Text);
            Assert.NotNull(parsed);
            Assert.Equal(line.Entry, parsed!.Entry);
            Assert.DoesNotContain(parsed.Diagnostics, d => d.Severity != SpidSeverity.Info);
            Assert.DoesNotContain("0x0", line.Text);
            Assert.False(string.IsNullOrWhiteSpace(line.Comment));
        }
        var ini = AssignmentCompiler.WriteIni(compiled).Text.Split("\r\n");
        for (var i = 0; i < ini.Length; i++)
            if (ini[i].StartsWith("Outfit", StringComparison.Ordinal) || ini[i].StartsWith("Item", StringComparison.Ordinal))
                Assert.StartsWith("; ", ini[i - 1]);
        Assert.DoesNotContain(ini, l => !l.StartsWith(';') && l.Contains(';'));
        Assert.True(ini[0] == AssignmentCompiler.ManagedMarker);
    }

    [Fact]
    public void ConditionalChancesAreReproducedBySimulationWithinAHundredthOfAPercent()
    {
        var assignment = PickOne("bandits", Stability.StablePerCharacter, ("DemoBanditLeatherOutfit", 30), ("DemoRangerOutfit", 25), ("DemoNobleOutfit", 20));
        var compiled = AssignmentCompiler.Compile(One(assignment), Env);
        var target = compiled.Assignments[0];
        Assert.Equal(3, target.Lines.Count);
        Assert.Equal([30m, 35.7143m, 44.4444m], target.Lines.Select(l => l.Entry.Chance.Percent));
        var ini = AssignmentCompiler.WriteIni(compiled).Text;
        var simulation = new SpidSimulator(SpidOptions.Default, Env.World.Resolver).Simulate([new SpidSourceFile("SSPG_20_Test_DISTR.ini", ini)],
            Env.World.Actors.Where(a => target.Target.Keys.Contains(a.Record.Key) && a.Outfit is not null));
        Assert.NotEmpty(simulation.Actors);
        foreach (var result in simulation.Actors)
        {
            Assert.InRange(result.ProbabilityOf(Outfit("DemoBanditLeatherOutfit").ToSpid()), 0.2999, 0.3001);
            Assert.InRange(result.ProbabilityOf(Outfit("DemoRangerOutfit").ToSpid()), 0.2499, 0.2501);
            Assert.InRange(result.ProbabilityOf(Outfit("DemoNobleOutfit").ToSpid()), 0.1999, 0.2001);
            Assert.InRange(result.KeepOriginalProbability, 0.2499, 0.2501);
        }
    }

    [Fact]
    public void TheAlwaysLineComesAfterTheSometimesLines()
    {
        var assignment = PickOne("bandits.archers", Stability.ReRollEachLaunch, ("DemoBanditPlateOutfit", 40), ("DemoBanditLeatherOutfit", 35));
        assignment.Always = Outfit("DemoRangerOutfit");
        var lines = AssignmentCompiler.Compile(One(assignment), Env).Assignments[0].Lines;
        Assert.Equal([CompiledLineRole.Sometimes, CompiledLineRole.Sometimes, CompiledLineRole.Always], lines.Select(l => l.Role));
        Assert.True(lines[^1].Entry.Chance.IsDefault);
        Assert.All(lines, l => Assert.Equal(lines[0].Entry.FormFilters, l.Entry.FormFilters));
    }

    [Theory]
    [InlineData("7.3", Stability.StablePerCharacter, "Outfit", true, false)]
    [InlineData("7.2", Stability.StablePerCharacter, "Outfit", false, true)]
    [InlineData("7.2", Stability.LockIntoSave, "FinalOutfit", false, false)]
    [InlineData("6.x", Stability.LockIntoSave, "Outfit", false, true)]
    [InlineData("7.3", Stability.ReRollEachLaunch, "Outfit", false, false)]
    public void StableChanceAndFinalOutfitAreVersionGated(string version, Stability stability, string key, bool bang, bool note)
    {
        var assignment = PickOne("bandits.archers", stability, ("DemoBanditPlateOutfit", 40));
        var compiled = AssignmentCompiler.Compile(One(assignment, version), Env).Assignments[0];
        var text = compiled.Lines.Single().Text;
        Assert.StartsWith(key + " = ", text);
        Assert.Equal(bang, text.EndsWith('!'));
        Assert.Equal(note, compiled.Notes.Any(n => n.Contains("SPID version", StringComparison.Ordinal)));
    }

    [Fact]
    public void GroupTargetsBecomeFiltersProvenEqualToTheResolvedPeople()
    {
        var who = new TargetSpec { Categories = [new CategoryPick("bandits.archers")] };
        var target = TargetResolver.Resolve(who, Env.Npcs);
        var filter = FilterSynthesizer.Synthesize(new FilterRequest(target.Keys.ToHashSet()) { ExcludeChildren = true, ExcludeFollowers = true }, Env.World);
        Assert.True(filter.Exact);
        Assert.Equal(FilterMethod.Filters, filter.Method);
        Assert.Equal(0, filter.StaleRiskCount);
        var entry = filter.ToEntry(SpidKey.Outfit, SpidFormRef.EditorId("x"), SpidChance.Always);
        var matched = Env.World.Actors.Where(a => SpidFilterEvaluator.Matches(entry, a, Env.World.Resolver)).Select(a => a.Record.Key).ToHashSet();
        Assert.True(matched.SetEquals(target.Keys));
    }

    [Fact]
    public void PeopleWithoutAnExactFilterFallBackToANameListWithAStalenessNote()
    {
        // Every second farmer: no faction or class describes exactly that.
        var farmers = TargetResolver.Resolve(new TargetSpec { Categories = [new CategoryPick("townsfolk.farmers")] }, Env.Npcs).Npcs;
        var half = farmers.Where((_, i) => i % 2 == 0).Select(n => n.Key).ToHashSet();
        var filter = FilterSynthesizer.Synthesize(new FilterRequest(half), Env.World);
        Assert.True(filter.Exact);
        Assert.NotEqual(FilterMethod.Filters, filter.Method);
        Assert.True(filter.StaleRiskCount > 0);

        var picked = new Assignment { Name = "Picked", Who = new TargetSpec { UniqueNpcs = [.. half] }, Always = Outfit("DemoRangerOutfit") };
        var compiled = AssignmentCompiler.Compile(One(picked), Env).Assignments[0];
        Assert.DoesNotContain(compiled.Notes, n => n.Contains("listed by name", StringComparison.Ordinal));

        var unpicked = new Assignment { Name = "Half", Who = new TargetSpec { Categories = [new CategoryPick("townsfolk.farmers")], Exclude = new ExclusionSpec { Custom = farmers.Where((_, i) => i % 2 == 1).Select(n => n.Key).ToList() } }, Always = Outfit("DemoRangerOutfit") };
        var exclusion = AssignmentCompiler.Compile(One(unpicked), Env).Assignments[0];
        Assert.True(exclusion.Segments.Single().Filter.Exact);
    }

    [Fact]
    public void ExtrasBecomeIndependentItemLinesAfterTheOutfits()
    {
        var assignment = new Assignment { Name = "x", Who = new TargetSpec { Categories = [new CategoryPick("bandits.archers")] }, Always = Outfit("DemoBanditLeatherOutfit") };
        var gloves = Armor("DemoRangerGloves");
        assignment.Extras.Add(new ExtraItem { Item = gloves, Chance = 30 });
        assignment.Extras.Add(new ExtraItem { Item = gloves, Chance = 30, Count = 2 });
        var lines = AssignmentCompiler.Compile(One(assignment), Env).Assignments[0].Lines;
        Assert.Equal([CompiledLineRole.Always, CompiledLineRole.Extra, CompiledLineRole.Extra], lines.Select(l => l.Role));
        Assert.All(lines.Skip(1), l => Assert.StartsWith("Item = ", l.Text));
        Assert.EndsWith("|2|30!", lines[2].Text);
        Assert.Contains("About 9 of 100 get all of them.", AssignmentCompiler.Summarize(assignment, Env));
    }

    [Fact]
    public void FemaleOnlyOutfitIsBlockingUntilLimitedToWomen()
    {
        var assignment = new Assignment { Name = "Huntress", Who = new TargetSpec { Categories = [new CategoryPick("townsfolk.hunters"), new CategoryPick("townsfolk.farmers")] }, Always = Outfit("DemoRangerHuntressOutfit") };
        var build = One(assignment);
        var report = AssignmentCompiler.CheckBuild(build, Env);
        var blocking = Assert.Single(report.Blocking, i => i.Safety?.Rule == SafetyRules.FemaleOnlyModel);
        Assert.False(report.CanSave);
        var fix = blocking.Fixes.First(f => f.Fix.Kind == AutoFixKind.LimitToSex);
        Assert.True(AssignmentCompiler.ApplyFix(assignment, fix.Fix));

        var after = AssignmentCompiler.CheckBuild(build, Env);
        Assert.True(after.CanSave);
        var compiled = after.Compiled.Assignments[0];
        Assert.All(compiled.Target.Npcs, n => Assert.Equal(NpcSex.Female, n.Sex));
        Assert.Equal(SpidSex.Female, compiled.Lines.Single().Entry.Traits.Sex);
        Assert.Contains("|F/", compiled.Lines.Single().Text);
    }

    [Fact]
    public void PlateWithoutBeastModelsLeavesOutKhajiitAndArgonians()
    {
        var assignment = new Assignment { Name = "Plate", Who = new TargetSpec { Categories = [new CategoryPick("townsfolk")] }, Always = Outfit("DemoBanditPlateOutfit") };
        var build = One(assignment);
        var report = AssignmentCompiler.CheckBuild(build, Env);
        var race = report.ShouldFix.First(i => i.Safety?.Rule == SafetyRules.RaceNotCovered);
        var fix = race.Fixes.First(f => f.Fix.Kind == AutoFixKind.ExcludeRaces);
        Assert.Contains("Khajiit", fix.PlainLabel);
        Assert.Contains("Argonian", fix.PlainLabel);
        AssignmentCompiler.ApplyFix(assignment, fix.Fix);

        var after = AssignmentCompiler.CheckBuild(build, Env);
        Assert.DoesNotContain(after.Items, i => i.Safety?.Rule == SafetyRules.RaceNotCovered);
        var compiled = after.Compiled.Assignments[0];
        Assert.DoesNotContain(compiled.Target.Npcs, n => n.Race?.EditorId is "KhajiitRace" or "ArgonianRace");
        var negated = compiled.Lines.Single().Entry.FormFilters.Negative.Select(c => Env.World.Resolver.Resolve(c.AllOf[0])?.EditorId).ToList();
        Assert.Contains("KhajiitRace", negated);
        Assert.Contains("ArgonianRace", negated);
    }

    [Fact]
    public void SplitByRaceGivesBeastRacesOnlyTheOutfitsTheyCanWear()
    {
        var assignment = PickOne("townsfolk", Stability.StablePerCharacter, ("DemoBanditPlateOutfit", 40), ("DemoBanditLeatherOutfit", 35));
        var report = AssignmentCompiler.CheckBuild(One(assignment), Env);
        var race = report.ShouldFix.First(i => i.Safety?.Rule == SafetyRules.RaceNotCovered);
        Assert.True(AssignmentCompiler.ApplyFix(assignment, race.Fixes.First(f => f.Fix.Kind == AutoFixKind.SplitByRace).Fix, race.OutfitKey));
        var compiled = AssignmentCompiler.Compile(One(assignment), Env).Assignments[0];
        Assert.Equal(2, compiled.Segments.Count);
        var beasts = compiled.Segments.Single(s => !s.AllowedOutfits.Contains(race.OutfitKey));
        Assert.Equal(75m, beasts.Shares.Single().Share);
        Assert.Equal(25m, beasts.KeepShare);
        Assert.All(compiled.Segments, s => Assert.True(s.Filter.Exact));
    }

    private static Assignment HuntressAndRanger()
    {
        var assignment = PickOne("townsfolk.hunters", Stability.StablePerCharacter, ("DemoRangerHuntressOutfit", 50), ("DemoRangerOutfit", 30));
        assignment.Who.Categories.Add(new CategoryPick("townsfolk.farmers"));
        return assignment;
    }

    [Fact]
    public void SplitBySexForAWomenOnlyPieceMakesAWomenGroupAndAMenGroup()
    {
        var assignment = HuntressAndRanger();
        var report = AssignmentCompiler.CheckBuild(One(assignment), Env);
        var item = report.Blocking.First(i => i.Safety?.Rule == SafetyRules.FemaleOnlyModel);
        var split = item.Fixes.Single(f => f.Fix.Kind == AutoFixKind.SplitBySex);
        Assert.Equal(TargetSex.Female, split.Fix.Sex);
        Assert.True(AssignmentCompiler.ApplyFix(assignment, split.Fix, item.OutfitKey));

        var after = AssignmentCompiler.CheckBuild(One(assignment), Env);
        Assert.True(after.CanSave);
        var compiled = after.Compiled.Assignments[0];
        Assert.Equal(2, compiled.Segments.Count);
        var women = compiled.Segments.Single(s => s.AllowedOutfits.Contains(item.OutfitKey));
        var men = compiled.Segments.Single(s => !s.AllowedOutfits.Contains(item.OutfitKey));
        Assert.Equal(SpidSex.Female, women.Filter.Traits.Sex);
        Assert.Equal(SpidSex.Male, men.Filter.Traits.Sex);
        Assert.All(compiled.Segments, s => Assert.True(s.Filter.Exact));
        Assert.All(women.People, k => Assert.Equal(NpcSex.Female, Env.Npcs.Find(k.ToString())!.Sex));
        Assert.Equal(2, women.Lines.Count);
        Assert.Equal(80m, men.Shares.Single().Share);
        Assert.All(women.Lines, l => Assert.Contains("|F/", l.Text));
        Assert.All(men.Lines, l => Assert.Contains("|M/", l.Text));
    }

    [Fact]
    public void SplitBySexForAMenOnlyPieceGivesItToMenOnly()
    {
        var assignment = HuntressAndRanger();
        var ranger = Outfit("DemoRangerOutfit").Key;
        var huntress = Outfit("DemoRangerHuntressOutfit").Key;
        Assert.True(AssignmentCompiler.ApplyFix(assignment, new AutoFix(AutoFixKind.SplitBySex) { Sex = TargetSex.Female }, huntress));
        Assert.True(AssignmentCompiler.ApplyFix(assignment, new AutoFix(AutoFixKind.SplitBySex) { Sex = TargetSex.Male }, ranger));
        var compiled = AssignmentCompiler.Compile(One(assignment), Env).Assignments[0];
        Assert.Equal(2, compiled.Segments.Count);
        var women = compiled.Segments.Single(s => s.Filter.Traits.Sex == SpidSex.Female);
        var men = compiled.Segments.Single(s => s.Filter.Traits.Sex == SpidSex.Male);
        Assert.Equal([huntress], women.AllowedOutfits);
        Assert.Equal([ranger], men.AllowedOutfits);
        Assert.Equal(80m, women.Shares.Single().Share);
        Assert.Equal(80m, men.Shares.Single().Share);
        Assert.All(compiled.Segments, s => Assert.True(s.Filter.Exact));
        Assert.Equal(2, compiled.Lines.Count);
    }

    [Fact]
    public void AMenOnlyPieceOffersAMenOnlySplit()
    {
        var targets = new[]
        {
            new SafetyTarget("w", "Nord (Female)", Mutagen.Bethesda.Plugins.FormKey.Null, TargetSex.Female, 3),
            new SafetyTarget("m", "Nord (Male)", Mutagen.Bethesda.Plugins.FormKey.Null, TargetSex.Male, 5),
        };
        var maleOnly = new SafetyFinding("male:1", SafetyRules.MaleOnlyModel, SafetySeverity.FYI, "women wear the men's version", "tech", 3, [targets[0]], [], []);
        var offered = Assert.Single(AssignmentCompiler.SexSplits(maleOnly, [], targets));
        Assert.Equal(AutoFixKind.SplitBySex, offered.Fix.Kind);
        Assert.Equal(TargetSex.Male, offered.Fix.Sex);
        Assert.Equal(3, offered.PeopleFixed);
        Assert.Contains("men only", offered.PlainLabel);

        // A women-only piece's split names its sex explicitly.
        var femaleOnly = maleOnly with { Rule = SafetyRules.FemaleOnlyModel };
        var planned = new ProposedChange(new AutoFix(AutoFixKind.SplitBySex), "Make separate rules for men and women", ["female:1"], 5, 0);
        Assert.Equal(TargetSex.Female, Assert.Single(AssignmentCompiler.SexSplits(femaleOnly, [planned], targets)).Fix.Sex);
    }

    [Fact]
    public void SummariesUsePlainLanguage()
    {
        var compiled = AssignmentCompiler.Compile(DemoBuildFixture.NewBuild(), Env);
        Assert.Matches(@"^Farmers and Hunters \(\d+ people, not children, followers or essential characters\) always wear Ranger Outfit\.", compiled.Assignments[0].Summary);
        Assert.Contains("40 of 100 wear Scrap Plate, 35 of 100 wear Patched Leathers, 25 of 100 keep their own clothes.", compiled.Assignments[1].Summary);
        Assert.DoesNotContain("0x", compiled.Summary);
    }

    [Fact]
    public void TargetResolverAppliesSexLevelAndExclusions()
    {
        var all = TargetResolver.Resolve(new TargetSpec { Categories = [new CategoryPick("bandits")], Exclude = new ExclusionSpec { Children = false, Followers = false, Essential = false } }, Env.Npcs);
        var women = TargetResolver.Resolve(new TargetSpec { Categories = [new CategoryPick("bandits")], Sex = SexChoice.Women }, Env.Npcs);
        var weak = TargetResolver.Resolve(new TargetSpec { Categories = [new CategoryPick("bandits")], Level = LevelBand.Weak }, Env.Npcs);
        var noArchers = TargetResolver.Resolve(new TargetSpec { Categories = [new CategoryPick("bandits"), new CategoryPick("bandits.archers", true)] }, Env.Npcs);
        Assert.True(all.Count > women.Count && women.Count > 0);
        Assert.All(women.Npcs, n => Assert.Equal(NpcSex.Female, n.Sex));
        Assert.All(weak.Npcs, n => Assert.InRange(NpcSpidActor.EffectiveLevel(n), 1, 15));
        Assert.DoesNotContain(noArchers.Npcs, n => n.CategoryId == "bandits.archers");
        Assert.True(women.ExcludedCounts[TargetResolver.ExcludedSex] > 0);
        Assert.StartsWith("e.g. ", all.SampleText);
        var children = TargetResolver.Resolve(new TargetSpec { Categories = [new CategoryPick("children.children")] }, Env.Npcs);
        Assert.Equal(0, children.Count);
        Assert.True(children.ExcludedCounts.GetValueOrDefault(TargetResolver.ExcludedChildren) > 0);
    }
}
