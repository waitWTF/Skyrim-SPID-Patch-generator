using System.Text.RegularExpressions;
using Mutagen.Bethesda;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Skyrim;
using WearableDistributor.Safety;
using static WearableDistributor.Core.Tests.Safety.SafetyFixture;

namespace WearableDistributor.Core.Tests.Safety;

public sealed class SafetyValidatorTests
{
    private static SafetyReport Check(SafetyFixture fixture, Outfit outfit, IReadOnlyList<SafetyTarget> targets, IMeshStatusSource? meshes = null,
        SafetyIgnoreList? ignored = null, string assignment = "A1")
    {
        var resolver = fixture.Build();
        var chain = resolver.Resolve(outfit.FormKey) ?? throw new InvalidOperationException("outfit not resolved");
        return SafetyValidator.Check(chain, targets, new SafetyContext(resolver) { Meshes = meshes, Ignored = ignored, AssignmentId = assignment });
    }

    private static SafetyFinding Single(SafetyReport report, string rule) => Assert.Single(report.Findings, finding => finding.Rule == rule);

    [Fact]
    public void ChainCarriesSourcesAndModelData()
    {
        var f = new SafetyFixture();
        var robe = f.Simple("Ranger Robe", BipedObjectFlag.Body, f.Khajiit);
        var list = f.List("RangerHoods", 25, false, (1, f.Simple("Ranger Hood", BipedObjectFlag.Head)));
        var outfit = f.Outfit("RangerOutfit", robe, list);
        var resolver = f.Build();
        var chain = resolver.Resolve(outfit.FormKey)!;
        Assert.Equal("SafetyGear.esp", chain.Outfit.Plugin);
        Assert.Equal("Ranger Gear Mod", chain.Outfit.ProvidingMod);
        var armor = Assert.IsType<ArmorNode>(chain.Items[0]);
        Assert.Equal(BipedSlots.Body, armor.SlotMask);
        Assert.Equal(f.Nord.FormKey, armor.Addons[0].PrimaryRace);
        Assert.Contains(f.Khajiit.FormKey, armor.Addons[0].AdditionalRaces);
        Assert.EndsWith("m.nif", armor.Addons[0].Models.Male);
        var leveled = Assert.IsType<LeveledNode>(chain.Items[1]);
        Assert.Equal(25, leveled.ChanceNone);
        Assert.IsType<ArmorNode>(leveled.Entries[0].Item);
        var vampire = resolver.Race(f.NordVampire.FormKey)!;
        Assert.Equal(f.Nord.FormKey, vampire.ArmorRace);
        Assert.True(resolver.Race(f.ChildRace.FormKey)!.IsChild);
    }

    [Fact]
    public void FemaleOnlyModelOnMenIsBlocking()
    {
        var f = new SafetyFixture();
        var hood = f.Armor("Ranger Hood", BipedObjectFlag.Body, f.Addon("HoodAA", null, "hood\\f.nif", f.Nord));
        var report = Check(f, f.Outfit("O", hood), [Target("m", f.Nord, TargetSex.Male, 3), Target("w", f.Nord, TargetSex.Female, 2)]);
        var finding = Single(report, SafetyRules.FemaleOnlyModel);
        Assert.Equal(SafetySeverity.Blocking, finding.Severity);
        Assert.Equal(3, finding.AffectedCount);
        Assert.Equal("3 men would be invisible in Ranger Hood: it has no model for men.", finding.PlainMessage);
        Assert.Contains(finding.AutoFixes, fix => fix.Kind == AutoFixKind.LimitToSex && fix.Sex == TargetSex.Female);
        Assert.False(report.CanSave);
    }

    [Fact]
    public void FemaleOnlyModelOnWomenIsFine()
    {
        var f = new SafetyFixture();
        var hood = f.Armor("Ranger Hood", BipedObjectFlag.Body, f.Addon("HoodAA", null, "hood\\f.nif", f.Nord));
        var report = Check(f, f.Outfit("O", hood), [Target("w", f.Nord, TargetSex.Female, 2)]);
        Assert.Empty(report.Findings);
        Assert.True(report.CanSave);
    }

    [Fact]
    public void MaleOnlyModelOnWomenIsOnlyFyi()
    {
        var f = new SafetyFixture();
        var shirt = f.Armor("Farm Shirt", BipedObjectFlag.Body, f.Addon("ShirtAA", "shirt\\m.nif", null, f.Nord));
        var report = Check(f, f.Outfit("O", shirt), [Target("m", f.Nord, TargetSex.Male, 4), Target("w", f.Nord, TargetSex.Female, 3)]);
        var finding = Assert.Single(report.Findings);
        Assert.Equal(SafetyRules.MaleOnlyModel, finding.Rule);
        Assert.Equal(SafetySeverity.FYI, finding.Severity);
        Assert.Equal(3, finding.AffectedCount);
        Assert.True(report.CanSave);
    }

