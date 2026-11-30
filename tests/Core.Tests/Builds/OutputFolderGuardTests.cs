using WearableDistributor.Builds;
using WearableDistributor.Core.Tests.Assignments;
using CliProgram = WearableDistributor.Cli.Program;

namespace WearableDistributor.Core.Tests.Builds;

/// <summary>A build is never saved into the game, another mod or MO2's overwrite folder (AGENTS rule 2, review P1-1).</summary>
public sealed class OutputFolderGuardTests
{
    public OutputFolderGuardTests() => Loc.Initialize("en");

    private static DemoGame Game => DemoBuildFixture.Game;
    private static GameFolders Folders => DemoBuildFixture.Environment.Folders!;

    [Fact]
    public void TheDemoEnvironmentKnowsItsGameAndModFolders()
    {
        Assert.Equal(Path.GetFullPath(Game.DataPath), Path.GetFullPath(Folders.DataPath));
        Assert.Equal(Path.GetFullPath(Game.GameRoot), Path.GetFullPath(Folders.GameRoot));
        Assert.Equal(Path.GetFullPath(Game.ModsPath), Path.GetFullPath(Folders.ModsPath));
        Assert.Equal(Path.GetFullPath(Game.OverwritePath), Path.GetFullPath(Folders.OverwritePath));
    }

    public static TheoryData<string> Refused => new() { "data", "data/SKSE", "game", "mod", "overwrite", "mods", "inside-mod" };

    private static string FolderFor(string kind) => kind switch
    {
        "data" => Game.DataPath,
        "data/SKSE" => Path.Combine(Game.DataPath, "SKSE"),
        "game" => Game.GameRoot,
        "mod" => Path.Combine(Game.ModsPath, DemoGameGenerator.BanditMod),
        "overwrite" => Game.OverwritePath,
        "mods" => Game.ModsPath,
        "inside-mod" => Path.Combine(Game.ModsPath, "SPID Outfits - Demo Build", "sub"),
        _ => throw new ArgumentException(kind),
    };

    [Theory]
    [MemberData(nameof(Refused))]
    public void GameAndModFoldersAreRefusedWithASuggestion(string kind)
    {
        var problem = OutputFolderGuard.Check(FolderFor(kind), Folders, "Demo Build");
        Assert.NotNull(problem);
        Assert.Equal(Path.Combine(Game.ModsPath, "SPID Outfits - Demo Build"), problem.SuggestedFolder);
        Assert.DoesNotContain("_DISTR", problem.Message, StringComparison.Ordinal);
        // The markers on disk find the same folders without the setup.
        Assert.NotNull(OutputFolderGuard.Check(FolderFor(kind), null, "Demo Build"));
    }

    [Fact]
    public void TheMessagesSayWhatTheFolderIs()
    {
        Assert.Contains("game's Data folder", OutputFolderGuard.Check(Game.DataPath, Folders, "B")!.Message);
        Assert.Contains("another mod (Demo Bandit Armors)", OutputFolderGuard.Check(FolderFor("mod"), Folders, "B")!.Message);
        Assert.Contains("overwrite folder", OutputFolderGuard.Check(Game.OverwritePath, null, "B")!.Message);
        Assert.Contains("SPID Outfits - B", OutputFolderGuard.Explain(OutputFolderGuard.Check(Game.DataPath, Folders, "B")!));
    }

    [Fact]
    public void TheBuildsOwnModFolderIsFine()
    {
        Assert.Null(OutputFolderGuard.Check(Path.Combine(Game.ModsPath, "SPID Outfits - Demo Build"), Folders, "Demo Build"));
        Assert.Null(OutputFolderGuard.Check(Path.Combine(Game.ModsPath, "SPID Outfits - Demo Build"), null, "Demo Build"));
        // An MO2 "empty mod" (only meta.ini) or a folder this app already wrote into is fine under any name.
        var empty = Path.Combine(TestEnvironment.NewFolder("guard"), "mods", "My SPID");
        Directory.CreateDirectory(empty);
        File.WriteAllText(Path.Combine(empty, "meta.ini"), "[General]\n");
        Assert.Null(OutputFolderGuard.Check(empty, new GameFolders { ModsPath = Path.GetDirectoryName(empty)! }, "X"));
        File.WriteAllText(Path.Combine(empty, "Other.esp"), "");
        Assert.NotNull(OutputFolderGuard.Check(empty, new GameFolders { ModsPath = Path.GetDirectoryName(empty)! }, "X"));
        File.WriteAllText(Path.Combine(empty, "!SSPG_10_X.manifest.json"), "{}");
        Assert.Null(OutputFolderGuard.Check(empty, new GameFolders { ModsPath = Path.GetDirectoryName(empty)! }, "X"));
        // An ordinary folder elsewhere.
        Assert.Null(OutputFolderGuard.Check(TestEnvironment.NewFolder("plain"), null, "X"));
    }

