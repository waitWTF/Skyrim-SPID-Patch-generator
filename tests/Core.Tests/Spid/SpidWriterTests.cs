using WearableDistributor.Spid;

namespace WearableDistributor.Core.Tests.Spid;

public sealed class SpidWriterTests
{
    private static SpidLine Parse(string text) => SpidParserTests.Parse(text);

    [Theory]
    [InlineData("Outfit = 0x800~MyOutfits.esl|NONE|BanditFaction|NONE|-C|NONE|40", "Outfit = 0x800~MyOutfits.esl|NONE|BanditFaction|NONE|-C|NONE|40")]
    [InlineData("Outfit = ArmorElvenOutfit|Whiterun Guard", "Outfit = ArmorElvenOutfit|Whiterun Guard")]
    [InlineData("Outfit = 0x12345~My Outfits.esp|*Guard,-Captain|NONE|NONE|M/-U", "Outfit = 0x12345~My Outfits.esp|*Guard,-Captain|NONE|NONE|M/-U")]
    [InlineData("FinalOutfit = MyNobleOutfit||NordRace+JobJarlFaction||F", "FinalOutfit = MyNobleOutfit|NONE|NordRace+JobJarlFaction|NONE|F")]
    [InlineData("Outfit = 0x801~MyOutfits.esp||||||58.3333", "Outfit = 0x801~MyOutfits.esp|NONE|NONE|NONE|NONE|NONE|58.3333")]
    [InlineData("Outfit = 0x801~MyOutfits.esp|NONE|NONE|NONE|NONE|NONE|50!", "Outfit = 0x801~MyOutfits.esp|NONE|NONE|NONE|NONE|NONE|50!")]
    [InlineData("Outfit = MyOutfit | ActorTypeNPC , -ActorTypeCreature | NONE", "Outfit = MyOutfit|ActorTypeNPC,-ActorTypeCreature")]
    [InlineData("SleepOutfit = 0x900~MyOutfits.esp||TownWhiterunFaction||-C", "SleepOutfit = 0x900~MyOutfits.esp|NONE|TownWhiterunFaction|NONE|-C")]
    [InlineData("DeathItem = 0xABC~MyLoot.esp||BanditFaction|||1-3|25", "DeathItem = 0xABC~MyLoot.esp|NONE|BanditFaction|NONE|NONE|1-3|25")]
    [InlineData("Item = LItemBanditBossShield||BanditFaction|10/30|-C|1", "Item = LItemBanditBossShield|NONE|BanditFaction|10/30|-C|1")]
    [InlineData("Outfit = 0x803~MyOutfits.esp|||14(50/100),5|F", "Outfit = 0x803~MyOutfits.esp|NONE|NONE|5,14(50/100)|F")]
    [InlineData("Outfit = 0x800 - MyOutfits.esl||BanditFaction", "Outfit = 0x800~MyOutfits.esl|NONE|BanditFaction")]
    [InlineData("Outfit = 0x0000801~MyOutfits.esp||0x00013746~Skyrim.esm", "Outfit = 0x801~MyOutfits.esp|NONE|0x13746~Skyrim.esm")]
    [InlineData("Outfit = 0xFE001ABC~Light.esp", "Outfit = 0xABC~Light.esp")]
    [InlineData("Outfit = A||||-F", "Outfit = A|NONE|NONE|NONE|M")]
    [InlineData("Outfit = A||||||100", "Outfit = A")]
    [InlineData("Outfit = A||||||40.50", "Outfit = A|NONE|NONE|NONE|NONE|NONE|40.5")]
    public void WritesCanonicalLines(string input, string expected) => Assert.Equal(expected, SpidWriter.Write(Parse(input)));

    [Fact]
    public void CanonicalOutputIsNotRewrittenBySpidAndHasNoDiagnostics()
    {
        foreach (var text in Corpus)
        {
            var written = SpidWriter.Write(Parse(text));
            var value = written[(written.IndexOf('=') + 1)..].Trim();
            Assert.Equal(value, SpidParser.Sanitize(value));
            Assert.DoesNotContain(Parse(written).Diagnostics, d => d.Code is SpidCodes.Rewrite or SpidCodes.LoadOrderByte);
        }
    }

    [Fact]
    public void RoundTripOverTheExampleCorpus()
    {
        foreach (var text in Corpus)
        {
            var entry = Parse(text).Entry;
            var written = SpidWriter.Write(entry);
            Assert.Equal(entry, Parse(written).Entry);
            Assert.Equal(written, SpidWriter.Write(Parse(written)));
        }
    }

