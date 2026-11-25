namespace WearableDistributor;

/// <summary>File lookups that work on case-sensitive file systems (Linux ext4, Proton prefixes).</summary>
public interface IFileSystem
{
    bool FileExists(string path);
    bool DirectoryExists(string path);

    /// <summary>
    /// Resolves <paramref name="relativePath"/> (either separator) below <paramref name="root"/>, matching every
    /// segment case-insensitively. Returns the real on-disk path, or null when nothing matches.
    /// </summary>
    string? ResolveCaseInsensitive(string root, string relativePath);
}

public static class FileSystem
{
    /// <summary>Replaceable for tests.</summary>
    public static IFileSystem Current { get; set; } = new PhysicalFileSystem();

    /// <summary>Normalises a game-relative path to forward slashes, the internal form.</summary>
    public static string ToInternal(string path) => (path ?? "").Replace('\\', '/');

    public static string[] Segments(string relativePath) => ToInternal(relativePath).Split('/', StringSplitOptions.RemoveEmptyEntries);
}

public sealed class PhysicalFileSystem : IFileSystem
{
    public bool FileExists(string path) => File.Exists(path);
    public bool DirectoryExists(string path) => Directory.Exists(path);

    public string? ResolveCaseInsensitive(string root, string relativePath)
    {
        if (string.IsNullOrWhiteSpace(root)) return null;
        var segments = FileSystem.Segments(relativePath);
        // Fast path: exact spelling (always the case on Windows and default macOS volumes).
        var exact = segments.Length == 0 ? root : Path.Combine([root, .. segments]);
        if (File.Exists(exact) || Directory.Exists(exact)) return exact;
        var current = root;
        if (!Directory.Exists(current)) return null;
        for (var i = 0; i < segments.Length; i++)
        {
            var segment = segments[i];
            if (segment is "." or "..") return null;
            var direct = Path.Combine(current, segment);
            if (i < segments.Length - 1 ? Directory.Exists(direct) : File.Exists(direct) || Directory.Exists(direct)) { current = direct; continue; }
            string? match;
            try
            {
                match = Directory.EnumerateFileSystemEntries(current)
                    .FirstOrDefault(entry => Path.GetFileName(entry).Equals(segment, StringComparison.OrdinalIgnoreCase));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
            if (match is null) return null;
            if (i < segments.Length - 1 && !Directory.Exists(match)) return null;
            current = match;
        }
        return current;
    }
}
