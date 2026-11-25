using WearableDistributor.Desktop.Categories;

namespace WearableDistributor.Desktop.ViewModels;

/// <summary>Placeholder data for pages until the NPC database (WS3) is wired in. Names follow PLAN §10.4.</summary>
public static class SampleData
{
    public static IReadOnlyList<CategoryNode> Categories() =>
    [
        new(Loc.T("Townsfolk"), 612, [new(Loc.T("Farmers"), 38), new(Loc.T("Hunters"), 21), new(Loc.T("Miners"), 19), new(Loc.T("Merchants"), 44)]) { IsExpanded = true },
        new(Loc.T("Guards"), 310, [new(Loc.T("Whiterun guards"), 62), new(Loc.T("Solitude guards"), 71), new(Loc.T("Windhelm guards"), 58)]),
        new(Loc.T("Bandits"), 480, [new(Loc.T("Archers"), 120), new(Loc.T("Mages"), 64), new(Loc.T("Warriors"), 270), new(Loc.T("Bosses"), 26)]) { IsExpanded = true },
        new(Loc.T("Uncategorized"), 23),
    ];

    /// <summary>A large list for the virtual-list sample (50,000 rows).</summary>
    public static IReadOnlyList<string> ManyPeople(int count = 50_000)
    {
        string[] first = ["Hilde", "Lars", "Sven", "Ysolda", "Aela", "Brynjolf", "Camilla", "Faendal", "Lydia", "Olfrid"];
        string[] group = ["Farmers", "Hunters", "Merchants", "Bandit archers", "Guards"];
        return Enumerable.Range(1, count).Select(i => $"{first[i % first.Length]} {i:N0} · {group[i % group.Length]}").ToList();
    }
}
