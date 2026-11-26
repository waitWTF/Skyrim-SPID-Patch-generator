using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WearableDistributor.Desktop.Dialogs;
using WearableDistributor.Desktop.ViewModels;

namespace WearableDistributor.Desktop.Onboarding;

public enum OnboardingState { Finding, Choose, Scanning, ScanProblems }

/// <summary>One radio row on the onboarding page.</summary>
public sealed partial class SetupChoiceViewModel(SetupCandidate candidate) : ObservableObject
{
    public SetupCandidate Candidate { get; } = candidate;
    public string Title => Candidate.Kind switch
    {
        SetupKind.Demo => Loc.T("Try the demo – no game needed"),
        SetupKind.ChooseFolder => Loc.T("Choose a folder myself…"),
        _ => Candidate.Detail is null ? Candidate.Title : $"{Candidate.Title} · {Candidate.Detail}",
    };
    public string? StatusText => Candidate.Kind is SetupKind.Demo or SetupKind.ChooseFolder ? null : Candidate.IsFound ? Loc.T("found") : Loc.T("not found");
    public bool HasStatus => StatusText is not null;
    [ObservableProperty] public partial bool IsSelected { get; set; }
}

/// <summary>First launch (PLAN §10.3): where is your game, then the first scan. States: finding, choose, scanning, problems.</summary>
public sealed partial class OnboardingViewModel : PageViewModel
{
    private readonly ISetupCandidatesProvider provider;
    private readonly IAppDialog dialog;
    private CancellationTokenSource? work;
    private ScanOutcome? lastOutcome;

    public OnboardingViewModel(ISetupCandidatesProvider provider, IAppDialog dialog)
        : base(Loc.T("Welcome"), Loc.T("Dress up Skyrim in three steps"))
    {
        this.provider = provider; this.dialog = dialog;
    }

    /// <summary>Raised when the user has a scanned setup (or the demo) and the shell should open.</summary>
    public event EventHandler<SetupCandidate>? Completed;
    /// <summary>Set by the view: opens the native folder picker (StorageProvider) and returns a local path.</summary>
    public Func<Task<string?>>? PickFolder { get; set; }

