namespace WearableDistributor.Spid;

/// <summary>Finds and reads the <c>_DISTR.ini</c> files SPID would load from one folder (01 §1.11).</summary>
public static class SpidFiles
{
    /// <summary>
    /// SPID's rule: the folder root only (not recursive), extension exactly <c>.ini</c>, and the path contains
    /// <c>_DISTR</c> (case-sensitive). Returned in SPID's order for <paramref name="options"/>.
    /// </summary>
    public static IReadOnlyList<string> Discover(string folder, SpidOptions? options = null)
    {
        options ??= SpidOptions.Default;
        var files = Directory.EnumerateFiles(folder, "*", SearchOption.TopDirectoryOnly)
            .Where(IsDistrFileName);
        return SpidSimulator.OrderPaths(files, options);
    }

    public static bool IsDistrFileName(string path)
    {
        var name = Path.GetFileName(path);
        return name.EndsWith(".ini", StringComparison.Ordinal) && name.Contains("_DISTR", StringComparison.Ordinal);
    }

    public static IReadOnlyList<SpidSourceFile> Read(string folder, SpidOptions? options = null) =>
        Discover(folder, options).Select(path => new SpidSourceFile(path, File.ReadAllText(path))).ToList();
}
