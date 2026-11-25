using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace WearableDistributor;

/// <summary>
/// Load-order fingerprint (03 §6.3): SHA-256 over the profile files (modlist, plugins, loadorder), <c>Skyrim.ccc</c>,
/// the Vortex manifest, the layer order, and (relative path, size, mtime) of every winning root plugin and
/// <c>*_DISTR.ini</c>. Root listings are re-read on every call, so new, removed or touched files change it
/// without rebuilding the whole virtual Data.
/// </summary>
public static class LoadOrderFingerprint
{
    public static string Compute(VirtualDataView view, IFileSystem? fileSystem = null)
    {
        fileSystem ??= FileSystem.Current;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Add(string text) => hash.AppendData(Encoding.UTF8.GetBytes(text + "\n"));
        Add("sspg-fingerprint/1");
        foreach (var path in view.ProfileFiles.Append(view.VortexManifestPath).Where(path => path.Length > 0).Distinct())
        {
            Add("file:" + Path.GetFileName(path));
            if (fileSystem.TryReadText(path) is { } text) Add(text); else Add("<missing>");
        }
        var winners = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var layer in view.Layers)
        {
            Add("layer:" + layer.Name);
            foreach (var entry in fileSystem.List(layer.Path))
            {
                if (entry.IsDirectory || entry.Name.EndsWith(".mohidden", StringComparison.OrdinalIgnoreCase)) continue;
                var extension = Path.GetExtension(entry.Name).ToLowerInvariant();
                if (extension is not (".esp" or ".esm" or ".esl") && !DistrIndex.IsDistrFile(entry.Name)) continue;
                winners[entry.Name.ToLowerInvariant()] = $"{layer.Index}|{entry.Length}|{entry.LastWriteUtc.Ticks}";
            }
        }
        foreach (var (name, value) in winners) Add(name + "|" + value);
        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    /// <summary>True when the setup changed since <paramref name="previousFingerprint"/> (or there is none).</summary>
    public static bool HasChanged(string? previousFingerprint, VirtualDataView view, IFileSystem? fileSystem = null)
        => string.IsNullOrEmpty(previousFingerprint) || !previousFingerprint.Equals(Compute(view, fileSystem), StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Stores serialisable scan results (JSON) keyed by the load-order fingerprint, in the per-user data folder
/// (<see cref="PlatformPaths.CacheRoot"/>). Never writes next to the game. Corrupt entries read as a miss.
/// </summary>
public sealed class ScanCache(string? directory = null)
{
    public const int Schema = 1;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    public string Directory { get; } = directory ?? PlatformPaths.CacheRoot;

    private sealed record Envelope<T>(int Schema, string Fingerprint, string SetupId, DateTime SavedUtc, T Payload);

    public void Save<T>(string fingerprint, T value, string setupId = "")
    {
        if (string.IsNullOrWhiteSpace(fingerprint)) throw new ArgumentException("A fingerprint is required.", nameof(fingerprint));
        System.IO.Directory.CreateDirectory(Directory);
        WriteAtomic(EntryPath(fingerprint), JsonSerializer.Serialize(new Envelope<T>(Schema, fingerprint, setupId, DateTime.UtcNow, value), Json));
        if (setupId.Length > 0)
        {
            System.IO.Directory.CreateDirectory(Path.Combine(Directory, "setups"));
            WriteAtomic(SetupPath(setupId), fingerprint);
        }
    }

    public bool TryLoad<T>(string fingerprint, out T? value)
    {
        value = default;
        var path = EntryPath(fingerprint);
        try
        {
            if (!File.Exists(path)) return false;
            var envelope = JsonSerializer.Deserialize<Envelope<T>>(File.ReadAllText(path), Json);
            if (envelope is null || envelope.Schema != Schema || !envelope.Fingerprint.Equals(fingerprint, StringComparison.OrdinalIgnoreCase)) return false;
            value = envelope.Payload;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            Diagnostics.Write(DiagnosticEvent.PreferencesLoadFailed, ex, DiagnosticLevel.Warning);
            return false;
        }
    }

    /// <summary>The fingerprint last saved for a setup (<see cref="GameSetupCandidate.Id"/>), or null.</summary>
    public string? LastFingerprint(string setupId)
    {
        try { return File.Exists(SetupPath(setupId)) ? File.ReadAllText(SetupPath(setupId)).Trim() : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>"Your mods changed since the last save": compares <paramref name="previousFingerprint"/> with the current state.</summary>
    public bool HasChanged(string? previousFingerprint, VirtualDataView view, IFileSystem? fileSystem = null)
        => LoadOrderFingerprint.HasChanged(previousFingerprint, view, fileSystem);

    /// <summary>Same, using the fingerprint last saved for <paramref name="setupId"/>.</summary>
    public bool HasChangedSinceLastSave(string setupId, VirtualDataView view, IFileSystem? fileSystem = null)
        => HasChanged(LastFingerprint(setupId), view, fileSystem);

    /// <summary>Keeps the newest <paramref name="keep"/> entries.</summary>
    public int Prune(int keep = 20)
    {
        try
        {
            if (!System.IO.Directory.Exists(Directory)) return 0;
            var stale = new DirectoryInfo(Directory).GetFiles("*.json").OrderByDescending(file => file.LastWriteTimeUtc).Skip(keep).ToList();
            foreach (var file in stale) file.Delete();
            return stale.Count;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return 0; }
    }

    private string EntryPath(string fingerprint) => Path.Combine(Directory, Sanitize(fingerprint) + ".json");
    private string SetupPath(string setupId) => Path.Combine(Directory, "setups", Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(setupId)))[..32].ToLowerInvariant() + ".txt");

    private static string Sanitize(string fingerprint)
    {
        var clean = new string(fingerprint.Where(char.IsAsciiLetterOrDigit).ToArray()).ToLowerInvariant();
        return clean.Length is > 0 and <= 64 ? clean : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(fingerprint))).ToLowerInvariant();
    }

    private static void WriteAtomic(string path, string content)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        File.WriteAllText(temp, content);
        File.Move(temp, path, overwrite: true);
    }
}
