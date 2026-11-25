using Avalonia;
using Avalonia.Headless;
using WearableDistributor.Desktop;

[assembly: AvaloniaTestApplication(typeof(WearableDistributor.Desktop.Tests.TestAppBuilder))]

namespace WearableDistributor.Desktop.Tests;

/// <summary>Runs the real App (theme, resources, view locator) on Avalonia.Headless with Skia.</summary>
public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp()
    {
        Loc.Initialize("en");
        return AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
    }
}
