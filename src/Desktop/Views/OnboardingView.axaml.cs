using Avalonia.Controls;
using Avalonia.Platform.Storage;
using WearableDistributor.Desktop.Onboarding;

namespace WearableDistributor.Desktop.Views;

public partial class OnboardingView : UserControl
{
    public OnboardingView() => InitializeComponent();

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is OnboardingViewModel vm) vm.PickFolder = PickFolderAsync;
    }

    /// <summary>Native folder picker on every OS (07 §1: StorageProvider), converted to a local path.</summary>
    private async Task<string?> PickFolderAsync()
    {
        var storage = TopLevel.GetTopLevel(this)?.StorageProvider;
        if (storage is null || !storage.CanPickFolder) return null;
        var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = Loc.T("Choose your Skyrim Data folder or mod manager folder"), AllowMultiple = false,
        });
        return folders.FirstOrDefault()?.TryGetLocalPath();
    }
}
