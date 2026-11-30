using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WearableDistributor.Desktop.Controls;
using WearableDistributor.Desktop.Dialogs;
using WearableDistributor.Desktop.Session;
using WearableDistributor.Safety;
using WearableDistributor.Session;

namespace WearableDistributor.Desktop.ViewModels;

/// <summary>An outfit mod in the left list ("Demo Ranger Outfits 2"); an empty key means all mods.</summary>
public sealed record OutfitModOption(string Key, string Label, int Count)
{
    public string CountText => Count.ToString("N0", Loc.Culture);
    public string AccessibleName => Loc.F($"{Label}, {Count} outfits");
}

/// <summary>One outfit card: picture placeholder, name, "from <i>mod</i>", sex badge (always with a word), warning chip.</summary>
public sealed partial class OutfitCard(OutfitEntry entry, Action? checkedChanged = null) : ObservableObject
{
    public OutfitEntry Entry { get; } = entry;
    /// <summary>Ticked for "Give these outfits to people…" (kept while the list is filtered).</summary>
    [ObservableProperty] public partial bool IsChecked { get; set; }
    partial void OnIsCheckedChanged(bool value) => checkedChanged?.Invoke();
    public string CheckName => Loc.F($"Choose {Name}");
    public string Name => Entry.Name;
    public string FromText => Loc.F($"from {Entry.Mod}");
    public string SexBadge => SexText(Entry.Sex);
    public bool HasWarning => Entry.HasWarnings;
    public string WarningChip => Entry.Safety.HasBlocking ? Loc.T("⚠ Must fix") : Loc.T("⚠ Should fix");
    public string WarningTip => Entry.Safety.Findings.FirstOrDefault(f => f.Severity != SafetySeverity.FYI)?.PlainMessage ?? "";
    public string PiecesText => string.Join(", ", Entry.PieceNames);
    public string AccessibleName => $"{Name}, {FromText}, {SexBadge}" + (HasWarning ? ", " + WarningChip.TrimStart('⚠', ' ') : "");

    public static string SexText(SexSupport sex) => sex == SexSupport.WomenOnly ? Loc.T("♀ women only") : Loc.T("♂♀ men and women");
}

/// <summary>The right-hand panel for one outfit: who it fits, what is in it, who gets it, and its safety notices.</summary>
public sealed class OutfitDetail
{
    public required string Title { get; init; }
    public required string Fits { get; init; }
    public required string FromText { get; init; }
    public string Pieces { get; init; } = "";
    public IReadOnlyList<string> WhoGetsIt { get; init; } = [];
    public IReadOnlyList<NoticeItem> Notices { get; init; } = [];
    public string Technical { get; init; } = "";
}

/// <summary>
/// Outfits (PLAN §10.5): outfit mods with counts on the left, outfit cards in two tabs in the middle, and who gets it
/// plus safety notices on the right. "Give this outfit to people… ▸" raises <see cref="AssignRequested"/>.
/// </summary>
public sealed partial class OutfitsViewModel : PageViewModel
{
    private readonly IShellActions shell;
    private readonly SessionHost host;
    private readonly IAppDialog dialog;
    private readonly DispatcherTimer debounce;
    private List<OutfitCard> all = [];
    private bool ready;

