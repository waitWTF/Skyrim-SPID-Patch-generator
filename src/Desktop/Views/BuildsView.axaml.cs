using Avalonia.Controls;
using Avalonia.Platform.Storage;
using WearableDistributor.Builds;
using WearableDistributor.Desktop.ViewModels;

namespace WearableDistributor.Desktop.Views;

/// <summary>Builds page; folder and file pickers use the native StorageProvider on every OS.</summary>
public partial class BuildsView : UserControl
{
    public BuildsView() => InitializeComponent();

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is not BuildsViewModel vm) return;
        vm.PickFolder ??= PickFolderAsync;
        vm.PickSaveFile ??= PickSaveAsync;
        vm.PickOpenFile ??= PickOpenAsync;
    }

    private IStorageProvider? Storage => TopLevel.GetTopLevel(this)?.StorageProvider;

    private static readonly FilePickerFileType BuildFile = new(Loc.T("Build file")) { Patterns = ["*" + BuildStore.ExportExtension] };

    private async Task<string?> PickFolderAsync()
    {
        if (Storage is not { CanPickFolder: true } storage) return null;
        var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = Loc.T("Choose the folder this build saves to") });
        return folders.FirstOrDefault()?.TryGetLocalPath();
    }

    private async Task<string?> PickSaveAsync(string suggested)
    {
        if (Storage is not { CanSave: true } storage) return null;
        var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions { Title = Loc.T("Export build"), SuggestedFileName = suggested, FileTypeChoices = [BuildFile] });
        return file?.TryGetLocalPath();
    }

    private async Task<string?> PickOpenAsync()
    {
        if (Storage is not { CanOpen: true } storage) return null;
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions { Title = Loc.T("Import build"), FileTypeFilter = [BuildFile] });
        return files.FirstOrDefault()?.TryGetLocalPath();
    }
}
