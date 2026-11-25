using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;
using WearableDistributor.Desktop.Onboarding;
using WearableDistributor.Desktop.Themes;
using WearableDistributor.Desktop.ViewModels;
using WearableDistributor.Desktop.Views;

namespace WearableDistributor.Desktop;

/// <summary>
/// Headless launch check: boots the real App (theme, resources, view locator) on Avalonia.Headless with Skia,
/// renders every page and state once and optionally writes PNG screenshots for review.
/// </summary>
internal static class SmokeTest
{
    public static int Run(string? screenshotDir)
    {
        try
        {
            AppBuilder.Configure<App>().UseSkia()
                .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
                .SetupWithoutStarting();
            if (screenshotDir is not null) Directory.CreateDirectory(screenshotDir);
            var rendered = RenderAll(screenshotDir);
            Console.WriteLine($"rendered {rendered} views");
            Console.WriteLine("smoke-ok");
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("smoke-failed: " + e);
            return 1;
        }
    }

    private static int RenderAll(string? dir)
    {
        var count = 0;
        var provider = new FakeSetupCandidatesProvider { Delay = TimeSpan.Zero, SkippedMods = ["BrokenArmor.esp", "OldPatch.esp"] };
        var vm = new MainWindowViewModel(provider, showOnboarding: true);
        var window = new MainWindow { DataContext = vm, Width = 1240, Height = 820 };
        window.Show();

        void Shot(string name)
        {
            Pump();
            using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException($"No frame for {name}.");
            if (dir is not null) frame.Save(Path.Combine(dir, name + ".png"));
            count++;
        }

        // Onboarding: loading, choose, scanning, scan problems.
        Shot("01-onboarding-loading");
        Wait(vm.Onboarding.LoadAsync());
        Shot("02-onboarding-choose");
        vm.Onboarding.State = OnboardingState.Scanning;
        vm.Onboarding.ProgressValue = 33; vm.Onboarding.ProgressText = Loc.F($"Reading your mods… {312} of {948}");
        Shot("03-onboarding-scanning");
        vm.Onboarding.State = OnboardingState.Choose;
        Wait(vm.Onboarding.PrimaryAsync());
        Shot("04-onboarding-scan-problems");
        vm.Onboarding.ContinueAnywayCommand.Execute(null);

        // Shell pages.
        var n = 5;
        foreach (var item in vm.NavItems)
        {
            item.IsSelected = true;
            Shot($"{n++:00}-page-{item.Key}");
        }

        // Status bar busy state, dialog, shared pieces, and 150 % text.
        vm.Navigate("people");
        vm.IsBusy = true; vm.Progress = 45; vm.StatusText = Loc.F($"Reading your mods… {427} of {948}");
        Shot($"{n++:00}-status-busy");
        vm.IsBusy = false; vm.StatusText = Loc.T("Ready.");
        vm.CheckAndSaveCommand.Execute(null);
        Shot($"{n++:00}-dialog");
        vm.Dialog.Cancel();
        vm.ShowPage(new GalleryViewModel(vm.Dialog));
        window.Height = 1180;
        Shot($"{n++:00}-shared-pieces");
        window.Height = 820;
        FontScale.Apply(Application.Current, 1.5);
        vm.Navigate("settings");
        Shot($"{n++:00}-page-settings-150pct");
        vm.Navigate("people");
        Shot($"{n++:00}-page-people-150pct");
        FontScale.Apply(Application.Current, 1.0);
        window.Close();
        return count;
    }

    private static void Pump()
    {
        for (var i = 0; i < 5; i++) { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
    }

    private static void Wait(Task task)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!task.IsCompleted && DateTime.UtcNow < deadline) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(5); }
        task.GetAwaiter().GetResult();
    }
}