    [Fact]
    public void RoundTripRandomEntries()
    {
        var random = new Random(4711);
        string[] names = ["BanditFaction", "NordRace", "Whiterun Guard", "ActorTypeNPC", "JobJarlFaction", "Skyrim.esm", "0x13746~Skyrim.esm", "0x801~Mine.esl"];
        for (var n = 0; n < 2000; n++)
        {
            // '*' is only representable on a single, non-negated atom (SPID allows one modifier per entry).
            SpidFilter<T> Filter<T>(Func<string, bool, T> atom) => new(Enumerable.Range(0, random.Next(0, 4)).Select(_ =>
            {
                var negated = random.Next(4) == 0;
                var count = negated ? 1 : random.Next(1, 4);
                var partial = !negated && count == 1 && random.Next(3) == 0;
                return new SpidFilterClause<T>(Enumerable.Range(0, count).Select(_ => atom(names[random.Next(names.Length)], partial)).ToValueList(), negated);
            }).ToValueList());
            bool? Tri() => random.Next(3) switch { 0 => null, 1 => true, _ => false };
            var entry = new SpidEntry(
                random.Next(3) switch { 0 => SpidKey.Outfit, 1 => SpidKey.FinalOutfit, _ => SpidKey.DeathItem },
                random.Next(2) == 0 ? SpidFormRef.FormId((uint)random.Next(0x800, 0xFFFFFF), "My Mod.esp") : SpidFormRef.EditorId("Target" + n),
                Filter((text, partial) => new SpidStringAtom(text, partial)),
                Filter((text, _) => SpidParser.ParseFormRef(text)),
                new SpidLevelFilters(random.Next(2) == 0 ? null : new SpidRange((uint)random.Next(1, 50), random.Next(2) == 0 ? null : (uint)random.Next(50, 90)),
                    Enumerable.Range(0, random.Next(0, 3)).Select(_ => new SpidSkillFilter((SpidSkill)random.Next(18), new SpidRange((uint)random.Next(0, 50), (uint)random.Next(50, 100)), random.Next(4) == 0)).ToValueList()),
                new SpidTraits((SpidSex)random.Next(3), Tri(), Tri(), Tri(), Tri(), Tri(), Tri()),
                random.Next(2) == 0 ? null : new SpidCount(random.Next(1, 5), random.Next(2) == 0 ? null : random.Next(5, 9)),
                new SpidChance(random.Next(3) == 0 ? 100m : Math.Round((decimal)random.NextDouble() * 100m, random.Next(0, 5)), random.Next(2) == 0));
            var written = SpidWriter.Write(entry);
            var parsed = Parse(written);
            Assert.False(parsed.IsRejected, written);
            Assert.Equal(entry, parsed.Entry);
        }
    }

    [Fact]
    public void FileWriterPutsCommentsOnTheirOwnLines()
    {
        var text = SpidWriter.WriteFile([
            new SpidWriterItem.Comment("group \"Bandit looks\" - generated\nsecond line"),
            new SpidWriterItem.Entry(Parse("Outfit = 0x801~MyOutfits.esp||BanditFaction||-C||40").Entry, "A 40 %"),
            new SpidWriterItem.Blank(),
            new SpidWriterItem.Entry(Parse("Outfit = 0x802~MyOutfits.esp||BanditFaction||-C||58.3333").Entry),
        ], "\n");
        Assert.Equal("""
            ; group "Bandit looks" - generated
            ; second line
            ; A 40 %
            Outfit = 0x801~MyOutfits.esp|NONE|BanditFaction|NONE|-C|NONE|40

            Outfit = 0x802~MyOutfits.esp|NONE|BanditFaction|NONE|-C|NONE|58.3333

            """.Replace("\r\n", "\n"), text);
        var reparsed = SpidParser.ParseFile("x_DISTR.ini", text);
        Assert.Equal(2, reparsed.Lines.Count);
        Assert.Empty(reparsed.AllDiagnostics);
    }

    [Fact]
    public void DefaultNewLineIsWindows() => Assert.EndsWith("\r\n", SpidWriter.WriteFile([Parse("Outfit = A").Entry]));

    internal static readonly string[] Corpus =
    [
        "Outfit = 0x800~MyOutfits.esl|NONE|BanditFaction|NONE|-C|NONE|40",
        "Outfit = ArmorElvenOutfit|Whiterun Guard",
        "Outfit = 0x12345~My Outfits.esp|*Guard,-Captain|NONE|NONE|M/-U",
        "FinalOutfit = MyNobleOutfit||NordRace+JobJarlFaction||F",
        "Outfit = 0x801~MyOutfits.esp||||||58.3333",
        "Outfit = 0x801~MyOutfits.esp|NONE|NONE|NONE|NONE|NONE|50!",
        "Outfit = MyOutfit | ActorTypeNPC , -ActorTypeCreature | NONE",
        "SleepOutfit = 0x900~MyOutfits.esp||TownWhiterunFaction||-C",
        "DeathItem = 0xABC~MyLoot.esp||BanditFaction|||1-3|25",
        "Item = LItemBanditBossShield||BanditFaction|10/30|-C|1",
        "Keyword = MyApp_Group_Bandits||BanditFaction,ForswornFaction",
        "Outfit = 0x802~MyOutfits.esp||-NordRace,-ImperialRace,MyMod.esp||-C",
        "Outfit = 0x803~MyOutfits.esp|||14(50/100),5|F",
        "Form = MyOutfit||BanditFaction",
        "Outfit = 0x800 - MyOutfits.esl||BanditFaction",
        "Outfit = 0x0000801~MyOutfits.esp||0x00013746~Skyrim.esm",
        "ExclusiveGroup = Weapons|IronSword,SteelSword",
        "Outfit = A|||w1(2/3)|F/-U/S/-C/L/-T/-D|2|0.5",
    ];
}