    public OutfitsViewModel(IShellActions shell, SessionHost host, IAppDialog dialog)
        : base(Loc.T("Outfits"), Loc.T("Every outfit your mods add, and who wears it."))
    {
        this.shell = shell; this.host = host; this.dialog = dialog;
        FitsOptions = [new("any", Loc.T("Anyone")), new("female", Loc.T("Women")), new("male", Loc.T("Men"))];
        SelectedFits = FitsOptions[0];
        debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        debounce.Tick += (_, _) => { debounce.Stop(); ApplyFilter(); };
        host.Opened += (_, _) => Load();
        host.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(SessionHost.State)) OnPropertyChanged(nameof(Host)); };
        ready = true;
        if (host.IsReady) Load();
    }

    public SessionHost Host => host;
    public IReadOnlyList<FilterOption> FitsOptions { get; }
    [ObservableProperty] public partial IReadOnlyList<OutfitModOption> Mods { get; private set; } = [];
    [ObservableProperty] public partial OutfitModOption? SelectedMod { get; set; }
    [ObservableProperty] public partial IReadOnlyList<OutfitCard> Cards { get; private set; } = [];
    [ObservableProperty] public partial OutfitCard? SelectedCard { get; set; }
    [ObservableProperty] public partial string SearchText { get; set; } = "";
    [ObservableProperty] public partial FilterOption SelectedFits { get; set; }
    /// <summary>0 = "Not given out yet", 1 = "Given out".</summary>
    [ObservableProperty] public partial int SelectedTab { get; set; }
    [ObservableProperty] public partial string NotGivenTabText { get; private set; } = "";
    [ObservableProperty] public partial string GivenTabText { get; private set; } = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasDetail))] public partial OutfitDetail? Detail { get; private set; }
    public bool HasDetail => Detail is not null;
    public IReadOnlyList<NoticeAction> ErrorActions => [new(Loc.T("Try again"), ScanCommand)];

    public bool HasCards => Cards.Count > 0;
    public bool HasNoCards => host.IsReady && Cards.Count == 0;
    public bool HasNoOutfits => host.IsReady && all.Count == 0;

    public string EmptyTitle => Loc.T("No outfits yet");
    public string EmptyText => Loc.T("We haven't looked at your mods yet. Scan my mods finds every outfit you have installed. Nothing is changed.");
    public string EmptyAction => Loc.T("Scan my mods");
    public string NoOutfitsText => Loc.T("Your mods don't add any outfits yet. Install an outfit mod, then scan again.");
    public string NoMatchText => Loc.T("No outfit here matches. Try the other tab, another mod, or clear the search.");
    public string PickOutfitText => Loc.T("Pick an outfit to see who it fits, who gets it now and whether anything needs a look.");

    /// <summary>The ticked outfits (across filters), else the selected one. Empty = nothing to give.</summary>
    public IReadOnlyList<OutfitCard> Chosen => all.Where(c => c.IsChecked).ToList() is { Count: > 0 } ticked ? ticked : SelectedCard is { } card ? [card] : [];
    public int CheckedCount => all.Count(c => c.IsChecked);
    public bool HasChecked => CheckedCount > 0;
    public bool CanAssign => Chosen.Count > 0;
    public string AssignHint => Loc.T("Tick one or more outfits, or pick one, to give it to people.");
    public string CheckedText => CheckedCount == 0 ? "" : CheckedCount == 1 ? Loc.T("1 outfit chosen") : Loc.F($"{CheckedCount} outfits chosen");

    public override string PrimaryActionText => Chosen.Count > 1 ? Loc.T("Give these outfits to people… ▸") : Loc.T("Give this outfit to people… ▸");
    public override Task PrimaryAsync() { if (CanAssign) Assign(); return Task.CompletedTask; }

    private void OnChosenChanged()
    {
        OnPropertyChanged(nameof(Chosen)); OnPropertyChanged(nameof(CheckedCount)); OnPropertyChanged(nameof(HasChecked)); OnPropertyChanged(nameof(CanAssign));
        OnPropertyChanged(nameof(CheckedText)); OnPropertyChanged(nameof(PrimaryActionText));
        AssignCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Ticks every outfit the list shows now (or unticks them when all are ticked).</summary>
    [RelayCommand]
    private void SelectAllVisible()
    {
        var tick = Cards.Any(c => !c.IsChecked);
        foreach (var card in Cards) card.IsChecked = tick;
    }

    [RelayCommand] private void ClearChosen() { foreach (var card in all) card.IsChecked = false; }

    /// <summary>The outfits the user wants to hand out. The rule wizard subscribes later.</summary>
    public event EventHandler<AssignTargets>? AssignRequested;

    [RelayCommand] private Task Scan() => shell.ScanAsync();

    [RelayCommand(CanExecute = nameof(CanAssign))]
    private void Assign()
    {
        var outfits = Chosen.Select(c => c.Entry.Id).ToList();
        if (outfits.Count == 0) return;
        AssignRequested?.Invoke(this, new AssignTargets([], [], outfits));
    }

    [RelayCommand] private void ClearFilters() { SearchText = ""; SelectedFits = FitsOptions[0]; SelectedMod = Mods.FirstOrDefault(); FlushSearch(); }

    [RelayCommand]
    private Task Fix(string? label) => dialog.ShowAsync(DialogRequest.Info(Loc.T("Fixes come with the rule wizard"),
        Loc.F($"\"{label}\" is applied when you give this outfit to people with the rule wizard, which arrives in a later step of this preview.")));

    private void Load()
    {
        all = host.Session.Outfits.Select(o => new OutfitCard(o, OnChosenChanged)).ToList();
        Mods = new[] { new OutfitModOption("", Loc.T("All outfit mods"), all.Count) }
            .Concat(host.Session.OutfitMods.Select(m => new OutfitModOption(m.Mod, m.Mod, m.Count))).ToList();
        SelectedMod = Mods[0];
        OnPropertyChanged(nameof(HasNoOutfits));
        ApplyFilter();
    }

    partial void OnSearchTextChanged(string value) { debounce.Stop(); debounce.Start(); }
    partial void OnSelectedFitsChanged(FilterOption value) => ApplyFilter();
    partial void OnSelectedModChanged(OutfitModOption? value) => ApplyFilter();
    partial void OnSelectedTabChanged(int value) => ApplyFilter();
    partial void OnSelectedCardChanged(OutfitCard? value) { Detail = value is null ? null : DetailFor(value.Entry); OnChosenChanged(); }

    public void FlushSearch() { debounce.Stop(); ApplyFilter(); }

    private void ApplyFilter()
    {
        if (!ready) return;
        var text = SearchText.Trim();
        var mod = SelectedMod?.Key ?? "";
        var matching = all.Where(c => (mod.Length == 0 || c.Entry.Mod.Equals(mod, StringComparison.OrdinalIgnoreCase))
            && (SelectedFits.Key != "male" || c.Entry.Sex == SexSupport.Both)
            && (text.Length == 0 || c.Name.Contains(text, StringComparison.CurrentCultureIgnoreCase) || c.PiecesText.Contains(text, StringComparison.CurrentCultureIgnoreCase))).ToList();
        var given = matching.Count(c => c.Entry.IsGivenOut);
        NotGivenTabText = Loc.F($"Not given out yet ({matching.Count - given})");
        GivenTabText = Loc.F($"Given out ({given})");
        var keep = SelectedCard;
        Cards = matching.Where(c => c.Entry.IsGivenOut == (SelectedTab == 1)).ToList();
        SelectedCard = keep is not null && Cards.Contains(keep) ? keep : null;
        OnPropertyChanged(nameof(HasCards)); OnPropertyChanged(nameof(HasNoCards));
    }

    /// <summary>Selects the outfit with this catalog id (switching tab and clearing filters as needed).</summary>
    public void Show(string outfitId)
    {
        var card = all.FirstOrDefault(c => c.Entry.Id.Equals(outfitId, StringComparison.OrdinalIgnoreCase));
        if (card is null) return;
        SearchText = ""; debounce.Stop(); SelectedFits = FitsOptions[0]; SelectedMod = Mods[0];
        SelectedTab = card.Entry.IsGivenOut ? 1 : 0;
        ApplyFilter();
        SelectedCard = card;
    }

    private OutfitDetail DetailFor(OutfitEntry entry)
    {
        var who = entry.GivenBy.Select(g => Loc.F($"{g.GroupName} · {GameSession.AboutOutOf100(g.AverageChance)} · {g.People} people · from {g.ProvidingMod}")).ToList();
        var notices = entry.Safety.Findings.Select(f => new NoticeItem(Severity(f.Severity), f.PlainMessage, [],
            f.AutoFixes.Select(FixLabel).Where(l => l is not null).Distinct().Select(l => new NoticeAction(l!, FixCommand, l)).ToList(),
            f.TechnicalDetail)).ToList();
        return new OutfitDetail
        {
            Title = entry.Name,
            Fits = entry.Sex == SexSupport.WomenOnly ? Loc.T("Fits: women only") : Loc.T("Fits: men and women"),
            FromText = Loc.F($"from {entry.Mod}"),
            Pieces = entry.PieceNames.Count == 0 ? Loc.T("Nothing in it") : string.Join(", ", entry.PieceNames),
            WhoGetsIt = who.Count > 0 ? who : [Loc.T("No one yet. No rule in your game hands it out.")],
            Notices = notices,
            Technical = string.Join("\n", new[] { Loc.F($"Internal name (EditorID): {entry.EditorId}"), Loc.F($"Game ID (FormID): {entry.Id}"), Loc.F($"Plugin file: {entry.Plugin}") }),
        };
    }

    private static NoticeSeverity Severity(SafetySeverity severity) => severity switch
    {
        SafetySeverity.Blocking => NoticeSeverity.Blocking,
        SafetySeverity.ShouldFix => NoticeSeverity.ShouldFix,
        _ => NoticeSeverity.Fyi,
    };

    private static string? FixLabel(AutoFix fix) => fix.Kind switch
    {
        AutoFixKind.LimitToSex => fix.Sex == TargetSex.Female ? Loc.T("Leave men out") : Loc.T("Leave women out"),
        AutoFixKind.SplitBySex => Loc.T("Pick another outfit for men"),
        AutoFixKind.ExcludeRaces => Loc.T("Leave these races out"),
        AutoFixKind.SplitByRace => Loc.T("Pick another outfit for these races"),
        AutoFixKind.DropPiece => Loc.T("Leave this piece out"),
        AutoFixKind.PickAnotherOutfit => Loc.T("Pick another outfit"),
        AutoFixKind.ExcludeTargets => Loc.T("Leave them out"),
        _ => null,
    };
}
