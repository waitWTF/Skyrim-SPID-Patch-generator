using Mutagen.Bethesda.Skyrim;
using WearableDistributor.Assignments;
using WearableDistributor.Builds;
using WearableDistributor.Core.Tests.Assignments;
using WearableDistributor.Migration;
using CliProgram = WearableDistributor.Cli.Program;

namespace WearableDistributor.Core.Tests.Migration;

/// <summary>A migrated "My existing patch" build on the demo game can be saved again, or moved into a new build (review P1-2).</summary>
public sealed class LegacyBuildSaveTests
{
    public LegacyBuildSaveTests() => Loc.Initialize("en");

    private static Build Migrated(out string output)
    {
        var folder = TestEnvironment.NewFolder("legacy");
        output = Path.Combine(folder, "WD Output");
        var corset = DemoBuildFixture.Environment.LoadOrder.SelectMany(m => m.Armors).First(a => a.EditorID == "DemoRangerHuntressCorset").FormKey;
        var excluded = $"\"ExcludedPieceFormIds\":[\"0x{corset.ID:X6}~{corset.ModKey.FileName}\"],";
        var rule = "{\"Collection\":\"Skyrim + official DLC\",\"Group\":\"Farmers\",\"Filters\":[]}";
        var json = "{\"SchemaVersion\":7,\"OutputPath\":\"" + output.Replace("\\", "\\\\") + "\",\"DistributionSettings\":{\"" + DemoGameGenerator.RangerPlugin +
                   "\":{" + excluded + "\"Chance\":\"100\",\"Gender\":\"Female\",\"TargetRules\":[" + rule + "]}}}";
        var path = Path.Combine(folder, "settings.json");
        File.WriteAllText(path, json);
        var build = SettingsMigration.LoadAndMigrate(path).Preferences.Builds.Single();
        Assert.True(build.IsLegacy);
        return build;
    }

    [Fact]
    public void AMigratedBuildIsSavedWithItsEarlierFileNames()
    {
        var build = Migrated(out var output);
        var view = BuildEnvironmentLoader.DemoView(DemoBuildFixture.Game.Root);
        var scan = BuildEnvironmentLoader.LegacyScan(view, cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotEmpty(LegacyBuildGenerator.Configurations(build, scan, out _));
        LegacyBuildGenerator.Generate(build, scan, folders: GameFolders.From(view));
        Assert.True(File.Exists(Path.Combine(output, PatchGenerator.OutputIniName)));
        Assert.True(File.Exists(Path.Combine(output, PatchGenerator.ManifestName)));

        // The guard applies to the earlier writer too.
        build.OutputFolder = DemoBuildFixture.Game.DataPath;
        Assert.Throws<InvalidOperationException>(() => LegacyBuildGenerator.Generate(build, scan, folders: GameFolders.From(view)));
    }

    [Fact]
    public void TheCliSavesAMigratedBuild()
    {
        var build = Migrated(out _);
        var root = TestEnvironment.NewFolder("legacy-cli");
        var file = Path.Combine(root, "legacy" + BuildStore.ExportExtension);
        BuildStore.WriteExport(build, file);
        var output = Path.Combine(root, "out");
        var (stdout, stderr) = (new StringWriter(), new StringWriter());
        Assert.Equal(CliProgram.Ok, CliProgram.Run(["generate", "--demo", DemoBuildFixture.Game.Root, "--build", file, "--out", output], stdout, stderr));
        Assert.Contains("keeps its file names", stdout.ToString());
        Assert.True(File.Exists(Path.Combine(output, PatchGenerator.OutputIniName)));
    }

    [Fact]
    public void MovingTheRulesMakesANormalBuildAndLeavesTheEarlierFilesAlone()
    {
        var build = Migrated(out var earlier);
        var newFolder = Path.Combine(TestEnvironment.NewFolder("moved"), "SPID Outfits - My existing patch");
        var ranger = DemoBuildFixture.Environment.LoadOrder.SelectMany(m => m.Outfits).First(o => o.EditorID == "DemoRangerOutfit");
        var notes = LegacyBuildGenerator.MoveToNewBuild(build, newFolder, member =>
            member.SourcePlugin == DemoGameGenerator.RangerPlugin ? new FormRefData(ranger.FormKey.ModKey.FileName, ranger.FormKey.ID, ranger.EditorID!, "Ranger Outfit") : null);
        Assert.False(build.IsLegacy);
        Assert.All(build.Assignments, a => Assert.Null(a.Legacy));
        Assert.Equal(newFolder, build.OutputFolder);
        Assert.Contains(earlier, notes[0]);
        Assert.Contains("turn the earlier patch off", notes[0]);
        Assert.Equal(DemoGameGenerator.RangerPlugin, build.Assignments.Single().Always!.Plugin);

        var plan = BuildGenerator.Plan(build, DemoBuildFixture.Environment);
        Assert.StartsWith("!SSPG_10_", plan.Files.Single(f => f.IsIni).RelativePath);
        BuildGenerator.Apply(plan);
        Assert.False(Directory.Exists(earlier));
    }
}
