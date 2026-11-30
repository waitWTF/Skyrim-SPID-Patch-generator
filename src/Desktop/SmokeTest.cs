using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using WearableDistributor.Desktop.Onboarding;
using WearableDistributor.Desktop.Themes;
using WearableDistributor.Desktop.ViewModels;
using WearableDistributor.Desktop.Views;

namespace WearableDistributor.Desktop;

/// <summary>
/// Headless launch check: boots the real App (theme, resources, view locator) on Avalonia.Headless with Skia,
/// renders every page and state once and optionally writes PNG screenshots for review. People and Outfits are
/// rendered with the real demo game, generated into a temporary folder so the user's profile is never touched.
/// </summary>
internal static class SmokeTest
{
    public static int Run(string? screenshotDir)
    {
        try
        {
            var scratch = Path.Combine(Path.GetTempPath(), "sspg-smoke-" + Environment.ProcessId);
            Environment.SetEnvironmentVariable(PlatformPaths.LocalAppDataVariable, Path.Combine(scratch, "localapp"));
            Environment.SetEnvironmentVariable(PlatformPaths.SettingsOverrideVariable, Path.Combine(scratch, "settings"));
            AppBuilder.Configure<App>().UseSkia()
                .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
                .SetupWithoutStarting();
            if (screenshotDir is not null) Directory.CreateDirectory(screenshotDir);
            var rendered = RenderAll(screenshotDir);
            Console.WriteLine($"rendered {rendered} views");
            Console.WriteLine("smoke-ok");
            try { Directory.Delete(scratch, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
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
        MainWindow window = null!;
        void Shot(string name)
        {
            Pump();
            using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException($"No frame for {name}.");
            if (dir is not null) frame.Save(Path.Combine(dir, name + ".png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            count++;
        }

        // Onboarding with illustrative candidates (this Mac has no game): loading, choose, scanning, scan problems.
        var provider = new FakeSetupCandidatesProvider { Delay = TimeSpan.Zero, SkippedMods = ["Broken Armor (BrokenArmor.esp)", "Old Patch (OldPatch.esp)"] };
        var onboarding = new MainWindowViewModel(provider, showOnboarding: true);
        window = new MainWindow { DataContext = onboarding, Width = 1240, Height = 820 };
        window.Show();
        Shot("01-onboarding-loading");
        Wait(onboarding.Onboarding.LoadAsync());
        Shot("02-onboarding-choose");
        onboarding.Onboarding.State = OnboardingState.Scanning;
        onboarding.Onboarding.ProgressValue = 33; onboarding.Onboarding.ProgressText = Loc.F($"Reading your mods… {312} of {948}");
        Shot("03-onboarding-scanning");
        onboarding.Onboarding.State = OnboardingState.Choose;
        Wait(onboarding.Onboarding.PrimaryAsync());
        Shot("04-onboarding-scan-problems");
        window.Close();

        // The shell with the real demo game.
        var vm = new MainWindowViewModel(showOnboarding: false);
        window = new MainWindow { DataContext = vm, Width = 1240, Height = 820 };
        window.Show();
        Wait(vm.Host.OpenAsync(vm.Host.Session.DemoCandidate));
        var n = 5;
        foreach (var item in vm.NavItems)
        {
            item.IsSelected = true;
            Shot($"{n++:00}-page-{item.Key}");
        }

        // People: a group, one person dressed by a rule, an uncategorized folder with suggestions.
        vm.Navigate("people");
        var people = vm.People;
        people.Groups.Selected = people.Groups.VisibleNodes.First(node => node.Id == "townsfolk.farmers");
        Shot("people");
        people.Groups.Selected = null;
        people.SelectedTab = 1;
        Pump();
        var list = window.GetVisualDescendants().OfType<ListBox>().First(l => l.Name == "PeopleList");
        list.SelectedItem = people.Rows.First(r => r.Npc.Dress.Rules.Any(rule => rule.ProvidingMod == DemoGameGenerator.RangerMod));
        Shot("people-detail");
        people.SelectedTab = 0;
        var folder = people.Groups.VisibleNodes.First(node => node.Id.StartsWith(TaxonomyTree.UncategorizedFromPrefix, StringComparison.Ordinal) && node.Name.Contains(DemoGameGenerator.FolkMod, StringComparison.Ordinal));
        people.Groups.Selected = folder;
        Pump();
        list.SelectedItem = people.Rows.FirstOrDefault(r => r.HasSuggestion);
        Shot("people-uncategorized");

        // Outfits: the list, and the women-only outfit with its warning.
        vm.Navigate("outfits");
        Shot("outfits");
        vm.Outfits.Show(vm.Host.Session.Outfits.First(o => o.Sex == WearableDistributor.Session.SexSupport.WomenOnly).Id);
        Shot("outfit-detail-warning");

        // The rule wizard, Rules, Builds and the repatch dialog (PLAN §10.6–10.9), saving into a temporary folder.
        var output = Path.Combine(Path.GetTempPath(), "sspg-smoke-out-" + Environment.ProcessId);
        vm.Workspace.Edit(vm.Workspace.Active, "folder", b => b.OutputFolder = output);
        window.Height = 1000;
        var wizard = vm.OpenEditor(null)!;
        wizard.ChooseGroups(["townsfolk.farmers", "townsfolk.hunters"]);
        wizard.ShowWho = true;
        Shot("wizard-who");
        wizard.SetAlways(wizard.AlwaysPicker.Items.First(r => r.Form?.EditorId == "DemoRangerHuntressOutfit").Form);
        wizard.GoTo(Rules.RuleEditorViewModel.CheckStep);
        Wait(wizard.CheckNowAsync());
        Shot("wizard-check");
        var fix = wizard.MustFix.SelectMany(n => n.Actions).FirstOrDefault(a => a.Label.StartsWith("Only", StringComparison.Ordinal));
        if (fix is not null) Wait(((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)fix.Command).ExecuteAsync(fix.Parameter));
        Wait(wizard.SaveAsync());

        var bandits = vm.OpenEditor(null)!;
        bandits.ChooseGroups(["bandits.archers"]);
        bandits.GoTo(Rules.RuleEditorViewModel.SometimesStep);
        foreach (var outfit in bandits.SometimesPicker.Items.Where(r => r.Mod == DemoGameGenerator.BanditMod).Take(2).ToList()) bandits.AddSometimes(outfit.Form!);
        Pump();
        var shareRows = bandits.Shares!.Rows.Where(r => r.IsOutfit).ToList();
        shareRows[0].TypedText = "40"; Pump(); shareRows[1].TypedText = "35"; Pump();
        bandits.Shares.ClearDeltaChips();
        bandits.RollCamp();
        Shot("wizard-sometimes");
        bandits.GoTo(Rules.RuleEditorViewModel.CheckStep);
        Wait(bandits.CheckNowAsync());
        Wait(bandits.SaveAsync());

        vm.Navigate("rules");
        Wait(Task.Delay(300));
        Shot("rules");
        vm.Navigate("builds");
        vm.BuildsPage.Duplicate();
        vm.BuildsPage.Selected = vm.BuildsPage.Rows.First();
        Shot("builds");

        var ini = Directory.GetFiles(output, "*_DISTR.ini").FirstOrDefault();
        if (ini is not null)
        {
            File.AppendAllText(ini, "; added by hand\n");
            Wait(vm.CheckAndSaveAsync());
            var check = (Rules.RuleEditorViewModel)vm.CurrentPage!;
            Wait(check.CheckNowAsync());
            var saving = check.SaveAsync();
            for (var i = 0; i < 400 && !vm.IsRepatchOpen; i++) { Pump(); Thread.Sleep(5); }
            vm.Repatch?.ToggleDifferencesCommand.Execute(null);
            Shot("repatch");
            vm.Repatch?.Continue();
            Wait(saving);
        }
        window.Height = 820;
        try { Directory.Delete(output, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }

        // Status bar busy state, dialog, shared pieces, and 150 % text.
        vm.Navigate("people");
        vm.IsBusy = true; vm.Progress = 45; vm.StatusText = Loc.F($"Reading your mods… {427} of {948}");
        Shot($"{n++:00}-status-busy");
        vm.IsBusy = false; vm.StatusText = Loc.T("Ready.");
        // A real confirmation dialog: "Delete the build …?" on Builds, then Keep it.
        vm.Navigate("builds");
        var asking = vm.BuildsPage.DeleteCommand.ExecuteAsync(null);
        Shot($"{n++:00}-dialog");
        vm.Dialog.Cancel();
        Wait(asking);
        vm.ShowPage(new GalleryViewModel(vm.Dialog));
        window.Height = 1180;
        Shot($"{n++:00}-shared-pieces");
        window.Height = 820;
        // 150 % through the Settings picker, so the picker shows the value the page is drawn with.
        var settings = (SettingsViewModel)vm.NavItems.Single(item => item.Key == "settings").Page;
        settings.SelectedTextSize = settings.TextSizes.Single(t => t.Scale == 1.5);
        vm.Navigate("settings");
        Shot($"{n++:00}-page-settings-150pct");
        vm.Navigate("people");
        Shot($"{n++:00}-page-people-150pct");
        settings.SelectedTextSize = settings.TextSizes.Single(t => t.Scale == 1.0);
        window.Close();
        return count;
    }

    private static void Pump()
    {
        for (var i = 0; i < 5; i++) { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
    }

    private static void Wait(Task task)
    {
        var deadline = DateTime.UtcNow.AddSeconds(120);
        while (!task.IsCompleted && DateTime.UtcNow < deadline) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(5); }
        task.GetAwaiter().GetResult();
    }
}
