using System.Text.RegularExpressions;

namespace WearableDistributor;

/// <summary>
/// Finds an installed Skyrim Special Edition Data folder: saved/contextual paths first, then Steam
/// (default folders, registry, libraryfolders.vdf), GOG and the Bethesda registry keys.
/// Extracted from the WPF main window; registry reads go through <see cref="IPlatformProbe"/>.
/// </summary>
public static class GameInstallLocator
{
    private const string SkyrimFolder = "Skyrim Special Edition";

    public static bool TryFindDataFolder(AppPreferences settings, out string path)
    {
        var contextual = GameDataLocator.Find(settings.DataPath, settings.PluginListPath, settings.BaseGameDataPath);
        if (contextual is not null) { path = contextual; return true; }
        path = Candidates(PlatformProbe.Current).FirstOrDefault(GameDataLocator.IsGameData) ?? "";
        return path.Length > 0;
    }

    /// <summary>Ordered candidate Data folders. Only existing folders matter to callers.</summary>
    public static List<string> Candidates(IPlatformProbe probe)
    {
        var roots = new List<string>();
        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (programFilesX86.Length > 0) roots.Add(SteamData(Path.Combine(programFilesX86, "Steam")));
        if (programFiles.Length > 0) roots.Add(SteamData(Path.Combine(programFiles, "Steam")));
        if (OperatingSystem.IsWindows()) roots.Add(@"C:\GOG Games\Skyrim Special Edition\Data");
        var steamRoot = programFilesX86.Length > 0 ? Path.Combine(programFilesX86, "Steam") : "";
        steamRoot = probe.ReadRegistryString(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath") ?? steamRoot;
        foreach (var key in new[] { @"HKEY_LOCAL_MACHINE\SOFTWARE\Bethesda Softworks\Skyrim Special Edition", @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Bethesda Softworks\Skyrim Special Edition" })
            if (probe.ReadRegistryString(key, "Installed Path") is { } installed) roots.Add(Path.Combine(installed, "Data"));
        if (steamRoot.Length > 0)
        {
            roots.Add(SteamData(steamRoot));
            roots.AddRange(SteamLibraries(steamRoot).Select(SteamData));
        }
        return roots.Where(root => root.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Library roots listed in <c>steamapps/libraryfolders.vdf</c>.</summary>
    public static IReadOnlyList<string> SteamLibraries(string steamRoot)
    {
        var steamLibraries = Path.Combine(steamRoot, "steamapps", "libraryfolders.vdf");
        try
        {
            if (!File.Exists(steamLibraries)) return [];
            return Regex.Matches(File.ReadAllText(steamLibraries), "\\\"path\\\"\\s+\\\"([^\\\"]+)\\\"", RegexOptions.IgnoreCase)
                .Select(match => match.Groups[1].Value.Replace("\\\\", "\\")).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Diagnostics.Write(DiagnosticEvent.SteamDiscoveryFailed, ex, DiagnosticLevel.Warning);
            return [];
        }
    }

    private static string SteamData(string steamRoot) => Path.Combine(steamRoot, "steamapps", "common", SkyrimFolder, "Data");
}
