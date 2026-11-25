namespace WearableDistributor;

/// <summary>Which per-user data layout to use. Separate from the running OS so tests can check every layout.</summary>
public enum PlatformKind { Windows, MacOS, Linux }

/// <summary>
/// Per-user folders for settings, support logs and output backups.
/// Windows keeps the historical <c>%LOCALAPPDATA%\WearableDistributor</c> exactly.
/// macOS uses <c>~/Library/Application Support/WearableDistributor</c>; Linux uses
/// <c>$XDG_DATA_HOME/WearableDistributor</c> or <c>~/.local/share/WearableDistributor</c>.
/// <c>WEARABLE_DISTRIBUTOR_SETTINGS_DIR</c> redirects settings, and a fully qualified
/// <c>LOCALAPPDATA</c> redirects backups (and, off Windows, the whole data root) for isolated runs.
/// </summary>
public static class PlatformPaths
{
    public const string AppFolderName = "WearableDistributor";
    public const string SettingsOverrideVariable = "WEARABLE_DISTRIBUTOR_SETTINGS_DIR";
    public const string LocalAppDataVariable = "LOCALAPPDATA";

    public static PlatformKind Current => OperatingSystem.IsWindows() ? PlatformKind.Windows : OperatingSystem.IsMacOS() ? PlatformKind.MacOS : PlatformKind.Linux;

    /// <summary>settings.json, SupportLogs and other per-user state.</summary>
    public static string SettingsRoot => ResolveSettingsRoot(Current, Environment.GetEnvironmentVariable, Home, WindowsLocalAppData);

    /// <summary>Root that holds <c>Backups\&lt;hash&gt;</c> snapshots for every output folder.</summary>
    public static string BackupsRoot => ResolveBackupsRoot(Current, Environment.GetEnvironmentVariable, Home, WindowsLocalAppData);

    /// <summary>Scan cache (<c>ScanCache/</c>): serialised discovery and scan results keyed by the load-order fingerprint.</summary>
    public static string CacheRoot => ResolveCacheRoot(Current, Environment.GetEnvironmentVariable, Home, WindowsLocalAppData);

    /// <summary>The platform's per-user local application data folder (without the app folder name).</summary>
    public static string LocalApplicationData => ResolveUserDataBase(Current, Environment.GetEnvironmentVariable, Home, WindowsLocalAppData);

    private static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private static string WindowsLocalAppData => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    internal static string ResolveSettingsRoot(PlatformKind platform, Func<string, string?> environment, string home, string windowsLocalAppData)
    {
        if (environment(SettingsOverrideVariable) is { Length: > 0 } isolated) return Path.GetFullPath(isolated);
        // Windows: unchanged from 0.4.x (known folder, not the environment variable).
        if (platform == PlatformKind.Windows) return Path.Combine(windowsLocalAppData, AppFolderName);
        return Path.Combine(ResolveUserDataBase(platform, environment, home, windowsLocalAppData), AppFolderName);
    }

    internal static string ResolveBackupsRoot(PlatformKind platform, Func<string, string?> environment, string home, string windowsLocalAppData)
        => Path.Combine(ResolveUserDataBase(platform, environment, home, windowsLocalAppData), AppFolderName, "Backups");

    internal static string ResolveCacheRoot(PlatformKind platform, Func<string, string?> environment, string home, string windowsLocalAppData)
        => Path.Combine(ResolveUserDataBase(platform, environment, home, windowsLocalAppData), AppFolderName, "ScanCache");

    internal static string ResolveUserDataBase(PlatformKind platform, Func<string, string?> environment, string home, string windowsLocalAppData)
    {
        // Honoured on every platform so tests and portable runs can isolate backups.
        var redirected = environment(LocalAppDataVariable);
        if (!string.IsNullOrWhiteSpace(redirected) && Path.IsPathFullyQualified(redirected)) return redirected;
        return platform switch
        {
            PlatformKind.Windows => windowsLocalAppData,
            PlatformKind.MacOS => Path.Combine(home, "Library", "Application Support"),
            _ => environment("XDG_DATA_HOME") is { Length: > 0 } xdg && Path.IsPathFullyQualified(xdg) ? xdg : Path.Combine(home, ".local", "share")
        };
    }
}
