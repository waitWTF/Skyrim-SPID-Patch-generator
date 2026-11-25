using System.Text.RegularExpressions;

namespace WearableDistributor;

/// <summary>Resolve the game Data independently of a mod staging/profile folder.</summary>
public static class GameDataLocator
{
    public static string? Find(string scanRoot, string profileList, string? fallback = null)
    {
        if (IsGameData(scanRoot)) return scanRoot;
        if (!string.IsNullOrWhiteSpace(scanRoot) && DataFolder(scanRoot) is { } nested && IsGameData(nested)) return nested;
        var candidates = new List<string>();
        foreach (var origin in new[] { scanRoot, Path.GetDirectoryName(profileList), Environment.CurrentDirectory, Path.GetDirectoryName(Environment.ProcessPath), AppContext.BaseDirectory })
        {
            if (string.IsNullOrWhiteSpace(origin)) continue;
            try
            {
                var directory = new DirectoryInfo(Path.GetFullPath(origin));
                for (var depth = 0; directory != null && depth < 6; depth++, directory = directory.Parent)
                {
                    candidates.Add(directory.FullName);
                    candidates.Add(DataFolder(directory.FullName) ?? Path.Combine(directory.FullName, "Data"));
                    var ini = Path.Combine(directory.FullName, "ModOrganizer.ini");
                    if (!File.Exists(ini)) continue;
                    // MO2 stores paths as Qt @ByteArray values with doubled backslashes.
                    foreach (var line in File.ReadLines(ini))
                    {
                        var match = Regex.Match(line, @"^\s*gamePath\s*=\s*(.*)$", RegexOptions.IgnoreCase);
                        if (!match.Success) continue;
                        var value = match.Groups[1].Value.Trim();
                        if (value.StartsWith("@ByteArray(", StringComparison.Ordinal) && value.EndsWith(')')) value = value[11..^1];
                        value = value.Trim('"').Replace("\\\\", "\\");
                        if (value.Length == 0 || value.Contains('@') || value.Contains('%')) continue;
                        if (!Path.IsPathRooted(value)) value = Path.GetFullPath(Path.Combine(directory.FullName, value));
                        candidates.Add(DataFolder(value) ?? Path.Combine(value, "Data"));
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { Diagnostics.Write(DiagnosticEvent.GameLocationProbeFailed, ex, DiagnosticLevel.Warning); }
        }
        if (!string.IsNullOrWhiteSpace(fallback)) candidates.Add(fallback);
        return candidates.Distinct(StringComparer.OrdinalIgnoreCase).FirstOrDefault(IsGameData);
    }

    /// <summary>True when <paramref name="path"/> holds Skyrim.esm (matched case-insensitively for Linux/Proton).</summary>
    public static bool IsGameData(string path) => !string.IsNullOrWhiteSpace(path) && Directory.Exists(path) &&
        FileSystem.Current.ResolveCaseInsensitive(path, "Skyrim.esm") is { } master && File.Exists(master);

    /// <summary>The game's "Data" folder below <paramref name="gameRoot"/>, in its on-disk spelling, or null.</summary>
    public static string? DataFolder(string gameRoot) => FileSystem.Current.ResolveCaseInsensitive(gameRoot, "Data") is { } data && Directory.Exists(data) ? data : null;
}
