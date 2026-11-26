using Avalonia.Controls;
using Avalonia.Controls.Templates;
using WearableDistributor.Desktop.Onboarding;
using WearableDistributor.Desktop.ViewModels;
using WearableDistributor.Desktop.Views;

namespace WearableDistributor.Desktop;

/// <summary>Maps each page view model to its view. Explicit (no reflection) so it stays trim-safe.</summary>
public sealed class ViewLocator : IDataTemplate
{
    public Control? Build(object? param) => param switch
    {
        PeopleViewModel => new PeopleView(),
        OutfitsViewModel => new OutfitsView(),
        RulesViewModel => new RulesView(),
        WearableDistributor.Desktop.Rules.RuleEditorViewModel => new RuleEditorView(),
        BuildsViewModel => new BuildsView(),
        SettingsViewModel => new SettingsView(),
        OnboardingViewModel => new OnboardingView(),
        GalleryViewModel => new GalleryView(),
        _ => new TextBlock { Text = param?.GetType().Name },
    };

    public bool Match(object? data) => data is PageViewModel;
}
