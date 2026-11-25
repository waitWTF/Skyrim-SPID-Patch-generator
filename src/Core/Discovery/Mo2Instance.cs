namespace WearableDistributor;

public enum Mo2ModState { Enabled, Disabled, Unmanaged }

/// <summary>One <c>modlist.txt</c> line. <see cref="Priority"/> 0 is the first line, which has the HIGHEST priority.</summary>
public sealed record Mo2ModListEntry(string Name, Mo2ModState State, int Priority)
{
    /// <summary>Separators group mods in MO2's list; they never provide files.</summary>
    public bool IsSeparator => Name.EndsWith("_separator", StringComparison.OrdinalIgnoreCase);

    /// <summary>Separator name as MO2 shows it ("Armor" for <c>Armor_separator</c>).</summary>
    public string DisplayName => IsSeparator ? Name[..^"_separator".Length] : Name;
}

public static class Mo2ModList
{
    /// <summary>
    /// Parses <c>modlist.txt</c>: <c>+</c> enabled, <c>-</c> disabled, <c>*</c> unmanaged (files already in real Data),
    /// no prefix = enabled, <c>#</c> comment. File order is kept (first line = highest priority); the first duplicate wins.
    /// </summary>
    public static IReadOnlyList<Mo2ModListEntry> Parse(string text)
    {
        var result = new List<Mo2ModListEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in (text ?? "").Split('\n'))
        {
            var line = raw.Trim().TrimStart('﻿');
            if (line.Length == 0 || line[0] == '#') continue;
            var state = line[0] switch { '+' => Mo2ModState.Enabled, '-' => Mo2ModState.Disabled, '*' => Mo2ModState.Unmanaged, _ => (Mo2ModState?)null };
            var name = (state is null ? line : line[1..]).Trim();
            if (name.Length == 0 || !seen.Add(name)) continue;
            result.Add(new Mo2ModListEntry(name, state ?? Mo2ModState.Enabled, result.Count));
        }
        return result;
    }

    /// <summary>Enabled, non-separator mods in ascending priority (lowest first), the order layers are applied.</summary>
    public static IEnumerable<Mo2ModListEntry> EnabledAscending(IReadOnlyList<Mo2ModListEntry> entries)
        => entries.Where(entry => entry.State == Mo2ModState.Enabled && !entry.IsSeparator).Reverse();
}

/// <summary>Nexus details from an MO2 <c>meta.ini</c>, or parsed from a Vortex staging folder name.</summary>
public sealed record ModMeta(int? NexusId, string Version, string Url, string InstallationFile)
{
    public string NexusUrl => NexusId is > 0 ? "https://www.nexusmods.com/skyrimspecialedition/mods/" + NexusId : Url;

    public static ModMeta? Read(IFileSystem fileSystem, string modFolder)
    {
        if (fileSystem.ResolveCaseInsensitive(modFolder, "meta.ini") is not { } path || QtSettingsIni.Load(fileSystem, path) is not { } ini) return null;
        int? id = int.TryParse(ini.Get("General", "modid"), out var value) && value > 0 ? value : null;
        return new ModMeta(id, ini.Get("General", "version", ""), ini.Get("General", "url", ""), ini.Get("General", "installationFile", ""));
    }

    /// <summary>Vortex folders are often <c>Name-12345-1-2-1700000000</c> (mod id, version, upload time).</summary>
    public static ModMeta? FromVortexFolderName(string source)
    {
        var match = System.Text.RegularExpressions.Regex.Match(source ?? "", @"-(\d+)-(\d+(?:-\d+)*)-(\d{9,11})$");
        if (!match.Success || !int.TryParse(match.Groups[1].Value, out var id)) return null;
        return new ModMeta(id, match.Groups[2].Value.Replace('-', '.'), "", "");
    }
}

