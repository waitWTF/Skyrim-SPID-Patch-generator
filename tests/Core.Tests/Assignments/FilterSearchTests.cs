using WearableDistributor.Assignments;
using WearableDistributor.Builds;
using WearableDistributor.Spid;

namespace WearableDistributor.Core.Tests.Assignments;

/// <summary>The filter search tries keywords, races and AND combinations before listing people by name, and always proves the result.</summary>
public sealed class FilterSearchTests
{
    public FilterSearchTests() => Loc.Initialize("en");

    private const string Plugin = "Search.esp";
    private uint next = 0x800;
    private readonly List<NpcRecord> records = [];
    private readonly Dictionary<string, string> forms = [];

    private string Form(string editorId)
    {
        if (!forms.TryGetValue(editorId, out var form)) forms[editorId] = form = $"0x{next++:X6}~{Plugin}";
        return form;
    }

    private NpcKey Npc(string name, string race, string cls, string[] factions, params string[] keywords)
    {
        var key = new NpcKey(Plugin, next++);
        records.Add(new NpcRecord
        {
            Key = key, EditorId = name, Name = name, OriginPlugin = Plugin, Sex = NpcSex.Male,
            Race = new NpcFormRef(Form(race), race), Classes = [new NpcFormRef(Form(cls), cls)],
            Factions = factions.Select(f => new NpcFactionRef(Form(f), f)).ToList(),
            Keywords = keywords.Select(k => new NpcFormRef(Form(k), k)).ToList(),
            DefaultOutfits = [new NpcFormRef(Form("SomeOutfit"), "SomeOutfit")],
        });
        return key;
    }

    private (FilterSet Filter, NpcSpidWorld World) Synthesize(IEnumerable<NpcKey> targets)
    {
        var world = new NpcSpidWorld(new NpcDatabase(records));
        var request = new FilterRequest(targets.ToHashSet());
        var filter = FilterSynthesizer.Synthesize(request, world);
        // The equality proof: the line matches exactly the requested people, nobody else.
        var entry = filter.ToEntry(SpidKey.Outfit, SpidFormRef.EditorId("x"), SpidChance.Always);
        var matched = world.Actors.Where(a => SpidFilterEvaluator.Matches(entry, a, world.Resolver)).Select(a => a.Record.Key).ToHashSet();
        Assert.True(filter.Exact);
        Assert.True(matched.SetEquals(request.Targets));
        return (filter, world);
    }

    private static bool NamesPeople(FilterSet filter, NpcSpidWorld world) =>
        filter.Forms.Clauses.SelectMany(c => c.AllOf).Any(f => world.Resolver.Resolve(f)?.Kind == SpidFormKind.Npc);

    [Fact]
    public void ARaceDescribesPeopleNoFactionOrClassDoes()
    {
        var targets = new List<NpcKey>();
        for (var i = 0; i < 4; i++)
        {
            targets.Add(Npc($"Cat{i}", "KhajiitRace", "Class" + (i % 2), [$"Camp{i}"]));
            Npc($"Nord{i}", "NordRace", "Class" + (i % 2), [$"Camp{i}"]);
            Npc($"Elf{i}", "WoodElfRace", "Class" + (i % 2), [$"Camp{i}"]);
        }
        var (filter, world) = Synthesize(targets);
        Assert.Equal(FilterMethod.Filters, filter.Method);
        Assert.Equal(0, filter.StaleRiskCount);
        Assert.Equal("KhajiitRace", world.Resolver.Resolve(filter.Forms.Positive.Single().AllOf.Single())?.EditorId);
    }

    [Fact]
    public void AKeywordDescribesPeopleWithNothingElseInCommon()
    {
        var targets = new List<NpcKey>();
        string[] races = ["NordRace", "ImperialRace", "BretonRace", "RedguardRace"];
        for (var i = 0; i < 4; i++)
        {
            targets.Add(Npc($"Night{i}", races[i], "Class" + i, [$"Town{i}"], "SSPGVampireKeyword"));
            Npc($"Day{i}a", races[i], "Class" + i, [$"Town{i}"]);
            Npc($"Day{i}b", races[i], "Class" + i, [$"Town{i}"]);
        }
        var (filter, world) = Synthesize(targets);
        Assert.Equal(FilterMethod.Filters, filter.Method);
        Assert.Equal("SSPGVampireKeyword", filter.Strings.Clauses.Single().AllOf.Single().Text);
        Assert.False(NamesPeople(filter, world));
        Assert.StartsWith("Outfit = 0x801~O.esp|SSPGVampireKeyword", SpidWriter.Write(filter.ToEntry(SpidKey.Outfit, SpidFormRef.FormId(0x801, "O.esp"), SpidChance.Always)));
    }

