namespace WearableDistributor;

/// <summary>One directory entry, captured in a single listing call (no extra stat per file).</summary>
public readonly record struct FileSystemEntry(string Name, string FullPath, bool IsDirectory, long Length, DateTime LastWriteUtc, bool IsLink);

/// <summary>
/// File lookups that work on case-sensitive file systems (Linux ext4, Proton prefixes).
/// Every member is read-only: discovery never writes to game or mod folders.
/// </summary>
public interface IFileSystem
{
    bool FileExists(string path);
    bool DirectoryExists(string path);

    /// <summary>
    /// Resolves <paramref name="relativePath"/> (either separator) below <paramref name="root"/>, matching every
    /// segment case-insensitively. Returns the real on-disk path, or null when nothing matches.
    /// </summary>
    string? ResolveCaseInsensitive(string root, string relativePath);

    /// <summary>Entries of one directory (not recursive). Empty when the folder is missing or unreadable.</summary>
    IReadOnlyList<FileSystemEntry> List(string directory) => PhysicalFileSystem.ListDirectory(directory);

    /// <summary>Size and modification time of one file or folder, or null.</summary>
    FileSystemEntry? Stat(string path) => PhysicalFileSystem.StatPath(path);

    /// <summary>Opens, reads and closes the file (never holds it locked).</summary>
    string ReadAllText(string path) => File.ReadAllText(path);

    /// <summary>The raw target of a symbolic link (may be relative to the link's folder), or null.</summary>
    string? ReadLinkTarget(string path)
    {
        try { return new FileInfo(path).LinkTarget; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }
}

public static class FileSystem
{
    /// <summary>Replaceable for tests.</summary>
    public static IFileSystem Current { get; set; } = new PhysicalFileSystem();

    /// <summary>Normalises a game-relative path to forward slashes, the internal form.</summary>
    public static string ToInternal(string path) => (path ?? "").Replace('\\', '/');

    public static string[] Segments(string relativePath) => ToInternal(relativePath).Split('/', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Case-folded key for a game-relative path (<c>/</c> separators, invariant lower case).</summary>
    public static string Key(string relativePath) => string.Join('/', Segments(relativePath)).ToLowerInvariant();

    /// <summary>Reads a text file, returning null instead of throwing when it is missing or unreadable.</summary>
    public static string? TryReadText(this IFileSystem fileSystem, string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        try { return fileSystem.FileExists(path) ? fileSystem.ReadAllText(path) : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Diagnostics.Write(DiagnosticEvent.IniReadFailed, ex, DiagnosticLevel.Warning);
            return null;
        }
    }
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

    internal static IReadOnlyList<FileSystemEntry> ListDirectory(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory)) return [];
        try
        {
            var info = new DirectoryInfo(directory);
            if (!info.Exists) return [];
            var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = 0, RecurseSubdirectories = false, ReturnSpecialDirectories = false };
            return info.EnumerateFileSystemInfos("*", options).Select(ToEntry).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException)
        {
            Diagnostics.Write(DiagnosticEvent.FolderReadFailed, ex, DiagnosticLevel.Warning);
            return [];
        }
    }

    internal static FileSystemEntry? StatPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        try
        {
            if (File.Exists(path)) return ToEntry(new FileInfo(path));
            if (Directory.Exists(path)) return ToEntry(new DirectoryInfo(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        return null;
    }

    private static FileSystemEntry ToEntry(FileSystemInfo item)
    {
        var link = (item.Attributes & FileAttributes.ReparsePoint) != 0;
        long length = 0;
        if (item is FileInfo file) { try { length = file.Length; } catch (IOException) { } }
        return new FileSystemEntry(item.Name, item.FullName, item is DirectoryInfo, length, item.LastWriteTimeUtc, link);
    }
}
