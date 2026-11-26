using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using WearableDistributor.Desktop.ViewModels;

namespace WearableDistributor.Desktop.Views;

/// <summary>
/// Keyboard: Tab reaches search, the named-character picker, both filters, the group tree, the tabs, the list
/// (arrows, Shift/Ctrl for several) and the detail panel. Enter in the search box searches now (it does not trigger
/// the page action).
/// </summary>
public partial class PeopleView : UserControl
{
    private PeopleViewModel? observed;
    private bool syncing;

    public PeopleView()
    {
        InitializeComponent();
        PeopleList.SelectionChanged += OnSelectionChanged;
        SearchBox.AddHandler(KeyDownEvent, OnSearchKeyDown, RoutingStrategies.Tunnel);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (observed is not null) observed.PropertyChanged -= OnVmChanged;
        observed = DataContext as PeopleViewModel;
        if (observed is not null) observed.PropertyChanged += OnVmChanged;
    }

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (syncing || observed is null) return;
        observed.SetSelection(PeopleList.SelectedItems?.OfType<PersonRow>().ToList() ?? []);
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(PeopleViewModel.FocusRow) || observed?.FocusRow is not { } row) return;
        syncing = true;
        try { PeopleList.SelectedItem = row; } finally { syncing = false; }
        PeopleList.ScrollIntoView(row);
    }

    private void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        observed?.FlushSearch();
        e.Handled = true;
    }
}
