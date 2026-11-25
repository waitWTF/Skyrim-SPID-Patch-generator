using System.Text.Json;
using Mutagen.Bethesda;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Skyrim;
using CliProgram = WearableDistributor.Cli.Program;

namespace WearableDistributor.Core.Tests;

public sealed class CliTests
{
    private static (int Code, string Out, string Err) Run(params string[] args)
    {
        var output = new StringWriter(); var error = new StringWriter();
        var code = CliProgram.Run(args, output, error);
        return (code, output.ToString(), error.ToString());
    }

    [Fact]
    public void VersionPrintsTheProductVersion()
    {
        var (code, output, _) = Run("version");
        Assert.Equal(CliProgram.Ok, code);
        Assert.StartsWith("sspg 0.5.0", output);
    }

    [Theory]
    [InlineData("simulate")]
    [InlineData("check")]
    [InlineData("generate")]
    public void PlannedCommandsAreStubs(string command)
    {
        var (code, _, error) = Run(command);
        Assert.Equal(CliProgram.NotImplemented, code);
        Assert.Contains("not yet implemented", error);
    }

    [Fact]
    public void DemoWritesAndClassifiesTheDemoGame()
    {
        var folder = Path.Combine(TestEnvironment.NewFolder(), "demo");
        var (code, output, _) = Run("demo", "--out", folder);
        Assert.Equal(CliProgram.Ok, code);
        Assert.True(File.Exists(Path.Combine(folder, "ModOrganizer.ini")));
        Assert.Contains("Matches demo expectations", output);
        Assert.Equal(CliProgram.Usage, Run("demo").Code);
    }

    [Fact]
    public void ScanRequiresData() => Assert.Equal(CliProgram.Usage, Run("scan").Code);

    [Fact]
    public void ScanCountsAFixtureGameAndWritesJson()
    {
        var game = TestEnvironment.NewFolder();
        var data = Path.Combine(game, "Data"); Directory.CreateDirectory(data);
        new SkyrimMod(ModKey.FromNameAndExtension("Skyrim.esm"), SkyrimRelease.SkyrimSE).WriteToBinary(Path.Combine(data, "Skyrim.esm"));
        var mod = new SkyrimMod(ModKey.FromNameAndExtension("CliRobes.esp"), SkyrimRelease.SkyrimSE);
        var armor = mod.Armors.AddNew("CliRobeBody"); armor.Name = "CLI robe";
        armor.BodyTemplate = new BodyTemplate { FirstPersonFlags = BipedObjectFlag.Body };
        mod.WriteToBinary(Path.Combine(data, mod.ModKey.FileName));
        var plugins = Path.Combine(game, "plugins.txt");
        File.WriteAllText(plugins, "*CliRobes.esp\n");
        var json = Path.Combine(game, "report", "scan.json");

        var (code, output, error) = Run("scan", "--data", data, "--plugins", plugins, "--json", json);

        Assert.True(code == CliProgram.Ok, error);
        Assert.Contains("Plugins in load order: 2", output);
        using var report = JsonDocument.Parse(File.ReadAllText(json));
        Assert.Equal(2, report.RootElement.GetProperty("LoadOrder").GetInt32());
        Assert.True(report.RootElement.GetProperty("HasProfileLoadOrder").GetBoolean());
    }
}
