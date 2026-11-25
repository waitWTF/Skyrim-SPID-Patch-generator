using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using WearableDistributor.Desktop.Categories;

namespace WearableDistributor.Desktop.Controls;

/// <summary>
/// Tri-state checkbox tree with counts over a <see cref="CategoryTreeViewModel"/>.
/// Keyboard: ↑/↓ move, → expand or enter, ← collapse or go to parent, Space toggles the box. One tab stop.
/// </summary>
public partial class CategoryTree : UserControl
{
    public CategoryTree()
    {
        InitializeComponent();
        List.AddHandler(KeyDownEvent, OnListKeyDown, RoutingStrategies.Tunnel);
    }

    private void OnListKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not CategoryTreeViewModel tree || tree.Selected is not { } node) return;
        switch (e.Key)
        {
            case Key.Right: tree.ExpandOrEnter(node); e.Handled = true; break;
            case Key.Left: tree.CollapseOrLeave(node); e.Handled = true; break;
            case Key.Space: tree.Toggle(node); e.Handled = true; break;
            default: return;
        }
        if (tree.Selected is { } selected) List.ScrollIntoView(selected);
        (List.ContainerFromItem(tree.Selected!) as Control)?.Focus(NavigationMethod.Directional);
    }
}
