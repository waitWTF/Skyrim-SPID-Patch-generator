using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using WearableDistributor.Desktop.ViewModels;

namespace WearableDistributor.Desktop.Views;

/// <summary>Enter in the search box searches now (it does not trigger the page action).</summary>
public partial class OutfitsView : UserControl
{
    public OutfitsView()
    {
        InitializeComponent();
        SearchBox.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            (DataContext as OutfitsViewModel)?.FlushSearch();
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
    }
}
