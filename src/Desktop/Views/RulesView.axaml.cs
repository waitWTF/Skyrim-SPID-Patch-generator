using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using WearableDistributor.Desktop.ViewModels;

namespace WearableDistributor.Desktop.Views;

/// <summary>Reorder by dragging the ⠿ handle or with Alt+↑/↓; Ctrl+Z / Ctrl+Shift+Z undo and redo.</summary>
public partial class RulesView : UserControl
{
    private RuleRow? dragging;

    public RulesView()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        RuleList.AddHandler(PointerReleasedEvent, OnPointerReleased, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    private RulesViewModel? Vm => DataContext as RulesViewModel;

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (Vm is not { } vm) return;
        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
        if (ctrl && e.Key == Key.Z) { if (e.KeyModifiers.HasFlag(KeyModifiers.Shift)) vm.Redo(); else vm.Undo(); e.Handled = true; return; }
        if (ctrl && e.Key == Key.Y) { vm.Redo(); e.Handled = true; return; }
        if (e.KeyModifiers == KeyModifiers.Alt && e.Key is Key.Up or Key.Down && RuleList.SelectedItem is RuleRow row)
        {
            var target = row.Position + (e.Key == Key.Up ? -1 : 1);
            vm.MoveTo(row.Position, target);
            Dispatcher.UIThread.Post(() =>
            {
                var index = Math.Clamp(target, 0, vm.Rows.Count - 1);
                RuleList.SelectedIndex = index;
                RuleList.ContainerFromIndex(index)?.Focus(NavigationMethod.Directional);
            });
            e.Handled = true;
        }
    }

    private void OnHandlePressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is Control { Tag: RuleRow row }) { dragging = row; e.Handled = true; }
    }

    private void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (dragging is not { } row || Vm is not { } vm) return;
        dragging = null;
        var target = (RuleList.InputHitTest(e.GetPosition(RuleList)) as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true);
        if (target?.DataContext is RuleRow over && over != row) vm.MoveTo(row.Position, over.Position);
    }
}
