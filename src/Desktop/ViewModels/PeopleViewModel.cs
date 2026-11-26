using System.ComponentModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WearableDistributor.Desktop.Categories;
using WearableDistributor.Desktop.Controls;
using WearableDistributor.Desktop.Dialogs;
using WearableDistributor.Desktop.Session;
using WearableDistributor.Session;

namespace WearableDistributor.Desktop.ViewModels;

/// <summary>A labelled choice for the filter boxes.</summary>
public sealed record FilterOption(string Key, string Label)
{
    public override string ToString() => Label;
}

/// <summary>One entry of the "Named character…" picker: "Lydia · from Skyrim".</summary>
public sealed record NamedCharacterOption(string Label, SessionNpc Npc)
{
    public override string ToString() => Label;
}

/// <summary>A notice in a detail panel, rendered as a <see cref="NoticeCard"/>.</summary>
public sealed record NoticeItem(NoticeSeverity Severity, string Title, IReadOnlyList<string> Messages, IReadOnlyList<NoticeAction> Actions, string? Details = null);

/// <summary>One row of the People list (flat, 36 px).</summary>
public sealed partial class PersonRow(SessionNpc npc, PeopleViewModel owner) : ObservableObject
{
    public SessionNpc Npc { get; } = npc;
    public NpcRecord Record => Npc.Record;
    public string Name => Npc.Name;
    public string GroupName => Record.CategoryId == TaxonomyTree.UncategorizedId ? Loc.T("Uncategorized") : GameSession.CategoryName(Record.CategoryId);
    public string Mod => Record.SourceMod;
    public string SexWord => Record.Sex switch { NpcSex.Female => Loc.T("Woman"), NpcSex.Male => Loc.T("Man"), _ => Loc.T("Varies") };
    public bool HasWarning => !owner.DressOf(Npc).HasEverydayOutfit || owner.DressOf(Npc).Rules.Any(r => !r.CanWear);
    public string WarningText => !owner.DressOf(Npc).HasEverydayOutfit
        ? Loc.T("No everyday outfit – rules can't change what they wear.")
        : Loc.T("A rule skips them: its outfit has no model for their race.");
    public bool IsUncategorized => Record.CategoryId == TaxonomyTree.UncategorizedId;
    public bool HasSuggestion => IsUncategorized && Record.SuggestedCategoryId is not null;
    public string SuggestionText => Record.SuggestedCategoryId is { } id ? Loc.F($"Suggested: {GameSession.CategoryName(id)}") : Loc.T("No suggestion yet");
    /// <summary>Compact form for the 36 px row: "Hunters?" (the full sentence is the tooltip).</summary>
    public string RowSuggestionText => Record.SuggestedCategoryId is { } id ? Loc.F($"{GameSession.CategoryName(id)}?") : Loc.T("No suggestion yet");
    public string AccessibleName => Loc.F($"{Name}, {GroupName}, from {Mod}") + (HasWarning ? ", " + WarningText : "");

    [RelayCommand] private void Confirm() => owner.ConfirmSuggestion(this);
    [RelayCommand] private void Change() => owner.StartChange(this);

    public void RefreshDress() { OnPropertyChanged(nameof(HasWarning)); OnPropertyChanged(nameof(WarningText)); OnPropertyChanged(nameof(AccessibleName)); }

    /// <summary>Category or suggestion changed: refresh the bound texts.</summary>
    public void Refresh()
    {
        OnPropertyChanged(nameof(GroupName)); OnPropertyChanged(nameof(IsUncategorized)); OnPropertyChanged(nameof(HasSuggestion));
        OnPropertyChanged(nameof(SuggestionText)); OnPropertyChanged(nameof(RowSuggestionText)); OnPropertyChanged(nameof(AccessibleName));
    }
}

