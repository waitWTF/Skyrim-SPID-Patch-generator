namespace WearableDistributor.Builds;

/// <summary>
/// The game and mod-manager folders of the open setup, for <see cref="OutputFolderGuard"/>. Every path is optional:
/// what is unknown is found from markers on disk instead (<c>Skyrim.esm</c>, <c>SkyrimSE.exe</c>, <c>ModOrganizer.ini</c>,
/// a mod's <c>meta.ini</c>, Vortex's staging marker).
/// </summary>
public sealed record GameFolders
{
    public string GameRoot { get; init; } = "";
    public string DataPath { get; init; } = "";
    /// <summary>MO2's <c>mods</c> folder.</summary>
    public string ModsPath { get; init; } = "";
    /// <summary>MO2's <c>overwrite</c> folder.</summary>
    public string OverwritePath { get; init; } = "";
    /// <summary>Vortex's staging folder (one sub-folder per installed mod).</summary>
    public string VortexStagingPath { get; init; } = "";

    public static GameFolders From(GameSetupCandidate setup)
    {
        var staging = setup.VortexManifestPath.Length > 0 ? VortexDeployment.Load(FileSystem.Current, setup.VortexManifestPath)?.StagingPath ?? "" : "";
        return new GameFolders
        {
            GameRoot = setup.GameRoot.Length > 0 ? setup.GameRoot : ParentOf(setup.DataPath), DataPath = setup.DataPath,
            ModsPath = setup.Mo2?.ModsDirectory is { Length: > 0 } m ? m : setup.Mo2ModsPath,
            OverwritePath = setup.Mo2?.OverwriteDirectory is { Length: > 0 } o ? o : setup.Mo2OverwritePath, VortexStagingPath = staging,
        };
    }

    public static GameFolders From(VirtualDataView view)
    {
        var mods = view.Layers.Where(l => l.Kind == VirtualLayerKind.Mod).Select(l => ParentOf(l.Path)).FirstOrDefault(p => p.Length > 0) ?? "";
        var vortex = view.VortexManifestPath.Length > 0;
        var staging = vortex ? VortexDeployment.Load(FileSystem.Current, view.VortexManifestPath)?.StagingPath ?? "" : "";
        return new GameFolders
        {
            GameRoot = view.GameRoot, DataPath = view.GameDataPath,
            ModsPath = vortex ? "" : mods,
            OverwritePath = view.Layers.FirstOrDefault(l => l.Kind == VirtualLayerKind.Overwrite)?.Path ?? "",
            VortexStagingPath = staging.Length > 0 ? staging : vortex ? mods : "",
        };
    }

    private static string ParentOf(string path) => path.Length == 0 ? "" : Path.GetDirectoryName(Path.GetFullPath(path).TrimEnd('/', '\\')) ?? "";
}

/// <summary>Why a folder can't hold a build, in plain words, with a folder that would work.</summary>
public sealed record OutputFolderProblem(string Message, string SuggestedFolder)
{
    public override string ToString() => Message;
}

/// <summary>
/// The one place that decides whether a build may write into a folder (AGENTS rule 2): never the game's Data folder or
/// the game folder, never another mod's folder in MO2's <c>mods</c> or Vortex's staging folder, never MO2's
/// <c>overwrite</c>. The build's own mod folder (<c>mods/SPID Outfits - &lt;Build&gt;</c>, or any folder that holds
/// this app's files) is fine. Used by <see cref="BuildGenerator.Plan"/>, <see cref="LegacyBuildGenerator"/>, the CLI
/// and the desktop folder pickers.
/// </summary>
public static class OutputFolderGuard
{
    private static readonly string[] GameExecutables = ["SkyrimSE.exe", "SkyrimSELauncher.exe", "skse64_loader.exe"];
    private const string VortexStagingMarker = "__vortex_staging_folder";

    /// <summary>"SPID Outfits - My Build": the mod folder name a build gets by default.</summary>
    public static string FolderNameFor(string buildName)
    {
        var name = Loc.F($"SPID Outfits - {buildName}");
        foreach (var bad in Path.GetInvalidFileNameChars().Concat(['/', '\\', ':'])) name = name.Replace(bad, '-');
        return name;
    }

