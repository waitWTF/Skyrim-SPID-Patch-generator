using System.Text.Json;
using Mutagen.Bethesda;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Skyrim;
using CliProgram = WearableDistributor.Cli.Program;

namespace WearableDistributor.Core.Tests.Discovery;

public sealed class CacheAndScanTests
{
    private static readonly IFileSystem Disk = new PhysicalFileSystem();

    [Fact]
    public void CachedResolverMatchesAnyCaseAndListsEachFolderOnce()
    {
        var root = TestEnvironment.NewFolder();
        Fx.Write(root, "Meshes/Armor/Body_0.NIF");
        Fx.Write(root, "Meshes/Armor/Boots.nif");
        var cached = new CachedFileSystem();

        var body = cached.ResolveCaseInsensitive(root, @"meshes\ARMOR\body_0.nif");
        var boots = cached.ResolveCaseInsensitive(root, "MESHES/armor/BOOTS.NIF");

        Assert.Equal(Path.Combine(Path.GetFullPath(root), "Meshes", "Armor", "Body_0.NIF"), body);
        Assert.Equal(Path.Combine(Path.GetFullPath(root), "Meshes", "Armor", "Boots.nif"), boots);
        Assert.Equal(3, cached.CachedDirectoryCount); // root, Meshes, Armor
        Assert.Null(cached.ResolveCaseInsensitive(root, "meshes/missing.nif"));
        Assert.Null(cached.ResolveCaseInsensitive(root, "../x"));
        Assert.True(cached.FileExists(boots!));
        Fx.Write(root, "Meshes/Armor/New.nif");
        Assert.Null(cached.ResolveCaseInsensitive(root, "meshes/armor/new.nif")); // cached listing
        cached.Invalidate(Path.Combine(root, "Meshes", "Armor"));
        Assert.NotNull(cached.ResolveCaseInsensitive(root, "meshes/armor/new.nif"));
    }

    [Fact]
    public void FingerprintChangesWhenAWinningPluginIsTouched()
    {
        var root = TestEnvironment.NewFolder();
        var (instance, _) = VirtualDataTests.PortableMo2(root);
        var setup = GameSetupDiscovery.Validate(instance, new FakeProbe(root), Disk)!;
        var view = VirtualDataBuilder.Build(setup, Disk);
        var cache = new ScanCache(Path.Combine(root, "cache"));

        var first = LoadOrderFingerprint.Compute(view, Disk);
        Assert.Equal(first, LoadOrderFingerprint.Compute(view, Disk));
        Assert.False(cache.HasChanged(first, view, Disk));

        File.SetLastWriteTimeUtc(Path.Combine(instance, "mods", "High", "High.esp"), DateTime.UtcNow.AddMinutes(-3));
        var touched = LoadOrderFingerprint.Compute(view, Disk);
        Assert.NotEqual(first, touched);
        Assert.True(cache.HasChanged(first, view, Disk));

        // Changing a mesh does not matter; enabling a mod does.
        File.SetLastWriteTimeUtc(Path.Combine(instance, "mods", "Low", "Meshes", "Armor", "Robe.nif"), DateTime.UtcNow.AddDays(-1));
        Assert.Equal(touched, LoadOrderFingerprint.Compute(view, Disk));
        File.WriteAllText(Path.Combine(instance, "profiles", "Main", "modlist.txt"), "+High\n+Disabled\n+Low\n");
        Assert.NotEqual(touched, LoadOrderFingerprint.Compute(view, Disk));
    }

    private sealed record Summary(int Plugins, List<string> Distr);

    [Fact]
    public void ScanCacheStoresResultsPerFingerprintInTheAppDataFolder()
    {
        var cache = new ScanCache();
        Assert.StartsWith(TestEnvironment.Root, cache.Directory);
        var fingerprint = new string('a', 64);
        Assert.False(cache.TryLoad<Summary>(fingerprint, out _));

        cache.Save(fingerprint, new Summary(3, ["A_DISTR.ini"]), "mo2:test");

        Assert.True(cache.TryLoad<Summary>(fingerprint, out var loaded));
        Assert.Equal(3, loaded!.Plugins);
        Assert.Equal(["A_DISTR.ini"], loaded.Distr);
        Assert.Equal(fingerprint, cache.LastFingerprint("mo2:test"));
        Assert.Null(cache.LastFingerprint("other"));
        File.WriteAllText(Path.Combine(cache.Directory, fingerprint + ".json"), "{ broken");
        Assert.False(cache.TryLoad<Summary>(fingerprint, out _));
    }

