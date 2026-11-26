using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using WearableDistributor.Desktop.Rules;

namespace WearableDistributor.Desktop.Views;

/// <summary>The rule wizard. The current step is scrolled into view; the folder picker uses the native StorageProvider.</summary>
public partial class RuleEditorView : UserControl
{
    private RuleEditorViewModel? observed;

    public RuleEditorView()
    {
        InitializeComponent();
        // Lists (groups, outfits) swallow Enter; in the wizard Enter always means "next" unless a text box or button owns it.
        AddHandler(KeyDownEvent, OnEnter, Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
    }

    private void OnEnter(object? sender, Avalonia.Input.KeyEventArgs e)
    {
        if (e.Key != Avalonia.Input.Key.Enter || e.KeyModifiers != Avalonia.Input.KeyModifiers.None || observed is null) return;
        if (e.Source is TextBox or Button or AutoCompleteBox or ComboBox) return;
        if (e.Source is Avalonia.Visual visual && Avalonia.VisualTree.VisualExtensions.FindAncestorOfType<TextBox>(visual) is not null) return;
        e.Handled = true;
        _ = observed.PrimaryAsync();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (observed is not null) observed.PropertyChanged -= OnVmChanged;
        observed = DataContext as RuleEditorViewModel;
        if (observed is null) return;
        observed.PropertyChanged += OnVmChanged;
        observed.PickFolder ??= PickFolderAsync;
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(RuleEditorViewModel.CurrentStep) || observed is null || observed.IsExpert) return;
        Control? card = observed.CurrentStep switch
        {
            RuleEditorViewModel.WhoStep => WhoCard, RuleEditorViewModel.AlwaysStep => AlwaysCard,
            RuleEditorViewModel.SometimesStep => SometimesCard, _ => CheckCard,
        };
        Dispatcher.UIThread.Post(() => card?.BringIntoView(), DispatcherPriority.Loaded);
    }

    private async Task<string?> PickFolderAsync()
    {
        var storage = TopLevel.GetTopLevel(this)?.StorageProvider;
        if (storage is null || !storage.CanPickFolder) return null;
        var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = Loc.T("Choose the folder this build saves to"), AllowMultiple = false });
        return folders.FirstOrDefault()?.TryGetLocalPath();
    }
}
