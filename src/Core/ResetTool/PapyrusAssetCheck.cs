using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WearableDistributor.ResetTool;

/// <summary>One script entry of papyrus/hashes.json.</summary>
public sealed record PapyrusScriptHash
{
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    /// <summary>Path of the .psc relative to the papyrus folder.</summary>
    [JsonPropertyName("source")] public string Source { get; init; } = "";
    /// <summary>Hash of the current .psc (see <see cref="PapyrusAssetCheck.HashText"/>).</summary>
    [JsonPropertyName("sourceSha256")] public string SourceSha256 { get; init; } = "";
    /// <summary>Path of the release .pex relative to the papyrus folder.</summary>
    [JsonPropertyName("pex")] public string Pex { get; init; } = "";
    /// <summary>Hash of the .psc the release .pex was compiled from; null until compiled on Windows.</summary>
    [JsonPropertyName("compiledFromSha256")] public string? CompiledFromSha256 { get; init; }
    /// <summary>Hash of the release .pex bytes; null until compiled on Windows.</summary>
    [JsonPropertyName("pexSha256")] public string? PexSha256 { get; init; }
    [JsonPropertyName("compiler")] public string? Compiler { get; init; }
}

/// <summary>The papyrus/hashes.json manifest.</summary>
public sealed record PapyrusHashManifest
{
    [JsonPropertyName("schemaVersion")] public int SchemaVersion { get; init; } = 1;
    [JsonPropertyName("hashAlgorithm")] public string HashAlgorithm { get; init; } = PapyrusAssetCheck.HashAlgorithmDescription;
    [JsonPropertyName("scripts")] public List<PapyrusScriptHash> Scripts { get; init; } = [];
}

public enum PapyrusAssetState
{
    /// <summary>The .pex exists and was compiled from the current .psc.</summary>
    UpToDate,
    /// <summary>The .psc listed in the manifest is missing.</summary>
    SourceMissing,
    /// <summary>The .psc changed but hashes.json was not updated.</summary>
    ManifestOutdated,
    /// <summary>No release .pex was compiled yet (needs the Creation Kit compiler on Windows).</summary>
    NotCompiled,
    /// <summary>The .pex file is missing although the manifest says it was compiled.</summary>
    PexMissing,
    /// <summary>The .pex was compiled from an older .psc.</summary>
    PexStale,
    /// <summary>The .pex bytes differ from the ones recorded at compile time.</summary>
    PexMismatch,
    /// <summary>The .pex file is older than its .psc on disk.</summary>
    PexOlderThanSource,
}

public sealed record PapyrusAssetFinding(string Script, PapyrusAssetState State, string Message)
{
    public bool IsProblem => State != PapyrusAssetState.UpToDate;
}

