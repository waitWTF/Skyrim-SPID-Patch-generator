using System.Text.RegularExpressions;

namespace WearableDistributor;

/// <summary>What created a Windows file tree on this host.</summary>
public enum WineRunner { NativeWindows, CrossOver, Whisky, Proton, Lutris, Bottles, Heroic, NaK, Wineskin, Wine }

/// <summary>
/// A Wine/Proton prefix: the folder that holds <c>drive_c/</c>, <c>dosdevices/</c> and <c>user.reg</c>.
/// All access is read-only.
/// </summary>
public sealed record WinePrefix(string Root, WineRunner Runner, string Name)
{
    public string DriveC => Path.Combine(Root, "drive_c");
    public string UserRegistry => Path.Combine(Root, "user.reg");

    /// <summary>Plain-language location, for example <c>CrossOver bottle "Steam"</c>.</summary>
    public string Label => Runner switch
    {
        WineRunner.CrossOver => $"CrossOver bottle \"{Name}\"",
        WineRunner.Whisky => $"Whisky bottle \"{Name}\"",
        WineRunner.Proton => $"Proton prefix {Name}",
        WineRunner.Lutris => $"Lutris prefix \"{Name}\"",
        WineRunner.Bottles => $"Bottles bottle \"{Name}\"",
        WineRunner.Heroic => $"Heroic prefix \"{Name}\"",
        WineRunner.NaK => $"NaK prefix \"{Name}\"",
        WineRunner.Wineskin => $"Wineskin wrapper \"{Name}\"",
        _ => $"Wine prefix {Root}"
    };

    /// <summary>True when <paramref name="folder"/> looks like a prefix (contains <c>drive_c</c>).</summary>
    public static bool IsPrefix(IFileSystem fileSystem, string folder) => fileSystem.ResolveCaseInsensitive(folder, "drive_c") is { } c && fileSystem.DirectoryExists(c);

    /// <summary><c>drive_c/users/*</c> except <c>Public</c>. Never hard-codes the user name (steamuser, crossover, $USER…).</summary>
    public IReadOnlyList<string> UserFolders(IFileSystem fileSystem)
    {
        if (fileSystem.ResolveCaseInsensitive(Root, "drive_c/users") is not { } users) return [];
        return fileSystem.List(users).Where(entry => entry.IsDirectory && !entry.Name.Equals("Public", StringComparison.OrdinalIgnoreCase))
            .Select(entry => entry.FullPath).Order(StringComparer.Ordinal).ToList();
    }

    /// <summary>Every user's <c>AppData/Local</c> (and the legacy <c>Local Settings/Application Data</c> alias) that exists.</summary>
    public IReadOnlyList<string> LocalAppDataFolders(IFileSystem fileSystem)
        => UserFolders(fileSystem).SelectMany(user => new[] { "AppData/Local", "Local Settings/Application Data" }
            .Select(relative => fileSystem.ResolveCaseInsensitive(user, relative))).OfType<string>().Where(fileSystem.DirectoryExists)
            .Distinct(StringComparer.Ordinal).ToList();

    /// <summary>The prefix that contains <paramref name="path"/> (walks up to the folder that holds <c>drive_c</c>), or null.</summary>
    public static WinePrefix? Containing(IFileSystem fileSystem, string path)
    {
        try
        {
            for (var folder = new DirectoryInfo(Path.GetFullPath(path)); folder is not null; folder = folder.Parent)
                if (folder.Name.Equals("drive_c", StringComparison.OrdinalIgnoreCase) && folder.Parent is { } root)
                    return new WinePrefix(root.FullName, GuessRunner(root.FullName), root.Name);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException or System.Security.SecurityException) { }
        return null;
    }