/// <summary>
/// A parsed MO2 instance (<c>ModOrganizer.ini</c>, 03 §1.2): Qt values decoded, <c>%BASE_DIR%</c> expanded, defaults
/// applied, Windows paths translated into the host (Wine prefix) and re-rooted at the ini folder when they do not exist.
/// </summary>
public sealed class Mo2Instance
{
    public required string IniPath { get; init; }
    public required string InstanceFolder { get; init; }
    public required bool IsPortable { get; init; }
    public string InstanceName => Path.GetFileName(InstanceFolder.TrimEnd('/', '\\'));
    public string GameName { get; private init; } = "";
    public string GameEdition { get; private init; } = "";
    public string RawGamePath { get; private init; } = "";
    public string? GameRoot { get; private set; }
    public string BaseDirectory { get; private set; } = "";
    public string ModsDirectory { get; private set; } = "";
    public string ProfilesDirectory { get; private set; } = "";
    public string OverwriteDirectory { get; private set; } = "";
    public string SelectedProfile { get; private init; } = "";
    public string ProfileName { get; private set; } = "";
    public string ProfileDirectory { get; private set; } = "";
    public IReadOnlyList<string> Profiles { get; private set; } = [];
    public WinePrefix? Prefix { get; private init; }
    public bool ReRooted { get; private set; }
    public List<string> Warnings { get; } = [];
    public List<string> Evidence { get; } = [];

    public bool IsSkyrimSpecialEdition => GameName.Length == 0 || GameName.Contains("Skyrim Special Edition", StringComparison.OrdinalIgnoreCase);

    public string ModListPath => ProfileDirectory.Length == 0 ? "" : Path.Combine(ProfileDirectory, "modlist.txt");
    public string PluginsTxtPath => ProfileDirectory.Length == 0 ? "" : Path.Combine(ProfileDirectory, "plugins.txt");
    public string LoadOrderPath => ProfileDirectory.Length == 0 ? "" : Path.Combine(ProfileDirectory, "loadorder.txt");

    public static Mo2Instance? Load(string iniPath, bool portable, WinePrefix? prefix, IFileSystem fileSystem, PlatformKind host)
    {
        if (QtSettingsIni.Load(fileSystem, iniPath) is not { } ini) return null;
        var folder = Path.GetDirectoryName(Path.GetFullPath(iniPath))!;
        prefix ??= WinePrefix.Containing(fileSystem, folder);
        var instance = new Mo2Instance
        {
            IniPath = iniPath, InstanceFolder = folder, IsPortable = portable, Prefix = prefix,
            GameName = ini.Get("General", "gameName", ""), GameEdition = ini.Get("General", "game_edition", ""),
            RawGamePath = ini.Get("General", "gamePath", ""), SelectedProfile = ini.Get("General", "selected_profile", "")
        };
        instance.Resolve(ini, fileSystem, host);
        return instance;
    }

