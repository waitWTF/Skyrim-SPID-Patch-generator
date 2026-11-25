namespace WearableDistributor.Core.Tests.Discovery;

public sealed class DiscoveryTests
{
    private static readonly IFileSystem Disk = new PhysicalFileSystem();

    /// <summary>
    /// A CrossOver bottle "Steam" with the game in the bottle's Steam (C:\ path) and a global MO2 instance whose mods
    /// live outside the bottle (Z:\ path). user.reg names it as the current instance.
    /// </summary>
    private static (string Home, string Bottle, string External) CrossOverBottle(bool withDosDevices)
    {
        var home = TestEnvironment.NewFolder();
        var bottle = Path.Combine(home, "Library", "Application Support", "CrossOver", "Bottles", "Steam");
        var game = Path.Combine(bottle, "drive_c", "Program Files (x86)", "Steam", "steamapps", "common", "Skyrim Special Edition");
        Fx.Game(game);
        Fx.Write(game, "steam_api64.dll");
        Fx.Write(game, "Data/SKSE/Plugins/po3_SpellPerkItemDistributor.dll");
        if (withDosDevices)
        {
            Directory.CreateDirectory(Path.Combine(bottle, "dosdevices"));
            Directory.CreateSymbolicLink(Path.Combine(bottle, "dosdevices", "c:"), "../drive_c");
            Directory.CreateSymbolicLink(Path.Combine(bottle, "dosdevices", "z:"), "/");
        }
        Fx.Write(bottle, "user.reg", "WINE REGISTRY Version 2\n\n[Software\\\\Mod Organizer Team\\\\Mod Organizer] 1700000000\n\"CurrentInstance\"=\"Skyrim SE\"\n");
        var external = Path.Combine(home, "Modding");
        Fx.Write(external, "mods/Robes/Robes_DISTR.ini");
        Fx.Write(external, "profiles/Default/modlist.txt", "+Robes\n");
        Fx.Write(external, "profiles/Default/plugins.txt", "");
        var appData = Path.Combine(bottle, "drive_c", "users", "crossover", "AppData", "Local");
        foreach (var name in new[] { "Skyrim SE", "Old" })
            Fx.Write(appData, $"ModOrganizer/{name}/ModOrganizer.ini", $"""
                [General]
                gameName=Skyrim Special Edition
                gamePath=@ByteArray(C:\\Program Files (x86)\\Steam\\steamapps\\common\\Skyrim Special Edition)
                selected_profile=@ByteArray(Default)
                [Settings]
                base_directory={Fx.ZPath(external).Replace('\\', '/')}
                mod_directory=%BASE_DIR%/mods
                """);
        Directory.CreateDirectory(Path.Combine(bottle, "drive_c", "users", "Public"));
        return (home, bottle, external);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CrossOverBottleTranslatesCAndZPaths(bool withDosDevices)
    {
        var (home, bottle, external) = CrossOverBottle(withDosDevices);
        var probe = new FakeProbe(home);

        var candidates = GameSetupDiscovery.Discover(probe, Disk);

        var best = candidates[0];
        Assert.Equal(GameSetupKind.MO2Instance, best.Kind);
        Assert.True(best.IsCurrentMo2Instance);
        Assert.Equal("Mod Organizer 2 (Skyrim SE) · profile Default · 1 mod", best.Label);
        Assert.Equal("CrossOver bottle \"Steam\"", best.Location);
        Assert.Equal(GameStore.Steam, best.Store);
        Assert.Equal(Path.GetFullPath(Path.Combine(bottle, "drive_c", "Program Files (x86)", "Steam", "steamapps", "common", "Skyrim Special Edition", "Data")), Path.GetFullPath(best.DataPath));
        Assert.Equal(Path.GetFullPath(Path.Combine(external, "mods")), Path.GetFullPath(best.Mo2ModsPath));
        Assert.Equal(Path.GetFullPath(Path.Combine(external, "profiles", "Default", "plugins.txt")), Path.GetFullPath(best.PluginsTxt));
        Assert.True(best.Score > candidates[1].Score);
        // The plain Steam candidate for the same game folder is absorbed by the MO2 setups.
        Assert.DoesNotContain(candidates, c => c.Kind == GameSetupKind.PlainData);
        Assert.Equal(2, candidates.Count);

        var view = VirtualDataBuilder.Build(best, Disk);
        Assert.Equal("Robes", DistrIndex.Build(view).Single().Provider);
    }

    [Fact]
    public void DosDevicesLinksMapOtherDrives()
    {
        var root = TestEnvironment.NewFolder();
        var prefix = Path.Combine(root, "pfx");
        Directory.CreateDirectory(Path.Combine(prefix, "drive_c"));
        Directory.CreateDirectory(Path.Combine(prefix, "dosdevices"));
        var volume = Path.Combine(root, "Volume");
        Fx.Write(volume, "Games/MO2/ModOrganizer.ini");
        Directory.CreateSymbolicLink(Path.Combine(prefix, "dosdevices", "d:"), volume);
        var wine = new WinePrefix(prefix, WineRunner.Wine, "pfx");
        var disk = new CachedFileSystem(); // returns the on-disk spelling
        Assert.Equal(Path.Combine(volume, "Games", "MO2"), WindowsPathTranslator.ToHost(@"D:\games\mo2", wine, disk, PlatformKind.Linux));
        Assert.Null(WindowsPathTranslator.ToHost(@"E:\nothing", wine, disk, PlatformKind.Linux));
        Assert.Null(WindowsPathTranslator.ToHost(@"\\server\share", wine, disk, PlatformKind.Linux));
        Assert.Equal(Path.Combine(prefix, "drive_c"), WindowsPathTranslator.ToHost(@"C:\", wine, disk, PlatformKind.Linux));
    }

    [Fact]
    public void CopiedInstanceIsReRootedAtTheIniFolder()
    {
        var root = TestEnvironment.NewFolder();
        var instance = Path.Combine(root, "Copied MO2");
        Fx.Game(Path.Combine(instance, "Stock Game"));
        Fx.Write(instance, "ModOrganizer.exe");
        Fx.Write(instance, "ModOrganizer.ini", """
            [General]
            gamePath=@ByteArray(D:\\Modding\\SSE\\Stock Game)
            selected_profile=@ByteArray(Gone)
            [Settings]
            base_directory=D:/Modding/SSE
            mod_directory=D:/Modding/SSE/mods
            """);
        Fx.Write(instance, "mods/A/A_DISTR.ini");
        Fx.Write(instance, "profiles/Default/modlist.txt", "+A\n");

        var setup = GameSetupDiscovery.Validate(Path.Combine(instance, "ModOrganizer.ini"), new FakeProbe(root), Disk)!;

        Assert.True(setup.IsUsable);
        Assert.Equal("Default", setup.Mo2ProfileName);
        Assert.Equal(Path.Combine(instance, "mods"), setup.Mo2ModsPath);
        Assert.True(setup.Mo2!.ReRooted);
        Assert.Contains(setup.Warnings, w => w.Contains("Stock Game"));
        Assert.Contains(setup.Warnings, w => w.Contains("\"Gone\""));
        Assert.Equal("A", DistrIndex.Build(VirtualDataBuilder.Build(setup, Disk)).Single().Provider);
    }

    [Fact]
    public void LinuxProtonSteamAndVortexAreFoundAndScored()
    {
        var home = TestEnvironment.NewFolder();
        var steam = Path.Combine(home, ".local", "share", "Steam");
        var library = Path.Combine(home, "Library2");
        Fx.Write(steam, "steamapps/libraryfolders.vdf", $$"""
            "libraryfolders" { "0" { "path" "{{steam}}" "apps" { } } "1" { "path" "{{library}}" "apps" { "489830" "1" } } }
            """);
        var game = Path.Combine(library, "steamapps", "common", "Skyrim Special Edition");
        var data = Fx.Game(game);
        Fx.Write(data, "vortex.deployment.json", """{ "gameId": "skyrimse", "files": [ { "relPath": "A.esp", "source": "A-1-1-0-1700000000", "time": 0 } ] }""");
        Fx.Write(data, "A.esp");
        var pfx = Path.Combine(library, "steamapps", "compatdata", "489830", "pfx");
        Fx.Write(pfx, "drive_c/users/steamuser/AppData/Local/Skyrim Special Edition/plugins.txt", "*A.esp\n");
        // A second, older plain install (no SKSE) in a Bottles bottle.
        var bottle = Path.Combine(home, ".local", "share", "bottles", "bottles", "Gaming");
        Fx.Game(Path.Combine(bottle, "drive_c", "Program Files (x86)", "Steam", "steamapps", "common", "Skyrim Special Edition"), skse: false);
        // And a Microsoft Store copy, which must rank lowest.
        Fx.Game(Path.Combine(bottle, "drive_c", "Program Files", "Epic Games", "SkyrimMS"), true, "appxmanifest.xml");

        var candidates = GameSetupDiscovery.Discover(new FakeProbe(home, PlatformKind.Linux), Disk);

        Assert.Equal(3, candidates.Count);
        Assert.Equal(GameSetupKind.Vortex, candidates[0].Kind);
        Assert.Equal("Vortex · 1 deployed mod · Steam", candidates[0].Label);
        Assert.Equal("Proton prefix 489830 (Skyrim SE)", candidates[0].Location);
        Assert.EndsWith(Path.Combine("Skyrim Special Edition", "plugins.txt"), candidates[0].PluginsTxt);
        Assert.Equal(GameSetupKind.PlainData, candidates[1].Kind);
        Assert.Contains(candidates[1].Warnings, w => w.Contains("SKSE"));
        Assert.Equal(GameStore.MicrosoftStore, candidates[2].Store);
        Assert.Contains(candidates[2].Warnings, w => w.Contains("Microsoft Store"));
        Assert.True(candidates[0].Score > candidates[1].Score && candidates[1].Score > candidates[2].Score);
    }

    [Fact]
    public void CloseScoresAskTheUserAndRecencyBreaksTies()
    {
        var root = TestEnvironment.NewFolder();
        var now = DateTime.UtcNow;
        var (a, _) = VirtualDataTests.PortableMo2(Path.Combine(root, "A"));
        var (b, _) = VirtualDataTests.PortableMo2(Path.Combine(root, "B"));
        File.SetLastWriteTimeUtc(Path.Combine(a, "profiles", "Main", "modlist.txt"), now.AddDays(-200));
        File.SetLastWriteTimeUtc(Path.Combine(a, "profiles", "Main", "plugins.txt"), now.AddDays(-200));
        var probe = new FakeProbe(root) { Now = now };
        probe.Context.AddRange([a, b]);

        var candidates = GameSetupDiscovery.Discover(probe, Disk).Where(c => c.IsMo2).ToList();

        Assert.Equal(2, candidates.Count);
        Assert.Equal(Path.Combine(b, "ModOrganizer.ini"), candidates[0].Mo2IniPath); // recently changed wins
        Assert.Equal(10, candidates[0].Score - candidates[1].Score);
        Assert.True(GameSetupDiscovery.NeedsUserChoice(candidates));
    }

    [Fact]
    public void OtherGamesAndEnderalAreNotOfferedAsSkyrim()
    {
        var root = TestEnvironment.NewFolder();
        Fx.Game(Path.Combine(root, "Enderal"), true, "Enderal Launcher.exe");
        var enderal = GameSetupDiscovery.Validate(Path.Combine(root, "Enderal"), new FakeProbe(root), Disk)!;
        Assert.False(enderal.IsUsable);
        Assert.True(enderal.Score < 0);
        Fx.Write(root, "FO4/ModOrganizer.ini", "[General]\ngameName=Fallout 4\n");
        Fx.Write(root, "FO4/ModOrganizer.exe");
        var probe = new FakeProbe(root); probe.Context.Add(Path.Combine(root, "FO4"));
        Assert.DoesNotContain(GameSetupDiscovery.Discover(probe, Disk), c => c.IsMo2);
    }
}
