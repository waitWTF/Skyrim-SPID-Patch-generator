using System.Text.RegularExpressions;

namespace WearableDistributor;

public enum VirtualLayerKind { Game, Mod, Overwrite }

/// <summary>One layer of the virtual Data. Index 0 is the real Data folder; higher indexes win.</summary>
public sealed record VirtualLayer(int Index, string Name, string Path, VirtualLayerKind Kind, ModMeta? Meta = null);

/// <summary>
/// The file the game sees at <see cref="RelativePath"/>: where it really is, which mod provides it and which
/// lower-priority providers it overrides (lowest first).
/// </summary>
public sealed record VirtualFile(string RelativePath, string AbsolutePath, string Provider, int LayerIndex, IReadOnlyList<string> OverriddenProviders,
    long Length, DateTime LastWriteUtc, ModMeta? Meta)
{
    public string FileName => System.IO.Path.GetFileName(RelativePath);
    public bool IsAtRoot => !RelativePath.Contains('/');
    public bool IsPlugin => IsAtRoot && System.IO.Path.GetExtension(RelativePath).ToLowerInvariant() is ".esp" or ".esm" or ".esl";
}

/// <summary>
/// What the game sees in <c>Data/</c> when launched through MO2 (USVFS) or after a Vortex deploy, computed without
/// launching anything: real Data, then enabled mods from lowest to highest priority, then overwrite. The winner is
/// chosen per case-folded relative path. Build it with <see cref="VirtualDataBuilder"/>.
/// </summary>
public sealed class VirtualDataView
{
    public const string GameProvider = "<game>";
    public const string OverwriteProvider = "<overwrite>";

    private readonly Dictionary<string, VirtualFile> files;

    internal VirtualDataView(string gameDataPath, IReadOnlyList<VirtualLayer> layers, Dictionary<string, VirtualFile> files, List<string> warnings)
    {
        GameDataPath = gameDataPath; Layers = layers; this.files = files; Warnings = warnings;
    }

    /// <summary>The real game Data folder (layer 0).</summary>
    public string GameDataPath { get; }

    /// <summary>The game folder that holds <c>Data</c> and <c>Skyrim.ccc</c>.</summary>
    public string GameRoot => Path.GetDirectoryName(Path.GetFullPath(GameDataPath).TrimEnd('/', '\\')) ?? GameDataPath;

    public GameSetupKind Kind { get; internal init; } = GameSetupKind.PlainData;
    public IReadOnlyList<VirtualLayer> Layers { get; }
    public IReadOnlyList<string> Warnings { get; }

    /// <summary>Profile files whose content defines the load order (modlist, plugins, loadorder). Used by the fingerprint.</summary>
    public IReadOnlyList<string> ProfileFiles { get; internal init; } = [];

    /// <summary><c>vortex.deployment.json</c> when the view came from Vortex.</summary>
    public string VortexManifestPath { get; internal init; } = "";

    /// <summary>The active <c>plugins.txt</c> for this setup, when known.</summary>
    public string PluginsTxt { get; internal init; } = "";

    /// <summary>Vortex files whose time differs from the manifest (changed after the last deploy).</summary>
    public IReadOnlyList<string> ModifiedSinceDeploy { get; internal init; } = [];

    public int Count => files.Count;

    public IEnumerable<VirtualFile> Files => files.Values;

    /// <summary>The winning file for a Data-relative path (either separator, any case), or null.</summary>
    public VirtualFile? Resolve(string relativePath) => files.GetValueOrDefault(FileSystem.Key(relativePath));