    private void Resolve(QtSettingsIni ini, IFileSystem fileSystem, PlatformKind host)
    {
        string? Translate(string value) => WindowsPathTranslator.ToHost(value, Prefix, fileSystem, host, InstanceFolder);

        // %BASE_DIR%: base_directory, or the ini folder when it is missing or does not exist here (copied instance).
        BaseDirectory = InstanceFolder;
        if (ini.Get("Settings", "base_directory") is { Length: > 0 } rawBase)
        {
            if (Translate(rawBase) is { } translated && fileSystem.DirectoryExists(translated)) BaseDirectory = translated;
            else { ReRooted = true; Warnings.Add($"MO2 base folder \"{rawBase}\" was not found here, so the instance folder is used instead."); }
        }
        ModsDirectory = Setting(ini, "mod_directory", "mods", fileSystem, Translate);
        ProfilesDirectory = Setting(ini, "profiles_directory", "profiles", fileSystem, Translate);
        OverwriteDirectory = Setting(ini, "overwrite_directory", "overwrite", fileSystem, Translate);

        // Game folder: gamePath, else the usual "Stock Game" copies next to the instance.
        if (RawGamePath.Length > 0 && Translate(RawGamePath) is { } game && GameRootInspector.GameRootFor(game, fileSystem) is { } root) GameRoot = root;
        else
        {
            foreach (var guess in new[] { "Stock Game", "Game Root", "Stock Folder", "Skyrim Special Edition" })
                if (fileSystem.ResolveCaseInsensitive(InstanceFolder, guess) is { } candidate && GameRootInspector.GameRootFor(candidate, fileSystem) is { } found)
                {
                    GameRoot = found; ReRooted = true;
                    Warnings.Add($"The game folder in ModOrganizer.ini was not found here; using \"{guess}\" next to the instance.");
                    break;
                }
            if (GameRoot is null) Warnings.Add(RawGamePath.Length == 0 ? "ModOrganizer.ini does not name the game folder. Choose the game's Data folder." : $"The game folder \"{RawGamePath}\" was not found. Choose the game's Data folder.");
        }

        // Profiles: selected_profile, then Default, then the first folder.
        Profiles = fileSystem.List(ProfilesDirectory).Where(entry => entry.IsDirectory).Select(entry => entry.Name).Order(StringComparer.OrdinalIgnoreCase).ToList();
        var safeSelected = SelectedProfile.Length > 0 && SelectedProfile == Path.GetFileName(SelectedProfile) && SelectedProfile is not "." and not ".." ? SelectedProfile : "";
        var chosen = Profiles.FirstOrDefault(name => name.Equals(safeSelected, StringComparison.OrdinalIgnoreCase))
            ?? Profiles.FirstOrDefault(name => name.Equals("Default", StringComparison.OrdinalIgnoreCase)) ?? Profiles.FirstOrDefault();
        if (chosen is null) { Warnings.Add("No MO2 profile folder was found."); return; }
        if (safeSelected.Length > 0 && !chosen.Equals(safeSelected, StringComparison.OrdinalIgnoreCase)) Warnings.Add($"Profile \"{SelectedProfile}\" was not found; using \"{chosen}\".");
        SelectProfile(chosen);
    }

    /// <summary>Switches to another profile of this instance (the UI lets the user pick).</summary>
    public void SelectProfile(string name)
    {
        if (!Profiles.Contains(name, StringComparer.OrdinalIgnoreCase)) throw new ArgumentException("Unknown MO2 profile: " + name, nameof(name));
        ProfileName = Profiles.First(profile => profile.Equals(name, StringComparison.OrdinalIgnoreCase));
        ProfileDirectory = Path.Combine(ProfilesDirectory, ProfileName);
    }

    private string Setting(QtSettingsIni ini, string key, string defaultName, IFileSystem fileSystem, Func<string, string?> translate)
    {
        var fallback = fileSystem.ResolveCaseInsensitive(BaseDirectory, defaultName) ?? Path.Combine(BaseDirectory, defaultName);
        if (ini.Get("Settings", key) is not { Length: > 0 } raw) return fallback;
        const string token = "%BASE_DIR%";
        string? resolved;
        if (raw.StartsWith(token, StringComparison.OrdinalIgnoreCase))
        {
            var rest = FileSystem.ToInternal(raw[token.Length..]).Trim('/');
            resolved = rest.Length == 0 ? BaseDirectory : fileSystem.ResolveCaseInsensitive(BaseDirectory, rest) ?? Path.Combine([BaseDirectory, .. FileSystem.Segments(rest)]);
        }
        else resolved = translate(raw);
        if (resolved is not null && fileSystem.DirectoryExists(resolved)) return resolved;
        if (fileSystem.DirectoryExists(fallback))
        {
            ReRooted = true;
            Warnings.Add($"MO2 folder \"{raw}\" ({key}) was not found here; using \"{defaultName}\" in the instance folder.");
            return fallback;
        }
        return resolved ?? fallback;
    }

    /// <summary>The profile's mod list, or empty when <c>modlist.txt</c> is missing.</summary>
    public IReadOnlyList<Mo2ModListEntry> ReadModList(IFileSystem fileSystem)
        => fileSystem.TryReadText(ModListPath) is { } text ? Mo2ModList.Parse(text) : [];
}
