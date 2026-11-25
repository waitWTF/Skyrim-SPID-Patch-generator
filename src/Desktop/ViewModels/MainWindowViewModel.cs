using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WearableDistributor.Desktop.Controls;
using WearableDistributor.Desktop.Dialogs;
using WearableDistributor.Desktop.Onboarding;

namespace WearableDistributor.Desktop.ViewModels;

/// <summary>A sidebar entry (SidebarChoice look). Checking it navigates.</summary>
public sealed partial class NavItemViewModel(string key, string title, string hint, PageViewModel page, Action<NavItemViewModel> select) : ObservableObject
{
    public string Key { get; } = key;
    public string Title { get; } = title;
    /// <summary>Sub-label under the title (≥ 11 px, PLAN §10.1).</summary>
    public string Hint { get; } = hint;
    public PageViewModel Page { get; } = page;
    [ObservableProperty] public partial bool IsSelected { get; set; }
    partial void OnIsSelectedChanged(bool value) { if (value) select(this); }
}

/// <summary>
/// The shell (PLAN §10.2): 210 px sidebar with nav + summary card, header with build switcher placeholder,
/// setup label and Scan, content host, and the status bar with LoadingIcon, thin progress and "Check &amp; save".
/// </summary>
public sealed partial class MainWindowViewModel : ObservableObject, IShellActions
{
    private readonly Stack<NavItemViewModel> history = new();
    private bool navigatingBack;

    public MainWindowViewModel(ISetupCandidatesProvider? setupProvider = null, bool showOnboarding = true)
    {
        Dialog = new AppDialogService();
        Onboarding = new OnboardingViewModel(setupProvider ?? new FakeSetupCandidatesProvider(), Dialog);
        Onboarding.Completed += (_, candidate) => FinishOnboarding(candidate);
        NavItems =
        [
            new("people", Loc.T("People"), Loc.T("Who gets new clothes"), new PeopleViewModel(this), Select),
            new("outfits", Loc.T("Outfits"), Loc.T("What they can wear"), new OutfitsViewModel(this), Select),
            new("rules", Loc.T("Rules"), Loc.T("Who wears what"), new RulesViewModel(this), Select),
            new("builds", Loc.T("Builds"), Loc.T("Saved sets of rules"), new BuildsViewModel(this), Select),
            new("settings", Loc.T("Settings"), Loc.T("Language and text size"), new SettingsViewModel(), Select),
        ];
        IsOnboarding = showOnboarding;
        NavItems[0].IsSelected = true;
        StatusText = Loc.T("Ready. Scan your mods to get started.");
    }

    public AppDialogService Dialog { get; }
    public OnboardingViewModel Onboarding { get; }
    public ObservableCollection<NavItemViewModel> NavItems { get; }
    public IReadOnlyList<string> Builds { get; } = [Loc.T("My Build")];

    [ObservableProperty] public partial NavItemViewModel? SelectedNav { get; private set; }
    [ObservableProperty] public partial PageViewModel? CurrentPage { get; private set; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsShellVisible))] public partial bool IsOnboarding { get; set; }
    [ObservableProperty] public partial string SelectedBuild { get; set; } = Loc.T("My Build");
    [ObservableProperty] public partial string SetupLabel { get; set; } = Loc.T("No game chosen yet");
    [ObservableProperty] public partial bool IsBusy { get; set; }
    [ObservableProperty] public partial double Progress { get; set; }
    [ObservableProperty] public partial string StatusText { get; set; }
    [ObservableProperty] public partial string SummaryTitle { get; set; } = Loc.T("0 rules");
    [ObservableProperty] public partial string SummaryText { get; set; } = Loc.T("No one gets new clothes yet.");

    public bool IsShellVisible => !IsOnboarding;
    public string AppVersion => Loc.F($"Version {(System.Reflection.Assembly.GetExecutingAssembly().GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false).FirstOrDefault() as System.Reflection.AssemblyInformationalVersionAttribute)?.InformationalVersion.Split('+')[0]}");

    private void Select(NavItemViewModel item)
    {
        foreach (var other in NavItems.Where(n => n != item)) other.IsSelected = false;
        if (SelectedNav is not null && SelectedNav != item && !navigatingBack) history.Push(SelectedNav);
        SelectedNav = item;
        CurrentPage = item.Page;
    }

    public void Navigate(string key) => NavItems.First(n => n.Key == key).IsSelected = true;

    /// <summary>Show a page that has no sidebar entry (e.g. the shared-pieces gallery). Esc returns.</summary>
    public void ShowPage(PageViewModel page)
    {
        if (SelectedNav is not null) { history.Push(SelectedNav); SelectedNav.IsSelected = false; SelectedNav = null; }
        CurrentPage = page;
    }

    /// <summary>Esc outside a dialog: let the page close a sub-state, else return to the previous page.</summary>
    public bool GoBack()
    {
        if (IsOnboarding) return Onboarding.GoBack();
        if (CurrentPage?.GoBack() == true) return true;
        if (!history.TryPop(out var previous)) return false;
        navigatingBack = true;
        try { previous.IsSelected = true; } finally { navigatingBack = false; }
        return true;
    }

    /// <summary>Enter (when no control used it): the current page's primary action.</summary>
    public Task PrimaryAsync() => IsOnboarding ? Onboarding.PrimaryAsync() : CurrentPage?.PrimaryAsync() ?? Task.CompletedTask;

    private void FinishOnboarding(SetupCandidate candidate)
    {
        SetupLabel = candidate.Kind == SetupKind.Demo ? Loc.T("Demo game · no Skyrim needed")
            : candidate.Detail is null ? candidate.Title : $"{candidate.Title} · {candidate.Detail}";
        IsOnboarding = false;
        StatusText = Loc.T("Ready.");
    }

    [RelayCommand] private void ShowOnboarding()
    {
        IsOnboarding = true;
        _ = Onboarding.LoadAsync();
    }

    [RelayCommand] public async Task ScanAsync()
    {
        if (IsBusy) return;
        IsBusy = true; Progress = 0;
        try
        {
            // Placeholder: the real scanner (WS1/WS3) reports through the same status bar.
            for (var i = 1; i <= 10; i++) { await Task.Delay(40); Progress = i * 10; StatusText = Loc.F($"Reading your mods… {i * 10} of 100"); }
            StatusText = Loc.T("Ready. Nothing in your game or mods was changed.");
        }
        finally { IsBusy = false; }
    }

    [RelayCommand] private async Task CheckAndSave()
    {
        var answer = await Dialog.ShowAsync(new DialogRequest(Loc.T("Nothing to save yet"),
            Loc.T("Make a rule first. Then Check & save looks for problems and writes your distribution file."),
            [new DialogButton(Loc.T("Close"), "close", IsCancel: true), new DialogButton(Loc.T("Make my first rule"), "rule", IsPrimary: true)],
            NoticeSeverity.Fyi));
        if (answer == "rule") await NewRuleAsync();
    }

    public Task NewRuleAsync()
    {
        Navigate("rules");
        return Dialog.ShowAsync(DialogRequest.Info(Loc.T("Coming soon"), Loc.T("The rule wizard arrives in a later step of this preview.")));
    }

    public Task NewBuildAsync() => Dialog.ShowAsync(DialogRequest.Info(Loc.T("Coming soon"), Loc.T("Builds arrive in a later step of this preview.")));
}