    /// <summary>Null when <paramref name="folder"/> may hold <paramref name="buildName"/>'s files; otherwise why not.</summary>
    public static OutputFolderProblem? Check(string folder, GameFolders? setup, string buildName)
    {
        if (string.IsNullOrWhiteSpace(folder)) return null;
        string full;
        try { full = Normalize(folder); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return new OutputFolderProblem(Loc.T("This is not a folder the app can use."), Suggest(setup, null, buildName)); }
        setup ??= new GameFolders();
        var mods = setup.ModsPath.Length > 0 ? Normalize(setup.ModsPath) : null;

        // ---- from the open setup
        if (setup.DataPath.Length > 0 && IsSameOrInside(full, Normalize(setup.DataPath)))
            return Problem(Same(full, setup.DataPath) ? DataMessage : InsideDataMessage, setup, mods, buildName);
        if (setup.OverwritePath.Length > 0 && IsSameOrInside(full, Normalize(setup.OverwritePath)))
            return Problem(OverwriteMessage, setup, mods, buildName);
        if (mods is not null && IsSameOrInside(full, mods) && ModFolderProblem(full, mods, buildName, false) is { } modProblem)
            return Problem(modProblem, setup, mods, buildName);
        if (setup.VortexStagingPath.Length > 0 && IsSameOrInside(full, Normalize(setup.VortexStagingPath)) &&
            ModFolderProblem(full, Normalize(setup.VortexStagingPath), buildName, true) is { } stagingProblem)
            return Problem(stagingProblem, setup, mods, buildName);
        if (setup.GameRoot.Length > 0 && IsSameOrInside(full, Normalize(setup.GameRoot)))
            return Problem(GameMessage, setup, mods, buildName);

        // ---- from markers on disk (no setup, or a folder of another setup)
        for (var dir = full; dir.Length > 0; dir = Path.GetDirectoryName(dir) ?? "")
        {
            var self = dir.Equals(full, StringComparison.OrdinalIgnoreCase);
            if (Has(dir, "Skyrim.esm")) return Problem(self ? DataMessage : InsideDataMessage, setup, mods, buildName);
            if (GameExecutables.Any(exe => Has(dir, exe))) return Problem(GameMessage, setup, mods, buildName);
            if (Has(dir, "ModOrganizer.ini"))
            {
                var parts = Relative(full, dir);
                if (parts.Length == 0) return Problem(Mo2RootMessage, setup, Path.Combine(dir, "mods"), buildName);
                if (parts[0].Equals("overwrite", StringComparison.OrdinalIgnoreCase)) return Problem(OverwriteMessage, setup, Path.Combine(dir, "mods"), buildName);
                if (parts[0].Equals("profiles", StringComparison.OrdinalIgnoreCase)) return Problem(Mo2RootMessage, setup, Path.Combine(dir, "mods"), buildName);
                if (parts[0].Equals("mods", StringComparison.OrdinalIgnoreCase) &&
                    ModFolderProblem(full, Path.Combine(dir, parts[0]), buildName, false) is { } problem)
                    return Problem(problem, setup, Path.Combine(dir, parts[0]), buildName);
                break;
            }
            if (Has(dir, VortexStagingMarker) && ModFolderProblem(full, dir, buildName, true) is { } vortexProblem)
                return Problem(vortexProblem, setup, mods, buildName);
            if (Path.GetDirectoryName(dir) is not { } parent || parent == dir) break;
        }
        // A mod folder outside any known manager layout: its meta.ini and foreign files give it away.
        if (Has(full, "meta.ini") && !IsOwnOrEmpty(full)) return Problem(Loc.F($"This folder belongs to another mod ({Path.GetFileName(full)}). Saving here would change that mod's files."), setup, mods, buildName);
        return null;
    }

    /// <summary>Throws <see cref="InvalidOperationException"/> with the plain explanation when the folder is refused.</summary>
    public static void EnsureAllowed(string folder, GameFolders? setup, string buildName)
    {
        if (Check(folder, setup, buildName) is { } problem) throw new InvalidOperationException(Explain(problem));
    }