/// <summary>
/// People (PLAN §10.4): category tree with real counts on the left, a virtualized list with two tabs, search and
/// filters in the middle, and the detail panel for one person or a group on the right. "Give these people an
/// outfit… ▸" raises <see cref="AssignRequested"/> (the rule wizard handles it in a later workstream).
/// </summary>
public sealed partial class PeopleViewModel : PageViewModel
{
    private readonly IShellActions shell;
    private readonly SessionHost host;
    private readonly IAppDialog dialog;
    private readonly DispatcherTimer debounce;
    private List<PersonRow> allRows = [];
    private IReadOnlyList<PersonRow> selected = [];
    private bool ready;

    public PeopleViewModel(IShellActions shell, SessionHost host, IAppDialog dialog)
        : base(Loc.T("People"), Loc.T("Everyone in your game, sorted into groups you can dress."))
    {
        this.shell = shell; this.host = host; this.dialog = dialog;
        ShowOptions = [new("everyone", Loc.T("Everyone")), new("named", Loc.T("Named characters"))];
        SexOptions = [new("any", Loc.T("Women and men")), new("female", Loc.T("Women")), new("male", Loc.T("Men"))];
        SelectedShow = ShowOptions[0]; SelectedSex = SexOptions[0];
        debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        debounce.Tick += (_, _) => { debounce.Stop(); ApplyFilter(); };
        host.Opened += (_, _) => Load();
        host.CategoriesChanged += (_, _) => OnCategoriesChanged();
        host.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(SessionHost.State)) OnPropertyChanged(nameof(Host)); };
        ready = true;
        if (host.IsReady) Load();
    }

    public SessionHost Host => host;
    public CategoryTreeViewModel Groups { get; private set; } = new([]);
    public IReadOnlyList<FilterOption> ShowOptions { get; }
    public IReadOnlyList<FilterOption> SexOptions { get; }
    public IReadOnlyList<NamedCharacterOption> NamedCharacters { get; private set; } = [];
    public IReadOnlyList<CategoryOption> LeafOptions { get; } = CategoryOption.AllLeaves();

    [ObservableProperty] public partial IReadOnlyList<PersonRow> Rows { get; private set; } = [];
    [ObservableProperty] public partial string SearchText { get; set; } = "";
    [ObservableProperty] public partial FilterOption SelectedShow { get; set; }
    [ObservableProperty] public partial FilterOption SelectedSex { get; set; }
    [ObservableProperty] public partial NamedCharacterOption? SelectedNamed { get; set; }
    /// <summary>0 = "No outfit rule yet", 1 = "Already dressed by a rule".</summary>
    [ObservableProperty] public partial int SelectedTab { get; set; }
    [ObservableProperty] public partial string NotDressedTabText { get; private set; } = "";
    [ObservableProperty] public partial string DressedTabText { get; private set; } = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasDetail))] public partial PersonDetail? Detail { get; private set; }
    public bool HasDetail => Detail is not null;
    public IReadOnlyList<NoticeAction> ErrorActions => [new(Loc.T("Try again"), ScanCommand)];
    [ObservableProperty] public partial string SelectionText { get; private set; } = "";
    /// <summary>The person whose group is being changed ("Change" on a suggestion), or null.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsChanging), nameof(ChangeTitle))] public partial PersonRow? Changing { get; private set; }
    [ObservableProperty] public partial CategoryOption? ChangeTo { get; set; }
    /// <summary>The row to bring into view and select (set by the named-character picker).</summary>
    [ObservableProperty] public partial PersonRow? FocusRow { get; private set; }

    public bool IsChanging => Changing is not null;
    public string ChangeTitle => Changing is null ? "" : Loc.F($"Which group does {Changing.Name} belong to?");
    public bool HasRows => Rows.Count > 0;
    public bool HasNoRows => host.IsReady && Rows.Count == 0;
    public IReadOnlyList<PersonRow> SelectedPeople => selected;

    public string EmptyTitle => Loc.T("We haven't looked at your mods yet");
    public string EmptyText => Loc.T("Scan my mods finds everyone in your game and sorts them into groups. Nothing is changed.");
    public string EmptyAction => Loc.T("Scan my mods");
    public string NoMatchTitle => Loc.T("No one matches");
    public string NoMatchText => Loc.T("Try another group or tab, or clear the search and filters.");
    public string PickGroupText => Loc.T("Pick a group on the left, like Farmers or Bandits, to see who's in it and what they wear.");

    public override string? PrimaryActionText => Loc.T("Give these people an outfit… ▸");
    public override Task PrimaryAsync() { Assign(); return Task.CompletedTask; }

    /// <summary>The people (and checked groups) the user wants to dress. The rule wizard subscribes later.</summary>
    public event EventHandler<AssignTargets>? AssignRequested;

    [RelayCommand] private Task Scan() => shell.ScanAsync();

    [RelayCommand]
    private void Assign()
    {
        var people = (selected.Count > 0 ? selected : Rows).Select(r => r.Npc.Key).ToList();
        var groups = Groups.CheckedLeaves.Select(n => n.Id).Where(id => id.Length > 0).ToList();
        AssignRequested?.Invoke(this, new AssignTargets(people, groups, []));
    }

    [RelayCommand]
    private void ClearFilters()
    {
        SearchText = ""; SelectedShow = ShowOptions[0]; SelectedSex = SexOptions[0]; Groups.Selected = null;
        FlushSearch();
    }

    // ------------------------------------------------------------------ loading

    private void Load()
    {
        var session = host.Session;
        simulation = null;
        allRows = session.Npcs.Select(n => new PersonRow(n, this)).ToList();
        NamedCharacters = session.Npcs.Where(n => n.Record.IsUnique)
            .Select(n => new NamedCharacterOption(Loc.F($"{n.Name} · from {n.Record.SourceMod}"), n)).ToList();
        OnPropertyChanged(nameof(NamedCharacters));
        RebuildTree(null);
        selected = [];
        ApplyFilter();
    }

    private void RebuildTree(string? keepSelected)
    {
        var expanded = Groups.Roots.SelectMany(r => r.SelfAndDescendants()).Where(n => n.IsExpanded).Select(n => n.Id).ToHashSet();
        var isFirst = Groups.Roots.Count == 0;
        Groups.PropertyChanged -= OnTreeChanged;
        var roots = host.Session.Categories.Select(c => new CategoryNode(c.Name, c.Count, c.Children.Select(l => new CategoryNode(l.Name, l.Count) { Id = l.Id })) { Id = c.Id }).ToList();
        foreach (var root in roots)
            root.IsExpanded = isFirst ? root.Id is "townsfolk" or TaxonomyTree.UncategorizedGroupId : expanded.Contains(root.Id);
        Groups = new CategoryTreeViewModel(roots);
        if (keepSelected is not null) Groups.Selected = Groups.VisibleNodes.FirstOrDefault(n => n.Id == keepSelected);
        Groups.PropertyChanged += OnTreeChanged;
        OnPropertyChanged(nameof(Groups));
    }

    private void OnTreeChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CategoryTreeViewModel.Selected)) { selected = []; ApplyFilter(); }
    }

    private void OnCategoriesChanged()
    {
        var keep = Groups.Selected?.Id;
        RebuildTree(keep);
        foreach (var row in allRows) row.Refresh();
        ApplyFilter();
    }

    // ------------------------------------------------------------------ filtering

    partial void OnSearchTextChanged(string value) { debounce.Stop(); debounce.Start(); }
    partial void OnSelectedShowChanged(FilterOption value) => ApplyFilter();
    partial void OnSelectedSexChanged(FilterOption value) => ApplyFilter();
    partial void OnSelectedTabChanged(int value) { selected = []; ApplyFilter(); }

    partial void OnSelectedNamedChanged(NamedCharacterOption? value)
    {
        if (value is null) return;
        var row = allRows.First(r => r.Npc == value.Npc);
        SearchText = ""; debounce.Stop();
        SelectedShow = ShowOptions[0]; SelectedSex = SexOptions[0];
        Groups.Selected = null;
        SelectedTab = DressOf(row.Npc).IsDressedByRule ? 1 : 0;
        ApplyFilter();
        SetSelection([row]);
        FocusRow = row;
    }

    private BuildSimulation? simulation;

    /// <summary>What a person will most likely wear: with the active build's rules (saved or not) once simulated.</summary>
    public CurrentDress DressOf(SessionNpc npc) => simulation is { } s && s.Dress.ContainsKey(npc.Key) ? s.DressOf(npc.Key) : npc.Dress;

    /// <summary>The active build's rules simulated over everyone (null = the files on disk only).</summary>
    public void SetSimulation(BuildSimulation? value)
    {
        simulation = value;
        foreach (var row in allRows) row.RefreshDress();
        ApplyFilter();
    }

    /// <summary>Runs a pending search now (tests, Enter in the search box).</summary>
    public void FlushSearch() { debounce.Stop(); ApplyFilter(); }

    private IEnumerable<PersonRow> Filtered()
    {
        var text = SearchText.Trim();
        var category = Groups.Selected?.Id;
        var named = SelectedShow.Key == "named";
        NpcSex? sex = SelectedSex.Key switch { "female" => NpcSex.Female, "male" => NpcSex.Male, _ => null };
        return allRows.Where(r =>
            (string.IsNullOrEmpty(category) || NpcDatabase.InCategory(r.Record, category)) &&
            (!named || r.Record.IsUnique) &&
            (sex is null || r.Record.Sex == sex) &&
            (text.Length == 0 || r.Name.Contains(text, StringComparison.CurrentCultureIgnoreCase) || r.Mod.Contains(text, StringComparison.CurrentCultureIgnoreCase)
                || r.GroupName.Contains(text, StringComparison.CurrentCultureIgnoreCase)));
    }

    private void ApplyFilter()
    {
        if (!ready) return;
        var matching = Filtered().ToList();
        var dressed = matching.Count(r => DressOf(r.Npc).IsDressedByRule);
        NotDressedTabText = Loc.F($"No outfit rule yet ({(matching.Count - dressed).ToString("N0", Loc.Culture)})");
        DressedTabText = Loc.F($"Already dressed by a rule ({dressed.ToString("N0", Loc.Culture)})");
        Rows = matching.Where(r => DressOf(r.Npc).IsDressedByRule == (SelectedTab == 1)).ToList();
        OnPropertyChanged(nameof(HasRows)); OnPropertyChanged(nameof(HasNoRows));
        selected = selected.Where(Rows.Contains).ToList();
        UpdateDetail();
    }

    // ------------------------------------------------------------------ selection and detail

    /// <summary>Called by the view when the list selection changes.</summary>
    public void SetSelection(IReadOnlyList<PersonRow> rows)
    {
        selected = rows;
        UpdateDetail();
    }

    private void UpdateDetail()
    {
        SelectionText = selected.Count switch
        {
            0 => Loc.F($"{Rows.Count.ToString("N0", Loc.Culture)} people shown"),
            1 => Loc.T("1 selected"),
            _ => Loc.F($"{selected.Count} selected"),
        };
        if (!host.IsReady) { Detail = null; return; }
        if (selected.Count == 1) { Detail = PersonDetail.ForPerson(selected[0], this); return; }
        if (selected.Count > 1) { Detail = PersonDetail.ForGroup(Loc.F($"{selected.Count} people selected"), selected, this); return; }
        if (Groups.Selected is { } node) { Detail = PersonDetail.ForGroup(Loc.F($"{node.Name} ({node.Count.ToString("N0", Loc.Culture)})"), Filtered().ToList(), this); return; }
        Detail = null;
    }

    // ------------------------------------------------------------------ corrections

    public void ConfirmSuggestion(PersonRow row)
    {
        if (row.Record.SuggestedCategoryId is not { } id) { StartChange(row); return; }
        host.Session.CorrectCategory(row.Record, id);
    }

    public void StartChange(PersonRow row)
    {
        Changing = row;
        ChangeTo = LeafOptions.FirstOrDefault(o => o.Id == (row.Record.SuggestedCategoryId ?? row.Record.CategoryId)) ?? LeafOptions[0];
    }

    [RelayCommand]
    private void SaveChange()
    {
        if (Changing is not { } row || ChangeTo is not { } target) return;
        Changing = null;
        host.Session.CorrectCategory(row.Record, target.Id);
    }

    [RelayCommand] private void CancelChange() => Changing = null;

    public override bool GoBack()
    {
        if (Changing is not null) { Changing = null; return true; }
        return false;
    }

    internal Task ExplainNoOutfitAsync() => dialog.ShowAsync(DialogRequest.Info(Loc.T("Why can't rules change them?"),
        Loc.T("The mod that applies rules in game can only swap an everyday outfit for another one. People who have no everyday outfit keep exactly what they carry, so rules skip them.")));

    internal Task ExplainRaceAsync() => dialog.ShowAsync(DialogRequest.Info(Loc.T("Why is the rule skipped?"),
        Loc.T("Clothes need a 3D model for each race. When an outfit has none for someone's race, the game would show them invisible, so the rule passes them on to the next one.")));

    [RelayCommand] private Task WhyNoOutfit() => ExplainNoOutfitAsync();
    [RelayCommand] private Task WhyRace() => ExplainRaceAsync();
}

