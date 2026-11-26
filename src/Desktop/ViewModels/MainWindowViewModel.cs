using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WearableDistributor.Desktop.Controls;
using WearableDistributor.Desktop.Dialogs;
using WearableDistributor.Desktop.Onboarding;
using WearableDistributor.Desktop.Session;
using WearableDistributor.Session;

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

    /// <param name="setupProvider">Onboarding's setup list and first scan; the real <see cref="SessionSetupCandidatesProvider"/> by default.</param>
    /// <param name="host">The shared game session; a new one with the per-user folders by default.</param>
    public MainWindowViewModel(ISetupCandidatesProvider? setupProvider = null, bool showOnboarding = true, SessionHost? host = null)
    {
        Dialog = new AppDialogService();
        Host = host ?? new SessionHost();
        Onboarding = new OnboardingViewModel(setupProvider ?? new SessionSetupCandidatesProvider(Host), Dialog);
        Onboarding.Completed += (_, candidate) => FinishOnboarding(candidate);
        People = new PeopleViewModel(this, Host, Dialog);
        Outfits = new OutfitsViewModel(this, Host, Dialog);
        People.AssignRequested += (_, targets) => _ = AssignAsync(targets);
        Outfits.AssignRequested += (_, targets) => _ = AssignAsync(targets);
        NavItems =
        [
            new("people", Loc.T("People"), Loc.T("Who gets new clothes"), People, Select),
            new("outfits", Loc.T("Outfits"), Loc.T("What they can wear"), Outfits, Select),
            new("rules", Loc.T("Rules"), Loc.T("Who wears what"), new RulesViewModel(this), Select),
            new("builds", Loc.T("Builds"), Loc.T("Saved sets of rules"), new BuildsViewModel(this), Select),
            new("settings", Loc.T("Settings"), Loc.T("Language, text size and game setup"), new SettingsViewModel(this), Select),
        ];
        IsOnboarding = showOnboarding;
        NavItems[0].IsSelected = true;
        StatusText = Loc.T("Ready. Scan your mods to get started.");
        Host.PropertyChanged += (_, e) => OnHostChanged(e.PropertyName);
        Host.Opened += (_, _) => UpdateFromSession();
        Host.CategoriesChanged += (_, _) => UpdateFromSession();
    }

    public SessionHost Host { get; }
    public PeopleViewModel People { get; }
    public OutfitsViewModel Outfits { get; }

    /// <summary>"Your mods changed since the last save – [Check &amp; update]".</summary>
    public bool ShowChangedBanner => Host.HasChanges && !Host.IsLoading;
    public IReadOnlyList<string> ChangedBannerMessages => [Loc.T("Check again so People and Outfits show what is in your game now.")];
    public IReadOnlyList<NoticeAction> ChangedBannerActions => [new(Loc.T("Check & update"), ScanCommand)];

    private void OnHostChanged(string? property)
    {
        switch (property)
        {
            case nameof(SessionHost.State):
                IsBusy = Host.IsLoading;
                if (Host.IsFailed) StatusText = Host.ErrorText ?? Loc.T("Something went wrong while reading your mods.");
                else if (Host.IsEmpty && !Host.Session.IsOpen) StatusText = Loc.T("Ready. Scan your mods to get started.");
                OnPropertyChanged(nameof(ShowChangedBanner));
                break;
            case nameof(SessionHost.Progress): Progress = Host.Progress; break;
            case nameof(SessionHost.ProgressText): if (Host.IsLoading) StatusText = Host.ProgressText; break;
            case nameof(SessionHost.HasChanges): OnPropertyChanged(nameof(ShowChangedBanner)); break;
        }
    }

    /// <summary>Header label, sidebar summary and status text from the open session.</summary>
    private void UpdateFromSession()
    {
        var session = Host.Session;
        if (!session.IsOpen) return;
        SetupLabel = session.SetupLabel;
        var people = session.Npcs.Count.ToString("N0", Loc.Culture);
        SummaryTitle = Loc.F($"{people} people · {session.OutfitMods.Count} outfit mods");
        var dressed = session.Npcs.Count(n => n.Dress.IsDressedByRule);
        SummaryText = dressed == 0 ? Loc.T("No rules yet. Nothing in your game changes.")
            : Loc.F($"No rules of yours yet. Your mods already dress {dressed} people.");
        StatusText = session.Skipped.Count > 0
            ? Loc.F($"Ready. {people} people and {session.Outfits.Count} outfits found. {session.Skipped.Count} mods could not be read and were skipped.")
            : Loc.F($"Ready. {people} people and {session.Outfits.Count} outfits found. Nothing in your game or mods was changed.");
    }

    /// <summary>Opens the setup saved by an earlier run (no onboarding); progress goes to the status bar.</summary>
    public async Task OpenSavedAsync(SessionSettings saved)
    {
        GameSetupCandidate? setup;
        try { setup = await Host.Session.RestoreAsync(saved); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { setup = null; }
        if (setup is null) { ShowOnboarding(); return; }
        SetupLabel = GameSession.LabelFor(setup);
        try { await Host.OpenAsync(setup); }
        catch (Exception e) when (e is not OperationCanceledException) { /* Host shows the error state. */ }
    }

    /// <summary>Window activated: notice mods that changed while the app was in the background.</summary>
    public void CheckForChanges() => Host.CheckForChanges();

    private Task AssignAsync(AssignTargets targets)
    {
        var count = targets.OutfitIds.Count > 0 ? Loc.F($"{targets.OutfitIds.Count} outfits") : Loc.F($"{targets.People.Count} people");
        return Dialog.ShowAsync(DialogRequest.Info(Loc.T("The rule wizard comes next"),
            Loc.F($"You picked {count}. Making a rule from them arrives in a later step of this preview.")));
    }

    public void ChangeSetup() => ShowOnboarding();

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
        UpdateFromSession();
    }

    [RelayCommand] public void ShowOnboarding()
    {
        IsOnboarding = true;
        _ = Onboarding.LoadAsync();
    }

    /// <summary>Scan button and "Check &amp; update": reads the open setup again, or asks where the game is first.</summary>
    [RelayCommand] public async Task ScanAsync()
    {
        if (Host.IsLoading) return;
        if (Host.Session.Setup is null) { ShowOnboarding(); return; }
        await Host.RescanAsync();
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
