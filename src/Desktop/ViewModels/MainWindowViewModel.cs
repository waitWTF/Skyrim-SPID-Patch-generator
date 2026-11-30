using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WearableDistributor.Desktop.Controls;
using WearableDistributor.Desktop.Dialogs;
using WearableDistributor.Assignments;
using WearableDistributor.Builds;
using WearableDistributor.Desktop.Onboarding;
using WearableDistributor.Desktop.Rules;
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
public sealed partial class MainWindowViewModel : ObservableObject, IShellActions, IRuleEditorShell
{
    private readonly Stack<NavItemViewModel> history = new();
    private bool navigatingBack;

    /// <param name="setupProvider">Onboarding's setup list and first scan; the real <see cref="SessionSetupCandidatesProvider"/> by default.</param>
    /// <param name="host">The shared game session; a new one with the per-user folders by default.</param>
    /// <param name="buildSettingsPath">The builds' settings.json; next to the host's session.json by default.</param>
    public MainWindowViewModel(ISetupCandidatesProvider? setupProvider = null, bool showOnboarding = true, SessionHost? host = null, string? buildSettingsPath = null)
    {
        Dialog = new AppDialogService();
        Host = host ?? new SessionHost();
        Workspace = new BuildWorkspace(Host, buildSettingsPath);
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
            new("rules", Loc.T("Rules"), Loc.T("Who wears what"), Rules = new RulesViewModel(this, Workspace), Select),
            new("builds", Loc.T("Builds"), Loc.T("Saved sets of rules"), BuildsPage = new BuildsViewModel(this, Workspace, Dialog), Select),
            new("settings", Loc.T("Settings"), Loc.T("Language, text size and game setup"), new SettingsViewModel(this, Workspace), Select),
        ];
        IsOnboarding = showOnboarding;
        NavItems[0].IsSelected = true;
        StatusText = Loc.T("Ready. Scan your mods to get started.");
        Host.PropertyChanged += (_, e) => OnHostChanged(e.PropertyName);
        Host.Opened += (_, _) => UpdateFromSession();
        Host.CategoriesChanged += (_, _) => UpdateFromSession();
        Workspace.Changed += (_, _) => { UpdateBuilds(); _ = SimulateAsync(); };
        Dialog.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(AppDialogService.IsOpen)) OnPropertyChanged(nameof(IsShellEnabled)); };
        UpdateBuilds();
    }

    public BuildWorkspace Workspace { get; }
    public RulesViewModel Rules { get; }
    public BuildsViewModel BuildsPage { get; }
    /// <summary>The open rule wizard (or whole-build Check &amp; save), if any.</summary>
    public RuleEditorViewModel? Editor => CurrentPage as RuleEditorViewModel;
    /// <summary>The repatch dialog (PLAN §10.9) while it is open.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsRepatchOpen), nameof(IsShellEnabled))] public partial RepatchViewModel? Repatch { get; private set; }
    public bool IsRepatchOpen => Repatch is not null;
    public bool IsShellEnabled => !Dialog.IsOpen && Repatch is null;
    /// <summary>The shell's "Check &amp; save" hides while the editor shows its own Save button (one primary per page).</summary>
    public bool IsCheckAndSaveVisible => CurrentPage is not RuleEditorViewModel;

    partial void OnCurrentPageChanged(PageViewModel? value) { OnPropertyChanged(nameof(IsCheckAndSaveVisible)); OnPropertyChanged(nameof(Editor)); }

    /// <summary>A rule editor that is left is done: its unsaved plan's temporary files go.</summary>
    partial void OnCurrentPageChanged(PageViewModel? oldValue, PageViewModel? newValue)
    {
        if (oldValue is IDisposable done && !ReferenceEquals(oldValue, newValue)) done.Dispose();
    }

    private bool updatingBuilds;
    private int simulationVersion;

    /// <summary>People shows "will most likely wear X" with the active build's rules, saved or not.</summary>
    public async Task SimulateAsync()
    {
        var version = ++simulationVersion;
        if (!Host.Session.IsOpen) return;
        var build = BuildWorkspace.Copy(Workspace.Active);
        if (build.ActiveAssignments.All(a => a.Legacy is not null && build.IsLegacy)) { People.SetSimulation(null); return; }
        try
        {
            if (await Workspace.EnvironmentAsync(build) is null || version != simulationVersion) return;
            var session = Host.Session;
            var simulation = await Workspace.RunWithEnvironmentAsync(() => session.Simulate(build));
            if (version == simulationVersion) People.SetSimulation(simulation);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException)
        {
            if (version == simulationVersion) People.SetSimulation(null);
        }
    }

    /// <summary>Header switcher and sidebar summary from the builds.</summary>
    private void UpdateBuilds()
    {
        updatingBuilds = true;
        try
        {
            Builds = Workspace.Builds.Select(b => b.Name).ToList();
            SelectedBuild = Workspace.Active.Name;
        }
        finally { updatingBuilds = false; }
        var (rules, people) = Workspace.Summary();
        SummaryTitle = rules == 1 ? Loc.F($"1 rule · {people} people") : Loc.F($"{rules} rules · {people} people");
        if (rules > 0) SummaryText = Loc.F($"{people} people get new clothes in \"{Workspace.Active.Name}\".");
        else if (Host.Session.IsOpen) UpdateSessionSummaryText();
        else SummaryText = Loc.T("No one gets new clothes yet.");
    }

    partial void OnSelectedBuildChanged(string value)
    {
        if (updatingBuilds || value is null) return;
        var index = Builds.ToList().IndexOf(value);
        if (index >= 0 && index < Workspace.Builds.Count) Workspace.Switch(Workspace.Builds[index]);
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
        UpdateBuilds();
        StatusText = session.Skipped.Count > 0
            ? Loc.F($"Ready. {people} people and {session.Outfits.Count} outfits found. {session.Skipped.Count} mods could not be read and were skipped.")
            : Loc.F($"Ready. {people} people and {session.Outfits.Count} outfits found. Nothing in your game or mods was changed.");
    }

    private void UpdateSessionSummaryText()
    {
        var session = Host.Session;
        var dressed = session.Npcs.Count(n => n.Dress.IsDressedByRule);
        SummaryText = dressed == 0 ? Loc.F($"No rules yet. {session.Npcs.Count} people and {session.OutfitMods.Count} outfit mods found; nothing in your game changes.")
            : Loc.F($"No rules of yours yet. Your mods already dress {dressed} people.");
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

    /// <summary>"Give these people an outfit…" / "Give this outfit to people…": the wizard, pre-filled.</summary>
    private Task AssignAsync(AssignTargets targets)
    {
        var editor = OpenEditor(null);
        if (editor is null) return Task.CompletedTask;
        if (targets.CategoryIds.Count > 0) editor.ChooseGroups(targets.CategoryIds);
        else foreach (var key in targets.People.Take(200)) editor.AddPerson(key);
        var outfits = targets.OutfitIds.Select(id => Host.Session.FindOutfit(id)).Where(o => o is { Kind: OutfitKind.Outfit })
            .Select(o => FormRefData.Parse(o!.Id, o.EditorId, o.Name)).OfType<FormRefData>().ToList();
        if (outfits.Count == 1) editor.SetAlways(outfits[0]);
        else if (outfits.Count is > 1 and <= 6) foreach (var outfit in outfits) editor.AddSometimes(outfit);
        if (editor.HasMatches) editor.GoTo(outfits.Count > 0 ? RuleEditorViewModel.CheckStep : RuleEditorViewModel.AlwaysStep);
        return Task.CompletedTask;
    }

    /// <summary>Opens the wizard on a draft of the active build: a new rule (null) or an existing one by id.</summary>
    public RuleEditorViewModel? OpenEditor(string? ruleId)
    {
        var draft = BuildWorkspace.Copy(Workspace.Active);
        Assignment rule;
        var isNew = ruleId is null;
        if (ruleId is null)
        {
            rule = new Assignment { Order = draft.Assignments.Count == 0 ? 0 : draft.Assignments.Max(a => a.Order) + 1 };
            draft.Assignments.Add(rule);
        }
        else rule = draft.Assignments.FirstOrDefault(a => a.Id == ruleId) ?? throw new KeyNotFoundException(ruleId);
        var editor = new RuleEditorViewModel(Workspace, Dialog, this, draft, rule, isNew);
        ShowPage(editor);
        return editor;
    }

    public void EditRule(string ruleId) => OpenEditor(ruleId);

    public Task CheckAndSaveAsync() => CheckAndSave();

    public Task<HandEditChoice?> AskRepatchAsync(GenerationPlan plan)
    {
        var dialog = new RepatchViewModel(plan);
        Repatch = dialog;
        return Finish(dialog);
        async Task<HandEditChoice?> Finish(RepatchViewModel open)
        {
            try { return await open.Result; }
            finally { if (Repatch == open) Repatch = null; }
        }
    }

    public void CloseEditor(string page) => Navigate(page);

    public void ChangeSetup() => ShowOnboarding();

    public AppDialogService Dialog { get; }
    public OnboardingViewModel Onboarding { get; }
    public ObservableCollection<NavItemViewModel> NavItems { get; }
    [ObservableProperty] public partial IReadOnlyList<string> Builds { get; private set; } = [];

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
        if (Repatch is not null) { Repatch.Cancel(); return true; }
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

    /// <summary>The single primary action: Check &amp; save for the active build (or make the first rule).</summary>
    [RelayCommand] private async Task CheckAndSave()
    {
        if (Workspace.Active.Assignments.Count == 0)
        {
            var answer = await Dialog.ShowAsync(new DialogRequest(Loc.T("Nothing to save yet"),
                Loc.T("Make a rule first. Then Check & save looks for problems and writes your distribution file."),
                [new DialogButton(Loc.T("Close"), "close", IsCancel: true), new DialogButton(Loc.T("Make my first rule"), "rule", IsPrimary: true)],
                NoticeSeverity.Fyi));
            if (answer == "rule") await NewRuleAsync();
            return;
        }
        ShowPage(new RuleEditorViewModel(Workspace, Dialog, this, BuildWorkspace.Copy(Workspace.Active), null, false));
    }

    public Task NewRuleAsync() { OpenEditor(null); return Task.CompletedTask; }

    public Task NewBuildAsync() { Navigate("builds"); BuildsPage.StartNewCommand.Execute(null); return Task.CompletedTask; }
}