    [Fact]
    public void AFactionAndClassPairDescribesTheirOverlap()
    {
        var targets = new List<NpcKey>();
        for (var i = 0; i < 4; i++) targets.Add(Npc($"BanditArcher{i}", "NordRace", "Archer", ["Bandits"]));
        for (var i = 0; i < 4; i++) Npc($"BanditMelee{i}", "NordRace", "Warrior", ["Bandits"]);
        for (var i = 0; i < 4; i++) Npc($"GuardArcher{i}", "NordRace", "Archer", ["Guards"]);
        var (filter, world) = Synthesize(targets);
        Assert.Equal(FilterMethod.Filters, filter.Method);
        var pair = filter.Forms.Positive.Single();
        Assert.Equal(["Bandits", "Archer"], pair.AllOf.Select(f => world.Resolver.Resolve(f)?.EditorId));
        Assert.Contains("+", SpidWriter.Write(filter.ToEntry(SpidKey.Outfit, SpidFormRef.FormId(0x801, "O.esp"), SpidChance.Always)));
    }

    [Fact]
    public void AKeywordAndAFactionTogetherDescribeTheirOverlap()
    {
        var targets = new List<NpcKey>();
        for (var i = 0; i < 4; i++) targets.Add(Npc($"BlessedBandit{i}", "NordRace", "Fighter", ["Bandits"], "SSPGBlessed"));
        for (var i = 0; i < 4; i++) Npc($"PlainBandit{i}", "NordRace", "Fighter", ["Bandits"]);
        for (var i = 0; i < 4; i++) Npc($"BlessedPriest{i}", "NordRace", "Fighter", ["Temple"], "SSPGBlessed");
        var (filter, world) = Synthesize(targets);
        Assert.Equal(FilterMethod.Filters, filter.Method);
        Assert.Equal("SSPGBlessed", filter.Strings.Clauses.Single().AllOf.Single().Text);
        Assert.Equal("Bandits", world.Resolver.Resolve(filter.Forms.Positive.Single().AllOf.Single())?.EditorId);
    }

    [Fact]
    public void WhenNothingFitsThePeopleAreStillListedByName()
    {
        var targets = new List<NpcKey>();
        for (var i = 0; i < 4; i++) { targets.Add(Npc($"Odd{i}", "NordRace", "Fighter", ["Town"])); Npc($"Even{i}", "NordRace", "Fighter", ["Town"]); }
        var (filter, world) = Synthesize(targets);
        Assert.NotEqual(FilterMethod.Filters, filter.Method);
        Assert.True(NamesPeople(filter, world));
    }

    [Fact]
    public void DemoBanditArchersCompileToAFilterNotAList()
    {
        var build = DemoBuildFixture.NewBuild();
        var compiled = AssignmentCompiler.Compile(build, DemoBuildFixture.Environment).Assignments.Single(a => a.Assignment.Name.StartsWith("Bandit archers", StringComparison.Ordinal));
        var world = DemoBuildFixture.Environment.World;
        Assert.All(compiled.Segments, segment =>
        {
            Assert.True(segment.Filter.Exact);
            Assert.Equal(FilterMethod.Filters, segment.Filter.Method);
            Assert.Equal(0, segment.Filter.StaleRiskCount);
            Assert.DoesNotContain(segment.Filter.Forms.Positive.SelectMany(c => c.AllOf), f => world.Resolver.Resolve(f)?.Kind == SpidFormKind.Npc);
        });
        Assert.DoesNotContain(compiled.Notes, n => n.Contains("listed by name", StringComparison.Ordinal));
    }
}
