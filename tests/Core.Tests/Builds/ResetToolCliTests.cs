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
}