/// <summary>One category leaf for the "Change" chooser: "Townsfolk › Hunters".</summary>
public sealed record CategoryOption(string Id, string Label)
{
    public override string ToString() => Label;

    public static IReadOnlyList<CategoryOption> AllLeaves() => TaxonomyTree.Default.Groups
        .Where(g => g.Id != TaxonomyTree.UncategorizedGroupId)
        .SelectMany(g => g.Children.Select(l => new CategoryOption(l.Id, $"{g.DisplayName} › {l.DisplayName}"))).ToList();
}

/// <summary>The right-hand panel: what one person or a group wears now, the rules that dress them and the likely result.</summary>
public sealed class PersonDetail
{
    public required string Title { get; init; }
    public string Subtitle { get; init; } = "";
    public IReadOnlyList<string> WearNow { get; init; } = [];
    public IReadOnlyList<string> Rules { get; init; } = [];
    public string MostLikely { get; init; } = "";
    public IReadOnlyList<string> Explanations { get; init; } = [];
    public IReadOnlyList<NoticeItem> Notices { get; init; } = [];
    public string Technical { get; init; } = "";
    public bool HasTechnical => Technical.Length > 0;
    /// <summary>The single uncategorized person, for "Suggested: X [✓ Yes] [Change]".</summary>
    public PersonRow? Suggestion { get; init; }
    public bool HasSuggestion => Suggestion is not null;

