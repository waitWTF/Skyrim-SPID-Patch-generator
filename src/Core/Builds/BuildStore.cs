using System.Text.Json;
using System.Text.Json.Serialization;
using WearableDistributor.Assignments;
using WearableDistributor.Migration;

namespace WearableDistributor.Builds;

/// <summary>The <c>.sspgbuild.json</c> export format.</summary>
public sealed class BuildExportFile
{
    public string Format { get; set; } = BuildStore.ExportFormat;
    public int Schema { get; set; } = SchemaVersions.Builds;
    public string AppVersion { get; set; } = BuildInfo.Label;
    public Build Build { get; set; } = new();
}

/// <summary>
/// Holds the builds (play-through set-ups) and their assignments in settings schema 8: create, switch, clone,
/// rename, delete, export/import, link an MO2 profile and set priorities. Every change is saved atomically through
/// <see cref="PreferencesService"/> (which keeps <c>settings.json.bak</c>). Settings from a newer app are read-only.
/// </summary>
public sealed class BuildStore
{
    public const string ExportFormat = "sspg-build";
    public const string ExportExtension = ".sspgbuild.json";
    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true, PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private BuildStore(string path, AppPreferences preferences, bool readOnly, MigrationResult? migration)
    {
        SettingsPath = path; Preferences = preferences; IsReadOnly = readOnly; Migration = migration;
    }

    public string SettingsPath { get; }
    public AppPreferences Preferences { get; }
    /// <summary>True when the settings come from a newer app (schema &gt; 8): nothing is saved.</summary>
    public bool IsReadOnly { get; }
    public MigrationResult? Migration { get; }
    public IReadOnlyList<Build> Builds => Preferences.Builds;
    public Build? Active => Preferences.Builds.FirstOrDefault(b => b.Id == Preferences.ActiveBuildId) ?? Preferences.Builds.FirstOrDefault();

    /// <summary>Opens (and if needed migrates) the settings file.</summary>
    public static BuildStore Open(string settingsPath)
    {
        var migration = SettingsMigration.LoadAndMigrate(settingsPath);
        return new BuildStore(settingsPath, migration.Preferences, migration.ReadOnly, migration);
    }

    /// <summary>Wraps already-loaded settings (tests, the UI session).</summary>
    public static BuildStore For(string settingsPath, AppPreferences preferences, bool readOnly = false) => new(settingsPath, preferences, readOnly, null);

    public Build Find(string id) => Preferences.Builds.FirstOrDefault(b => b.Id == id) ?? throw new KeyNotFoundException(Loc.T("That build no longer exists."));

    public Build Create(string name, string outputFolder = "", int? priority = null)
    {
        var build = new Build { Name = CleanName(name), OutputFolder = outputFolder.Trim(), Priority = priority ?? NextPriority() };
        build.Slug = UniqueSlug(Build.MakeSlug(build.Name), build);
        Preferences.Builds.Add(build);
        if (Preferences.Builds.Count == 1) Preferences.ActiveBuildId = build.Id;
        Save();
        return build;
    }

    public void Switch(string id) { Find(id); Preferences.ActiveBuildId = id; Save(); }

    public Build Clone(string id, string? newName = null)
    {
        var source = Find(id);
        var copy = Copy(source);
        copy.Id = Guid.NewGuid().ToString("N")[..12];
        copy.Name = CleanName(newName ?? Loc.F($"{source.Name} (copy)"));
        copy.IsLegacy = false;
        copy.LastPatch = null;
        copy.Slug = UniqueSlug(Build.MakeSlug(copy.Name), copy);
        foreach (var assignment in copy.Assignments) assignment.Id = Assignment.NewId();
        Preferences.Builds.Add(copy);
        Save();
        return copy;
    }

    /// <summary>Renames a build. The file names only follow while nothing has been written yet.</summary>
    public void Rename(string id, string name)
    {
        var build = Find(id);
        build.Name = CleanName(name);
        if (build.LastPatch is null && !build.IsLegacy) build.Slug = UniqueSlug(Build.MakeSlug(build.Name), build);
        Save();
    }

    /// <summary>Removes the build from the list. Its output folder is left untouched.</summary>
    public void Delete(string id)
    {
        var build = Find(id);
        Preferences.Builds.Remove(build);
        if (Preferences.ActiveBuildId == id) Preferences.ActiveBuildId = Preferences.Builds.FirstOrDefault()?.Id ?? "";
        Save();
    }

    public void SetPriority(string id, int priority)
    {
        var build = Find(id);
        if (priority is < 0 or > 99) throw new ArgumentOutOfRangeException(nameof(priority), Loc.T("Choose a priority from 0 to 99."));
        if (build.LastPatch is not null && build.Priority != priority && !build.IsLegacy)
            throw new InvalidOperationException(Loc.T("This build was already saved to its folder. Its priority is part of the file names, so clone it to use another priority."));
        build.Priority = priority;
        Save();
    }

    /// <summary>
    /// Turns "my rules win over other mods" on or off. After a save this renames the build's files on the next save
    /// (the plan lists the old files as removed and the new ones as added; a backup is made first).
    /// </summary>
    public void SetWinsOverOtherMods(string id, bool wins)
    {
        var build = Find(id);
        build.WinsOverOtherMods = wins;
        Save();
    }

    /// <summary>Applies a one-click overlap choice to the build and saves. Returns false when it no longer applies.</summary>
    public bool ApplyOverlapChoice(string id, OverlapChoice choice)
    {
        var build = Find(id);
        if (!AssignmentCompiler.ApplyOverlapChoice(build, choice)) return false;
        Save();
        return true;
    }

