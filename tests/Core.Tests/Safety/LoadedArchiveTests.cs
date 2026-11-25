namespace WearableDistributor.Core.Tests.Safety;

public sealed class LoadedArchiveTests
{
    [Theory]
    [InlineData("RangerGear.bsa", true)]
    [InlineData("rangergear - textures.BSA", true)]
    [InlineData("RangerGear - Meshes.bsa", false)]
    [InlineData("OldUnusedMod.bsa", false)]
    [InlineData("Skyrim - Meshes0.bsa", true)]
    [InlineData("Listed.bsa", true)]
    [InlineData("RangerGear.esp", false)]
    public void SkyrimArchiveRule(string archive, bool loaded) =>
        Assert.Equal(loaded, MeshAssetIndex.IsArchiveLoaded(archive, ["Skyrim.esm", "RangerGear.esp"], ["Listed.bsa"]));

    [Fact]
    public void OnlyLoadedArchivesProvideMeshes()
    {
        var data = TestEnvironment.NewFolder();
        File.WriteAllBytes(Path.Combine(data, "RangerGear.bsa"), [1]);
        File.WriteAllBytes(Path.Combine(data, "Disabled.bsa"), [1]);
        var lister = new FakeArchiveLister(new()
        {
            ["RangerGear.bsa"] = [@"Meshes\Armor\Ranger\Robe.nif"],
            ["Disabled.bsa"] = ["meshes/armor/disabled/robe.nif"]
        });

        var legacy = new MeshAssetIndex(data, true, lister);
        legacy.RefreshArchives(TestContext.Current.CancellationToken);
        Assert.Equal("Archive", legacy.Status("armor/disabled/robe.nif"));

        var index = new MeshAssetIndex(data, true, lister);
        index.UseActivePlugins(["Skyrim.esm", "rangergear.esp"]);
        index.RefreshArchives(TestContext.Current.CancellationToken);
        Assert.Equal("Archive", index.Status("ARMOR/RANGER/robe.NIF"));
        Assert.Equal("Archive", index.Status(@"meshes\armor\ranger\robe.nif"));
        Assert.Equal("RangerGear.bsa", index.ArchiveFor("armor/ranger/robe.nif"));
        Assert.Equal("Missing", index.Status("armor/disabled/robe.nif"));
    }
}
