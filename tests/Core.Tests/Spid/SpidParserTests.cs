using WearableDistributor.Spid;

namespace WearableDistributor.Core.Tests.Spid;

public sealed class SpidParserTests
{
    internal static SpidLine Parse(string text, SpidOptions? options = null) =>
        SpidParser.ParseLine(text, options, "Test_DISTR.ini", 1) ?? throw new InvalidOperationException("not an entry: " + text);

    private static bool Has(SpidLine line, string code) => line.Diagnostics.Any(d => d.Code == code);

    // ---- docs/research/01-spid.md §6.2, one test per example ----

    [Fact]
    public void Example01_CanonicalEslLine()
    {
        var line = Parse("Outfit = 0x800~MyOutfits.esl|NONE|BanditFaction|NONE|-C|NONE|40");
        Assert.Equal(SpidKey.Outfit, line.Key);
        Assert.Equal(SpidFormRefKind.FormIdPlugin, line.Target.Kind);
        Assert.Equal(0x800u, line.Target.LocalId);
        Assert.Equal("MyOutfits.esl", line.Target.Plugin);
        Assert.True(line.StringFilters.IsEmpty);
        Assert.Equal("BanditFaction", Assert.Single(line.FormFilters.Clauses).AllOf[0].Text);
        Assert.False(line.Traits.Child);
        Assert.Equal(40m, line.Chance.Percent);
        Assert.Empty(line.Diagnostics);
    }

    [Fact]
    public void Example02_EditorIdAndNameWithSpace()
    {
        var line = Parse("Outfit = ArmorElvenOutfit|Whiterun Guard");
        Assert.Equal(SpidFormRefKind.EditorId, line.Target.Kind);
        Assert.Equal(new SpidStringAtom("Whiterun Guard"), line.StringFilters.Clauses[0].AllOf[0]);
        Assert.Equal(SpidChance.Always, line.Chance);
        Assert.False(line.IsRejected);
    }

    [Fact]
    public void Example03_PartialExclusionTraitsAndPluginWithSpace()
    {
        var line = Parse("Outfit = 0x12345~My Outfits.esp|*Guard,-Captain|NONE|NONE|M/-U");
        Assert.Equal("My Outfits.esp", line.Target.Plugin);
        Assert.Equal(new SpidStringAtom("Guard", Partial: true), line.StringFilters.Clauses[0].AllOf[0]);
        Assert.True(line.StringFilters.Clauses[1].Negated);
        Assert.Equal("Captain", line.StringFilters.Clauses[1].AllOf[0].Text);
        Assert.Equal(SpidSex.Male, line.Traits.Sex);
        Assert.False(line.Traits.Unique);
    }

    [Fact]
    public void Example04_FinalOutfitWithAndChainAndEmptySections()
    {
        var line = Parse("FinalOutfit = MyNobleOutfit||NordRace+JobJarlFaction||F");
        Assert.Equal(SpidKey.FinalOutfit, line.Key);
        Assert.True(line.IsFinal);
        var clause = Assert.Single(line.FormFilters.Clauses);
        Assert.Equal(["NordRace", "JobJarlFaction"], clause.AllOf.Select(f => f.Text));
        Assert.Equal(SpidSex.Female, line.Traits.Sex);
    }

    [Fact]
    public void Example05_SixPipesIsSevenSections()
    {
        var line = Parse("Outfit = 0x801~MyOutfits.esp||||||58.3333");
        Assert.False(line.IsRejected);
        Assert.Equal(58.3333m, line.Chance.Percent);
    }

    [Fact]
    public void Example06_SevenPipesIsRejected()
    {
        var line = Parse("Outfit = 0x801~MyOutfits.esp|||||||50");
        Assert.True(line.IsRejected);
        Assert.True(Has(line, SpidCodes.TooManySections));
    }

    [Fact]
    public void Example07_StableChance()
    {
        var line = Parse("Outfit = 0x801~MyOutfits.esp|NONE|NONE|NONE|NONE|NONE|50!");
        Assert.Equal(new SpidChance(50m, Stable: true), line.Chance);
        Assert.Empty(line.Diagnostics);
        Assert.True(Has(Parse("Outfit = A||||||50!", SpidOptions.For(SpidVersion.V7_2)), SpidCodes.StableNeedsVersion));
    }

