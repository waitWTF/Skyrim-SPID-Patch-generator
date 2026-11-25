namespace WearableDistributor.Core.Tests;

public sealed class PlatformPathsTests
{
    private static Func<string, string?> Env(params (string Name, string Value)[] values)
        => name => values.FirstOrDefault(v => v.Name == name).Value;

    private const string WinLocal = @"C:\Users\Test\AppData\Local";

    [Fact]
    public void WindowsKeepsLocalAppDataLayout()
    {
        Assert.Equal(Path.Combine(WinLocal, "WearableDistributor"), PlatformPaths.ResolveSettingsRoot(PlatformKind.Windows, Env(), "/home/x", WinLocal));
        Assert.Equal(Path.Combine(WinLocal, "WearableDistributor", "Backups"), PlatformPaths.ResolveBackupsRoot(PlatformKind.Windows, Env(), "/home/x", WinLocal));
    }

    [Fact]
    public void MacOSUsesApplicationSupport()
    {
        Assert.Equal(Path.Combine("/Users/t", "Library", "Application Support", "WearableDistributor"), PlatformPaths.ResolveSettingsRoot(PlatformKind.MacOS, Env(), "/Users/t", ""));
        Assert.Equal(Path.Combine("/Users/t", "Library", "Application Support", "WearableDistributor", "Backups"), PlatformPaths.ResolveBackupsRoot(PlatformKind.MacOS, Env(), "/Users/t", ""));
    }

    [Fact]
    public void LinuxUsesXdgDataHomeOrLocalShare()
    {
        Assert.Equal(Path.Combine("/home/t", ".local", "share", "WearableDistributor"), PlatformPaths.ResolveSettingsRoot(PlatformKind.Linux, Env(), "/home/t", ""));
        Assert.Equal(Path.Combine("/data/xdg", "WearableDistributor"), PlatformPaths.ResolveSettingsRoot(PlatformKind.Linux, Env(("XDG_DATA_HOME", "/data/xdg")), "/home/t", ""));
        Assert.Equal(Path.Combine("/home/t", ".local", "share", "WearableDistributor"), PlatformPaths.ResolveSettingsRoot(PlatformKind.Linux, Env(("XDG_DATA_HOME", "relative")), "/home/t", ""));
    }

    [Theory]
    [InlineData(PlatformKind.Windows)]
    [InlineData(PlatformKind.MacOS)]
    [InlineData(PlatformKind.Linux)]
    public void EnvironmentOverridesStillRedirect(PlatformKind platform)
    {
        var settings = Path.Combine(Path.GetTempPath(), "isolated-settings");
        var local = Path.Combine(Path.GetTempPath(), "isolated-local");
        var env = Env((PlatformPaths.SettingsOverrideVariable, settings), (PlatformPaths.LocalAppDataVariable, local));
        Assert.Equal(Path.GetFullPath(settings), PlatformPaths.ResolveSettingsRoot(platform, env, "/home/t", WinLocal));
        Assert.Equal(Path.Combine(local, "WearableDistributor", "Backups"), PlatformPaths.ResolveBackupsRoot(platform, env, "/home/t", WinLocal));
    }

    [Fact]
    public void TestRunIsIsolatedFromTheRealProfile()
    {
        Assert.StartsWith(TestEnvironment.Root, PlatformPaths.SettingsRoot);
        Assert.StartsWith(TestEnvironment.Root, PlatformPaths.BackupsRoot);
        Assert.StartsWith(TestEnvironment.Root, SupportLog.DirectoryPath);
    }
}

public sealed class FileSystemTests
{
    [Fact]
    public void ResolvesEverySegmentCaseInsensitively()
    {
        var root = TestEnvironment.NewFolder();
        Directory.CreateDirectory(Path.Combine(root, "Meshes", "Armor"));
        var file = Path.Combine(root, "Meshes", "Armor", "Body_0.NIF");
        File.WriteAllBytes(file, [1]);
        var resolved = FileSystem.Current.ResolveCaseInsensitive(root, @"meshes\armor\body_0.nif");
        Assert.NotNull(resolved);
        Assert.True(File.Exists(resolved));
        Assert.Equal(Path.GetFullPath(file), Path.GetFullPath(resolved!), ignoreCase: true);
        Assert.NotNull(FileSystem.Current.ResolveCaseInsensitive(root, "MESHES/ARMOR/BODY_0.nif"));
    }

