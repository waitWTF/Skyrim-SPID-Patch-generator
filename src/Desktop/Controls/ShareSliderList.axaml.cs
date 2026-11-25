using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace WearableDistributor.Desktop.Controls;

/// <summary>
/// Rows with slider + number + lock bound to a <see cref="Shares.ShareSliderListViewModel"/> (05 §5.3).
/// Sliders: arrows ±1, Page Up/Down ±10 (Avalonia Slider). Number box: Enter commits and locks the row.
/// </summary>
public partial class ShareSliderList : UserControl
{
    public ShareSliderList() => InitializeComponent();

    private void OnNumberKeyDown(object? sender, KeyEventArgs e)
    {
        if (sender is not TextBox box) return;
        switch (e.Key)
        {
            case Key.Enter:
                CommitNumber(box);
                e.Handled = true; // Enter here commits the number; it must not trigger the page's primary action.
                break;
            case Key.Up or Key.Down or Key.PageUp or Key.PageDown when int.TryParse(box.Text, out var number):
                var step = e.Key is Key.PageUp or Key.PageDown ? 10 : 1;
                var sign = e.Key is Key.Up or Key.PageUp ? 1 : -1;
                box.Text = Math.Clamp(number + sign * step, 0, 100).ToString(Loc.Culture);
                CommitNumber(box);
                e.Handled = true;
                break;
        }
    }

    private static void CommitNumber(TextBox box)
    {
        if (box.DataContext is Shares.ShareRowViewModel row) row.TypedText = box.Text ?? "";
    }
}