    public static PersonDetail ForPerson(PersonRow row, PeopleViewModel page)
    {
        var npc = row.Npc; var dress = page.DressOf(npc); var record = npc.Record;
        var rules = dress.Rules.Select(r => r.CanWear
            ? Loc.F($"{r.OutfitName} · {GameSession.AboutOutOf100(r.WinProbability)} · from {r.ProvidingMod}")
            : Loc.F($"{r.OutfitName} · skipped, no model for their race · from {r.ProvidingMod}")).ToList();
        var technical = string.Join("\n", new[]
        {
            Loc.F($"Internal name (EditorID): {record.EditorId}"),
            Loc.F($"Game ID (FormID): {record.FormId}"),
            Loc.F($"Plugin file: {record.OriginPlugin}") + (record.WinningPlugin.Length > 0 && record.WinningPlugin != record.OriginPlugin ? Loc.F($" (changed by {record.WinningPlugin})") : ""),
            Loc.F($"Everyday outfit: {dress.EverydayOutfitEditorId ?? "-"}"),
        }.Concat(dress.Rules.Select(r => $"{r.FileName}:{r.LineNumber}  {r.RawLine}")).Concat(dress.TechnicalExplanations));
        return new PersonDetail
        {
            Title = npc.Name,
            Subtitle = Loc.F($"{row.GroupName} · {row.SexWord} · from {row.Mod}"),
            WearNow = [dress.EverydayOutfit ?? Loc.T("No everyday outfit")],
            Rules = rules.Count > 0 ? rules : [Loc.T("None yet")],
            MostLikely = dress.MostLikely.KeepsOwn
                ? Loc.F($"Keeps {dress.MostLikely.Name} ({GameSession.AboutOutOf100(dress.MostLikely.Probability)})")
                : Loc.F($"{dress.MostLikely.Name} ({GameSession.AboutOutOf100(dress.MostLikely.Probability)})"),
            Explanations = dress.Explanations,
            Notices = BuildNotices([npc], page),
            Technical = technical,
            Suggestion = row.IsUncategorized ? row : null,
        };
    }