    [Fact]
    public void UncoveredRaceShouldBeFixedAndProposesExclusion()
    {
        var f = new SafetyFixture();
        var robe = f.Simple("Ranger Robe");
        var targets = new[] { Target("n", f.Nord, TargetSex.Male, 5), Target("k", f.Khajiit, TargetSex.Female, 2), Target("a", f.Argonian, TargetSex.Male, 1) };
        var report = Check(f, f.Outfit("O", robe), targets);
        var finding = Single(report, SafetyRules.RaceNotCovered);
        Assert.Equal(SafetySeverity.ShouldFix, finding.Severity);
        Assert.Equal(3, finding.AffectedCount);
        Assert.Contains("Khajiit", finding.PlainMessage);
        Assert.Contains("Argonian", finding.PlainMessage);
        var resolver = f.Build();
        var changes = AutoFixPlanner.Plan(report.Findings, targets, new TargetSpecDescriptor(), resolver);
        var exclude = Assert.Single(changes, change => change.Fix.Kind == AutoFixKind.ExcludeRaces);
        Assert.Equal("Leave out these races: Khajiit, Argonian", exclude.PlainLabel);
        Assert.Equal(3, exclude.PeopleFixed);
        Assert.Equal(5, exclude.PeopleRemaining);
    }

    [Fact]
    public void AdditionalRacesCoverTheRace()
    {
        var f = new SafetyFixture();
        var robe = f.Simple("Ranger Robe", BipedObjectFlag.Body, f.Khajiit);
        var report = Check(f, f.Outfit("O", robe), [Target("k", f.Khajiit, TargetSex.Male, 2)]);
        Assert.DoesNotContain(report.Findings, finding => finding.Rule == SafetyRules.RaceNotCovered);
    }

    [Fact]
    public void ArmorRaceChainCoversVampires()
    {
        var f = new SafetyFixture();
        var robe = f.Simple("Ranger Robe");
        var report = Check(f, f.Outfit("O", robe), [Target("v", f.NordVampire, TargetSex.Male, 2)]);
        Assert.Empty(report.Findings);
    }

    [Fact]
    public void ChildRaceIsNotCoveredAndChildrenAreTooBroad()
    {
        var f = new SafetyFixture();
        var report = Check(f, f.Outfit("O", f.Simple("Ranger Robe")), [Target("c", f.ChildRace, TargetSex.Female, 2)]);
        Assert.Equal(SafetySeverity.ShouldFix, Single(report, SafetyRules.RaceNotCovered).Severity);
        var children = Single(report, SafetyRules.Children);
        Assert.Equal(SafetySeverity.ShouldFix, children.Severity);
        Assert.Contains(children.AutoFixes, fix => fix.Group == TargetGroup.Children);
    }

    [Fact]
    public void FollowersAndEssentialAreTooBroad()
    {
        var f = new SafetyFixture();
        var targets = new[] { Target("n", f.Nord, TargetSex.Male, 9), Target("l", f.Nord, TargetSex.Female) with { IsFollower = true }, Target("j", f.Nord, TargetSex.Male) with { IsEssential = true } };
        var report = Check(f, f.Outfit("O", f.Simple("Ranger Robe")), targets);
        Assert.Equal(1, Single(report, SafetyRules.Followers).AffectedCount);
        Assert.Equal(1, Single(report, SafetyRules.Essential).AffectedCount);
        var changes = AutoFixPlanner.Plan(report.Findings, targets, new TargetSpecDescriptor { ExcludeEssential = true });
        Assert.Contains(changes, change => change.PlainLabel == "Leave out companions" && change.PeopleRemaining == 10);
        Assert.DoesNotContain(changes, change => change.Fix.Group == TargetGroup.Essential);
    }

    [Fact]
    public void SlotConflictSuggestsDroppingTheSmallerPiece()
    {
        var f = new SafetyFixture();
        var robe = f.Simple("Ranger Robe", BipedObjectFlag.Body | BipedObjectFlag.Hands);
        var gloves = f.Simple("Leather Gloves", BipedObjectFlag.Hands);
        var report = Check(f, f.Outfit("O", robe, gloves), [Target("n", f.Nord, TargetSex.Male)]);
        var finding = Single(report, SafetyRules.SlotConflict);
        Assert.Equal(SafetySeverity.ShouldFix, finding.Severity);
        Assert.Contains("the hands", finding.PlainMessage);
        Assert.Equal(gloves.FormKey, Assert.Single(finding.AutoFixes).Pieces.Single());
    }

