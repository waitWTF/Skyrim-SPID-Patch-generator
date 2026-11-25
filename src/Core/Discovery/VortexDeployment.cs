using System.Text.Json;

namespace WearableDistributor;

/// <summary>One deployed file: <c>Data/&lt;RelativePath&gt;</c> came from the staging folder <c>Source</c>.</summary>
public sealed record VortexDeployedFile(string RelativePath, string Source, long Time, IReadOnlyList<string> Merged);

/// <summary>
/// <c>Data/vortex.deployment.json</c> (Vortex <c>IDeploymentManifest</c>, 03 §2.2). Vortex already resolved conflicts,
/// so the manifest lists only winners. It "may be missing or outdated": callers compare <c>Time</c> with the file.
/// </summary>
public sealed record VortexDeployment(string ManifestPath, string GameId, string StagingPath, string DeploymentMethod, long DeploymentTime, IReadOnlyList<VortexDeployedFile> Files)
{
    public const string FileName = "vortex.deployment.json";

    public bool IsSkyrimSpecialEdition => GameId.Length == 0 || GameId.Equals("skyrimse", StringComparison.OrdinalIgnoreCase);

    /// <summary>Distinct staging folders (≈ deployed mods).</summary>
    public int ModCount => Files.Select(file => file.Source).Where(source => source.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Count();

    public static string? Find(IFileSystem fileSystem, string dataPath)
        => fileSystem.ResolveCaseInsensitive(dataPath, FileName) is { } path && fileSystem.FileExists(path) ? path : null;

    public static VortexDeployment? Load(IFileSystem fileSystem, string manifestPath)
    {
        if (fileSystem.TryReadText(manifestPath) is not { } text) return null;
        try { return Parse(text, manifestPath); }
        catch (JsonException ex) { Diagnostics.Write(DiagnosticEvent.IniReadFailed, ex, DiagnosticLevel.Warning); return null; }
    }

    public static VortexDeployment Parse(string json, string manifestPath = "")
    {
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        var root = document.RootElement;
        string Text(JsonElement element, string name) => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";
        long Number(JsonElement element, string name) => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number) ? number : 0;
        var files = new List<VortexDeployedFile>();
        if (root.TryGetProperty("files", out var list) && list.ValueKind == JsonValueKind.Array)
            foreach (var item in list.EnumerateArray())
            {
                var relative = FileSystem.ToInternal(Text(item, "relPath")).TrimStart('/');
                if (relative.Length == 0) continue;
                var merged = item.TryGetProperty("merged", out var m) && m.ValueKind == JsonValueKind.Array
                    ? m.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString() ?? "").ToList() : [];
                files.Add(new VortexDeployedFile(relative, Text(item, "source"), Number(item, "time"), merged));
            }
        return new VortexDeployment(manifestPath, Text(root, "gameId"), Text(root, "stagingPath"), Text(root, "deploymentMethod"), Number(root, "deploymentTime"), files);
    }
}
