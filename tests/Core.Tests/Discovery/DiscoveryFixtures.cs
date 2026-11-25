namespace WearableDistributor.Core.Tests.Discovery;

/// <summary>Synthetic, Bethesda-free folder trees for discovery tests.</summary>
internal static class Fx
{
    public static string Write(string root, string relative, string content = "x", DateTime? modifiedUtc = null)
    {
        var path = Path.Combine([root, .. FileSystem.Segments(relative)]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        if (modifiedUtc is { } time) File.SetLastWriteTimeUtc(path, time);
        return path;
    }

    /// <summary>A fake Skyrim SE game folder: SkyrimSE.exe, skse64_loader.exe and Data/Skyrim.esm (dummy bytes).</summary>
    public static string Game(string root, bool skse = true, params string[] extraRootFiles)
    {
        Write(root, "SkyrimSE.exe");
        if (skse) Write(root, "skse64_loader.exe");
        Write(root, "Data/Skyrim.esm");
        foreach (var file in extraRootFiles) Write(root, file);
        return Path.Combine(root, "Data");
    }

    /// <summary>Windows spelling of a host path through Wine's Z: drive.</summary>
    public static string ZPath(string hostPath) => "Z:" + Path.GetFullPath(hostPath).Replace('/', '\\');

    /// <summary>QSettings writes backslashes doubled inside values.</summary>
    public static string QtEscape(string value) => value.Replace("\\", "\\\\");
}

internal sealed class FakeProbe(string home, PlatformKind kind = PlatformKind.MacOS) : IPlatformProbe
{
    public Dictionary<(string Key, string Value), string> Registry { get; } = [];
    public List<string> Context { get; } = [];
    public DateTime Now { get; set; } = DateTime.UtcNow;
    public string? ReadRegistryString(string keyPath, string valueName) => Registry.GetValueOrDefault((keyPath, valueName));
    public string? FindLoadedModuleDirectory(IReadOnlyCollection<string> moduleNames) => null;
    public IReadOnlyList<string> FixedDriveRoots() => [];
    public PlatformKind Kind => kind;
    public string HomeDirectory => home;
    public string WindowsLocalAppData => Path.Combine(home, "AppData", "Local");
    public string? GetEnvironmentVariable(string name) => null;
    public IReadOnlyList<string> ContextFolders => Context;
    public DateTime UtcNow => Now;
}