    [Fact]
    public void Example08_SpacesAroundSeparatorsAreStrippedAndFlaggedAsRewrite()
    {
        var line = Parse("Outfit = MyOutfit | ActorTypeNPC , -ActorTypeCreature | NONE");
        Assert.Equal("MyOutfit", line.Target.Text);
        Assert.Equal("ActorTypeNPC", line.StringFilters.Clauses[0].AllOf[0].Text);
        Assert.True(line.StringFilters.Clauses[1].Negated);
        Assert.Equal("ActorTypeCreature", line.StringFilters.Clauses[1].AllOf[0].Text);
        Assert.True(Has(line, SpidCodes.Rewrite));
        Assert.False(line.IsRejected);
    }

    [Fact]
    public void Example09_InlineCommentBecomesPartOfTheEditorId()
    {
        var line = Parse("Outfit = MyOutfit ; bandit look");
        Assert.Equal("MyOutfit ; bandit look", line.Target.Text);
        Assert.True(line.IsRejected);
        Assert.True(Has(line, SpidCodes.InlineComment));
    }

    [Theory]
    [InlineData("; Outfit = MyOutfit||BanditFaction")]
    [InlineData("# also a comment")]
    [InlineData("   ; indented comment")]
    [InlineData("")]
    public void Example10And11_WholeLineCommentsAreIgnored(string text) => Assert.Null(SpidParser.ParseLine(text));

    [Fact]
    public void Example12_SleepOutfit()
    {
        var line = Parse("SleepOutfit = 0x900~MyOutfits.esp||TownWhiterunFaction||-C");
        Assert.Equal(SpidKey.SleepOutfit, line.Key);
        Assert.False(line.Traits.Child);
    }

    [Fact]
    public void Example13_DeathItemWithCountRangeAndChance()
    {
        var line = Parse("DeathItem = 0xABC~MyLoot.esp||BanditFaction|||1-3|25");
        Assert.Equal(SpidKey.DeathItem, line.Key);
        Assert.Equal(new SpidCount(1, 3), line.Count);
        Assert.Equal(25m, line.Chance.Percent);
    }

    [Fact]
    public void Example14_LeveledItemWithLevelRange()
    {
        var line = Parse("Item = LItemBanditBossShield||BanditFaction|10/30|-C|1");
        Assert.Equal(new SpidRange(10, 30), line.LevelFilters.ActorLevel);
        Assert.Equal(new SpidCount(1), line.Count);
    }

    [Fact]
    public void Example15_KeywordLine()
    {
        var line = Parse("Keyword = MyApp_Group_Bandits||BanditFaction,ForswornFaction");
        Assert.Equal(SpidLineType.Keyword, line.Type);
        Assert.Equal(2, line.FormFilters.Clauses.Count);
    }

    [Fact]
    public void Example16_ExclusionsAndPluginFilter()
    {
        var line = Parse("Outfit = 0x802~MyOutfits.esp||-NordRace,-ImperialRace,MyMod.esp||-C");
        var clauses = line.FormFilters.Clauses;
        Assert.True(clauses[0].Negated && clauses[1].Negated && !clauses[2].Negated);
        Assert.Equal(SpidFormRefKind.PluginName, clauses[2].AllOf[0].Kind);
    }

    [Fact]
    public void Example17_SkillAndLevel()
    {
        var line = Parse("Outfit = 0x803~MyOutfits.esp|||14(50/100),5|F");
        Assert.Equal(new SpidSkillFilter(SpidSkill.Destruction, new SpidRange(50, 100)), Assert.Single(line.LevelFilters.Skills));
        Assert.Equal(new SpidRange(5), line.LevelFilters.ActorLevel);
    }

    [Fact]
    public void Example18_HalfOpenLevelIsRejectedByDefault()
    {
        Assert.True(Has(Parse("Outfit = 0x803~MyOutfits.esp|||5/"), SpidCodes.LevelHalfOpen));
        Assert.True(Parse("Outfit = 0x803~MyOutfits.esp|||5/").IsRejected);
        var lenient = Parse("Outfit = 0x803~MyOutfits.esp|||5/", new SpidOptions { AcceptHalfOpenLevelRange = true });
        Assert.False(lenient.IsRejected);
        Assert.Equal(new SpidRange(5), lenient.LevelFilters.ActorLevel);
    }

    [Fact]
    public void Example19_FormKeyIsAcceptedButNoted()
    {
        var line = Parse("Form = MyOutfit||BanditFaction");
        Assert.Equal(SpidLineType.Form, line.Type);
        Assert.True(Has(line, SpidCodes.FormInference));
        Assert.False(line.IsRejected);
    }

    [Fact]
    public void Example20_KeysAreCaseSensitive()
    {
        var line = Parse("outfit = MyOutfit");
        Assert.Equal(SpidLineType.Unknown, line.Type);
        Assert.True(line.IsRejected);
        Assert.Contains("Outfit", line.Diagnostics.Single(d => d.Code == SpidCodes.KeyCase).Suggestion);
    }

