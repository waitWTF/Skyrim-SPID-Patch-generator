using System.Diagnostics;
using System.Runtime.Versioning;

namespace WearableDistributor;

/// <summary>OS facilities that only exist on some platforms. Every member degrades to "nothing found".</summary>
public interface IPlatformProbe
{
    /// <summary>Reads a string value such as <c>HKEY_CURRENT_USER\Software\Valve\Steam</c> / <c>SteamPath</c>. Null off Windows.</summary>
    string? ReadRegistryString(string keyPath, string valueName);

    /// <summary>Folder of the first loaded native module with one of these names (MO2's usvfs DLL), or null.</summary>
    string? FindLoadedModuleDirectory(IReadOnlyCollection<string> moduleNames);

    /// <summary>Root folders of ready, fixed drives (Windows); empty elsewhere.</summary>
    IReadOnlyList<string> FixedDriveRoots();
}

public static class PlatformProbe
{
    /// <summary>Replaceable for tests and for future Wine/Proton probes.</summary>
    public static IPlatformProbe Current { get; set; } = OperatingSystem.IsWindows() ? new WindowsPlatformProbe() : new UnixPlatformProbe();
}

[SupportedOSPlatform("windows")]
public sealed class WindowsPlatformProbe : IPlatformProbe
{
    public string? ReadRegistryString(string keyPath, string valueName)
    {
        if (!OperatingSystem.IsWindows()) return null;
        try { return Microsoft.Win32.Registry.GetValue(keyPath, valueName, null) as string; }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException or ArgumentException)
        { Diagnostics.Write(DiagnosticEvent.RegistryDiscoveryFailed, ex, DiagnosticLevel.Warning); return null; }
    }

    public string? FindLoadedModuleDirectory(IReadOnlyCollection<string> moduleNames)
    {
        try
        {
            using var process = Process.GetCurrentProcess();
            return process.Modules.Cast<ProcessModule>()
                .Where(module => moduleNames.Contains(module.ModuleName, StringComparer.OrdinalIgnoreCase))
                .Select(module => Path.GetDirectoryName(module.FileName)).FirstOrDefault();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException)
        { Diagnostics.Write(DiagnosticEvent.Mo2ModuleProbeFailed, ex, DiagnosticLevel.Warning); return null; }
    }

    public IReadOnlyList<string> FixedDriveRoots()
    {
        try { return DriveInfo.GetDrives().Where(drive => drive.DriveType == DriveType.Fixed && drive.IsReady).Select(drive => drive.RootDirectory.FullName).ToList(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Diagnostics.Write(DiagnosticEvent.FolderDiscoveryFailed, ex, DiagnosticLevel.Warning); return []; }
    }
}

/// <summary>macOS/Linux: no registry, no usvfs, no drive letters.</summary>
public sealed class UnixPlatformProbe : IPlatformProbe
{
    public string? ReadRegistryString(string keyPath, string valueName) => null;
    public string? FindLoadedModuleDirectory(IReadOnlyCollection<string> moduleNames) => null;
    public IReadOnlyList<string> FixedDriveRoots() => [];
}