    [Fact]
    public void ForeignModAndVortexFoldersAreFoundByTheirMarkers()
    {
        var root = TestEnvironment.NewFolder("markers");
        var mod = Path.Combine(root, "custom mods", "Armor Pack");
        Directory.CreateDirectory(mod);
        File.WriteAllText(Path.Combine(mod, "meta.ini"), "[General]\nmodid=1\n");
        File.WriteAllText(Path.Combine(mod, "ArmorPack.esp"), "");
        Assert.Contains("another mod (Armor Pack)", OutputFolderGuard.Check(mod, null, "X")!.Message);

        var staging = Path.Combine(root, "vortex", "skyrimse");
        var vortexMod = Path.Combine(staging, "Cool Armor-123-1-0");
        Directory.CreateDirectory(vortexMod);
        File.WriteAllText(Path.Combine(staging, "__vortex_staging_folder"), "");
        File.WriteAllText(Path.Combine(vortexMod, "Cool.esp"), "");
        Assert.Contains("Vortex installed", OutputFolderGuard.Check(vortexMod, null, "X")!.Message);
        Assert.NotNull(OutputFolderGuard.Check(staging, null, "X"));
        Assert.Null(OutputFolderGuard.Check(Path.Combine(staging, "SPID Outfits - X"), null, "X"));
        Assert.Contains("Vortex installed", OutputFolderGuard.Check(vortexMod, new GameFolders { VortexStagingPath = staging }, "X")!.Message);
    }

    [Fact]
    public void PlanRefusesTheGameDataFolderAndWritesNothing()
    {
        var before = Directory.GetFiles(Game.DataPath).Length;
        var build = DemoBuildFixture.NewBuild(Game.DataPath);
        var error = Assert.Throws<InvalidOperationException>(() => BuildGenerator.Plan(build, DemoBuildFixture.Environment));
        Assert.Contains("game's Data folder", error.Message);
        Assert.Contains("SPID Outfits - ", error.Message);
        Assert.Equal(before, Directory.GetFiles(Game.DataPath).Length);
    }

    [Theory]
    [InlineData("Game/Data")]
    [InlineData("mods/Demo Bandit Armors")]
    [InlineData("overwrite")]
    public void TheCliRefusesGameAndModFolders(string relative)
    {
        var root = TestEnvironment.NewFolder("cli-guard");
        var demo = Path.Combine(root, "demo");
        var buildFile = Path.Combine(root, "b" + BuildStore.ExportExtension);
        var output = new StringWriter(); var error = new StringWriter();
        Assert.Equal(CliProgram.Ok, CliProgram.Run(["demo", "--out", demo, "--classify", "no"], output, error));
        Assert.Equal(CliProgram.Ok, CliProgram.Run(["demo-build", "--demo", demo, "--out", buildFile], output, error));
        var target = Path.Combine(demo, relative);
        Directory.CreateDirectory(target);
        var files = Directory.GetFiles(target).Length;
        error = new StringWriter();
        Assert.Equal(CliProgram.Failure, CliProgram.Run(["generate", "--demo", demo, "--build", buildFile, "--out", target], new StringWriter(), error));
        Assert.Contains("Choose a folder of its own instead", error.ToString());
        Assert.Equal(files, Directory.GetFiles(target).Length);
    }
}

/// <summary>Plans that are never saved leave no temporary folders behind (review P3-5).</summary>
public sealed class TempFolderTests
{
    public TempFolderTests() => Loc.Initialize("en");

    [Fact]
    public void DisposingAPlanDeletesItsStagingFolder()
    {
        var plan = BuildGenerator.Plan(DemoBuildFixture.NewBuild(), DemoBuildFixture.Environment);
        Assert.True(Directory.Exists(plan.StagingFolder));
        plan.Dispose();
        Assert.False(Directory.Exists(plan.StagingFolder));
        plan.Dispose();
    }

    [Fact]
    public void TheStartupSweepRemovesOnlyOldFoldersOfThisApp()
    {
        var root = TestEnvironment.NewFolder("sweep");
        string Make(string name, TimeSpan age)
        {
            var path = Path.Combine(root, name);
            Directory.CreateDirectory(path);
            File.WriteAllText(Path.Combine(path, "x.ini"), "");
            Directory.SetLastWriteTimeUtc(path, DateTime.UtcNow - age);
            return path;
        }
        var oldStage = Make("sspg-stage-old", TimeSpan.FromDays(3));
        var oldEsp = Make("sspg-esp-old", TimeSpan.FromDays(2));
        var fresh = Make("sspg-stage-new", TimeSpan.FromMinutes(5));
        var other = Make("someone-else", TimeSpan.FromDays(9));
        Assert.Equal(2, BuildGenerator.SweepStaleTempFolders(TimeSpan.FromDays(1), root));
        Assert.False(Directory.Exists(oldStage));
        Assert.False(Directory.Exists(oldEsp));
        Assert.True(Directory.Exists(fresh));
        Assert.True(Directory.Exists(other));
    }
}