    [Fact]
    public void ReturnsNullForMissingOrTraversal()
    {
        var root = TestEnvironment.NewFolder();
        Assert.Null(FileSystem.Current.ResolveCaseInsensitive(root, "meshes/none.nif"));
        Assert.Null(FileSystem.Current.ResolveCaseInsensitive(root, "../outside.nif"));
        Assert.Null(FileSystem.Current.ResolveCaseInsensitive(Path.Combine(root, "missing"), "x.nif"));
    }

    [Fact]
    public void GameDataIsFoundWithAnySpellingOfSkyrimEsm()
    {
        var game = TestEnvironment.NewFolder();
        var data = Path.Combine(game, "Data");
        Directory.CreateDirectory(data);
        File.WriteAllBytes(Path.Combine(data, "skyrim.esm"), [0]);
        Assert.True(GameDataLocator.IsGameData(data));
        Assert.Equal(data, GameDataLocator.Find(game, ""));
    }

    [Fact]
    public void MeshIndexFindsLooseFilesThroughLowerCaseKeys()
    {
        var data = TestEnvironment.NewFolder();
        Directory.CreateDirectory(Path.Combine(data, "Meshes", "Test"));
        File.WriteAllBytes(Path.Combine(data, "Meshes", "Test", "Robe.nif"), [1, 2]);
        var index = new MeshAssetIndex(data);
        index.RefreshArchives(TestContext.Current.CancellationToken);
        Assert.Equal("Loose", index.Status(@"test\robe.nif"));
        Assert.Equal("Missing", index.Status("test/other.nif"));
    }
}

public sealed class PlatformProbeTests
{
    [Fact]
    public void NonWindowsProbeReportsNothing()
    {
        var probe = new UnixPlatformProbe();
        Assert.Null(probe.ReadRegistryString(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath"));
        Assert.Null(probe.FindLoadedModuleDirectory(["usvfs_x64.dll"]));
        Assert.Empty(probe.FixedDriveRoots());
    }

    [Fact]
    public void InstallCandidatesUseRegistryValuesFromTheProbe()
    {
        var steam = TestEnvironment.NewFolder();
        var library = TestEnvironment.NewFolder();
        Directory.CreateDirectory(Path.Combine(steam, "steamapps"));
        File.WriteAllText(Path.Combine(steam, "steamapps", "libraryfolders.vdf"), "\"libraryfolders\" { \"1\" { \"path\" \"" + library.Replace("\\", "\\\\") + "\" } }");
        var candidates = GameInstallLocator.Candidates(new FakeProbe(steam));
        Assert.Contains(Path.Combine(steam, "steamapps", "common", "Skyrim Special Edition", "Data"), candidates);
        Assert.Contains(Path.Combine(library, "steamapps", "common", "Skyrim Special Edition", "Data"), candidates);
        Assert.DoesNotContain(candidates, c => c.StartsWith(@"H:\", StringComparison.OrdinalIgnoreCase));
    }

    private sealed class FakeProbe(string steamRoot) : IPlatformProbe
    {
        public string? ReadRegistryString(string keyPath, string valueName) => valueName == "SteamPath" ? steamRoot : null;
        public string? FindLoadedModuleDirectory(IReadOnlyCollection<string> moduleNames) => null;
        public IReadOnlyList<string> FixedDriveRoots() => [];
    }
}

public sealed class ActivityHistoryTests
{
    [Fact]
    public void RaisesEventsWithoutAUiDispatcher()
    {
        var added = new List<ActivityEntry>();
        var cleared = 0;
        void OnAdded(ActivityEntry e) => added.Add(e);
        void OnCleared() => cleared++;
        ActivityHistory.Added += OnAdded; ActivityHistory.Cleared += OnCleared;
        try
        {
            ActivityHistory.Add("probe " + Guid.NewGuid());
            ActivityHistory.Add(added[0].Action); // consecutive duplicates are collapsed
            Assert.Single(added);
            ActivityHistory.Clear();
            Assert.Equal(1, cleared);
            Assert.Equal("Activity history cleared.", ActivityHistory.Snapshot().Single().Action);
        }
        finally { ActivityHistory.Added -= OnAdded; ActivityHistory.Cleared -= OnCleared; }
    }
}