    private static WineRunner GuessRunner(string root)
    {
        var path = FileSystem.ToInternal(root);
        if (path.Contains("/CrossOver/Bottles/", StringComparison.OrdinalIgnoreCase)) return WineRunner.CrossOver;
        if (path.Contains("Whisky/Bottles/", StringComparison.OrdinalIgnoreCase)) return WineRunner.Whisky;
        if (path.Contains("/compatdata/", StringComparison.OrdinalIgnoreCase)) return WineRunner.Proton;
        if (path.Contains("/bottles/bottles/", StringComparison.OrdinalIgnoreCase)) return WineRunner.Bottles;
        return WineRunner.Wine;
    }
}

/// <summary>
/// Turns Windows paths (from <c>ModOrganizer.ini</c>, <c>libraryfolders.vdf</c>, registry values) into host paths.
/// Inside a prefix the drive letter goes through the <c>dosdevices/&lt;x&gt;:</c> symlink, falling back to
/// <c>C:</c> → <c>drive_c</c> and <c>Z:</c> → <c>/</c>. Each remaining segment is matched case-insensitively.
/// </summary>
public static partial class WindowsPathTranslator
{
    [GeneratedRegex(@"^([A-Za-z]):(?:[\\/]+(.*))?$")]
    private static partial Regex DrivePath();

    /// <summary>
    /// The host path for <paramref name="windowsPath"/>, or null when it cannot be mapped (UNC, unknown drive).
    /// The result may not exist; callers check. Relative paths are resolved against <paramref name="relativeTo"/>.
    /// </summary>
    public static string? ToHost(string windowsPath, WinePrefix? prefix, IFileSystem fileSystem, PlatformKind host, string? relativeTo = null)
    {
        var value = (windowsPath ?? "").Trim().Trim('"');
        if (value.Length == 0) return null;
        if (value.StartsWith(@"\\", StringComparison.Ordinal) || value.StartsWith("//", StringComparison.Ordinal)) return null; // UNC share
        var drive = DrivePath().Match(value);
        if (!drive.Success)
        {
            if (Path.IsPathRooted(value) && value.StartsWith('/') && host != PlatformKind.Windows) return value; // already a host path
            if (relativeTo is null) return null;
            return ResolveBelow(relativeTo, value, fileSystem);
        }
        var letter = char.ToLowerInvariant(drive.Groups[1].Value[0]);
        var rest = drive.Groups[2].Success ? drive.Groups[2].Value : "";
        if (host == PlatformKind.Windows && prefix is null) return Path.GetFullPath(value);
        // Outside any prefix (native Linux MO2 helpers, copied instances) only Wine's Z: → / mapping is certain.
        if (prefix is null) return letter == 'z' ? ResolveBelow("/", rest, fileSystem) : null;
        var driveRoot = DriveRoot(prefix, letter, fileSystem);
        return driveRoot is null ? null : ResolveBelow(driveRoot, rest, fileSystem);
    }

    /// <summary>Host folder for drive <paramref name="letter"/> inside <paramref name="prefix"/>, or null.</summary>
    public static string? DriveRoot(WinePrefix prefix, char letter, IFileSystem fileSystem)
    {
        letter = char.ToLowerInvariant(letter);
        var dosdevices = Path.Combine(prefix.Root, "dosdevices");
        var link = Path.Combine(dosdevices, letter + ":");
        if (fileSystem.ReadLinkTarget(link) is { Length: > 0 } target)
        {
            try { return Path.GetFullPath(Path.IsPathRooted(target) ? target : Path.Combine(dosdevices, target)); }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException) { }
        }
        // Copied bottles often lose dosdevices; Wine's defaults are c: → drive_c and z: → /.
        return letter switch
        {
            'c' => fileSystem.ResolveCaseInsensitive(prefix.Root, "drive_c") ?? prefix.DriveC,
            'z' => "/",
            _ => null
        };
    }

    private static string ResolveBelow(string root, string relative, IFileSystem fileSystem)
    {
        var segments = FileSystem.Segments(relative);
        if (segments.Length == 0) return root;
        if (segments.Any(segment => segment == "..")) return Path.GetFullPath(Path.Combine([root, .. segments]));
        return fileSystem.ResolveCaseInsensitive(root, string.Join('/', segments)) ?? Path.Combine([root, .. segments]);
    }
}
