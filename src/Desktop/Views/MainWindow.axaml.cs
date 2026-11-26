using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using WearableDistributor.Desktop.Dialogs;
using WearableDistributor.Desktop.ViewModels;

namespace WearableDistributor.Desktop.Views;

/// <summary>
/// Keyboard contract (PLAN §10.10): Enter = the page's primary action (or the dialog's), Esc = close dialog or go back,
/// ↑/↓ in the sidebar move between pages. The dialog takes focus when it opens and gives it back when it closes.
/// </summary>
public partial class MainWindow : Window
{
    private IInputElement? focusBeforeDialog;
    private MainWindowViewModel? observed;

    public MainWindow()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Bubble);
        NavList.AddHandler(KeyDownEvent, OnNavKeyDown, RoutingStrategies.Tunnel);
        Activated += (_, _) => Vm?.CheckForChanges();
    }

    private MainWindowViewModel? Vm => DataContext as MainWindowViewModel;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (observed is not null) observed.Dialog.PropertyChanged -= OnDialogChanged;
        observed = Vm;
        if (observed is not null) observed.Dialog.PropertyChanged += OnDialogChanged;
    }

    private void OnDialogChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(AppDialogService.IsOpen) || Vm is not { } vm) return;
        if (vm.Dialog.IsOpen)
        {
            focusBeforeDialog ??= FocusManager?.GetFocusedElement();
            Dispatcher.UIThread.Post(FocusDialogButton, DispatcherPriority.Loaded);
        }
        else
        {
            var restore = focusBeforeDialog; focusBeforeDialog = null;
            Dispatcher.UIThread.Post(() => restore?.Focus(), DispatcherPriority.Loaded);
        }
    }

    private void FocusDialogButton()
    {
        var buttons = DialogButtons.GetVisualDescendants().OfType<Button>().ToList();
        (buttons.FirstOrDefault(b => b.Tag is DialogButton { IsPrimary: true }) ?? buttons.FirstOrDefault())?.Focus(NavigationMethod.Tab);
    }

    private void OnDialogButtonClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: DialogButton button }) Vm?.Dialog.Choose(button);
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled || Vm is not { } vm || e.KeyModifiers != KeyModifiers.None) return;
        if (vm.Repatch is { } repatch && !vm.Dialog.IsOpen && e.Key is Key.Escape or Key.Enter)
        {
            if (e.Key == Key.Escape) repatch.Cancel(); else repatch.Continue();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape)
        {
            if (vm.Dialog.IsOpen) vm.Dialog.Cancel();
            else vm.GoBack();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            if (vm.Dialog.IsOpen) vm.Dialog.Accept();
            else _ = vm.PrimaryAsync();
            e.Handled = true;
        }
    }

    private void OnNavKeyDown(object? sender, KeyEventArgs e)
    {
        if (Vm is not { } vm || e.Key is not (Key.Up or Key.Down)) return;
        var items = vm.NavItems;
        var index = vm.SelectedNav is null ? 0 : items.IndexOf(vm.SelectedNav);
        index = Math.Clamp(index + (e.Key == Key.Down ? 1 : -1), 0, items.Count - 1);
        items[index].IsSelected = true;
        NavList.ContainerFromIndex(index)?.GetVisualDescendants().OfType<RadioButton>().FirstOrDefault()?.Focus(NavigationMethod.Directional);
        e.Handled = true;
    }
}
