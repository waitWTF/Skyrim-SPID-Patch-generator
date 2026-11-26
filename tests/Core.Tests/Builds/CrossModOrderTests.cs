using System.Text.Json;
using WearableDistributor.Assignments;
using WearableDistributor.Builds;
using WearableDistributor.Core.Tests.Assignments;
using WearableDistributor.Spid;

namespace WearableDistributor.Core.Tests.Builds;

/// <summary>"Win over other mods": file names that sort first (SPID 7.2+) or last (6.x), and renaming through the transaction.</summary>
public sealed class CrossModOrderTests
{
    public CrossModOrderTests() => Loc.Initialize("en");

    private static BuildEnvironment Env => DemoBuildFixture.Environment;

    /// <summary>Names real mods use, including the tricks people use to sort early or late.</summary>
    private static readonly string[] OtherMods =
    [
        "AAA_Outfits_DISTR.ini", "000_Priority_DISTR.ini", "_Early_DISTR.ini", "__First_DISTR.ini", "aaa_lower_DISTR.ini",
        "0_DISTR.ini", "Immersive Armors_DISTR.ini", "SSPG_05_Other_DISTR.ini", "zzz_Last_DISTR.ini", "ZZZ_DISTR.ini", "#Hash_DISTR.ini",
        "$Dollar_DISTR.ini", "-Dash_DISTR.ini", "(Paren)_DISTR.ini", "[Bracket]_DISTR.ini", "yy_DISTR.ini",
    ];

    [Theory]
    [InlineData(SpidPathOrder.Ordinal)]
    [InlineData(SpidPathOrder.OrdinalIgnoreCase)]
    public void OurFileSortsFirstForSpid72AndLater(SpidPathOrder pathOrder)
    {
        var build = new Build { Slug = "MyBuild", Priority = 50 };
        Assert.True(build.WinsOverOtherMods);
        Assert.Equal("!SSPG_50_MyBuild_DISTR.ini", build.Files.Ini);
        var options = SpidOptions.Default with { PathOrder = pathOrder };
        Assert.Equal(build.Files.Ini, SpidSimulator.OrderPaths(OtherMods.Append(build.Files.Ini), options)[0]);

        // Without the option the name stays "SSPG_…" and every name above sorts first.
        build.WinsOverOtherMods = false;
        Assert.Equal("SSPG_50_MyBuild_DISTR.ini", build.Files.Ini);
        var order = SpidSimulator.OrderPaths(OtherMods.Append(build.Files.Ini), options);
        Assert.True(order.ToList().IndexOf(build.Files.Ini) > order.ToList().IndexOf("AAA_Outfits_DISTR.ini"));
    }

    [Fact]
    public void Spid6SortsLastBecauseItChecksFilesZtoA()
    {
        var build = new Build { Slug = "MyBuild", Priority = 10, SpidTarget = new SpidTarget { Version = "6.x" } };
        Assert.Equal(SpidCrossFileOrder.ZtoA, build.SpidTarget.ToOptions().CrossFileOrder);
        Assert.Equal("~SSPG_10_MyBuild_DISTR.ini", build.Files.Ini);
        Assert.Equal(build.Files.Ini, SpidSimulator.OrderPaths(OtherMods.Append(build.Files.Ini), build.SpidTarget.ToOptions())[0]);
        // An explicit A→Z override uses the 7.2+ strategy.
        build.SpidTarget.CrossFileOrder = SpidCrossFileOrder.AtoZ;
        Assert.Equal("!SSPG_10_MyBuild_DISTR.ini", build.Files.Ini);
        Assert.True(BuildFileNames.IsBuildFile("~SSPG_10_MyBuild.esp"));
        Assert.True(BuildFileNames.IsBuildFile("!SSPG_10_MyBuild.manifest.json"));
        Assert.False(BuildFileNames.IsBuildFile("!!SSPG_10_MyBuild.esp"));
    }

    [Fact]
    public void BuildsSavedBeforeTheOptionExistedKeepTheirNames()
    {
        var saved = JsonSerializer.Serialize(new Build { Slug = "Old", LastPatch = new LastPatchInfo { ManifestPath = "/x/SSPG_10_Old.manifest.json" } }, BuildStore.JsonOptions);
        var withoutOption = System.Text.RegularExpressions.Regex.Replace(saved, @",?\s*""WinsOverOtherMods"": true", "");
        Assert.DoesNotContain("WinsOverOtherMods", withoutOption);
        var old = JsonSerializer.Deserialize<Build>(withoutOption, BuildStore.JsonOptions)!;
        Assert.False(old.WinsOverOtherMods);
        Assert.Equal("SSPG_10_Old_DISTR.ini", old.Files.Ini);

        var neverSaved = JsonSerializer.Deserialize<Build>("{\"Slug\": \"New\"}", BuildStore.JsonOptions)!;
        Assert.True(neverSaved.WinsOverOtherMods);
        var explicitOn = JsonSerializer.Deserialize<Build>(saved, BuildStore.JsonOptions)!;
        Assert.True(explicitOn.WinsOverOtherMods);
    }

