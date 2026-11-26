namespace WearableDistributor;

internal static class BuildInfo
{
    /// <summary>"v0.5.0-nightly" style label, taken from the assembly's informational version (build metadata stripped).</summary>
    public static string Label { get; } = "v" + ((typeof(BuildInfo).Assembly
        .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
        .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion
        ?? typeof(BuildInfo).Assembly.GetName().Version?.ToString() ?? "0.0.0").Split('+')[0]);
    /// <summary>Settings and support log folder. See <see cref="PlatformPaths"/> for per-OS locations and overrides.</summary>
    public static string SettingsRoot => PlatformPaths.SettingsRoot;
    public static void CheckOutput(string root)
    {
        if (File.Exists(Path.Combine(root, "SkyrimSPIDPresetTest.esp")) || File.Exists(Path.Combine(root, "SkyrimSPIDPresetTest.patch.json")))
            throw new InvalidDataException("This folder contains an experimental test patch. Choose your released WearableDistributor output folder or a new folder. Test output is not merged into released output.");
    }
}
