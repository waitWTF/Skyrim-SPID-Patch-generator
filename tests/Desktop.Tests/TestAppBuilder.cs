using Avalonia;
using Avalonia.Headless;
using WearableDistributor.Desktop;

[assembly: AvaloniaTestApplication(typeof(WearableDistributor.Desktop.Tests.TestAppBuilder))]

namespace WearableDistributor.Desktop.Tests;

/// <summary>Runs the real App (theme, resources, view locator) on Avalonia.Headless with Skia.</summary>
public static class TestAppBuilder
{
    /// <summary>Per-run folder for settings, the demo game and the scan cache; tests never touch the real profile.</summary>
    public static string Root { get; } = Path.Combine(Path.GetTempPath(), "sspg-desktop-tests", DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..6]);

    public static AppBuilder BuildAvaloniaApp()
    {
        Directory.CreateDirectory(Root);
        Environment.SetEnvironmentVariable(PlatformPaths.LocalAppDataVariable, Path.Combine(Root, "localapp"));
        Environment.SetEnvironmentVariable(PlatformPaths.SettingsOverrideVariable, Path.Combine(Root, "settings"));
        Loc.Initialize("en");
        return AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
    }
}
