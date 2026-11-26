using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WearableDistributor.Desktop.Rules;
using WearableDistributor.Desktop.Themes;

namespace WearableDistributor.Desktop.ViewModels;

/// <summary>What pages may ask the shell to do.</summary>
public interface IShellActions
{
    Task ScanAsync();
    Task NewRuleAsync();
    Task NewBuildAsync();
    /// <summary>Opens the wizard for an existing rule of the active build.</summary>
    void EditRule(string ruleId);
    /// <summary>Opens Check &amp; save for the active build.</summary>
    Task CheckAndSaveAsync();
    /// <summary>Opens onboarding again to pick another game setup.</summary>
    void ChangeSetup();
}

/// <summary>A text-size choice for Settings.</summary>
public sealed record TextSizeOption(double Scale, string Label);

/// <summary>A SPID version in plain words, with what it changes.</summary>
public sealed record SpidVersionOption(string Version, string Label, string Help)
{
    public override string ToString() => Label;
}

/// <summary>Settings: SPID version (per build), text size, language and the game setup.</summary>
public sealed partial class SettingsViewModel : PageViewModel
{
    private readonly IShellActions? shell;
    private readonly BuildWorkspace? workspace;
    private bool loading;

    public SettingsViewModel(IShellActions? shell = null, BuildWorkspace? workspace = null) : base(Loc.T("Settings"), Loc.T("Language, text size and where things are saved."))
    {
        this.shell = shell; this.workspace = workspace;
        loading = true;
        TextSizes = FontScale.Steps.Select(s => new TextSizeOption(s, Loc.F($"{s * 100:0} %"))).ToList();
        SelectedTextSize = TextSizes.OrderBy(t => Math.Abs(t.Scale - FontScale.Current)).First();
        Languages = Loc.Languages;
        SelectedLanguage = Languages.FirstOrDefault(l => l.Code.Equals(Loc.Preference, StringComparison.OrdinalIgnoreCase)) ?? Languages[0];
        SpidVersions =
        [
            new("7.3", Loc.T("SPID 7.3 or newer (recommended)"), Loc.T("Each person keeps their random pick for the whole playthrough.")),
            new("7.2", Loc.T("SPID 7.2"), Loc.T("Random picks are made again every time the game starts.")),
            new("6.x", Loc.T("SPID 6 or older"), Loc.T("For old setups. Random picks are made again every game start, and files are read in a different order.")),
        ];
        if (workspace is not null) workspace.Changed += (_, _) => LoadVersion();
        LoadVersion();
    }

    public IReadOnlyList<TextSizeOption> TextSizes { get; }
    public IReadOnlyList<LanguageOption> Languages { get; }
    public IReadOnlyList<SpidVersionOption> SpidVersions { get; }
    [ObservableProperty] public partial TextSizeOption SelectedTextSize { get; set; }
    [ObservableProperty] public partial LanguageOption SelectedLanguage { get; set; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(SpidHelp))] public partial SpidVersionOption? SelectedSpidVersion { get; set; }
    [ObservableProperty] public partial string? LanguageSavedText { get; private set; }
    public string SpidHelp => SelectedSpidVersion?.Help ?? "";
    public string SpidIntro => Loc.T("Spell Perk Item Distributor (SPID) is the mod that applies your rules in the game. Pick the version you have installed, so the app only writes what it understands.");
    public bool HasWorkspace => workspace is not null;
    [RelayCommand] private void ChangeSetup() => shell?.ChangeSetup();

    public string LanguageNote => Loc.T("The new language is used the next time the app starts.");

    private void LoadVersion()
    {
        if (workspace is null) return;
        loading = true;
        try
        {
            var current = workspace.Active.SpidTarget.ParsedVersion;
            SelectedSpidVersion = SpidVersions.FirstOrDefault(v => Spid.SpidOptions.TryParseVersion(v.Version, out var parsed) && parsed == current) ?? SpidVersions[0];
        }
        finally { loading = false; }
    }

    partial void OnSelectedSpidVersionChanged(SpidVersionOption? value)
    {
        if (loading || value is null || workspace is null) return;
        workspace.Edit(workspace.Active, Loc.T("SPID version changed"), b => b.SpidTarget.Version = value.Version);
    }

    partial void OnSelectedTextSizeChanged(TextSizeOption value)
    {
        if (Avalonia.Application.Current is { } app) FontScale.Apply(app, value.Scale);
    }

    /// <summary>Stored in settings.json (read at start-up by <see cref="Loc.InitializeFromSettings"/>).</summary>
    partial void OnSelectedLanguageChanged(LanguageOption value)
    {
        if (loading || workspace is null || value.Code.Equals(workspace.Store.Preferences.Language, StringComparison.OrdinalIgnoreCase)) return;
        workspace.Store.Preferences.Language = value.Code;
        LanguageSavedText = workspace.TrySave() ? Loc.T("Saved. Restart the app to see the new language.") : workspace.SaveError;
    }
}