/// <summary>
/// Detects shipped .pex files that do not belong to the current .psc sources. The .pex files can only be compiled
/// on Windows (Creation Kit PapyrusCompiler.exe), so the compile step records the source hash it compiled from in
/// papyrus/hashes.json; this check compares that record with the files on disk.
/// </summary>
public static class PapyrusAssetCheck
{
    public const string ManifestFileName = "hashes.json";
    public const string HashAlgorithmDescription = "SHA-256 (lowercase hex); .psc text is hashed with CRLF converted to LF, .pex bytes as they are";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    /// <summary>Hash of a script's text, independent of the line endings Git checked out.</summary>
    public static string HashText(byte[] content)
    {
        var text = Encoding.UTF8.GetString(content).Replace("\r\n", "\n", StringComparison.Ordinal);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    public static string HashBytes(byte[] content) => Convert.ToHexStringLower(SHA256.HashData(content));

    public static PapyrusHashManifest ReadManifest(string papyrusRoot)
    {
        var path = Path.Combine(papyrusRoot, ManifestFileName);
        return JsonSerializer.Deserialize<PapyrusHashManifest>(File.ReadAllText(path), JsonOptions)
            ?? throw new InvalidDataException($"{path} is empty.");
    }

    public static void WriteManifest(string papyrusRoot, PapyrusHashManifest manifest)
    {
        var json = JsonSerializer.Serialize(manifest, JsonOptions).Replace("\r\n", "\n", StringComparison.Ordinal) + "\n";
        File.WriteAllText(Path.Combine(papyrusRoot, ManifestFileName), json, new UTF8Encoding(false));
    }

    /// <summary>
    /// Builds a manifest for every .psc in <paramref name="sourceDirectory"/>. With <paramref name="recordCompiledPex"/>
    /// (the Windows release step, right after compiling) the existing .pex files are recorded as compiled from the
    /// current sources; otherwise compile records are carried over from <paramref name="previous"/>.
    /// </summary>
    public static PapyrusHashManifest CreateManifest(string papyrusRoot, string sourceDirectory = "source", string pexDirectory = "pex",
        bool recordCompiledPex = false, string? compiler = null, PapyrusHashManifest? previous = null)
    {
        var scripts = new List<PapyrusScriptHash>();
        foreach (var psc in Directory.GetFiles(Path.Combine(papyrusRoot, sourceDirectory), "*.psc").Order(StringComparer.Ordinal))
        {
            var name = Path.GetFileNameWithoutExtension(psc);
            var sourceHash = HashText(File.ReadAllBytes(psc));
            var pexRelative = $"{pexDirectory}/{name}.pex";
            var pexPath = Path.Combine(papyrusRoot, pexDirectory, name + ".pex");
            var old = previous?.Scripts.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            var entry = new PapyrusScriptHash
            {
                Name = name,
                Source = $"{sourceDirectory}/{name}.psc",
                SourceSha256 = sourceHash,
                Pex = pexRelative,
                CompiledFromSha256 = old?.CompiledFromSha256,
                PexSha256 = old?.PexSha256,
                Compiler = old?.Compiler,
            };
            if (recordCompiledPex && File.Exists(pexPath))
                entry = entry with { CompiledFromSha256 = sourceHash, PexSha256 = HashBytes(File.ReadAllBytes(pexPath)), Compiler = compiler };
            scripts.Add(entry);
        }
        return new PapyrusHashManifest { Scripts = scripts };
    }

    /// <summary>Checks every script in papyrus/hashes.json against the files on disk.</summary>
    public static IReadOnlyList<PapyrusAssetFinding> Check(string papyrusRoot) => Check(papyrusRoot, ReadManifest(papyrusRoot));

    public static IReadOnlyList<PapyrusAssetFinding> Check(string papyrusRoot, PapyrusHashManifest manifest)
    {
        var findings = new List<PapyrusAssetFinding>();
        foreach (var script in manifest.Scripts)
            findings.Add(CheckScript(papyrusRoot, script));
        return findings;
    }

    private static PapyrusAssetFinding CheckScript(string root, PapyrusScriptHash script)
    {
        var pscPath = Path.Combine(root, script.Source);
        var pexPath = Path.Combine(root, script.Pex);
        if (!File.Exists(pscPath))
            return new(script.Name, PapyrusAssetState.SourceMissing, $"{script.Source} is missing.");

        var currentHash = HashText(File.ReadAllBytes(pscPath));
        if (!currentHash.Equals(script.SourceSha256, StringComparison.OrdinalIgnoreCase))
            return new(script.Name, PapyrusAssetState.ManifestOutdated,
                $"{script.Source} changed after {ManifestFileName} was written. Update the manifest and recompile {script.Name}.pex on Windows.");

        if (string.IsNullOrEmpty(script.CompiledFromSha256) || string.IsNullOrEmpty(script.PexSha256))
            return new(script.Name, PapyrusAssetState.NotCompiled,
                $"{script.Name}.pex has not been compiled yet. Compile it on Windows with the Creation Kit compiler.");

        if (!File.Exists(pexPath))
            return new(script.Name, PapyrusAssetState.PexMissing, $"{script.Pex} is missing.");

        if (!script.CompiledFromSha256.Equals(currentHash, StringComparison.OrdinalIgnoreCase))
            return new(script.Name, PapyrusAssetState.PexStale,
                $"{script.Pex} was compiled from an older {script.Name}.psc. Recompile it on Windows.");

        if (!HashBytes(File.ReadAllBytes(pexPath)).Equals(script.PexSha256, StringComparison.OrdinalIgnoreCase))
            return new(script.Name, PapyrusAssetState.PexMismatch,
                $"{script.Pex} does not match the file recorded at compile time.");

        if (File.GetLastWriteTimeUtc(pexPath) < File.GetLastWriteTimeUtc(pscPath))
            return new(script.Name, PapyrusAssetState.PexOlderThanSource,
                $"{script.Pex} is older than {script.Source}. Recompile it on Windows to be sure it is current.");

        return new(script.Name, PapyrusAssetState.UpToDate, $"{script.Pex} is up to date.");
    }
}
