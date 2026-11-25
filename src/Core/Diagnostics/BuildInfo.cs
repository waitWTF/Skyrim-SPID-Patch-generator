namespace WearableDistributor;

internal static class BuildInfo
{
    public const string Label = "v0.4.12 · LOCAL LANGUAGE PREVIEW";
    /// <summary>Settings and support log folder. See <see cref="PlatformPaths"/> for per-OS locations and overrides.</summary>
    public static string SettingsRoot => PlatformPaths.SettingsRoot;
    public static void CheckOutput(string root)
    {
        if (File.Exists(Path.Combine(root, "SkyrimSPIDPresetTest.esp")) || File.Exists(Path.Combine(root, "SkyrimSPIDPresetTest.patch.json")))
            throw new InvalidDataException("This folder contains an experimental test patch. Choose your released WearableDistributor output folder or a new folder. Test output is not merged into released output.");
    }
}
