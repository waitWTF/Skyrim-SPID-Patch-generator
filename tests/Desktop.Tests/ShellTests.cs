using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using WearableDistributor.Desktop.Controls;
using WearableDistributor.Desktop.Onboarding;
using WearableDistributor.Desktop.ViewModels;
using WearableDistributor.Desktop.Views;

namespace WearableDistributor.Desktop.Tests;

public sealed class ShellTests
{
    private static (MainWindow Window, MainWindowViewModel Vm) OpenShell(bool onboarding = false)
    {
        var vm = new MainWindowViewModel(new FakeSetupCandidatesProvider { Delay = TimeSpan.Zero }, onboarding);
        var window = new MainWindow { DataContext = vm };
        window.Show();
        Pump();
        return (window, vm);
    }

    private static void Pump() { for (var i = 0; i < 3; i++) Dispatcher.UIThread.RunJobs(); }

    private static T? PageView<T>(MainWindow window) where T : Control =>
        window.GetVisualDescendants().OfType<T>().FirstOrDefault(v => v.IsEffectivelyVisible);

    [AvaloniaFact]
    public void Shell_renders_sidebar_header_content_and_status_bar()
    {
        var (window, vm) = OpenShell();
        var nav = window.GetVisualDescendants().OfType<RadioButton>().Where(r => r.Classes.Contains("sidebar")).ToList();
        Assert.Equal(["People", "Outfits", "Rules", "Builds", "Settings"], nav.Select(r => (string?)Avalonia.Automation.AutomationProperties.GetName(r)));
        Assert.NotNull(PageView<PeopleView>(window));
        var primary = window.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("primary") && b.IsEffectivelyVisible).ToList();
        Assert.Single(primary);
        Assert.Equal("Check & save", primary[0].Content);
        Assert.NotNull(window.CaptureRenderedFrame());
        Assert.Equal(210, window.FindControl<Grid>("Shell")!.ColumnDefinitions[0].Width.Value);
        Assert.False(vm.IsOnboarding);
    }

    [AvaloniaFact]
    public void Navigation_switches_pages_by_click_model_and_arrow_keys()
    {
        var (window, vm) = OpenShell();
        vm.NavItems[2].IsSelected = true; Pump();
        Assert.NotNull(PageView<RulesView>(window));
        Assert.Null(PageView<PeopleView>(window));

        var rules = window.GetVisualDescendants().OfType<RadioButton>().First(r => r.IsChecked == true);
        rules.Focus();
        window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None); Pump();
        Assert.Equal("builds", vm.SelectedNav?.Key);
        Assert.NotNull(PageView<BuildsView>(window));

        // Esc goes back to the previous page.
        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None); Pump();
        Assert.Equal("rules", vm.SelectedNav?.Key);
    }

    [AvaloniaFact]
    public void Dialog_closes_on_Esc_with_the_cancel_result_and_on_Enter_with_the_primary_one()
    {
        var (window, vm) = OpenShell();
        var answer = vm.Dialog.ShowAsync(Dialogs.DialogRequest.Confirm("Delete this rule?", "Body", "Delete rule", "Keep it"));
        Pump();
        Assert.True(window.FindControl<Panel>("DialogLayer")!.IsVisible);
        Assert.False(window.FindControl<Grid>("Shell")!.IsEnabled); // the shell behind is inert
        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None); Pump();
        Assert.False(vm.Dialog.IsOpen);
        Assert.Equal("cancel", answer.Result);
        Assert.False(window.FindControl<Panel>("DialogLayer")!.IsVisible);

        var second = vm.Dialog.ShowAsync(Dialogs.DialogRequest.Confirm("Delete this rule?", "Body", "Delete rule", "Keep it"));
        Pump();
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None); Pump();
        Assert.Equal("ok", second.Result);
    }

    [AvaloniaFact]
    public void Empty_state_shows_its_single_button()
    {
        var (window, vm) = OpenShell();
        vm.Navigate("outfits"); Pump();
        var empty = window.GetVisualDescendants().OfType<EmptyState>().Single(e => e.IsEffectivelyVisible);
        var buttons = empty.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible).ToList();
        var button = Assert.Single(buttons);
        Assert.Equal("Scan my mods", button.Content);
        Assert.Equal("No outfits yet", empty.Title);
        Assert.NotNull(button.Command);
    }

    [AvaloniaFact]
    public void Every_page_renders_and_every_interactive_control_has_a_name()
    {
        var (window, vm) = OpenShell();
        foreach (var item in vm.NavItems)
        {
            item.IsSelected = true; Pump();
            Assert.NotNull(window.CaptureRenderedFrame());
            var unnamed = window.GetVisualDescendants().OfType<Control>()
                .Where(c => c.IsEffectivelyVisible && c.Focusable && c is Button or ComboBox or TextBox or CheckBox or Slider or ListBox or RadioButton)
                .Where(c => string.IsNullOrWhiteSpace(Avalonia.Automation.AutomationProperties.GetName(c)) && c is not Button { Content: string })
                .Select(c => $"{item.Key}: {c.GetType().Name} {c.Name}").ToList();
            Assert.Empty(unnamed);
        }
    }

    [AvaloniaFact]
    public async Task Onboarding_lists_candidates_plus_demo_and_the_demo_opens_the_shell()
    {
        var (window, vm) = OpenShell(onboarding: true);
        await vm.Onboarding.LoadAsync(); Pump();
        Assert.Equal(5, vm.Onboarding.Choices.Count);
        Assert.Contains(vm.Onboarding.Choices, c => c.Title == "Try the demo – no game needed");
        Assert.NotNull(PageView<OnboardingView>(window));

        vm.Onboarding.Choices.Single(c => c.Candidate.Kind == SetupKind.Demo).IsSelected = true;
        await vm.Onboarding.PrimaryAsync(); Pump();
        Assert.False(vm.IsOnboarding);
        Assert.Contains("Demo", vm.SetupLabel);
    }

    [AvaloniaFact]
    public async Task Onboarding_shows_the_skipped_mods_state_and_the_failed_discovery_notice()
    {
        var vm = new MainWindowViewModel(new FakeSetupCandidatesProvider { Delay = TimeSpan.Zero, SkippedMods = ["a.esp", "b.esp"] });
        await vm.Onboarding.LoadAsync();
        await vm.Onboarding.PrimaryAsync();
        Assert.True(vm.Onboarding.HasScanProblems);
        Assert.Equal("We couldn't read 2 mods. They were skipped.", vm.Onboarding.ProblemText);
        Assert.True(vm.IsOnboarding);

        var failing = new MainWindowViewModel(new FakeSetupCandidatesProvider { Delay = TimeSpan.Zero, FailDiscovery = true });
        await failing.Onboarding.LoadAsync();
        Assert.True(failing.Onboarding.FindFailed);
        Assert.Equal(2, failing.Onboarding.Choices.Count); // demo + choose a folder still offered
    }

    [AvaloniaFact]
    public void Text_scale_rewrites_the_type_ramp()
    {
        var app = Avalonia.Application.Current!;
        Themes.FontScale.Apply(app, 1.5);
        Assert.Equal(19.5, app.Resources["FontSizeBody"]);
        Assert.Equal(30.0, app.Resources["FontSizePageTitle"]);
        Themes.FontScale.Apply(app, 1.0);
        Assert.Equal(13.0, app.Resources["FontSizeBody"]);
    }

    [AvaloniaFact]
    public void Tr_extension_uses_the_core_catalogs()
    {
        try
        {
            Loc.Initialize("de");
            Assert.NotEqual("Cancel", new Localization.TrExtension("Cancel").ProvideValue(null!));
        }
        finally { Loc.Initialize("en"); }
        Assert.Equal("Cancel", new Localization.TrExtension("Cancel").ProvideValue(null!));
    }
}
