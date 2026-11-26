using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace WearableDistributor.Desktop.Categories;

/// <summary>
/// One node of the tri-state category tree (Townsfolk ▸ Farmers 38). Checking a parent checks every child;
/// a parent whose children differ shows the "some" state (null). Clicking a "some" box checks all.
/// </summary>
public sealed partial class CategoryNode : ObservableObject
{
    private bool? isChecked = false;

    public CategoryNode(string name, int count, IEnumerable<CategoryNode>? children = null)
    {
        Name = name; Count = count;
        foreach (var child in children ?? []) { child.Parent = this; Children.Add(child); }
    }

    public string Name { get; }
    public int Count { get; }
    /// <summary>Optional stable id (a Core category id such as <c>bandits.archers</c>).</summary>
    public string Id { get; init; } = "";
    public CategoryNode? Parent { get; private set; }
    public ObservableCollection<CategoryNode> Children { get; } = [];
    public bool HasChildren => Children.Count > 0;
    public int Depth => Parent is null ? 0 : Parent.Depth + 1;
    public double Indent => Depth * 18;

    [ObservableProperty] public partial bool IsExpanded { get; set; }

    /// <summary>true, false, or null for "some of the groups inside".</summary>
    public bool? IsChecked
    {
        get => isChecked;
        set => SetChecked(isChecked is null ? true : value ?? true, updateChildren: true, updateParent: true);
    }

    public string CountText => Count.ToString("N0", Loc.Culture);
    public string AccessibleName => Loc.F($"{Name}, {Count} people, {StateWord}");
    private string StateWord => isChecked switch { true => Loc.T("chosen"), false => Loc.T("not chosen"), _ => Loc.T("some chosen") };

    public IEnumerable<CategoryNode> SelfAndDescendants() => Children.SelectMany(c => c.SelfAndDescendants()).Prepend(this);

    public void SetChecked(bool? value, bool updateChildren, bool updateParent)
    {
        if (isChecked == value && !updateChildren) return;
        isChecked = value;
        OnPropertyChanged(nameof(IsChecked)); OnPropertyChanged(nameof(AccessibleName));
        if (updateChildren && value.HasValue) foreach (var child in Children) child.SetChecked(value, true, false);
        if (updateParent) Parent?.Recompute();
    }

    private void Recompute()
    {
        var states = Children.Select(c => c.IsChecked).Distinct().ToList();
        SetChecked(states.Count == 1 ? states[0] : null, updateChildren: false, updateParent: true);
    }
}
