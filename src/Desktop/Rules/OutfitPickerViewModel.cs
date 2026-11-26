using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using WearableDistributor.Assignments;
using WearableDistributor.Desktop.ViewModels;
using WearableDistributor.Safety;
using WearableDistributor.Session;

namespace WearableDistributor.Desktop.Rules;

/// <summary>One row of the outfit picker: a mod header, or an outfit with its sex badge and safety chip.</summary>
public sealed class OutfitPickRow
{
    private OutfitPickRow(string title) { Title = title; IsHeader = true; }

    public OutfitPickRow(FormRefData form, string name, string mod, string sexBadge, string safetyChip, bool needsLook)
    {
        Form = form; Title = name; Mod = mod; SexBadge = sexBadge; SafetyChip = safetyChip; NeedsLook = needsLook;
    }

    public static OutfitPickRow Header(string mod) => new(mod);

    public bool IsHeader { get; }
    public bool IsItem => !IsHeader;
    public FormRefData? Form { get; }
    public string Title { get; }
    public string Mod { get; } = "";
    public string SexBadge { get; } = "";
    /// <summary>"✓ Looks fine" or "⚠ Should fix" (always a word with the icon).</summary>
    public string SafetyChip { get; } = "";
    public bool NeedsLook { get; }
    public bool LooksFine => IsItem && !NeedsLook;
    public string AccessibleName => IsHeader ? Loc.F($"From {Title}") : $"{Title}, {SexBadge}, {SafetyChip.TrimStart('⚠', '✓', ' ')}";
    public override string ToString() => Title;
}

/// <summary>
/// Searchable picker grouped by mod (05 pattern 1/24): outfits for "Always gets" and "Sometimes gets", or single
/// clothing pieces for "Extras". Search is debounced; the list is replaced once per change (virtualized ListBox).
/// </summary>
public sealed partial class OutfitPickerViewModel : ObservableObject
{
    private readonly IReadOnlyList<OutfitPickRow> all;
    private readonly DispatcherTimer debounce;

    private OutfitPickerViewModel(IReadOnlyList<OutfitPickRow> rows, string placeholder)
    {
        all = rows;
        Placeholder = placeholder;
        debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        debounce.Tick += (_, _) => { debounce.Stop(); Filter(); };
        Rows = Group(all);
    }

    /// <summary>Whole outfits from the catalog (loose piece sets can't be handed out as an outfit).</summary>
    public static OutfitPickerViewModel ForOutfits(GameSession session) => new(session.Outfits
        .Where(o => o.Kind == OutfitKind.Outfit && FormRefData.Parse(o.Id) is not null)
        .Select(o => new OutfitPickRow(FormRefData.Parse(o.Id, o.EditorId, o.Name)!, o.Name, o.Mod, OutfitCard.SexText(o.Sex),
            o.Safety.HasBlocking ? Loc.T("⚠ Must fix") : o.HasWarnings ? Loc.T("⚠ Should fix") : Loc.T("✓ Looks fine"), o.HasWarnings))
        .OrderBy(r => r.Mod, StringComparer.CurrentCultureIgnoreCase).ThenBy(r => r.Title, StringComparer.CurrentCultureIgnoreCase).ToList(),
        Loc.T("Search outfits…"));

    /// <summary>Single clothing pieces inside the catalog's outfits (for "each on its own chance").</summary>
    public static OutfitPickerViewModel ForPieces(GameSession session) => new(session.Outfits
        .Where(o => o.Chain is not null)
        .SelectMany(o => o.Chain!.AllArmor().Select(a => (Armor: a, o.Mod)))
        .DistinctBy(x => x.Armor.Source.Key)
        .Select(x => new OutfitPickRow(new FormRefData(x.Armor.Source.Key.ModKey.FileName, x.Armor.Source.Key.ID, x.Armor.Source.EditorId, x.Armor.Name),
            x.Armor.Name, x.Mod, Loc.T("clothing piece"), Loc.T("✓ Looks fine"), false))
        .OrderBy(r => r.Mod, StringComparer.CurrentCultureIgnoreCase).ThenBy(r => r.Title, StringComparer.CurrentCultureIgnoreCase).ToList(),
        Loc.T("Search clothing pieces…"));

    public string Placeholder { get; }
    public bool IsEmpty => all.Count == 0;
    [ObservableProperty] public partial IReadOnlyList<OutfitPickRow> Rows { get; private set; }
    [ObservableProperty] public partial string SearchText { get; set; } = "";
    [ObservableProperty] public partial OutfitPickRow? Selected { get; set; }

    /// <summary>An outfit was chosen (headers are ignored).</summary>
    public event EventHandler<FormRefData>? Picked;

    partial void OnSearchTextChanged(string value) { debounce.Stop(); debounce.Start(); }

    partial void OnSelectedChanged(OutfitPickRow? value)
    {
        if (value is null) return;
        if (value.IsHeader) { Selected = null; return; }
        Picked?.Invoke(this, value.Form!);
    }

    public void FlushSearch() { debounce.Stop(); Filter(); }

    /// <summary>Picks the first item whose name contains <paramref name="text"/> (tests, keyboard).</summary>
    public bool Pick(Func<OutfitPickRow, bool> match)
    {
        var row = all.FirstOrDefault(match);
        if (row is null) return false;
        Selected = row;
        return true;
    }

    public IEnumerable<OutfitPickRow> Items => all;

    private void Filter()
    {
        var text = SearchText.Trim();
        Rows = Group(text.Length == 0 ? all : all.Where(r => r.Title.Contains(text, StringComparison.CurrentCultureIgnoreCase) || r.Mod.Contains(text, StringComparison.CurrentCultureIgnoreCase)).ToList());
    }

    private static IReadOnlyList<OutfitPickRow> Group(IReadOnlyList<OutfitPickRow> rows)
    {
        var result = new List<OutfitPickRow>(rows.Count + 8);
        foreach (var group in rows.GroupBy(r => r.Mod))
        {
            result.Add(OutfitPickRow.Header(group.Key));
            result.AddRange(group);
        }
        return result;
    }
}