    /// <summary>The message plus the suggestion, in one sentence block.</summary>
    public static string Explain(OutputFolderProblem problem) =>
        problem.Message + " " + Loc.F($"Choose a folder of its own instead, for example {problem.SuggestedFolder}");

    private static string DataMessage => Loc.T("This is the game's Data folder. Saving here mixes your build into the game's own files, and it could not be cleanly turned off or removed again.");
    private static string InsideDataMessage => Loc.T("This folder is inside the game's Data folder. Saving here mixes your build into the game's own files, and it could not be cleanly turned off or removed again.");
    private static string GameMessage => Loc.T("This is the game's own folder. The app never writes into the game itself.");
    private static string OverwriteMessage => Loc.T("This is Mod Organizer's overwrite folder. Files there belong to no mod, so your build could not be turned off or removed cleanly.");
    private static string Mo2RootMessage => Loc.T("This is Mod Organizer's own folder. Your build needs a mod folder of its own.");
    private static string ModsRootMessage => Loc.T("This is the folder that holds all your mods. Your build needs a mod folder of its own inside it.");
    private static string InsideModMessage => Loc.T("This folder is inside a mod's folder. The game only reads a mod's files at the top of its folder.");

    /// <summary>Inside a manager's folder of mods (MO2 <c>mods</c> or Vortex staging): only a build's own mod folder is fine.</summary>
    private static string? ModFolderProblem(string full, string modsRoot, string buildName, bool vortex)
    {
        var parts = Relative(full, modsRoot);
        if (parts.Length == 0) return ModsRootMessage;
        if (parts.Length > 1) return InsideModMessage;
        var name = parts[0];
        if (name.Equals(FolderNameFor(buildName), StringComparison.OrdinalIgnoreCase) || name.Equals("SPID Outfits - " + buildName, StringComparison.OrdinalIgnoreCase)) return null;
        if (IsOwnOrEmpty(full)) return null;
        return vortex
            ? Loc.F($"This folder holds a mod that Vortex installed ({name}). Saving here would change that mod's files.")
            : Loc.F($"This folder belongs to another mod ({name}). Saving here would change that mod's files.");
    }

    /// <summary>Missing, empty (an MO2 "empty mod" with only meta.ini counts), or already holding this app's files.</summary>
    private static bool IsOwnOrEmpty(string folder)
    {
        if (!Directory.Exists(folder)) return true;
        var entries = Directory.EnumerateFileSystemEntries(folder).Select(Path.GetFileName).OfType<string>().ToList();
        if (entries.All(e => e.Equals("meta.ini", StringComparison.OrdinalIgnoreCase))) return true;
        return entries.Any(e => (BuildFileNames.IsBuildFile(e) && e.EndsWith(".manifest.json", StringComparison.OrdinalIgnoreCase)) ||
                                e.Equals(PatchGenerator.ManifestName, StringComparison.OrdinalIgnoreCase));
    }

    private static OutputFolderProblem Problem(string message, GameFolders setup, string? mods, string buildName) =>
        new(message, Suggest(setup, mods, buildName));

    private static string Suggest(GameFolders? setup, string? mods, string buildName)
    {
        var name = FolderNameFor(buildName.Trim().Length > 0 ? buildName.Trim() : Loc.T("My Build"));
        if (mods is { Length: > 0 }) return Path.Combine(mods, name);
        if (setup is { ModsPath.Length: > 0 }) return Path.Combine(setup.ModsPath, name);
        return Path.Combine(PlatformPaths.LocalApplicationData, PlatformPaths.AppFolderName, "Builds", name);
    }

    private static bool Has(string dir, string file)
    {
        try { return FileSystem.Current.ResolveCaseInsensitive(dir, file) is { } path && (File.Exists(path) || Directory.Exists(path)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
    }

    private static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    private static bool Same(string a, string b) => Normalize(a).Equals(Normalize(b), StringComparison.OrdinalIgnoreCase);

    private static bool IsSameOrInside(string path, string root) =>
        path.Equals(root, StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith(root + Path.AltDirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private static string[] Relative(string path, string root) =>
        Path.GetRelativePath(root, path) is var relative && relative == "." ? [] : relative.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
}