    [Fact]
    public void ChangingTheOptionAfterASaveRenamesTheFilesThroughTheTransaction()
    {
        var build = DemoBuildFixture.NewBuild();
        build.WinsOverOtherMods = false;
        BuildGenerator.Apply(BuildGenerator.Plan(build, Env));
        var folder = build.OutputFolder;
        Assert.True(File.Exists(Path.Combine(folder, "SSPG_10_DemoBuild_DISTR.ini")));
        // A line the user added above the managed block must survive the rename.
        var oldIni = Path.Combine(folder, "SSPG_10_DemoBuild_DISTR.ini");
        const string mine = "Keyword = MyOwnKeyword|NONE|BanditFaction";
        File.WriteAllText(oldIni, mine + "\r\n\r\n" + File.ReadAllText(oldIni));

        build.WinsOverOtherMods = true;
        var plan = BuildGenerator.Plan(build, Env);
        Assert.Equal("SSPG_10_DemoBuild_DISTR.ini", plan.RenamedFrom!.Ini);
        Assert.Contains(plan.Files, f => f.RelativePath == "SSPG_10_DemoBuild_DISTR.ini" && f.Change == FileChangeKind.Removed && !f.HandEdited);
        Assert.Contains(plan.Files, f => f.RelativePath == "SSPG_10_DemoBuild.manifest.json" && f.Change == FileChangeKind.Removed);
        Assert.Contains(plan.Files, f => f.RelativePath == "!SSPG_10_DemoBuild_DISTR.ini" && f.Change == FileChangeKind.Added);
        Assert.Contains(plan.Notes, n => n.Contains("renamed", StringComparison.Ordinal));

        var result = BuildGenerator.Apply(plan);
        Assert.Contains("SSPG_10_DemoBuild_DISTR.ini", result.Removed);
        Assert.False(File.Exists(oldIni));
        Assert.False(File.Exists(Path.Combine(folder, "SSPG_10_DemoBuild.manifest.json")));
        var newIni = File.ReadAllText(Path.Combine(folder, "!SSPG_10_DemoBuild_DISTR.ini"));
        Assert.True(newIni.IndexOf(mine, StringComparison.Ordinal) is >= 0 and var at && at < newIni.IndexOf(AssignmentCompiler.ManagedMarker, StringComparison.Ordinal));
        Assert.EndsWith("!SSPG_10_DemoBuild.manifest.json", build.LastPatch!.ManifestPath);
        Assert.False(BuildGenerator.Plan(build, Env).HasChanges);

        // Backup first: undo brings the old names back.
        BuildGenerator.RestoreLastBackup(folder);
        Assert.True(File.Exists(oldIni));
        Assert.False(File.Exists(Path.Combine(folder, "!SSPG_10_DemoBuild_DISTR.ini")));
    }

    [Fact]
    public void OurLinesWinAgainstTheDemoModsOnlyWithTheOption()
    {
        double PlateShare(bool wins)
        {
            var build = DemoBuildFixture.NewBuild();
            build.WinsOverOtherMods = wins;
            var ini = AssignmentCompiler.WriteIni(AssignmentCompiler.Compile(build, Env)).Text;
            var archers = TargetResolver.Resolve(AssignmentCompiler.EffectiveTarget(build.Assignments[1]), Env.Npcs).Keys;
            var plate = build.Assignments[1].Sometimes!.Entries[0].Outfit.ToSpid();
            var simulation = new SpidSimulator(build.SpidTarget.ToOptions(), Env.World.Resolver, Env.CanWear())
                .Simulate(Env.OtherDistrFiles.Append(new SpidSourceFile(build.Files.Ini, ini)), Env.World.Actors.Where(a => archers.Contains(a.Record.Key) && a.Outfit is not null));
            return simulation.Actors.Average(a => a.OutfitLines.Where(c => c.Line.SourceFile == build.Files.Ini && c.Line.Target.IdentityKey == plate.IdentityKey).Sum(c => c.WinProbability));
        }
        Assert.InRange(PlateShare(true), 0.3999, 0.4001);
        Assert.True(PlateShare(false) < 0.35);
    }
}
