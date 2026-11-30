using WearableDistributor.Builds;
using WearableDistributor.Core.Tests.Assignments;
using CliProgram = WearableDistributor.Cli.Program;

namespace WearableDistributor.Core.Tests.Builds;

/// <summary><c>sspg generate --reset-tool</c> turns on the "refresh outfits" tool for that run (review P1-3).</summary>
public sealed class ResetToolCliTests
{
    public ResetToolCliTests() => Loc.Initialize("en");

    [Fact]
    public void TheResetToolFlagAddsThePluginAndTheWindowsNote()
    {
        var root = TestEnvironment.NewFolder("reset-cli");
        var file = Path.Combine(root, "b" + BuildStore.ExportExtension);
        BuildStore.WriteExport(DemoBuildFixture.NewBuild(), file);
        var output = Path.Combine(root, "SPID Outfits - Demo");
        var (stdout, stderr) = (new StringWriter(), new StringWriter());
        Assert.Equal(CliProgram.Ok, CliProgram.Run(["generate", "--demo", DemoBuildFixture.Game.Root, "--build", file, "--out", output, "--reset-tool", "--dry-run"], stdout, stderr));
        Assert.Contains("compiled on Windows", stdout.ToString());
        Assert.Contains(".esp", stdout.ToString());

        stdout = new StringWriter();
        Assert.Equal(CliProgram.Ok, CliProgram.Run(["generate", "--demo", DemoBuildFixture.Game.Root, "--build", file, "--out", output, "--dry-run"], stdout, stderr));
        Assert.DoesNotContain("compiled on Windows", stdout.ToString());
    }

    [Fact]
    public void GenerateOutputHasNoDoubleFullStopsOrRepeatedFindings()
    {
        var root = TestEnvironment.NewFolder("cli-text");
        var file = Path.Combine(root, "b" + BuildStore.ExportExtension);
        BuildStore.WriteExport(DemoBuildFixture.NewBuild(), file);
        var stdout = new StringWriter();
        Assert.Equal(CliProgram.Ok, CliProgram.Run(["generate", "--demo", DemoBuildFixture.Game.Root, "--build", file, "--out", Path.Combine(root, "out"), "--dry-run"], stdout, new StringWriter()));
        var lines = stdout.ToString().Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        Assert.DoesNotContain(lines, l => l.StartsWith("Changes:", StringComparison.Ordinal) && l.EndsWith("..", StringComparison.Ordinal));
        var findings = lines.Where(l => l.StartsWith("    - ", StringComparison.Ordinal)).ToList();
        Assert.Equal(findings.Count, findings.Distinct().Count());
    }

    [Fact]
    public void SimulateReadsThePeopleFromTheDemoAndMergesTheSameOutfit()
    {
        var root = TestEnvironment.NewFolder("cli-sim");
        var file = Path.Combine(root, "b" + BuildStore.ExportExtension);
        BuildStore.WriteExport(DemoBuildFixture.NewBuild(), file);
        var output = Path.Combine(root, "out");
        Assert.Equal(CliProgram.Ok, CliProgram.Run(["generate", "--demo", DemoBuildFixture.Game.Root, "--build", file, "--out", output], new StringWriter(), new StringWriter()));
        var stdout = new StringWriter();
        Assert.Equal(CliProgram.Ok, CliProgram.Run(["simulate", "--demo", DemoBuildFixture.Game.Root, "--distr", output, "--who", "archer"], stdout, new StringWriter()));
        var first = stdout.ToString().Split('\n').Select(l => l.Trim()).SkipWhile(l => !l.EndsWith(':')).Skip(1).TakeWhile(l => l.Contains(" %  ")).ToList();
        // 35 % from our rule + 6.25 % from the other mod's line for the same outfit: one outcome, not two.
        Assert.Contains(first, l => l.StartsWith("41.25 %", StringComparison.Ordinal));
        Assert.Contains(first, l => l.StartsWith("40 %", StringComparison.Ordinal));
        Assert.Equal(3, first.Count);
    }
}