    [Fact]
    public void AlternativesInsideARandomListAreNoConflict()
    {
        var f = new SafetyFixture();
        var list = f.List("Robes", 0, false, (1, f.Simple("Robe A")), (1, f.Simple("Robe B")));
        var report = Check(f, f.Outfit("O", list), [Target("n", f.Nord, TargetSex.Male)]);
        Assert.Empty(report.Findings);
    }

    [Fact]
    public void EmptyOutfitShouldBeFixed()
    {
        var f = new SafetyFixture();
        var report = Check(f, f.Outfit("O", Array.Empty<FormKey>()), [Target("n", f.Nord, TargetSex.Male)]);
        Assert.Equal(SafetySeverity.ShouldFix, Single(report, SafetyRules.EmptyOutfit).Severity);
    }

    [Fact]
    public void OutfitWithoutBodyPieceShouldBeFixed()
    {
        var f = new SafetyFixture();
        var report = Check(f, f.Outfit("O", f.Simple("Ranger Hood", BipedObjectFlag.Head)), [Target("n", f.Nord, TargetSex.Male, 4)]);
        var finding = Single(report, SafetyRules.NoBody);
        Assert.Equal(SafetySeverity.ShouldFix, finding.Severity);
        Assert.Equal(4, finding.AffectedCount);
    }

    [Fact]
    public void ChanceNoneOnTheBodyListShouldBeFixed()
    {
        var f = new SafetyFixture();
        var list = f.List("MaybeRobe", 30, false, (1, f.Simple("Ranger Robe")));
        var report = Check(f, f.Outfit("O", list), [Target("n", f.Nord, TargetSex.Male, 2)]);
        var finding = Single(report, SafetyRules.BodyMaySkip);
        Assert.Equal(SafetySeverity.ShouldFix, finding.Severity);
        Assert.Contains("30%", finding.PlainMessage);
    }

    [Fact]
    public void ChanceNoneOnAnAccessoryListIsFyi()
    {
        var f = new SafetyFixture();
        var hoods = f.List("MaybeHood", 50, false, (1, f.Simple("Ranger Hood", BipedObjectFlag.Head)));
        var report = Check(f, f.Outfit("O", f.Simple("Ranger Robe"), hoods), [Target("n", f.Nord, TargetSex.Male)]);
        Assert.Equal(SafetySeverity.FYI, Single(report, SafetyRules.ListMaySkip).Severity);
    }

    [Fact]
    public void LevelGatedBodyListAffectsOnlyLowLevelPeople()
    {
        var f = new SafetyFixture();
        var list = f.List("VeteranRobe", 0, false, (20, f.Simple("Veteran Robe")));
        var targets = new[] { Target("low", f.Nord, TargetSex.Male, 3) with { Level = 5 }, Target("high", f.Nord, TargetSex.Male, 2) with { Level = 30 } };
        var report = Check(f, f.Outfit("O", list), targets);
        var finding = Single(report, SafetyRules.BodyLevelGated);
        Assert.Equal(3, finding.AffectedCount);
        Assert.Equal("low", Assert.Single(finding.AffectedTargets).Id);
        Assert.Contains("level 20", finding.PlainMessage);
    }

    [Fact]
    public void TargetsWithoutDefaultOutfitAreFyi()
    {
        var f = new SafetyFixture();
        var report = Check(f, f.Outfit("O", f.Simple("Ranger Robe")), [Target("n", f.Nord, TargetSex.Male, 2) with { HasDefaultOutfit = false }]);
        var finding = Single(report, SafetyRules.NoDefaultOutfit);
        Assert.Equal(SafetySeverity.FYI, finding.Severity);
        Assert.Equal(TargetGroup.NoDefaultOutfit, Assert.Single(finding.AutoFixes).Group);
    }

    [Fact]
    public void TemplateInventoryAndCarriedClothesShouldBeFixed()
    {
        var f = new SafetyFixture();
        var report = Check(f, f.Outfit("O", f.Simple("Ranger Robe")),
            [Target("t", f.Nord, TargetSex.Male) with { UsesTemplateInventory = true }, Target("c", f.Nord, TargetSex.Female) with { CarriesOutfitItemsInInventory = true }]);
        Assert.Equal(SafetySeverity.ShouldFix, Single(report, SafetyRules.TemplateInventory).Severity);
        Assert.Equal(SafetySeverity.ShouldFix, Single(report, SafetyRules.InventoryItems).Severity);
    }

