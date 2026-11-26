using WearableDistributor.Assignments;
using WearableDistributor.Builds;

namespace WearableDistributor.Core.Tests.Assignments;

/// <summary>One synthetic demo game, scanned once and shared by the assignment, build and generation tests.</summary>
internal static class DemoBuildFixture
{
    private static readonly Lazy<(DemoGame Game, BuildEnvironment Environment)> Shared = new(() =>
    {
        var game = DemoGameGenerator.Create(Path.Combine(TestEnvironment.NewFolder("demo-build"), "demo"));
        return (game, BuildEnvironmentLoader.FromDemo(game.Root));
    });

    public static DemoGame Game => Shared.Value.Game;
    public static BuildEnvironment Environment => Shared.Value.Environment;

    /// <summary>A fresh demo build writing into a new empty folder.</summary>
    public static Build NewBuild(string? output = null) =>
        DemoBuildFactory.Create(Environment, output ?? Path.Combine(TestEnvironment.NewFolder("out"), "SPID Outfits - Demo"));
}
