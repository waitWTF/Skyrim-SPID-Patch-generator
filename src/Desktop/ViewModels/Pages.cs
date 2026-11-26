using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WearableDistributor.Desktop.Categories;
using WearableDistributor.Desktop.Themes;

namespace WearableDistributor.Desktop.ViewModels;

/// <summary>Placeholder actions the shell provides to pages until the real services arrive (WS1–WS5).</summary>
public interface IShellActions
{
    Task ScanAsync();
    Task NewRuleAsync();
    Task NewBuildAsync();
    /// <summary>Opens onboarding again to pick another game setup.</summary>
    void ChangeSetup();
}

/// <summary>Rules (PLAN §10.7). Placeholder: empty state #10 from 05 §4.2.</summary>
public sealed partial class RulesViewModel(IShellActions shell) : PageViewModel(Loc.T("Rules"), Loc.T("Rules say who wears what. When rules overlap, the higher one wins."))
{
    public string EmptyTitle => Loc.T("No rules yet");
    public string EmptyText => Loc.T("Dress up Skyrim in three steps: choose who, choose what they wear, then check and save. Start with an example: Farmers wear farm clothes.");
    public string EmptyAction => Loc.T("Make my first rule");
    public override string PrimaryActionText => EmptyAction;
    public override Task PrimaryAsync() => shell.NewRuleAsync();
    [RelayCommand] private Task NewRule() => shell.NewRuleAsync();
}

/// <summary>Builds (PLAN §10.8). Placeholder empty state.</summary>
public sealed partial class BuildsViewModel(IShellActions shell) : PageViewModel(Loc.T("Builds"), Loc.T("A build is a saved set of rules. Each build becomes one mod you turn on in your mod manager."))
{
    public string EmptyTitle => Loc.T("No builds yet");
    public string EmptyText => Loc.T("Make a build to keep your rules together. You can have one for each playthrough.");
    public string EmptyAction => Loc.T("New build");
    public override string PrimaryActionText => EmptyAction;
    public override Task PrimaryAsync() => shell.NewBuildAsync();
    [RelayCommand] private Task NewBuild() => shell.NewBuildAsync();
}

/// <summary>A text-size choice for Settings.</summary>
public sealed record TextSizeOption(double Scale, string Label);

/// <summary>Settings. Real content: language (read-only list for now) and the global text size.</summary>
public sealed partial class SettingsViewModel : PageViewModel
{
    private readonly IShellActions? shell;

    public SettingsViewModel(IShellActions? shell = null) : base(Loc.T("Settings"), Loc.T("Language, text size and where things are saved."))
    {
        this.shell = shell;
        TextSizes = FontScale.Steps.Select(s => new TextSizeOption(s, Loc.F($"{s * 100:0} %"))).ToList();
        SelectedTextSize = TextSizes.OrderBy(t => Math.Abs(t.Scale - FontScale.Current)).First();
        Languages = Loc.Languages;
        SelectedLanguage = Languages.FirstOrDefault(l => l.Code.Equals(Loc.Preference, StringComparison.OrdinalIgnoreCase)) ?? Languages[0];
    }

    public IReadOnlyList<TextSizeOption> TextSizes { get; }
    public IReadOnlyList<LanguageOption> Languages { get; }
    [ObservableProperty] public partial TextSizeOption SelectedTextSize { get; set; }
    [ObservableProperty] public partial LanguageOption SelectedLanguage { get; set; }
    [RelayCommand] private void ChangeSetup() => shell?.ChangeSetup();

    public string LanguageNote => Loc.T("The new language is used the next time the app starts.");

    partial void OnSelectedTextSizeChanged(TextSizeOption value)
    {
        if (Avalonia.Application.Current is { } app) FontScale.Apply(app, value.Scale);
    }
}
