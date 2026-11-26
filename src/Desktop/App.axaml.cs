using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using WearableDistributor.Desktop.Themes;
using WearableDistributor.Desktop.ViewModels;
using WearableDistributor.Desktop.Views;

namespace WearableDistributor.Desktop;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        FontScale.ApplyPlatformFont(this);
        FontScale.Apply(this, 1.0);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // Onboarding only on the first run; afterwards the saved setup opens straight away (Settings › Change game setup…).
            var saved = WearableDistributor.Session.SessionSettings.Load();
            var firstRun = !(saved.FirstRunDone && saved.HasSetup);
            var vm = new MainWindowViewModel(showOnboarding: firstRun);
            desktop.MainWindow = new MainWindow { DataContext = vm };
            if (firstRun) _ = vm.Onboarding.LoadAsync();
            else _ = vm.OpenSavedAsync(saved);
        }
        base.OnFrameworkInitializationCompleted();
    }
}