    [Fact]
    public void MissingMeshShouldBeFixedPerSex()
    {
        var f = new SafetyFixture();
        var robe = f.Simple("Ranger Robe");
        var meshes = new FakeMeshes("meshes/armor/Ranger Robe/m.nif");
        var report = Check(f, f.Outfit("O", robe), [Target("m", f.Nord, TargetSex.Male), Target("w", f.Nord, TargetSex.Female, 2)], meshes);
        var finding = Single(report, SafetyRules.MissingMesh);
        Assert.Equal(SafetySeverity.ShouldFix, finding.Severity);
        Assert.Equal(2, finding.AffectedCount);
        Assert.Contains("women", finding.PlainMessage);
        Assert.Contains(@"meshes\armor\Ranger Robe\f.nif", finding.TechnicalDetail);
        Assert.Equal("File", finding.Cause[^1].Kind);
    }

    [Fact]
    public void MeshLookupIsCaseAndSeparatorInsensitive()
    {
        var f = new SafetyFixture();
        var robe = f.Simple("Ranger Robe");
        var meshes = new FakeMeshes("MESHES/ARMOR/ranger robe/M.NIF", "Armor\\Ranger Robe\\F.nif");
        var report = Check(f, f.Outfit("O", robe), [Target("m", f.Nord, TargetSex.Male), Target("w", f.Nord, TargetSex.Female)], meshes);
        Assert.Empty(report.Findings);
    }

    [Fact]
    public void BrokenReferenceIsBlocking()
    {
        var f = new SafetyFixture();
        var outfit = f.Outfit("O", f.Simple("Ranger Robe").FormKey, new FormKey(f.Gear.ModKey, 0xABC));
        var report = Check(f, outfit, [Target("n", f.Nord, TargetSex.Male)]);
        Assert.Equal(SafetySeverity.Blocking, Single(report, SafetyRules.BrokenReference).Severity);
        Assert.False(report.CanSave);
    }

    [Fact]
    public void MissingMasterIsBlocking()
    {
        var f = new SafetyFixture();
        var addon = new SkyrimMod(ModKey.FromNameAndExtension("SafetyExtra.esp"), Mutagen.Bethesda.Skyrim.SkyrimRelease.SkyrimSE);
        f.Extra.Add(addon);
        var absent = ModKey.FromNameAndExtension("NotInstalled.esm");
        var outfit = addon.Outfits.AddNew("ExtraOutfit");
        outfit.Items = [new Mutagen.Bethesda.Plugins.FormLink<IOutfitTargetGetter>(new FormKey(absent, 0x801))];
        var resolver = f.Build();
        var chain = resolver.Resolve(outfit.FormKey)!;
        var report = SafetyValidator.Check(chain, [Target("n", f.Nord, TargetSex.Male)], new SafetyContext(resolver));
        var finding = Single(report, SafetyRules.MissingMod);
        Assert.Equal(SafetySeverity.Blocking, finding.Severity);
        Assert.Contains("NotInstalled.esm", finding.PlainMessage);
        Assert.True(chain.MissingMasters.ContainsKey("SafetyExtra.esp"));
    }

    [Fact]
    public void IgnoredFindingsAreReportedSeparatelyPerAssignment()
    {
        var f = new SafetyFixture();
        var outfit = f.Outfit("O", f.Simple("Ranger Hood", BipedObjectFlag.Head));
        var targets = new[] { Target("n", f.Nord, TargetSex.Male) with { HasDefaultOutfit = false } };
        var ignore = new SafetyIgnoreList();
        ignore.Ignore(SafetyRules.NoBody, "A1");
        var report = Check(f, outfit, targets, ignored: ignore, assignment: "A1");
        Assert.Equal(1, report.IgnoredCount);
        Assert.Equal(SafetyRules.NoBody, report.Ignored[0].Id);
        Assert.DoesNotContain(report.Findings, finding => finding.Id == SafetyRules.NoBody);
        var other = Check(f, outfit, targets, ignored: ignore, assignment: "A2");
        Assert.Equal(0, other.IgnoredCount);
    }

    [Fact]
    public void BlockingFindingsCannotBeIgnored()
    {
        var f = new SafetyFixture();
        var hood = f.Armor("Ranger Hood", BipedObjectFlag.Body, f.Addon("HoodAA", null, "hood\\f.nif", f.Nord));
        var ignore = new SafetyIgnoreList();
        ignore.Ignore(SafetyRules.FemaleOnlyModel + ":" + hood.FormKey, "A1");
        var report = Check(f, f.Outfit("O", hood), [Target("m", f.Nord, TargetSex.Male)], ignored: ignore);
        Assert.Equal(0, report.IgnoredCount);
        Assert.False(report.CanSave);
    }