    /// <summary>
    /// Winning files in <paramref name="directory"/> (Data root by default) whose name matches the glob
    /// <paramref name="pattern"/> (<c>*</c>, <c>?</c>; case-insensitive). Sorted by relative path (ordinal, case-insensitive).
    /// </summary>
    public IEnumerable<VirtualFile> EnumerateFiles(string pattern = "*", string directory = "", bool recursive = false)
    {
        var folder = FileSystem.Key(directory);
        var prefix = folder.Length == 0 ? "" : folder + "/";
        var regex = new Regex("^" + Regex.Escape(pattern).Replace(@"\*", ".*").Replace(@"\?", ".") + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return files.Where(pair => pair.Key.StartsWith(prefix, StringComparison.Ordinal) && (recursive || !pair.Key[prefix.Length..].Contains('/')) && regex.IsMatch(pair.Value.FileName))
            .Select(pair => pair.Value).OrderBy(file => file.RelativePath, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Root-level plugins (<c>.esp/.esm/.esl</c>), the only ones the game loads.</summary>
    public IEnumerable<VirtualFile> Plugins => EnumerateFiles().Where(file => file.IsPlugin);
}

/// <summary>Builds a <see cref="VirtualDataView"/> for MO2, Vortex or a plain Data folder (03 §6.2). Read-only.</summary>
public static class VirtualDataBuilder
{
    public static VirtualDataView Build(GameSetupCandidate setup, IFileSystem? fileSystem = null)
    {
        fileSystem ??= FileSystem.Current;
        if (setup.IsMo2 && setup.Mo2 is { } mo2)
            return BuildMo2(setup.DataPath, mo2.ModsDirectory, mo2.OverwriteDirectory, mo2.ReadModList(fileSystem), fileSystem,
                profileFiles: [mo2.ModListPath, mo2.PluginsTxtPath, mo2.LoadOrderPath], pluginsTxt: setup.PluginsTxt, kind: setup.Kind);
        if (setup.Kind == GameSetupKind.Vortex && setup.VortexManifestPath.Length > 0)
            return BuildVortex(setup.DataPath, setup.VortexManifestPath, fileSystem, setup.PluginsTxt);
        return BuildPlain(setup.DataPath, fileSystem, setup.PluginsTxt, setup.Kind);
    }

    /// <summary>Only the real Data folder.</summary>
    public static VirtualDataView BuildPlain(string dataPath, IFileSystem? fileSystem = null, string pluginsTxt = "", GameSetupKind kind = GameSetupKind.PlainData)
    {
        fileSystem ??= FileSystem.Current;
        var state = new State(fileSystem);
        state.AddLayer(new VirtualLayer(0, VirtualDataView.GameProvider, dataPath, VirtualLayerKind.Game));
        return state.Finish(dataPath, kind, SiblingProfileFiles(dataPath, pluginsTxt), pluginsTxt);
    }

    /// <summary>
    /// MO2: real Data, then enabled mods from <paramref name="modList"/> (first line = highest priority; <c>-</c> disabled,
    /// <c>*</c> unmanaged and <c>*_separator</c> skipped), then overwrite last. <c>.mohidden</c> files and folders are ignored.
    /// </summary>
    public static VirtualDataView BuildMo2(string dataPath, string modsDirectory, string overwriteDirectory, IReadOnlyList<Mo2ModListEntry> modList,
        IFileSystem? fileSystem = null, IReadOnlyList<string>? profileFiles = null, string pluginsTxt = "", GameSetupKind kind = GameSetupKind.MO2Portable)
    {
        fileSystem ??= FileSystem.Current;
        var state = new State(fileSystem);
        state.AddLayer(new VirtualLayer(0, VirtualDataView.GameProvider, dataPath, VirtualLayerKind.Game));
        var installed = fileSystem.List(modsDirectory).Where(entry => entry.IsDirectory).ToDictionary(entry => entry.Name, entry => entry.FullPath, StringComparer.OrdinalIgnoreCase);
        foreach (var mod in Mo2ModList.EnabledAscending(modList))
        {
            if (!installed.TryGetValue(mod.Name, out var folder)) { state.Warnings.Add($"Enabled mod \"{mod.Name}\" has no folder in the mods directory."); continue; }
            state.AddLayer(new VirtualLayer(state.Layers.Count, mod.Name, folder, VirtualLayerKind.Mod, ModMeta.Read(fileSystem, folder)));
        }
        var listed = modList.Select(entry => entry.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var unlisted = installed.Keys.Where(name => !listed.Contains(name) && !name.EndsWith("_separator", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.OrdinalIgnoreCase).ToList();
        if (unlisted.Count > 0)
            state.Warnings.Add($"{unlisted.Count} mod folder(s) are not in modlist.txt yet (MO2 adds them when it starts): {string.Join(", ", unlisted.Take(5))}{(unlisted.Count > 5 ? ", …" : "")}. They are left out.");
        if (overwriteDirectory.Length > 0 && fileSystem.DirectoryExists(overwriteDirectory))
            state.AddLayer(new VirtualLayer(state.Layers.Count, VirtualDataView.OverwriteProvider, overwriteDirectory, VirtualLayerKind.Overwrite));
        var profile = (profileFiles ?? []).Where(path => path.Length > 0).ToList();
        return state.Finish(dataPath, kind, profile.Concat(SiblingProfileFiles(dataPath, "")).ToList(), pluginsTxt);
    }

    /// <summary>
    /// Vortex: files are already deployed into Data, so there is one layer; the manifest attributes each
    /// <c>relPath</c> to its staging folder (the mod). Files absent from the manifest belong to the game or were copied by hand.
    /// </summary>
    public static VirtualDataView BuildVortex(string dataPath, string manifestPath, IFileSystem? fileSystem = null, string pluginsTxt = "")
    {
        fileSystem ??= FileSystem.Current;
        var state = new State(fileSystem);
        state.AddLayer(new VirtualLayer(0, VirtualDataView.GameProvider, dataPath, VirtualLayerKind.Game));
        var modified = new List<string>();
        if (VortexDeployment.Load(fileSystem, manifestPath) is { } manifest)
        {
            foreach (var deployed in manifest.Files)
            {
                var key = FileSystem.Key(deployed.RelativePath);
                if (!state.Winners.TryGetValue(key, out var file)) continue;
                state.Winners[key] = file with { Provider = deployed.Source, Meta = ModMeta.FromVortexFolderName(deployed.Source) };
                var mtime = new DateTimeOffset(DateTime.SpecifyKind(file.LastWriteUtc, DateTimeKind.Utc)).ToUnixTimeMilliseconds();
                // The manifest time is milliseconds since the epoch; allow FAT/Wine rounding.
                if (deployed.Time > 0 && Math.Abs(mtime - deployed.Time) > 2000 && Math.Abs(mtime / 1000 - deployed.Time) > 2) modified.Add(file.RelativePath);
            }
            if (!manifest.IsSkyrimSpecialEdition) state.Warnings.Add($"The Vortex manifest is for \"{manifest.GameId}\".");
        }
        else state.Warnings.Add("The Vortex deployment manifest could not be read; mods cannot be told apart from game files.");
        if (modified.Count > 0) state.Warnings.Add($"{modified.Count} deployed file(s) changed after Vortex deployed them.");
        var view = state.Finish(dataPath, GameSetupKind.Vortex, SiblingProfileFiles(dataPath, pluginsTxt), pluginsTxt);
        return new VirtualDataView(view.GameDataPath, view.Layers, state.Winners, state.Warnings)
        {
            Kind = GameSetupKind.Vortex, ProfileFiles = view.ProfileFiles, PluginsTxt = pluginsTxt, VortexManifestPath = manifestPath, ModifiedSinceDeploy = modified
        };
    }

    /// <summary>plugins.txt plus its loadorder.txt neighbour, and Skyrim.ccc in the game folder.</summary>
    private static List<string> SiblingProfileFiles(string dataPath, string pluginsTxt)
    {
        var list = new List<string>();
        if (pluginsTxt.Length > 0) { list.Add(pluginsTxt); list.Add(Path.Combine(Path.GetDirectoryName(pluginsTxt) ?? "", "loadorder.txt")); }
        list.Add(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(dataPath).TrimEnd('/', '\\')) ?? dataPath, "Skyrim.ccc"));
        return list;
    }

    private sealed class State(IFileSystem fileSystem)
    {
        public List<VirtualLayer> Layers { get; } = [];
        public List<string> Warnings { get; } = [];
        public Dictionary<string, VirtualFile> Winners { get; } = new(StringComparer.Ordinal);
        private readonly Dictionary<string, List<int>> providers = new(StringComparer.Ordinal);
        private int skippedLinks;

        public void AddLayer(VirtualLayer layer)
        {
            Layers.Add(layer);
            var seenInLayer = new HashSet<string>(StringComparer.Ordinal);
            var caseClashes = 0;
            var pending = new Stack<(string Folder, string Relative)>();
            pending.Push((layer.Path, ""));
            while (pending.TryPop(out var item))
            {
                foreach (var entry in fileSystem.List(item.Folder))
                {
                    if (entry.Name.EndsWith(".mohidden", StringComparison.OrdinalIgnoreCase)) continue;
                    var relative = item.Relative.Length == 0 ? entry.Name : item.Relative + "/" + entry.Name;
                    if (layer.Kind == VirtualLayerKind.Mod && item.Relative.Length == 0
                        && (entry.Name.Equals("meta.ini", StringComparison.OrdinalIgnoreCase) || (entry.IsDirectory && entry.Name.Equals("Root", StringComparison.OrdinalIgnoreCase))))
                        continue; // MO2 metadata and Root Builder files are not part of Data
                    if (entry.IsDirectory)
                    {
                        if (entry.IsLink) { skippedLinks++; continue; } // never follow links out of the layer
                        pending.Push((entry.FullPath, relative));
                        continue;
                    }
                    var key = FileSystem.Key(relative);
                    if (!seenInLayer.Add(key)) caseClashes++;
                    if (!providers.TryGetValue(key, out var list)) providers[key] = list = [];
                    if (list.Count == 0 || list[^1] != layer.Index) list.Add(layer.Index);
                    Winners[key] = new VirtualFile(relative, entry.FullPath, layer.Name, layer.Index, [], entry.Length, entry.LastWriteUtc, layer.Meta);
                }
            }
            if (caseClashes > 0) Warnings.Add($"\"{layer.Name}\" has {caseClashes} file(s) that differ only by upper/lower case; the last one listed is used.");
        }

        public VirtualDataView Finish(string dataPath, GameSetupKind kind, IReadOnlyList<string> profileFiles, string pluginsTxt)
        {
            foreach (var (key, list) in providers)
                if (list.Count > 1) Winners[key] = Winners[key] with { OverriddenProviders = list.Take(list.Count - 1).Select(index => Layers[index].Name).ToList() };
            if (skippedLinks > 0) Warnings.Add($"{skippedLinks} linked folder(s) were skipped.");
            return new VirtualDataView(dataPath, Layers, Winners, Warnings) { Kind = kind, ProfileFiles = profileFiles, PluginsTxt = pluginsTxt };
        }
    }
}