    public ObservableCollection<SetupChoiceViewModel> Choices { get; } = [];
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsFinding), nameof(IsChoosing), nameof(IsScanning), nameof(HasScanProblems))]
    public partial OnboardingState State { get; set; } = OnboardingState.Finding;
    [ObservableProperty] public partial bool FindFailed { get; set; }
    [ObservableProperty] public partial string? ProgressText { get; set; }
    [ObservableProperty] public partial double ProgressValue { get; set; }
    [ObservableProperty] public partial string? ProblemText { get; set; }

    public bool IsFinding => State == OnboardingState.Finding;
    public bool IsChoosing => State is OnboardingState.Choose;
    public bool IsScanning => State == OnboardingState.Scanning;
    public bool HasScanProblems => State == OnboardingState.ScanProblems;
    public SetupChoiceViewModel? SelectedChoice => Choices.FirstOrDefault(c => c.IsSelected);

    public override string PrimaryActionText => Loc.T("Scan my mods");

    public IReadOnlyList<string> FindFailedMessages => [Loc.T("You can still try the demo or choose the folder yourself.")];
    public IReadOnlyList<Controls.NoticeAction> FindFailedActions => [new(Loc.T("Try again"), RetryCommand)];
    public IReadOnlyList<Controls.NoticeAction> ProblemActions => ScanFailed
        ? [new(Loc.T("Choose again"), BackToChoicesCommand), new(Loc.T("Try again"), TryAgainCommand)]
        : [new(Loc.T("Show which"), ShowSkippedCommand), new(Loc.T("Try again"), TryAgainCommand)];

    [RelayCommand] private void BackToChoices() { ScanFailed = false; State = OnboardingState.Choose; }

    public async Task LoadAsync()
    {
        work?.Cancel(); work = new CancellationTokenSource();
        State = OnboardingState.Finding; FindFailed = false;
        IReadOnlyList<SetupCandidate> found;
        try { found = await provider.FindAsync(work.Token); }
        catch (OperationCanceledException) { return; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            found = []; FindFailed = true;
        }
        Choices.Clear();
        foreach (var c in found) Choices.Add(new SetupChoiceViewModel(c));
        Choices.Add(new SetupChoiceViewModel(new SetupCandidate(SetupKind.Demo, "Demo")));
        Choices.Add(new SetupChoiceViewModel(new SetupCandidate(SetupKind.ChooseFolder, "Folder")));
        Choices[0].IsSelected = true;
        State = OnboardingState.Choose;
    }

    [RelayCommand] private Task Retry() => LoadAsync();

    public override async Task PrimaryAsync() => await Scan();

    [RelayCommand] private async Task Scan()
    {
        var choice = SelectedChoice;
        if (choice is null || State == OnboardingState.Scanning) return;
        var candidate = choice.Candidate;
        if (candidate.Kind == SetupKind.ChooseFolder)
        {
            var path = PickFolder is null ? null : await PickFolder();
            if (string.IsNullOrEmpty(path)) return;
            candidate = candidate with { Path = path, Title = Path.GetFileName(path.TrimEnd('/', '\\')) };
        }
        work?.Cancel(); work = new CancellationTokenSource();
        State = OnboardingState.Scanning;
        ProgressValue = 0; ProgressText = Loc.T("Reading your mods…");
        var progress = new Progress<ScanProgress>(p =>
        {
            ProgressValue = p.Total == 0 ? 0 : 100.0 * p.Done / p.Total;
            ProgressText = Loc.F($"Reading your mods… {p.Done} of {p.Total}");
        });
        try
        {
            lastOutcome = await provider.ScanAsync(candidate, progress, work.Token);
        }
        catch (OperationCanceledException) { State = OnboardingState.Choose; return; }
        catch (SetupNotFoundException)
        {
            Fail(Loc.T("That folder doesn't look like a Skyrim setup. Choose the game folder, its Data folder, or your Mod Organizer 2 folder."));
            return;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Fail(Loc.T("We couldn't read your mods. Nothing in your game or mods was changed. Try again, or choose another setup."));
            return;
        }
        ScanFailed = false;
        if (lastOutcome.Skipped.Count > 0)
        {
            ProblemText = Loc.F($"We couldn't read {lastOutcome.Skipped.Count} mods. They were skipped.");
            State = OnboardingState.ScanProblems;
            pendingCandidate = candidate;
            return;
        }
        Completed?.Invoke(this, candidate);
    }

    private SetupCandidate? pendingCandidate;

    /// <summary>The scan did not work at all: show what happened and what to do; "Continue" is hidden.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanContinue), nameof(ProblemActions))] public partial bool ScanFailed { get; set; }
    public bool CanContinue => HasScanProblems && !ScanFailed;

    private void Fail(string message)
    {
        ScanFailed = true; lastOutcome = null; pendingCandidate = null;
        ProblemText = message;
        State = OnboardingState.ScanProblems;
    }

    partial void OnStateChanged(OnboardingState value) => OnPropertyChanged(nameof(CanContinue));

    [RelayCommand] private void CancelScan() => work?.Cancel();

    [RelayCommand] private Task ShowSkipped() => dialog.ShowAsync(new DialogRequest(
        Loc.T("Mods that were skipped"), string.Join("\n", lastOutcome?.Skipped ?? []),
        [new DialogButton(Loc.T("Close"), "close", IsPrimary: true, IsCancel: true)]));

    [RelayCommand] private void ContinueAnyway() { if (pendingCandidate is not null) Completed?.Invoke(this, pendingCandidate); }

    [RelayCommand] private Task TryAgain() => Scan();

    public override bool GoBack()
    {
        if (State == OnboardingState.Scanning) { work?.Cancel(); return true; }
        if (State == OnboardingState.ScanProblems) { State = OnboardingState.Choose; return true; }
        return false;
    }
}