    [Fact]
    public void PlannerPreviewsSexLimit()
    {
        var f = new SafetyFixture();
        var hood = f.Armor("Ranger Hood", BipedObjectFlag.Body, f.Addon("HoodAA", null, "hood\\f.nif", f.Nord));
        var targets = new[] { Target("m", f.Nord, TargetSex.Male, 3), Target("w", f.Nord, TargetSex.Female, 5) };
        var report = Check(f, f.Outfit("O", hood), targets);
        var changes = AutoFixPlanner.Plan(report.Findings, targets, new TargetSpecDescriptor());
        var only = Assert.Single(changes, change => change.Fix.Kind == AutoFixKind.LimitToSex);
        Assert.Equal("Only women", only.PlainLabel);
        Assert.Equal(3, only.PeopleFixed);
        Assert.Equal(5, only.PeopleRemaining);
        Assert.Contains(changes, change => change.PlainLabel == "Remove Ranger Hood from the outfit");
        Assert.DoesNotContain(AutoFixPlanner.Plan(report.Findings, targets, new TargetSpecDescriptor { Sex = SexFilter.Women }), change => change.Fix.Kind == AutoFixKind.LimitToSex);
    }

    private static readonly string[] BannedWords =
    [
        "FormID", "Form ID", "ARMA", "ARMO", "OTFT", "LVLI", "ArmorAddon", "Armor Addon", "keyword", "faction", "EditorID", "Editor ID",
        "RNAM", "MOD2", "MOD3", "WNAM", "DOFT", "CNTO", "BSA", "NIF", "plugin", "slot", "leveled", "ChanceNone", "template", "SPID", "0x"
    ];

    [Fact]
    public void MessagesContainNoJargon()
    {
        var f = new SafetyFixture();
        var robe = f.Simple("Ranger Robe", BipedObjectFlag.Body | BipedObjectFlag.Hands);
        var hood = f.Armor("Ranger Hood", BipedObjectFlag.Head, f.Addon("HoodAA", null, "hood\\f.nif", f.Nord, BipedObjectFlag.Head));
        var shirt = f.Armor("Farm Shirt", BipedObjectFlag.Feet, f.Addon("ShirtAA", "shirt\\m.nif", null, f.Nord, BipedObjectFlag.Feet));
        var gloves = f.Simple("Leather Gloves", BipedObjectFlag.Hands);
        var empty = f.Armor("Ghost Cloak", BipedObjectFlag.Tail);
        var maybe = f.List("MaybeRobe", 30, false, (1, robe));
        var gated = f.List("VeteranRing", 10, false, (20, f.Simple("Ring", BipedObjectFlag.Ring)));
        var outfit = f.Outfit("O", maybe.FormKey, hood.FormKey, shirt.FormKey, gloves.FormKey, empty.FormKey, gated.FormKey, new FormKey(f.Gear.ModKey, 0xABC), new FormKey(ModKey.FromNameAndExtension("Gone.esm"), 0x900));
        var targets = new[]
        {
            Target("m", f.Nord, TargetSex.Male, 3) with { HasDefaultOutfit = false, UsesTemplateInventory = true, Level = 2 },
            Target("w", f.Nord, TargetSex.Female, 2) with { CarriesOutfitItemsInInventory = true, IsFollower = true, IsEssential = true },
            Target("k", f.Khajiit, TargetSex.Male), Target("c", f.ChildRace, TargetSex.Female)
        };
        var report = Check(f, outfit, targets, new FakeMeshes());
        var rules = report.Findings.Select(finding => finding.Rule).ToHashSet();
        Assert.True(rules.Count >= 14, "expected most rules to fire, got: " + string.Join(", ", rules));
        var resolver = f.Build();
        var texts = report.Findings.Select(finding => finding.PlainMessage)
            .Concat(AutoFixPlanner.Plan(report.Findings, targets, new TargetSpecDescriptor(), resolver).Select(change => change.PlainLabel)).ToList();
        foreach (var text in texts)
            foreach (var word in BannedWords)
                Assert.False(Regex.IsMatch(text, @"(?<![A-Za-z])" + Regex.Escape(word), RegexOptions.IgnoreCase), $"'{word}' in: {text}");
        Assert.All(report.Findings, finding => Assert.False(string.IsNullOrWhiteSpace(finding.TechnicalDetail)));
    }
}
