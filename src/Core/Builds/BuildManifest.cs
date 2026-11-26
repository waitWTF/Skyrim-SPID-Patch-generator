using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WearableDistributor.Builds;

public sealed class ManifestFile
{
    public string Path { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public long SizeBytes { get; set; }
}

public sealed class ManifestAssignment
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Hash of the compiled lines.</summary>
    public string Hash { get; set; } = "";
    /// <summary>Line range counted from the managed marker line (= 1), so hand-written lines above it don't shift it.</summary>
    public int FirstLine { get; set; }
    public int LastLine { get; set; }
}

/// <summary>Manifest v8 (PLAN §3.2), written beside a build's files as <c>SSPG_&lt;prio&gt;_&lt;Slug&gt;.manifest.json</c>.</summary>
public sealed class BuildManifest
{
    public const string FormatName = "sspg-build-manifest";
    public string Format { get; set; } = FormatName;
    public int Schema { get; set; } = SchemaVersions.Builds;
    public string AppVersion { get; set; } = "";
    public string BuildId { get; set; } = "";
    public string BuildName { get; set; } = "";
    public string SpidVersion { get; set; } = "";
    /// <summary>Informational only: excluded from every comparison.</summary>
    public DateTime? GeneratedAtUtc { get; set; }
    public string LoadOrderFingerprint { get; set; } = "";
    public List<ManifestFile> Files { get; set; } = [];
    public List<ManifestAssignment> Assignments { get; set; } = [];
    /// <summary>EditorID → local FormID of every record in the build's plugin, so IDs never change between saves.</summary>
    public SortedDictionary<string, uint> RecordIds { get; set; } = new(StringComparer.Ordinal);
    /// <summary>Short hashes of every line this app wrote into the INI (to tell hand-written lines apart when merging).</summary>
    public List<string> IniLineHashes { get; set; } = [];

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public byte[] ToBytes() => Encoding.UTF8.GetBytes(JsonSerializer.Serialize(this, JsonOptions).Replace("\r\n", "\n") + "\n");

    public static BuildManifest? TryRead(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var manifest = JsonSerializer.Deserialize<BuildManifest>(File.ReadAllText(path), JsonOptions);
            return manifest?.Format == FormatName ? manifest : null;
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The manifest without its timestamp, for "did anything change?".</summary>
    public string ComparableText()
    {
        var at = GeneratedAtUtc; GeneratedAtUtc = null;
        try { return Encoding.UTF8.GetString(ToBytes()); } finally { GeneratedAtUtc = at; }
    }

    public ManifestFile? FileFor(string relativePath) => Files.FirstOrDefault(f => f.Path.Equals(relativePath, StringComparison.OrdinalIgnoreCase));

    public static string Sha256(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    public static string LineHash(string line) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(line.Trim())))[..10];
}
