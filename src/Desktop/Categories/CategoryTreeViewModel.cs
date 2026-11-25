using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace WearableDistributor.Desktop.Categories;

/// <summary>
/// Flattens a <see cref="CategoryNode"/> tree into <see cref="VisibleNodes"/> so a virtualized ListBox can show
/// thousands of groups. Expanding or collapsing inserts or removes only the affected rows.
/// </summary>
public sealed partial class CategoryTreeViewModel : ObservableObject
{
    public CategoryTreeViewModel(IEnumerable<CategoryNode> roots)
    {
        Roots = roots.ToList();
        foreach (var node in Roots.SelectMany(r => r.SelfAndDescendants())) node.PropertyChanged += OnNodeChanged;
        foreach (var root in Roots) AddVisible(root, VisibleNodes.Count);
    }

    public IReadOnlyList<CategoryNode> Roots { get; }
    public ObservableCollection<CategoryNode> VisibleNodes { get; } = [];
    [ObservableProperty] public partial CategoryNode? Selected { get; set; }

    public IEnumerable<CategoryNode> CheckedLeaves => Roots.SelectMany(r => r.SelfAndDescendants()).Where(n => !n.HasChildren && n.IsChecked == true);
    public int CheckedCount => CheckedLeaves.Sum(n => n.Count);

    /// <summary>Right arrow: expand, or step into the first child.</summary>
    public void ExpandOrEnter(CategoryNode node)
    {
        if (!node.HasChildren) return;
        if (!node.IsExpanded) node.IsExpanded = true;
        else Selected = node.Children[0];
    }

    /// <summary>Left arrow: collapse, or step out to the parent.</summary>
    public void CollapseOrLeave(CategoryNode node)
    {
        if (node.HasChildren && node.IsExpanded) node.IsExpanded = false;
        else if (node.Parent is not null) Selected = node.Parent;
    }

    /// <summary>Space: toggle the box like a click does.</summary>
    public void Toggle(CategoryNode node) => node.IsChecked = node.IsChecked != true;

    private void OnNodeChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not CategoryNode node) return;
        if (e.PropertyName == nameof(CategoryNode.IsExpanded))
        {
            var index = VisibleNodes.IndexOf(node);
            if (index < 0) return;
            if (node.IsExpanded) { var at = index + 1; foreach (var child in node.Children) at = AddVisible(child, at); }
            else RemoveDescendants(node, index);
        }
        else if (e.PropertyName == nameof(CategoryNode.IsChecked)) OnPropertyChanged(nameof(CheckedCount));
    }

    private int AddVisible(CategoryNode node, int at)
    {
        VisibleNodes.Insert(at++, node);
        if (node.IsExpanded) foreach (var child in node.Children) at = AddVisible(child, at);
        return at;
    }

    private void RemoveDescendants(CategoryNode node, int index)
    {
        while (index + 1 < VisibleNodes.Count && VisibleNodes[index + 1].Depth > node.Depth) VisibleNodes.RemoveAt(index + 1);
    }
}