    public void LinkProfile(string id, string instance, string profile)
    {
        var build = Find(id);
        build.Mo2ProfileLink = string.IsNullOrWhiteSpace(profile) ? null : new Mo2ProfileLink { Instance = instance.Trim(), Profile = profile.Trim() };
        Save();
    }

    /// <summary>Replaces a build with an edited copy (same id).</summary>
    public void Update(Build build)
    {
        var index = Preferences.Builds.FindIndex(b => b.Id == build.Id);
        if (index < 0) throw new KeyNotFoundException(Loc.T("That build no longer exists."));
        NormalizeBuild(build);
        Preferences.Builds[index] = build;
        Save();
    }

    public void Export(string id, string path)
    {
        var build = Copy(Find(id));
        build.LastPatch = null;
        var full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        var temp = full + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(new BuildExportFile { Build = build }, JsonOptions));
        File.Move(temp, full, true);
    }

    public static Build ReadExport(string path)
    {
        var file = JsonSerializer.Deserialize<BuildExportFile>(File.ReadAllText(path), JsonOptions)
            ?? throw new InvalidDataException(Loc.T("The build file is empty."));
        if (file.Format != ExportFormat) throw new InvalidDataException(Loc.T("This is not a Skyrim SPID Patch Generator build file."));
        if (file.Schema > SchemaVersions.Builds) throw new InvalidDataException(Loc.T("This build was made by a newer app. Update Skyrim SPID Patch Generator to open it."));
        NormalizeBuild(file.Build);
        return file.Build;
    }

    public static void WriteExport(Build build, string path)
    {
        var copy = Copy(build); copy.LastPatch = null;
        File.WriteAllText(path, JsonSerializer.Serialize(new BuildExportFile { Build = copy }, JsonOptions));
    }

    /// <summary>Imports a build as a new one (new id, unique file names, nothing written yet).</summary>
    public Build Import(string path, string? outputFolder = null)
    {
        var build = ReadExport(path);
        build.Id = Guid.NewGuid().ToString("N")[..12];
        build.LastPatch = null;
        build.IsLegacy = false;
        if (outputFolder is not null) build.OutputFolder = outputFolder;
        build.Slug = UniqueSlug(Build.MakeSlug(build.Slug.Length > 0 ? build.Slug : build.Name), build);
        Preferences.Builds.Add(build);
        Save();
        return build;
    }

    public void Save()
    {
        if (IsReadOnly) throw new InvalidOperationException(Loc.T("These settings were made by a newer version of the app, so they are read-only here."));
        PreferencesService.Save(SettingsPath, Preferences);
    }

    /// <summary>Fills defaults and clamps values after reading JSON.</summary>
    public static void NormalizeBuild(Build build)
    {
        build.Id = string.IsNullOrWhiteSpace(build.Id) ? Guid.NewGuid().ToString("N")[..12] : build.Id.Trim();
        build.Name = CleanName(build.Name);
        build.Slug = Build.MakeSlug(string.IsNullOrWhiteSpace(build.Slug) ? build.Name : build.Slug);
        build.OutputFolder = (build.OutputFolder ?? "").Trim();
        build.Priority = Math.Clamp(build.Priority, 0, 99);
        build.SpidTarget ??= new SpidTarget();
        build.Assignments = (build.Assignments ?? []).Where(a => a is not null).ToList();
        foreach (var a in build.Assignments)
        {
            a.Id = string.IsNullOrWhiteSpace(a.Id) ? Assignment.NewId() : a.Id;
            a.Name ??= "";
            a.Who ??= new TargetSpec();
            a.Who.Categories ??= []; a.Who.UniqueNpcs ??= []; a.Who.Exclude ??= new ExclusionSpec(); a.Who.Exclude.Custom ??= [];
            a.Who.ExcludedRaces ??= []; a.Who.LegacyAudiences ??= [];
            a.Extras ??= []; a.IgnoredWarnings ??= []; a.Fixes ??= [];
            if (a.Sometimes is { } s)
            {
                s.Entries = (s.Entries ?? []).Where(e => e?.Outfit is not null).ToList();
                foreach (var e in s.Entries) e.Share = Math.Clamp(e.Share, 0, 100);
                s.KeepOriginalShare = Math.Clamp(s.KeepOriginalShare, 0, 100);
            }
            foreach (var e in a.Extras) e.Chance = Math.Clamp(e.Chance, 0, 100);
        }
    }

    private int NextPriority() => Preferences.Builds.Where(b => !b.IsLegacy).Select(b => b.Priority + 10).DefaultIfEmpty(10).Max() is var p && p > 99 ? 99 : p;

    private string UniqueSlug(string slug, Build self)
    {
        var candidate = slug; var n = 2;
        while (Preferences.Builds.Any(b => !ReferenceEquals(b, self) && b.Slug.Equals(candidate, StringComparison.OrdinalIgnoreCase)))
            candidate = slug[..Math.Min(slug.Length, 29)] + n++;
        return candidate;
    }

    private static string CleanName(string? name)
    {
        var clean = (name ?? "").Trim().Replace('\r', ' ').Replace('\n', ' ');
        if (clean.Length > 80) clean = clean[..80];
        return clean.Length == 0 ? "My Build" : clean;
    }

    internal static Build Copy(Build build) => JsonSerializer.Deserialize<Build>(JsonSerializer.Serialize(build, JsonOptions), JsonOptions)!;
}
