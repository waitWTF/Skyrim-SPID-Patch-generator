using System.Collections.Concurrent;

namespace WearableDistributor;

/// <summary>
/// Case-insensitive resolver for case-sensitive hosts (Linux ext4/btrfs, Proton prefixes, case-sensitive APFS).
/// Every directory is listed at most once; later lookups in that folder are dictionary hits. Directories that
/// differ only by case are merged (the last listed spelling wins, as the virtual Data does). Thread-safe.
/// Call <see cref="Invalidate"/> after the user changes files, or create a new instance per scan.
/// </summary>
public sealed class CachedFileSystem(IFileSystem? inner = null) : IFileSystem
{
    private readonly IFileSystem inner = inner ?? new PhysicalFileSystem();
    private readonly ConcurrentDictionary<string, Listing> listings = new(PathComparer);

    /// <summary>Directory listings served from the cache since creation (for tests and diagnostics).</summary>
    public int CachedDirectoryCount => listings.Count;

    private static StringComparer PathComparer => OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private sealed record Listing(IReadOnlyList<FileSystemEntry> Entries, Dictionary<string, FileSystemEntry> ByFoldedName);

    public bool FileExists(string path) => Stat(path) is { IsDirectory: false };
    public bool DirectoryExists(string path) => Stat(path) is { IsDirectory: true };

    public IReadOnlyList<FileSystemEntry> List(string directory) => GetListing(directory).Entries;

    public FileSystemEntry? Stat(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        var full = Path.GetFullPath(path);
        var parent = Path.GetDirectoryName(full);
        var name = Path.GetFileName(full);
        // Roots ("/" or "C:\") have no parent listing.
        if (parent is null || name.Length == 0) return inner.Stat(full);
        foreach (var entry in GetListing(parent).Entries) if (entry.Name == name) return entry;
        // Case-insensitive hosts (Windows, default macOS) also accept another spelling, like the OS does.
        if (PathComparer == StringComparer.OrdinalIgnoreCase)
            foreach (var entry in GetListing(parent).Entries) if (entry.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) return entry;
        return null;
    }

    public string ReadAllText(string path) => inner.ReadAllText(path);
    public string? ReadLinkTarget(string path) => inner.ReadLinkTarget(path);

    public string? ResolveCaseInsensitive(string root, string relativePath)
    {
        if (string.IsNullOrWhiteSpace(root)) return null;
        var current = Path.GetFullPath(root);
        if (!inner.DirectoryExists(current)) return null;
        var segments = FileSystem.Segments(relativePath);
        for (var i = 0; i < segments.Length; i++)
        {
            var segment = segments[i];
            if (segment is "." or "..") return null;
            if (!GetListing(current).ByFoldedName.TryGetValue(segment.ToLowerInvariant(), out var match)) return null;
            if (i < segments.Length - 1 && !match.IsDirectory) return null;
            current = match.FullPath;
        }
        return current;
    }

    /// <summary>Forgets one folder's listing, or every listing when <paramref name="directory"/> is null.</summary>
    public void Invalidate(string? directory = null)
    {
        if (directory is null) listings.Clear();
        else listings.TryRemove(Path.GetFullPath(directory), out _);
    }

    private Listing GetListing(string directory) => listings.GetOrAdd(Path.GetFullPath(directory), key =>
    {
        var entries = inner.List(key);
        var folded = new Dictionary<string, FileSystemEntry>(StringComparer.Ordinal);
        foreach (var entry in entries) folded[entry.Name.ToLowerInvariant()] = entry;
        return new Listing(entries, folded);
    });
}
