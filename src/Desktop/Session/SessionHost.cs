using CommunityToolkit.Mvvm.ComponentModel;
using WearableDistributor.Session;

namespace WearableDistributor.Desktop.Session;

public enum SessionState { None, Loading, Ready, Failed }

/// <summary>
/// The app's one <see cref="GameSession"/> plus its UI state: loading with progress, ready, or failed with a plain
/// message. Onboarding, the status bar, the sidebar summary and every page read it. Opening runs in the background;
/// events and properties change on the caller's (UI) thread.
/// </summary>
public sealed partial class SessionHost : ObservableObject
{
    private CancellationTokenSource? work;

    public SessionHost(GameSession? session = null, string? settingsPath = null)
    {
        Session = session ?? new GameSession();
        SettingsPath = settingsPath ?? SessionSettings.DefaultPath;
        Session.CategoriesChanged += (_, _) => CategoriesChanged?.Invoke(this, EventArgs.Empty);
    }

    public GameSession Session { get; }
    public string SettingsPath { get; }

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsLoading), nameof(IsReady), nameof(IsFailed), nameof(IsEmpty))]
    public partial SessionState State { get; private set; }
    [ObservableProperty] public partial double Progress { get; private set; }
    [ObservableProperty] public partial string ProgressText { get; private set; } = "";
    [ObservableProperty] public partial string? ErrorText { get; private set; }
    [ObservableProperty] public partial string? ErrorDetails { get; private set; }
    /// <summary>"Your mods changed since the last save".</summary>
    [ObservableProperty] public partial bool HasChanges { get; private set; }

    public bool IsLoading => State == SessionState.Loading;
    public bool IsReady => State == SessionState.Ready;
    public bool IsFailed => State == SessionState.Failed;
    public bool IsEmpty => State == SessionState.None;

    /// <summary>A setup was opened (or opened again); pages rebuild their lists.</summary>
    public event EventHandler? Opened;
    /// <summary>A category correction changed groups and counts.</summary>
    public event EventHandler? CategoriesChanged;

    /// <summary>
    /// Opens <paramref name="setup"/>. Cancelling returns null and leaves the previous session as it was.
    /// Other failures set <see cref="SessionState.Failed"/> and are rethrown for the caller.
    /// </summary>
    public async Task<SessionOpenResult?> OpenAsync(GameSetupCandidate setup, IProgress<SessionProgress>? extra = null, CancellationToken cancellationToken = default)
    {
        work?.Cancel();
        work = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var token = work.Token;
        var previous = State;
        State = SessionState.Loading; Progress = 0; ProgressText = Loc.T("Getting ready…"); ErrorText = null; ErrorDetails = null;
        var progress = new Progress<SessionProgress>(p => { Report(p); extra?.Report(p); });
        try
        {
            var result = await Session.OpenAsync(setup, progress, token);
            State = SessionState.Ready; HasChanges = false; Progress = 100;
            Opened?.Invoke(this, EventArgs.Empty);
            return result;
        }
        catch (OperationCanceledException)
        {
            State = Session.IsOpen && previous == SessionState.Ready ? SessionState.Ready : SessionState.None;
            return null;
        }
        catch (Exception e)
        {
            State = SessionState.Failed;
            ErrorText = Plain(e);
            ErrorDetails = e.GetType().Name + ": " + e.Message;
            throw;
        }
    }

    /// <summary>Reads the open setup again (Scan button, "Check &amp; update").</summary>
    public async Task<SessionOpenResult?> RescanAsync()
    {
        if (Session.Setup is not { } setup) return null;
        try { return await OpenAsync(setup); }
        catch (Exception e) when (e is not OperationCanceledException) { return null; }
    }

    public void Cancel() => work?.Cancel();

    /// <summary>Compares the load order with the one that was opened and raises the banner when it changed.</summary>
    public bool CheckForChanges()
    {
        if (State != SessionState.Ready) return false;
        return HasChanges = Session.HasChangedSinceOpen();
    }

    /// <summary>Remembers the chosen setup and that onboarding is done (Settings has "Change game setup…").</summary>
    public void RememberSetup(GameSetupCandidate chosen)
    {
        var settings = SessionSettings.Load(SettingsPath);
        settings.Remember(chosen, GameSession.LabelFor(chosen));
        try { settings.Save(SettingsPath); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { ErrorDetails = e.Message; }
    }

    public SessionSettings LoadSettings() => SessionSettings.Load(SettingsPath);

    private void Report(SessionProgress p)
    {
        switch (p.Stage)
        {
            case SessionStage.Reading:
                Progress = p.Total == 0 ? 0 : 80.0 * p.Done / p.Total;
                ProgressText = Loc.F($"Reading your mods… {p.Done} of {p.Total}");
                break;
            case SessionStage.Sorting: Progress = 82; ProgressText = Loc.T("Sorting people into groups…"); break;
            case SessionStage.Outfits: Progress = 88; ProgressText = Loc.T("Looking at the outfits your mods add…"); break;
            case SessionStage.Rules: Progress = 94; ProgressText = Loc.T("Checking which rules already dress people…"); break;
            case SessionStage.Done: Progress = 100; break;
            default: ProgressText = Loc.T("Getting ready…"); break;
        }
    }

    private static string Plain(Exception e) => e switch
    {
        FileNotFoundException => Loc.T("We couldn't find the main game file (Skyrim.esm) in this setup. Choose the game folder or your mod manager folder again."),
        DirectoryNotFoundException => Loc.T("A folder of this setup is missing. Check that the game and your mod manager are still where they were."),
        UnauthorizedAccessException => Loc.T("We aren't allowed to read some of your game files. Check the folder permissions, then try again."),
        _ => Loc.T("Something went wrong while reading your mods. Nothing in your game or mods was changed. Try again, or choose the setup again."),
    };
}