    public static PersonDetail ForGroup(string title, IReadOnlyList<PersonRow> rows, PeopleViewModel page)
    {
        var people = rows.Select(r => r.Npc).ToList();
        var wear = people.GroupBy(n => page.DressOf(n).EverydayOutfit ?? Loc.T("No everyday outfit"))
            .OrderByDescending(g => g.Count()).Take(4).Select(g => Loc.F($"{g.Key} · {g.Count()}")).ToList();
        var rules = people.SelectMany(n => page.DressOf(n).Rules.Where(r => r.Applies).Select(r => (n, r)))
            .GroupBy(x => (x.r.OutfitName, x.r.ProvidingMod))
            .OrderByDescending(g => g.Count())
            .Select(g => Loc.F($"{g.Key.OutfitName} · {GameSession.AboutOutOf100(g.Average(x => x.r.WinProbability))} · from {g.Key.ProvidingMod} · {g.Select(x => x.n).Distinct().Count()} people")).ToList();
        var changed = people.Count(n => !page.DressOf(n).MostLikely.KeepsOwn);
        return new PersonDetail
        {
            Title = title,
            WearNow = wear,
            Rules = rules.Count > 0 ? rules : [Loc.T("None yet")],
            MostLikely = people.Count == 0 ? "" : changed == 0 ? Loc.T("Everyone keeps their everyday clothes")
                : Loc.F($"{changed} of {people.Count} most likely wear new clothes from a rule"),
            Notices = BuildNotices(people, page),
        };
    }

