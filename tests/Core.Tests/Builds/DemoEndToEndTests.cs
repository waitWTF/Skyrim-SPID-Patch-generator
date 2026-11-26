using WearableDistributor.Assignments;
using WearableDistributor.Builds;
using WearableDistributor.Spid;
using CliProgram = WearableDistributor.Cli.Program;

namespace WearableDistributor.Core.Tests.Builds;

/// <summary>demo → scan → NPC database → demo build → generate → check → simulate, through the CLI.</summary>
public sealed class DemoEndToEndTests
{
    public DemoEndToEndTests() => Loc.Initialize("en");

    private static (int Code, string Out, string Err) Run(params string[] args)
    {
        var output = new StringWriter(); var error = new StringWriter();
        var code = CliProgram.Run(args, output, error);
        return (code, output.ToString(), error.ToString());
    }

    [Fact]
    public void TheWholePipelineRunsOnTheDemoGame()
    {
        var root = TestEnvironment.NewFolder("e2e");
        var demo = Path.Combine(root, "demo");
        var buildFile = Path.Combine(root, "demo" + BuildStore.ExportExtension);
        var output = Path.Combine(root, "SPID Outfits - Demo");
        Assert.Equal(CliProgram.Ok, Run("demo", "--out", demo, "--classify", "no").Code);

        var made = Run("demo-build", "--demo", demo, "--out", buildFile);
        Assert.Equal(CliProgram.Ok, made.Code);
        Assert.Contains("always wear Ranger Outfit", made.Out);

        var dry = Run("generate", "--demo", demo, "--build", buildFile, "--out", output, "--dry-run");
        Assert.Equal(CliProgram.Ok, dry.Code);
        Assert.Contains("Dry run: nothing was written.", dry.Out);
        Assert.Contains("people get new clothes", dry.Out);
        Assert.Contains("+Outfit = ", dry.Out);
        Assert.False(Directory.Exists(output) && Directory.EnumerateFiles(output).Any());

        var generated = Run("generate", "--demo", demo, "--build", buildFile, "--out", output);
        Assert.Equal(CliProgram.Ok, generated.Code);
        Assert.Contains("Safety check:", generated.Out);
        Assert.Contains("40 of 100 wear Scrap Plate", generated.Out);
        Assert.True(File.Exists(Path.Combine(output, "!SSPG_10_DemoBuild_DISTR.ini")));
        Assert.True(File.Exists(Path.Combine(output, "!SSPG_10_DemoBuild.manifest.json")));

        var check = Run("check", "--distr", output);
        Assert.Equal(CliProgram.Ok, check.Code);
        Assert.Contains("0 error(s)", check.Out);

        var again = Run("generate", "--demo", demo, "--build", buildFile, "--out", output);
        Assert.Contains("already up to date", again.Out);

        // Simulate our file together with the demo's other mods' DISTR files (Demo Bandit Armors sorts before "SSPG_",
        // but after "!SSPG_"): our lines are checked first, so bandit archers get Scrap Plate 40 %, Patched Leathers 35 %,
        // and the remaining 25 % fall through to the other mods' lines.
        var environment = BuildEnvironmentLoader.FromDemo(demo, output);
        var build = BuildStore.ReadExport(buildFile);
        Assert.True(build.WinsOverOtherMods);
        Assert.NotEmpty(environment.OtherDistrFiles);
        var archers = TargetResolver.Resolve(AssignmentCompiler.EffectiveTarget(build.Assignments[1]), environment.Npcs).Keys;
        var ours = SpidFiles.Read(output).Single();
        Assert.Equal(Path.GetFileName(ours.Path), SpidSimulator.OrderPaths(environment.OtherDistrFiles.Select(f => f.Path).Append(Path.GetFileName(ours.Path)), SpidOptions.Default)[0]);
        var simulation = new SpidSimulator(SpidOptions.Default, environment.World.Resolver, environment.CanWear())
            .Simulate(environment.OtherDistrFiles.Append(new SpidSourceFile(Path.GetFileName(ours.Path), ours.Content)),
                environment.World.Actors.Where(a => archers.Contains(a.Record.Key) && a.Outfit is not null));
        Assert.NotEmpty(simulation.Actors);
        var plate = build.Assignments[1].Sometimes!.Entries[0].Outfit.ToSpid();
        var leather = build.Assignments[1].Sometimes!.Entries[1].Outfit.ToSpid();
        double OursFor(SpidActorResult a, SpidFormRef outfit) => a.OutfitLines
            .Where(c => Path.GetFileName(c.Line.SourceFile) == build.Files.Ini && c.Line.Target.IdentityKey == outfit.IdentityKey).Sum(c => c.WinProbability);
        Assert.InRange(simulation.Actors.Average(a => OursFor(a, plate)), 0.3999, 0.4001);
        Assert.InRange(simulation.Actors.Average(a => OursFor(a, leather)), 0.3499, 0.3501);
        var fallThrough = simulation.Actors.Average(a => 1 - a.OutfitLines.Where(c => Path.GetFileName(c.Line.SourceFile) == build.Files.Ini).Sum(c => c.WinProbability));
        Assert.InRange(fallThrough, 0.2499, 0.2501);
        // The other mod's 25 % Patched Leathers line for BanditFaction only sees the people our rule leaves alone.
        Assert.InRange(simulation.Actors.Average(a => a.ProbabilityOf(plate)), 0.3999, 0.4001);
        Assert.InRange(simulation.Actors.Average(a => a.KeepOriginalProbability), 0.18, 0.2501);
    }
}
