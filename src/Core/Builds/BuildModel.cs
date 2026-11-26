using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;
using WearableDistributor.Assignments;
using WearableDistributor.Spid;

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
public sealed class Build : IJsonOnDeserializing, IJsonOnDeserialized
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

    private bool? winsOverOtherMods = true;
    /// <summary>
    /// True (the default for new builds): the file names sort so that SPID checks this build's lines before other mods'
    /// (<c>!SSPG_…</c> for SPID 7.2+, <c>~SSPG_…</c> for 6.x, where the last file wins). False keeps <c>SSPG_…</c>, so mods
    /// whose names sort earlier win. Builds saved before this option existed read as false, so their file names stay.
    /// Changing it after a save renames the files on the next save (the old files are removed through the backup transaction).
    /// </summary>
    public bool WinsOverOtherMods { get => winsOverOtherMods ?? true; set => winsOverOtherMods = value; }

    void IJsonOnDeserializing.OnDeserializing() => winsOverOtherMods = null;
    void IJsonOnDeserialized.OnDeserialized() => winsOverOtherMods ??= LastPatch is null;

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
    /// <summary>'!' (0x21) sorts before digits, '_' and letters: first in SPID 7.2+'s A→Z, case-sensitive file order.</summary>
    public const string FirstPrefix = "!";
    /// <summary>'~' (0x7E) sorts after letters of both cases: last in A→Z order, so first in SPID 6.x's Z→A order.</summary>
    public const string LastPrefix = "~";
    private const string ManifestSuffix = ".manifest.json";

    /// <summary>The character before <c>SSPG_</c>: empty, <see cref="FirstPrefix"/> or <see cref="LastPrefix"/>.</summary>
    public string Lead => Legacy || Manifest.Length == 0 || Manifest[0] is not ('!' or '~') ? "" : Manifest[..1];

    public static BuildFileNames For(Build build) => build.IsLegacy
        ? new(PatchGenerator.OutputPluginName, PatchGenerator.OutputIniName, PatchGenerator.ManifestName, true)
        : For(build.Priority, build.Slug, LeadFor(build.WinsOverOtherMods, build.SpidTarget.ToOptions().CrossFileOrder));

    public static BuildFileNames For(int priority, string slug) => For(priority, slug, "");

    public static BuildFileNames For(int priority, string slug, string lead)
    {
        var prefix = $"{lead}SSPG_{Math.Clamp(priority, 0, 99):D2}_{slug}";
        return new(prefix + ".esp", prefix + "_DISTR.ini", prefix + ManifestSuffix, false);
    }

    /// <summary>
    /// The lead character that makes our file win against other mods: SPID 7.2+ checks files A→Z and the first line
    /// wins, so sort first ('!'); SPID 6.x checks Z→A (the last file wins), so sort last ('~'). Empty when not wanted.
    /// </summary>
    public static string LeadFor(bool winsOverOtherMods, SpidCrossFileOrder order) =>
        !winsOverOtherMods ? "" : order == SpidCrossFileOrder.ZtoA ? LastPrefix : FirstPrefix;

    /// <summary>The names the build was last written with (from <see cref="Build.LastPatch"/>) when they differ from the current ones.</summary>
    public static BuildFileNames? Previous(Build build)
    {
        if (build.IsLegacy || build.LastPatch is not { ManifestPath.Length: > 0 } last) return null;
        var name = Path.GetFileName(last.ManifestPath.Replace('\\', '/'));
        if (!name.EndsWith(ManifestSuffix, StringComparison.OrdinalIgnoreCase) || !IsBuildFile(name)) return null;
        var prefix = name[..^ManifestSuffix.Length];
        var names = new BuildFileNames(prefix + ".esp", prefix + "_DISTR.ini", prefix + ManifestSuffix, false);
        return names == build.Files ? null : names;
    }

    /// <summary>The build's own <c>_DISTR.ini</c> names (current and last written), left out of "other mods".</summary>
    public static IReadOnlyList<string> OwnIniNames(Build build) =>
        Previous(build) is { } previous ? [build.Files.Ini, previous.Ini] : [build.Files.Ini];

    /// <summary>True when <paramref name="path"/> (any folder) is one of the build's own <c>_DISTR.ini</c> files.</summary>
    public static bool IsOwnIni(Build build, string path)
    {
        var name = Path.GetFileName(path.Replace('\\', '/'));
        return OwnIniNames(build).Any(n => n.Equals(name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>True for a name this app writes for a new-style build (used by the output allow-list).</summary>
    public static bool IsBuildFile(string relativePath)
    {
        var path = relativePath.Replace('\\', '/');
        return System.Text.RegularExpressions.Regex.IsMatch(path, @"^[!~]?SSPG_\d{2}_[A-Za-z0-9]{1,32}(\.esp|_DISTR\.ini|\.manifest\.json)$")
            || System.Text.RegularExpressions.Regex.IsMatch(path, @"^Scripts/SSPG_[A-Za-z0-9_]{1,64}\.pex$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    }
}