    private static void Plugin(string folder, string name, params string[] masters)
    {
        Directory.CreateDirectory(folder);
        var mod = new SkyrimMod(ModKey.FromNameAndExtension(name), SkyrimRelease.SkyrimSE);
        if (name != "Skyrim.esm")
        {
            var armor = mod.Armors.AddNew(Path.GetFileNameWithoutExtension(name) + "Robe");
            armor.Name = "Robe"; armor.BodyTemplate = new BodyTemplate { FirstPersonFlags = BipedObjectFlag.Body };
        }
        mod.WriteToBinary(Path.Combine(folder, name));
    }

    [Fact]
    public void ScannerReadsMo2ModsThroughTheVirtualDataWithoutUsvfs()
    {
        var root = TestEnvironment.NewFolder();
        var game = Path.Combine(root, "Game");
        Fx.Write(game, "SkyrimSE.exe");
        Plugin(Path.Combine(game, "Data"), "Skyrim.esm");
        var instance = Path.Combine(root, "MO2");
        Fx.Write(instance, "ModOrganizer.exe");
        Fx.Write(instance, "ModOrganizer.ini", $"[General]\ngameName=Skyrim Special Edition\ngamePath=@ByteArray({Fx.QtEscape(game)})\nselected_profile=@ByteArray(Main)\n");
        Fx.Write(instance, "profiles/Main/modlist.txt", "+Robes\n-Unused\n");
        Fx.Write(instance, "profiles/Main/plugins.txt", "*VirtualRobes.esp\n");
        Plugin(Path.Combine(instance, "mods", "Robes"), "VirtualRobes.esp");
        Plugin(Path.Combine(instance, "mods", "Unused"), "UnusedRobes.esp");
        Fx.Write(instance, "mods/Robes/VirtualRobes_DISTR.ini", "Outfit = 0x800~VirtualRobes.esp|NONE\n");

        var setup = GameSetupDiscovery.Validate(instance, new FakeProbe(root), Disk)!;
        var view = VirtualDataBuilder.Build(setup, Disk);
        var result = new WearableScanService().Scan(view, new AppPreferences(), null, TestContext.Current.CancellationToken);

        Assert.True(result.HasProfileLoadOrder);
        Assert.Equal(["Skyrim.esm", "VirtualRobes.esp"], result.LoadOrder);
        Assert.Contains(result.Plugins, p => p.Plugin == "VirtualRobes.esp" && p.SourcePath.StartsWith(Path.Combine(instance, "mods", "Robes"), StringComparison.Ordinal));
        Assert.Contains(result.DistributionRules, rule => rule.Path.EndsWith("VirtualRobes_DISTR.ini", StringComparison.Ordinal));
        Assert.Contains(result.Diagnostics, line => line.StartsWith("Virtual Data (MO2Portable)", StringComparison.Ordinal));
    }

    [Fact]
    public void CliDiscoverPrintsTextAndJson()
    {
        var root = TestEnvironment.NewFolder();
        var (instance, _) = VirtualDataTests.PortableMo2(root);

        var output = new StringWriter(); var error = new StringWriter();
        Assert.Equal(CliProgram.Ok, CliProgram.Run(["discover", "--path", instance], output, error));
        Assert.Contains("1. Mod Organizer 2 · profile Main · 2 mods", output.ToString());

        output = new StringWriter();
        Assert.Equal(CliProgram.Ok, CliProgram.Run(["discover", "--path", instance, "--json"], output, error));
        using var json = JsonDocument.Parse(output.ToString());
        var first = json.RootElement.GetProperty("candidates")[0];
        Assert.Equal("MO2Portable", first.GetProperty("Kind").GetString());
        Assert.Equal("Main", first.GetProperty("Mo2ProfileName").GetString());

        Assert.Equal(CliProgram.Failure, CliProgram.Run(["discover", "--path", TestEnvironment.NewFolder()], output, error));
    }
}
