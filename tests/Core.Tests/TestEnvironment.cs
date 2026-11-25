using System.Runtime.CompilerServices;

// Settings, backups and Loc are process-wide; run tests one at a time.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace WearableDistributor.Core.Tests;

/// <summary>
/// Redirects every per-user folder (settings, support logs, output backups) into a temp folder before
/// any Core code runs, so tests never touch the real profile.
/// </summary>
internal static class TestEnvironment
{
    public static string Root { get; private set; } = "";

    [ModuleInitializer]
    internal static void Initialize()
    {
        Root = Path.Combine(Path.GetTempPath(), "sspg-core-tests", DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(Root);
        Environment.SetEnvironmentVariable(PlatformPaths.LocalAppDataVariable, Path.Combine(Root, "localapp"));
        Environment.SetEnvironmentVariable(PlatformPaths.SettingsOverrideVariable, Path.Combine(Root, "settings"));
    }

    /// <summary>A fresh, empty folder for one test.</summary>
    public static string NewFolder([CallerMemberName] string name = "")
    {
        var folder = Path.Combine(Root, name + "-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(folder);
        return folder;
    }
}