    private static IReadOnlyList<NoticeItem> BuildNotices(IReadOnlyList<SessionNpc> people, PeopleViewModel page)
    {
        var list = new List<NoticeItem>();
        var noOutfit = people.Count(n => !page.DressOf(n).HasEverydayOutfit);
        if (noOutfit > 0)
            list.Add(new NoticeItem(NoticeSeverity.Fyi,
                people.Count == 1 ? Loc.T("No everyday outfit – rules can't change what they wear.") : Loc.F($"{noOutfit} have no everyday outfit – rules can't change them."),
                [], [new NoticeAction(Loc.T("Why?"), page.WhyNoOutfitCommand)]));
        var skipped = people.Where(n => page.DressOf(n).HasEverydayOutfit && page.DressOf(n).Rules.Any(r => !r.CanWear)).ToList();
        if (skipped.Count > 0)
        {
            var outfits = string.Join(", ", skipped.SelectMany(n => page.DressOf(n).Rules.Where(r => !r.CanWear).Select(r => r.OutfitName)).Distinct());
            list.Add(new NoticeItem(NoticeSeverity.ShouldFix,
                people.Count == 1 ? Loc.F($"A rule would give {outfits}, but it has no model for their race, so it skips them.")
                    : Loc.F($"{skipped.Count} are skipped by a rule for {outfits}: it has no model for their race."),
                [], [new NoticeAction(Loc.T("Why?"), page.WhyRaceCommand)]));
        }
        return list;
    }
}
