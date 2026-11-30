using WearableDistributor.Assignments;
using WearableDistributor.Spid;

namespace WearableDistributor.Builds;

/// <summary>Builds a <see cref="BuildEnvironment"/> from a discovered set-up, a Data folder or the demo game.</summary>
public static class BuildEnvironmentLoader
{
    /// <summary>Scans the virtual Data (plugins, NPCs, other mods' <c>_DISTR.ini</c>) and loads the plugins read-only.</summary>
    /// <param name="excludeOutputFolder">The build's own output folder: its files are left out of "other mods".</param>
    public static BuildEnvironment FromView(VirtualDataView view, string? excludeOutputFolder = null, IProgress<ScanProgress>? progress = null)
    {
        var preferences = new AppPreferences { DataPath = view.GameDataPath, PluginListPath = view.PluginsTxt };
        var scan = new WearableScanService().Scan(view, preferences, progress, CancellationToken.None);
        var plugins = view.Files.Where(f => f.IsPlugin).GroupBy(f => f.FileName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var database = NpcDatabase.Build(scan.NpcSource, new NpcDatabaseOptions
        {
            ModOfPlugin = plugin => plugins.TryGetValue(plugin, out var file) && !file.Provider.StartsWith('<') ? file.Provider : null
        });
        database.Classify();
        var fingerprint = LoadOrderFingerprint.Compute(view);
        database.LoadOrderFingerprint = fingerprint;
        var excluded = excludeOutputFolder is { Length: > 0 } ? Path.GetFullPath(excludeOutputFolder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar : null;
        var entries = DistrIndex.Build(view)
            .Where(entry => excluded is null || !Path.GetFullPath(entry.AbsolutePath).StartsWith(excluded, StringComparison.OrdinalIgnoreCase)).ToList();
        var distr = entries.Select(entry => new SpidSourceFile(entry.FileName, File.ReadAllText(entry.AbsolutePath))).ToList();
        var providers = entries.GroupBy(e => e.FileName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => WearableDistributor.Session.PlainNames.ModOrGame(g.First().Provider, g.Key), StringComparer.OrdinalIgnoreCase);
        var mods = BuildEnvironment.LoadPlugins(scan.LoadOrder, name => plugins.TryGetValue(name, out var file) ? file.AbsolutePath : null);
        return new BuildEnvironment(database)
        {
            LoadOrder = mods, OtherDistrFiles = distr, DistrProviders = providers, LoadOrderFingerprint = fingerprint, PapyrusRoot = FindPapyrusRoot(),
            Folders = GameFolders.From(view),
        };
    }

    /// <summary>The scan the earlier patch writer needs to save a migrated build (<see cref="LegacyBuildGenerator"/>).</summary>
    public static WearableScanResult LegacyScan(VirtualDataView view, IProgress<ScanProgress>? progress = null, CancellationToken cancellationToken = default) =>
        new WearableScanService().Scan(view, new AppPreferences { DataPath = view.GameDataPath, PluginListPath = view.PluginsTxt }, progress, cancellationToken);

    /// <summary>The virtual Data of the demo game (an MO2 instance folder made by <c>sspg demo</c>).</summary>
    public static VirtualDataView DemoView(string demoRoot)
    {
        var setup = GameSetupDiscovery.Validate(demoRoot, PlatformProbe.Current, FileSystem.Current)
            ?? throw new InvalidDataException(Loc.T("This folder is not a demo game. Create one with 'sspg demo --out <folder>'."));
        return VirtualDataBuilder.Build(setup, new CachedFileSystem());
    }

    /// <summary>The demo game (an MO2 instance folder made by <c>sspg demo</c>).</summary>
    public static BuildEnvironment FromDemo(string demoRoot, string? excludeOutputFolder = null) => FromView(DemoView(demoRoot), excludeOutputFolder);

    /// <summary>A plain Data folder (optionally with a plugins.txt).</summary>
    public static BuildEnvironment FromDataFolder(string dataPath, string pluginsTxt = "", string? excludeOutputFolder = null) =>
        FromView(VirtualDataBuilder.BuildPlain(Path.GetFullPath(dataPath), new CachedFileSystem(), pluginsTxt), excludeOutputFolder);

    /// <summary>The app's <c>papyrus</c> folder: beside the app, or in the source tree when running from a checkout.</summary>
    public static string? FindPapyrusRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "papyrus", "hashes.json"))) return Path.Combine(dir.FullName, "papyrus");
        return null;
    }
}