    [Fact]
    public void Example21_PluginPipeIdIsInvalidAndExplained()
    {
        var line = Parse("Outfit = MyOutfits.esp|0x800");
        Assert.True(line.IsRejected);
        Assert.True(line.HasPluginPipeForm);
        Assert.Contains("0x800~MyOutfits.esp", line.Diagnostics.Single(d => d.Code == SpidCodes.PluginPipeForm).Suggestion);
    }

    [Fact]
    public void Example22_LegacyHyphenIsSanitized()
    {
        var line = Parse("Outfit = 0x800 - MyOutfits.esl||BanditFaction");
        Assert.Equal(SpidFormRef.FormId(0x800, "MyOutfits.esl"), line.Target);
        Assert.True(Has(line, SpidCodes.Rewrite));
    }

    [Fact]
    public void Example23_LeadingZerosAreStripped()
    {
        var line = Parse("Outfit = 0x0000801~MyOutfits.esp||0x00013746~Skyrim.esm");
        Assert.Equal("0x801~MyOutfits.esp", line.Target.Text);
        Assert.Equal(SpidFormRef.FormId(0x13746, "Skyrim.esm"), line.FormFilters.Clauses[0].AllOf[0]);
        Assert.True(Has(line, SpidCodes.Rewrite));
    }

    [Fact]
    public void Example24_ExclusiveGroupIsKeptVerbatim()
    {
        var line = Parse("ExclusiveGroup = Weapons|IronSword,SteelSword");
        Assert.Equal(SpidLineType.ExclusiveGroup, line.Type);
        Assert.Equal("Weapons|IronSword,SteelSword", line.Entry.RawValue);
        Assert.False(line.IsRejected);
    }

    // ---- further edge cases ----

    [Fact]
    public void SectionHeaderHidesEverythingBelowIt()
    {
        var file = SpidParser.ParseFile("x_DISTR.ini", "Outfit = A\n[Extra]\nOutfit = B\n; c\nOutfit = C\n");
        Assert.Equal("A", Assert.Single(file.Lines).Target.Text);
        Assert.Equal(SpidCodes.SectionIgnored, Assert.Single(file.Diagnostics).Code);
    }

    [Fact]
    public void FileKeepsLineNumbersAndHandlesCrLfAndBom()
    {
        var file = SpidParser.ParseFile("x_DISTR.ini", "﻿; header\r\n\r\nOutfit = A|NONE|BanditFaction\r\nItem = B\r\nnonsense line\r\n");
        Assert.Equal([3, 4], file.Lines.Select(l => l.LineNumber));
        Assert.Equal(SpidCodes.NotAnEntry, Assert.Single(file.Diagnostics).Code);
    }

    [Fact]
    public void NoneIsCaseInsensitiveAndEqualsEmpty()
    {
        Assert.Equal(Parse("Outfit = A|||||").Entry, Parse("Outfit = A|none|None|NONE|nOnE|NONE|").Entry);
        Assert.Equal(Parse("Outfit = A").Entry, Parse("Outfit = A|||||").Entry);
    }

    [Fact]
    public void TrailingPipesAreFine() => Assert.False(Parse("Outfit = A|B|").IsRejected);

    [Fact]
    public void SemicolonInsideFilterValueStaysInTheValue()
    {
        var line = Parse("Outfit = A|Bandit;Chief");
        Assert.Equal("Bandit;Chief", line.StringFilters.Clauses[0].AllOf[0].Text);
        Assert.False(line.IsRejected);
        Assert.True(Has(line, SpidCodes.InlineComment));
    }

    [Fact]
    public void EslThreeDigitIdsAndLoadOrderByteStripping()
    {
        Assert.Equal(0xFFFu, Parse("Outfit = 0xFFF~Light.esl").Target.LocalId);
        var full = Parse("Outfit = 0xFE001ABC~Light.esp");
        Assert.Equal("0xABC~Light.esp", full.Target.Text);
        Assert.True(Has(full, SpidCodes.LoadOrderByte));
        Assert.Equal("0x12345~Big.esp", Parse("Outfit = 0x2A012345~Big.esp").Target.Text);
    }

    [Theory]
    [InlineData("-F", SpidSex.Male)]
    [InlineData("-M", SpidSex.Female)]
    [InlineData("F", SpidSex.Female)]
    [InlineData("M", SpidSex.Male)]
    [InlineData("M/F", SpidSex.Female)]
    public void SexTraitsAndNegation(string traits, SpidSex expected) => Assert.Equal(expected, Parse($"Outfit = A||||{traits}").Traits.Sex);

