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
}

/// <summary>People (PLAN §10.4). Placeholder: group tree on the left, empty state in the middle.</summary>
public sealed partial class PeopleViewModel(IShellActions shell) : PageViewModel(Loc.T("People"), Loc.T("Everyone in your game, sorted into groups you can dress."))
{
    public CategoryTreeViewModel Groups { get; } = new(SampleData.Categories());
    public string EmptyTitle => Loc.T("Pick a group");
    public string EmptyText => Loc.T("Pick a group on the left, like Farmers or Bandits, to see who's in it and what they wear.");
    public string EmptyAction => Loc.T("Scan my mods");
    [RelayCommand] private Task Scan() => shell.ScanAsync();
}

/// <summary>Outfits (PLAN §10.5). Placeholder: empty state #2 from 05 §4.2.</summary>
public sealed partial class OutfitsViewModel(IShellActions shell) : PageViewModel(Loc.T("Outfits"), Loc.T("Every outfit your mods add, and who wears it."))
{
    public string EmptyTitle => Loc.T("No outfits yet");
    public string EmptyText => Loc.T("We haven't looked at your mods yet. Scan my mods finds every outfit you have installed. Nothing is changed.");
    public string EmptyAction => Loc.T("Scan my mods");
    public override string PrimaryActionText => EmptyAction;
    public override Task PrimaryAsync() => shell.ScanAsync();
    [RelayCommand] private Task Scan() => shell.ScanAsync();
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
    public SettingsViewModel() : base(Loc.T("Settings"), Loc.T("Language, text size and where things are saved."))
    {
        TextSizes = FontScale.Steps.Select(s => new TextSizeOption(s, Loc.F($"{s * 100:0} %"))).ToList();
        SelectedTextSize = TextSizes.OrderBy(t => Math.Abs(t.Scale - FontScale.Current)).First();
        Languages = Loc.Languages;
        SelectedLanguage = Languages.FirstOrDefault(l => l.Code.Equals(Loc.Preference, StringComparison.OrdinalIgnoreCase)) ?? Languages[0];
    }

    public IReadOnlyList<TextSizeOption> TextSizes { get; }
    public IReadOnlyList<LanguageOption> Languages { get; }
    [ObservableProperty] public partial TextSizeOption SelectedTextSize { get; set; }
    [ObservableProperty] public partial LanguageOption SelectedLanguage { get; set; }
    public string LanguageNote => Loc.T("The new language is used the next time the app starts.");

    partial void OnSelectedTextSizeChanged(TextSizeOption value)
    {
        if (Avalonia.Application.Current is { } app) FontScale.Apply(app, value.Scale);
    }
}
