using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;
using WearableDistributor.Assignments;

namespace WearableDistributor.Builds;

public sealed class Mo2ProfileLink
{
    /// <summary>MO2 instance folder (or instance name).</summary>
    public string Instance { get; set; } = "";
    public string Profile { get; set; } = "";
}

/// <summary>What was written the last time this build was saved.</summary>
public sealed class LastPatchInfo
{
    public string ManifestPath { get; set; } = "";
    public string LoadOrderFingerprint { get; set; } = "";
    /// <summary>Informational only.</summary>
    public DateTime? GeneratedAtUtc { get; set; }
}

/// <summary>A play-through set-up = one output mod folder (PLAN §3.1).</summary>
public sealed class Build
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    public string Name { get; set; } = "My Build";
    /// <summary>File-name part: "My Build" → "MyBuild". Frozen once a patch was written so file names never change.</summary>
    public string Slug { get; set; } = "MyBuild";
    public string OutputFolder { get; set; } = "";
    public Mo2ProfileLink? Mo2ProfileLink { get; set; }
    /// <summary>0–99. Lower = applied first (SPID first-wins); it is the file-name prefix.</summary>
    public int Priority { get; set; } = 10;
    public SpidTarget SpidTarget { get; set; } = new();
    public List<Assignment> Assignments { get; set; } = [];
    public LastPatchInfo? LastPatch { get; set; }
    /// <summary>Add the inventory reset tool (quest + power) to the build's plugin.</summary>
    public bool IncludeResetTool { get; set; }
    /// <summary>Migrated from schema ≤ 7: keeps the legacy file names and the existing generator.</summary>
    public bool IsLegacy { get; set; }

    [JsonIgnore] public IEnumerable<Assignment> ActiveAssignments => Assignments.Where(a => a.Enabled).OrderBy(a => a.Order).ThenBy(a => Assignments.IndexOf(a));
    [JsonIgnore] public BuildFileNames Files => BuildFileNames.For(this);

    /// <summary>"My Build" → "MyBuild"; letters and digits only, at most 32 characters, never empty.</summary>
    public static string MakeSlug(string name)
    {
        var builder = new StringBuilder();
        var upper = true;
        foreach (var ch in (name ?? "").Normalize(NormalizationForm.FormD))
        {
            if (char.IsAsciiLetterOrDigit(ch)) { builder.Append(upper ? char.ToUpperInvariant(ch) : ch); upper = false; }
            else if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) upper = true;
            if (builder.Length >= 32) break;
        }
        return builder.Length == 0 ? "Build" : builder.ToString();
    }
}

/// <summary>Output file names of a build (PLAN §3.3).</summary>
public sealed record BuildFileNames(string Plugin, string Ini, string Manifest, bool Legacy)
{
    public const string ScriptsFolder = "Scripts";

    public static BuildFileNames For(Build build) => build.IsLegacy
        ? new(PatchGenerator.OutputPluginName, PatchGenerator.OutputIniName, PatchGenerator.ManifestName, true)
        : For(build.Priority, build.Slug);

    public static BuildFileNames For(int priority, string slug)
    {
        var prefix = $"SSPG_{Math.Clamp(priority, 0, 99):D2}_{slug}";
        return new(prefix + ".esp", prefix + "_DISTR.ini", prefix + ".manifest.json", false);
    }

    /// <summary>True for a name this app writes for a new-style build (used by the output allow-list).</summary>
    public static bool IsBuildFile(string relativePath)
    {
        var path = relativePath.Replace('\\', '/');
        return System.Text.RegularExpressions.Regex.IsMatch(path, @"^SSPG_\d{2}_[A-Za-z0-9]{1,32}(\.esp|_DISTR\.ini|\.manifest\.json)$")
            || System.Text.RegularExpressions.Regex.IsMatch(path, @"^Scripts/SSPG_[A-Za-z0-9_]{1,64}\.pex$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    }
}