    [Fact]
    public void AllTraitsWithNegation()
    {
        var traits = Parse("Outfit = A||||F/-U/S/-C/L/-T/-D").Traits;
        Assert.Equal(new SpidTraits(SpidSex.Female, false, true, false, true, false, false), traits);
    }

    [Fact]
    public void UnknownTraitsAreIgnoredWithAWarning()
    {
        var line = Parse("Outfit = A||||Fem/-C");
        Assert.True(Has(line, SpidCodes.UnknownTrait));
        Assert.Equal(new SpidTraits(Child: false), line.Traits);
    }

    [Fact]
    public void DeadTraitNeedsSeventwo()
    {
        Assert.True(Has(Parse("Outfit = A||||-D", SpidOptions.For(SpidVersion.V6)), SpidCodes.DeadNeedsVersion));
        Assert.False(Parse("Outfit = A||||-D").Traits.Dead);
    }

    [Fact]
    public void PlusChainsAndModifierMixing()
    {
        var chain = Parse("Outfit = A|Bandit+Archer+ActorTypeNPC,Hunter");
        Assert.Equal(3, chain.StringFilters.Clauses[0].AllOf.Count);
        Assert.Single(chain.StringFilters.Clauses[1].AllOf);

        var mixed = Parse("Outfit = A|-Bandit+Archer");
        Assert.True(Has(mixed, SpidCodes.ModifierMix));
        Assert.Equal("-Bandit", mixed.StringFilters.Clauses[0].AllOf[0].Text);
        Assert.False(mixed.StringFilters.Clauses[0].Negated);
    }

    [Fact]
    public void WildcardIsOnlyForStrings()
    {
        Assert.True(Parse("Outfit = A|*Guard").StringFilters.Clauses[0].AllOf[0].Partial);
        Assert.True(Has(Parse("Outfit = A||*Guard"), SpidCodes.PartialInForms));
    }

    [Fact]
    public void FinalIsDroppedOnNonOutfitsAndRejectedOnOldVersions()
    {
        var item = Parse("FinalItem = A");
        Assert.Equal(SpidKey.Item, item.Key);
        Assert.True(Has(item, SpidCodes.FinalOnNonOutfit));
        Assert.True(Parse("FinalOutfit = A", SpidOptions.For(SpidVersion.V6)).IsRejected);
    }

    [Fact]
    public void ActorLevelKeepsOnlyTheLastRange()
    {
        var line = Parse("Outfit = A|||5/10,7/12");
        Assert.Equal(new SpidRange(7, 12), line.LevelFilters.ActorLevel);
        Assert.True(Has(line, SpidCodes.LevelRepeated));
    }

    [Fact]
    public void SingleSkillValueMeansAtLeastUnlessConfigured()
    {
        Assert.Equal(new SpidRange(50), Parse("Outfit = A|||14(50)").LevelFilters.Skills[0].Range);
        Assert.Equal(new SpidRange(50, 50), Parse("Outfit = A|||14(50)", new SpidOptions { SingleSkillValueIsExact = true }).LevelFilters.Skills[0].Range);
        Assert.True(Parse("Outfit = A|||w1(2/3)").LevelFilters.Skills[0].IsWeight);
    }

    [Theory]
    [InlineData("abc", true)]
    [InlineData("50 ; note", false)]
    [InlineData("150", false)]
    public void ChanceParsing(string chance, bool rejected) => Assert.Equal(rejected, Parse("Outfit = A||||||" + chance).IsRejected);

    [Fact]
    public void RawFormIdsAreWarnedAbout()
    {
        var line = Parse("Outfit = 0x12345");
        Assert.Equal(SpidFormRefKind.RawFormId, line.Target.Kind);
        Assert.True(Has(line, SpidCodes.RawFormId));
    }

    [Fact]
    public void HexLookingEditorIdsStayEditorIds() => Assert.Equal(SpidFormRefKind.EditorId, Parse("Outfit = Face").Target.Kind);

    [Fact]
    public void LinkedLinesAreKeptVerbatim()
    {
        var line = Parse("LinkedItem = Torch|MyOutfit");
        Assert.Equal(SpidLineType.Linked, line.Type);
        Assert.Equal("LinkedItem = Torch|MyOutfit", SpidWriter.Write(line));
    }

    [Fact]
    public void AtMostSevenSectionsIsAPublicConstant() => Assert.Equal(7, SpidParser.MaxSections);
}
