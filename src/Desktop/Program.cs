using Avalonia;

namespace WearableDistributor.Desktop;

internal static class Program
{
    /// <summary>
    /// <c>dotnet run --project src/Desktop</c> opens the app.
    /// <c>-- --smoke-test</c> boots headlessly, renders every page once, prints <c>smoke-ok</c> and exits 0.
    /// <c>-- --screenshots &lt;dir&gt;</c> does the same and saves one PNG per page and state (Skia).
    /// </summary>
    [STAThread]
    public static int Main(string[] args)
    {
        Loc.InitializeFromSettings();
        // Temporary folders of plans that were never saved (a crash, a closed window) older than a day.
        WearableDistributor.Builds.BuildGenerator.SweepStaleTempFolders(TimeSpan.FromDays(1));
        if (args.Contains("--smoke-test") || args.Contains("--screenshots"))
        {
            var index = Array.IndexOf(args, "--screenshots");
            var dir = index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
            // Reproducible output: English unless --lang <code> (e.g. de, fr, zh-Hans) asks for a catalog.
            var lang = Array.IndexOf(args, "--lang");
            Loc.Initialize(lang >= 0 && lang + 1 < args.Length ? args[lang + 1] : "en");
            return SmokeTest.Run(dir);
        }
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    /// <summary>Also used by the Avalonia designer.</summary>
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();
}
