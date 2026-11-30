using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WearableDistributor.Assignments;
using WearableDistributor.Builds;
using WearableDistributor.Desktop.Categories;
using WearableDistributor.Desktop.Controls;
using WearableDistributor.Desktop.Dialogs;
using WearableDistributor.Desktop.Shares;
using WearableDistributor.Desktop.ViewModels;
using WearableDistributor.Safety;
using WearableDistributor.Session;
using WearableDistributor.Spid;

namespace WearableDistributor.Desktop.Rules;

/// <summary>What the rule editor needs from the shell.</summary>
public interface IRuleEditorShell
{
    /// <summary>Asks what to do with files changed outside the app (PLAN §10.9). Null = don't save.</summary>
    Task<HandEditChoice?> AskRepatchAsync(GenerationPlan plan);
    /// <summary>Leaves the editor and shows a page ("rules", "people").</summary>
    void CloseEditor(string page);
    Task NewRuleAsync();
}

/// <summary>
/// The rule wizard (PLAN §10.6): Who? → Always gets → Sometimes gets → Check &amp; save, as vertical numbered steps that
/// collapse into one-line summaries. The expert view opens all four at once and adds the written lines (read-only).
/// It edits a copy of the build (<see cref="Draft"/>) and only commits it on Save; with no rule it is the
/// whole-build "Check &amp; save". Enter = next, Esc = back.
/// </summary>
public sealed partial class RuleEditorViewModel : PageViewModel, IDisposable
{
    public const int WhoStep = 0, AlwaysStep = 1, SometimesStep = 2, CheckStep = 3;

    private readonly BuildWorkspace workspace;
    private readonly IAppDialog dialog;
    private readonly IRuleEditorShell shell;
    private readonly bool isNew;
    private readonly Dictionary<string, FormRefData> shareOutfits = [];
    private readonly DispatcherTimer checkTimer;
    private readonly Random random = new();
    private ResolvedTarget? target;
    private BuildCheckReport? report;
    private GenerationPlan? plan;
    private int checkVersion;
    private bool loading;
    private bool saving;

    public RuleEditorViewModel(BuildWorkspace workspace, IAppDialog dialog, IRuleEditorShell shell, Build draft, Assignment? rule, bool isNew)
        : base(rule is null ? Loc.T("Check & save") : isNew ? Loc.T("New rule") : Loc.T("Change rule"),
               rule is null ? Loc.T("Looks for problems in all rules of this build, then writes your distribution file.")
                            : Loc.T("Choose who, choose what they wear, then check and save. Nothing is written until you save."))
    {
        this.workspace = workspace; this.dialog = dialog; this.shell = shell; this.isNew = isNew;
        Draft = draft; Rule = rule;
        checkTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        checkTimer.Tick += (_, _) => { checkTimer.Stop(); _ = CheckNowAsync(); };
        var session = workspace.Host.Session;
        Steps =
        [
            new WizardStep(WhoStep, Loc.T("Who?"), this), new WizardStep(AlwaysStep, Loc.T("Always gets"), this),
            new WizardStep(SometimesStep, Loc.T("Sometimes gets"), this), new WizardStep(CheckStep, Loc.T("Check & save"), this),
        ];
        SexOptions = [new("any", Loc.T("Anyone")), new("women", Loc.T("Women")), new("men", Loc.T("Men"))];
        StrengthOptions = [new("any", Loc.T("Any strength")), new("weak", Loc.T("Weak")), new("medium", Loc.T("Medium")), new("strong", Loc.T("Strong"))];
        AlwaysPicker = OutfitPickerViewModel.ForOutfits(session);
        SometimesPicker = OutfitPickerViewModel.ForOutfits(session);
        PiecesPicker = OutfitPickerViewModel.ForPieces(session);
        AlwaysPicker.Picked += (_, form) => SetAlways(form);
        SometimesPicker.Picked += (_, form) => { AddSometimes(form); IsAddingSometimes = false; Dispatcher.UIThread.Post(() => SometimesPicker.Selected = null); };
        PiecesPicker.Picked += (_, form) => { AddExtra(form); IsAddingExtra = false; Dispatcher.UIThread.Post(() => PiecesPicker.Selected = null); };
        NamedCharacters = session.Npcs.Where(n => n.Record.IsUnique).Select(n => new NamedCharacterOption(Loc.F($"{n.Name} · from {n.Record.SourceMod}"), n)).ToList();
        Groups = new CategoryTreeViewModel([]);
        loading = true;
        try
        {
            SelectedSex = SexOptions[0]; SelectedStrength = StrengthOptions[0];
            if (rule is not null) LoadRule(rule);
            else foreach (var step in Steps) step.IsAvailable = step.Index == CheckStep;
            RuleName = rule?.Name ?? "";
        }
        finally { loading = false; }
        OnWhoChanged(); OnAlwaysChanged(); UpdateShareTexts();
        CurrentStep = rule is null ? CheckStep : WhoStep;
        UpdateSteps();
        if (rule is null) RequestCheck(immediate: true);
    }

    public BuildWorkspace Workspace => workspace;
    public Build Draft { get; private set; }
    /// <summary>The rule being edited inside <see cref="Draft"/>; null for the whole-build check.</summary>
    public Assignment? Rule { get; private set; }
    public bool IsBuildCheck => Rule is null;
    public bool IsRuleEditor => Rule is not null;
    public IReadOnlyList<WizardStep> Steps { get; }
    public WizardStep Who => Steps[WhoStep];
    public WizardStep Always => Steps[AlwaysStep];
    public WizardStep Sometimes => Steps[SometimesStep];
    public WizardStep Check => Steps[CheckStep];

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(PrimaryActionText), nameof(CanGoBack))] public partial int CurrentStep { get; private set; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ExpertToggleText), nameof(IsWizard))] public partial bool IsExpert { get; set; }
    public bool IsWizard => !IsExpert;
    public string ExpertToggleText => IsExpert ? Loc.T("Switch to step-by-step") : Loc.T("Switch to expert view");
    public bool CanGoBack => CurrentStep > 0 && IsRuleEditor && IsWizard;
    /// <summary>Step 1 needs at least one person before going on.</summary>
    public bool CanNext => CurrentStep != WhoStep || HasMatches;
    public bool ShowNext => IsWizard && IsRuleEditor && CurrentStep < CheckStep;
    public bool ShowSave => !ShowNext;
    public IReadOnlyList<string> NoMatchMessages => [NoMatchText];

    partial void OnCurrentStepChanged(int value) => NotifyNav();
    partial void OnIsExpertChanged(bool value) => NotifyNav();
    partial void OnHasMatchesChanged(bool value) => NotifyNav();

    private void NotifyNav()
    {
        OnPropertyChanged(nameof(CanNext)); OnPropertyChanged(nameof(ShowNext)); OnPropertyChanged(nameof(ShowSave)); OnPropertyChanged(nameof(CanGoBack));
    }
    [ObservableProperty] public partial string RuleName { get; set; } = "";

    public override string? PrimaryActionText => IsSaved ? null : CurrentStep switch
    {
        WhoStep => Loc.T("Next: Always gets ▸"),
        AlwaysStep => Loc.T("Next: Sometimes gets ▸"),
        SometimesStep => Loc.T("Next: Check & save ▸"),
        _ => Loc.T("Save to my build ✓"),
    };

    public override bool PrimaryWritesFiles => !(CurrentStep < CheckStep && !IsExpert);

    public override Task PrimaryAsync()
    {
        if (IsSaved) return Task.CompletedTask;
        if (CurrentStep < CheckStep && !IsExpert) { Next(); return Task.CompletedTask; }
        return SaveAsync();
    }

    /// <summary>Esc: one step back; on the first step the shell leaves the editor.</summary>
    public override bool GoBack()
    {
        if (IsExpert || IsBuildCheck || CurrentStep == 0 || IsSaved) return false;
        GoTo(CurrentStep - 1);
        return true;
    }

    [RelayCommand] public void Next()
    {
        if (CurrentStep == WhoStep && !HasMatches) return;
        if (CurrentStep < CheckStep) GoTo(CurrentStep + 1);
    }

    [RelayCommand] private void Back() => GoBack();

    public void GoTo(int step)
    {
        if (IsBuildCheck) step = CheckStep;
        CurrentStep = Math.Clamp(step, 0, CheckStep);
        UpdateSteps();
        if (CurrentStep == CheckStep) RequestCheck(immediate: true);
    }

    [RelayCommand] private void ToggleExpert()
    {
        IsExpert = !IsExpert;
        UpdateSteps();
        RequestCheck(immediate: true);
    }

    private void UpdateSteps()
    {
        foreach (var step in Steps)
        {
            step.IsExpert = IsExpert;
            step.State = step.Index == CurrentStep ? StepState.Current : step.Index < CurrentStep ? StepState.Done : StepState.Future;
        }
        Who.Summary = WhoSummary(); Always.Summary = AlwaysSummary(); Sometimes.Summary = SometimesSummary();
    }

    /// <summary>Something the check depends on changed: re-check now (Check step open) or soon (expert view).</summary>
    private void Changed()
    {
        if (loading) return;
        UpdateSteps();
        Invalidate();
        if (Check.IsOpen) RequestCheck(immediate: false);
    }

    private void Invalidate()
    {
        report = null;
        IsSaved = false;
        OnPropertyChanged(nameof(CanSave));
    }

    // ================================================================== step 1: Who?

    public CategoryTreeViewModel Groups { get; private set; }
    [ObservableProperty] public partial IReadOnlyList<CategoryNode> ChosenGroups { get; private set; } = [];
    [ObservableProperty] public partial bool ShowMoreGroups { get; set; }
    public IReadOnlyList<NamedCharacterOption> NamedCharacters { get; }
    [ObservableProperty] public partial NamedCharacterOption? SelectedNamed { get; set; }
    public ObservableCollection<PersonChip> NamedPicks { get; } = [];
    public IReadOnlyList<FilterOption> SexOptions { get; }
    public IReadOnlyList<FilterOption> StrengthOptions { get; }
    [ObservableProperty] public partial FilterOption SelectedSex { get; set; }
    [ObservableProperty] public partial FilterOption SelectedStrength { get; set; }
    [ObservableProperty] public partial bool ExcludeChildren { get; set; } = true;
    [ObservableProperty] public partial bool ExcludeFollowers { get; set; } = true;
    [ObservableProperty] public partial bool ExcludeEssential { get; set; } = true;
    [ObservableProperty] public partial bool IsAddingExclusion { get; set; }
    [ObservableProperty] public partial IReadOnlyList<NamedCharacterOption> ExclusionCandidates { get; private set; } = [];
    [ObservableProperty] public partial NamedCharacterOption? SelectedExclusion { get; set; }
    public ObservableCollection<PersonChip> ExcludedPicks { get; } = [];
    [ObservableProperty] public partial string CountText { get; private set; } = "";
    [ObservableProperty] public partial string NoMatchText { get; private set; } = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasNoMatches), nameof(HasNothingChosen))] public partial bool HasMatches { get; private set; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasNoMatches), nameof(HasNothingChosen))] public partial bool HasChoice { get; private set; }
    public bool HasNoMatches => HasChoice && !HasMatches;
    public bool HasNothingChosen => !HasChoice;
    [ObservableProperty] public partial bool ShowWho { get; set; }
    [ObservableProperty] public partial IReadOnlyList<string> MatchedNames { get; private set; } = [];
    public string NothingChosenText => Loc.T("Who should get new clothes? Tick one or more groups. You'll see how many people match before you go on.");
    public int MatchCount => target?.Count ?? 0;

    private void LoadRule(Assignment rule)
    {
        var who = rule.Who;
        BuildTree(who.Categories.Where(c => !c.Excluded).Select(c => c.Id).ToHashSet(StringComparer.OrdinalIgnoreCase));
        ShowMoreGroups = ChosenGroups.Count == 0;
        foreach (var key in who.UniqueNpcs) NamedPicks.Add(Chip(key, NamedPicks, who.UniqueNpcs));
        foreach (var key in who.Exclude.Custom) ExcludedPicks.Add(Chip(key, ExcludedPicks, who.Exclude.Custom));
        SelectedSex = SexOptions.First(o => o.Key == who.Sex switch { SexChoice.Men => "men", SexChoice.Women => "women", _ => "any" });
        SelectedStrength = StrengthOptions.First(o => o.Key == who.Level switch { LevelBand.Weak => "weak", LevelBand.Medium => "medium", LevelBand.Strong => "strong", _ => "any" });
        ExcludeChildren = who.Exclude.Children; ExcludeFollowers = who.Exclude.Followers; ExcludeEssential = who.Exclude.Essential;
        IsPickOne = rule.Extras.Count == 0 || rule.Sometimes?.Entries.Count > 0;
        foreach (var extra in rule.Extras) ExtraRows.Add(NewExtraRow(extra));
        RebuildShares();
    }

    private void BuildTree(IReadOnlySet<string> chosen)
    {
        var session = workspace.Host.Session;
        var roots = session.Categories.Select(c => new CategoryNode(c.Name, c.Count, c.Children.Select(l => new CategoryNode(l.Name, l.Count) { Id = l.Id })) { Id = c.Id }).ToList();
        foreach (var node in roots.SelectMany(r => r.SelfAndDescendants()).Where(n => chosen.Contains(n.Id)))
            node.SetChecked(true, updateChildren: true, updateParent: true);
        foreach (var root in roots) root.IsExpanded = root.Id == "townsfolk" || root.IsChecked != false;
        Groups.PropertyChanged -= OnTreeChanged;
        Groups = new CategoryTreeViewModel(roots);
        Groups.PropertyChanged += OnTreeChanged;
        OnPropertyChanged(nameof(Groups));
        ChosenGroups = Chosen(roots);
    }

    /// <summary>Fully ticked top groups stay one entry ("Townsfolk"); otherwise the ticked groups inside.</summary>
    private static IReadOnlyList<CategoryNode> Chosen(IEnumerable<CategoryNode> roots) =>
        roots.SelectMany(r => r.IsChecked == true && r.HasChildren && r.Id.Length > 0 ? [r] : r.Children.Where(c => c.IsChecked == true)).ToList();

    private void OnTreeChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(CategoryTreeViewModel.CheckedCount) || Rule is null) return;
        ChosenGroups = Chosen(Groups.Roots);
        Rule.Who.Categories = ChosenGroups.Select(n => new CategoryPick(n.Id)).ToList();
        OnWhoChanged();
    }

    /// <summary>Ticks groups by id (pre-fill from People, tests).</summary>
    public void ChooseGroups(IEnumerable<string> ids)
    {
        var set = ids.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var node in Groups.Roots.SelectMany(r => r.SelfAndDescendants()).Where(n => set.Contains(n.Id))) node.IsChecked = true;
    }

    /// <summary>Adds one hand-picked person (pre-fill from a People selection).</summary>
    public void AddPerson(NpcKey key)
    {
        if (Rule is null || Rule.Who.UniqueNpcs.Contains(key)) return;
        Rule.Who.UniqueNpcs.Add(key);
        NamedPicks.Add(Chip(key, NamedPicks, Rule.Who.UniqueNpcs));
        OnWhoChanged();
    }

    private PersonChip Chip(NpcKey key, ObservableCollection<PersonChip> chips, List<NpcKey> list)
    {
        var name = workspace.Host.Session.Find(key)?.Name ?? key.ToString();
        return new PersonChip(name, key, chip => { chips.Remove(chip); list.Remove(chip.Key); OnWhoChanged(); });
    }

    partial void OnSelectedNamedChanged(NamedCharacterOption? value)
    {
        if (value is null || Rule is null) return;
        if (!Rule.Who.UniqueNpcs.Contains(value.Npc.Key))
        {
            Rule.Who.UniqueNpcs.Add(value.Npc.Key);
            NamedPicks.Add(Chip(value.Npc.Key, NamedPicks, Rule.Who.UniqueNpcs));
            OnWhoChanged();
        }
        Dispatcher.UIThread.Post(() => SelectedNamed = null);
    }

    partial void OnSelectedExclusionChanged(NamedCharacterOption? value)
    {
        if (value is null || Rule is null) return;
        if (!Rule.Who.Exclude.Custom.Contains(value.Npc.Key))
        {
            Rule.Who.Exclude.Custom.Add(value.Npc.Key);
            ExcludedPicks.Add(Chip(value.Npc.Key, ExcludedPicks, Rule.Who.Exclude.Custom));
            OnWhoChanged();
        }
        IsAddingExclusion = false;
        Dispatcher.UIThread.Post(() => SelectedExclusion = null);
    }

    partial void OnSelectedSexChanged(FilterOption value)
    {
        if (Rule is null || loading) return;
        Rule.Who.Sex = value.Key switch { "men" => SexChoice.Men, "women" => SexChoice.Women, _ => SexChoice.Any };
        OnWhoChanged();
    }

    partial void OnSelectedStrengthChanged(FilterOption value)
    {
        if (Rule is null || loading) return;
        Rule.Who.Level = value.Key switch { "weak" => LevelBand.Weak, "medium" => LevelBand.Medium, "strong" => LevelBand.Strong, _ => LevelBand.Any };
        OnWhoChanged();
    }

    partial void OnExcludeChildrenChanged(bool value) { if (Rule is not null && !loading) { Rule.Who.Exclude.Children = value; OnWhoChanged(); } }
    partial void OnExcludeFollowersChanged(bool value) { if (Rule is not null && !loading) { Rule.Who.Exclude.Followers = value; OnWhoChanged(); } }
    partial void OnExcludeEssentialChanged(bool value) { if (Rule is not null && !loading) { Rule.Who.Exclude.Essential = value; OnWhoChanged(); } }

    [RelayCommand] private void ToggleMoreGroups() => ShowMoreGroups = !ShowMoreGroups;
    [RelayCommand] private void ToggleWho() => ShowWho = !ShowWho;
    [RelayCommand] private void AddExclusion() => IsAddingExclusion = !IsAddingExclusion;

    private void OnWhoChanged()
    {
        if (Rule is null || loading) return;
        target = workspace.Resolve(Rule);
        var count = target?.Count ?? 0;
        HasChoice = Rule.Who.Categories.Count > 0 || Rule.Who.UniqueNpcs.Count > 0 || Rule.Who.LegacyAudiences.Count > 0;
        HasMatches = count > 0;
        CountText = count == 0 ? "" : Loc.F($"This affects {count.ToString("N0", Loc.Culture)} people") + (target!.Samples.Count > 0 ? " · " + target.SampleText : "");
        MatchedNames = target?.Npcs.Select(n => workspace.Host.Session.Find(n.Key)?.Name ?? n.DisplayName).ToList() ?? [];
        ExclusionCandidates = target?.Npcs.Select(n => new NamedCharacterOption(Loc.F($"{n.DisplayName} · from {n.SourceMod}"), workspace.Host.Session.Find(n.Key)!))
            .Where(o => o.Npc is not null).ToList() ?? [];
        NoMatchText = NoMatch();
        OnPropertyChanged(nameof(MatchCount)); OnPropertyChanged(nameof(NoMatchMessages));
        if (Shares is not null) RebuildShares();
        foreach (var row in ExtraRows.ToList()) { var i = ExtraRows.IndexOf(row); ExtraRows[i] = NewExtraRow(row.Item); }
        Changed();
    }

    /// <summary>05 §4.2 #4 with the choices that actually narrow this rule.</summary>
    private string NoMatch()
    {
        if (Rule is null) return "";
        var narrowing = new List<string>();
        if (Rule.Who.Sex == SexChoice.Women) narrowing.Add(Loc.T("Women"));
        if (Rule.Who.Sex == SexChoice.Men) narrowing.Add(Loc.T("Men"));
        if (Rule.Who.Level != LevelBand.Any) narrowing.Add(SelectedStrength.Label);
        if (Rule.Who.Exclude.Children) narrowing.Add(Loc.T("children"));
        if (Rule.Who.Exclude.Followers) narrowing.Add(Loc.T("my followers"));
        if (Rule.Who.Exclude.Essential) narrowing.Add(Loc.T("essential characters"));
        return narrowing.Count == 0
            ? Loc.T("No one matches all of these. Try ticking more groups, or add a named character.")
            : Loc.F($"No one matches all of these. Try removing {string.Join(" " + Loc.T("or") + " ", narrowing.Take(2))}, or tick more groups.");
    }

    private string GroupNoun()
    {
        if (Rule is null) return Loc.T("people");
        var names = ChosenGroups.Select(n => n.Name.ToLower(Loc.Culture)).ToList();
        return names.Count == 1 && NamedPicks.Count == 0 ? names[0] : Loc.T("people");
    }

    private string WhoSummary()
    {
        if (Rule is null) return "";
        var parts = new List<string>();
        var names = ChosenGroups.Select(n => n.Name).Concat(NamedPicks.Select(p => p.Label)).ToList();
        parts.Add(names.Count == 0 ? Loc.T("Nobody chosen yet") : string.Join(", ", names));
        var not = new List<string>();
        if (Rule.Who.Exclude.Children) not.Add(Loc.T("children"));
        if (Rule.Who.Exclude.Followers) not.Add(Loc.T("followers"));
        if (Rule.Who.Exclude.Essential) not.Add(Loc.T("essential characters"));
        if (not.Count > 0) parts.Add(Loc.F($"but not {string.Join(" " + Loc.T("or") + " ", not)}"));
        if (HasChoice) parts.Add(Loc.F($"{MatchCount.ToString("N0", Loc.Culture)} people"));
        return string.Join(" · ", parts);
    }

    // ================================================================== step 2: Always gets

    public OutfitPickerViewModel AlwaysPicker { get; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasAlways), nameof(HasNoAlways))] public partial string AlwaysName { get; private set; } = "";
    public bool HasAlways => AlwaysName.Length > 0;
    public bool HasNoAlways => !HasAlways;
    public string AlwaysHelp => Loc.T("Optional. Pick an outfit everyone in this group will wear. Leave it empty if you only want 'sometimes' outfits.");

    public void SetAlways(FormRefData? form)
    {
        if (Rule is null) return;
        Rule.Always = form?.Clone();
        OnAlwaysChanged();
        Changed();
    }

    [RelayCommand] private void ClearAlways() { AlwaysPicker.Selected = null; SetAlways(null); }

    private void OnAlwaysChanged()
    {
        AlwaysName = Rule?.Always is { } always ? Name(always) : "";
    }

    private string AlwaysSummary() => Rule is null ? "" : Rule.Always is { } a ? Name(a) : Loc.T("Nothing for everyone");

    // ================================================================== step 3: Sometimes gets

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsExtras))] public partial bool IsPickOne { get; set; } = true;
    public bool IsExtras { get => !IsPickOne; set => IsPickOne = !value; }
    public string ModeHelp => Loc.T("Pick one at random: each person gets exactly one of these, or keeps their normal clothes. Each on its own chance: every item is rolled separately (useful for extras like hoods).");
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasShares), nameof(HasNoShares))] public partial ShareSliderListViewModel? Shares { get; private set; }
    public bool HasShares => Shares is not null;
    public bool HasNoShares => Shares is null;
    public OutfitPickerViewModel SometimesPicker { get; }
    [ObservableProperty] public partial bool IsAddingSometimes { get; set; }
    [ObservableProperty] public partial string ShareCountsText { get; private set; } = "";
    [ObservableProperty] public partial IReadOnlyList<CampFigure> Camp { get; private set; } = [];
    public bool HasCamp => Camp.Count > 0;
    public bool SupportsStable => Draft.SpidTarget.ToOptions().SupportsStableChance;
    public string StabilityNote => Loc.T("Your SPID version picks again every time the game starts. Choose SPID 7.3 in Settings to keep each person's pick.");
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsReRoll))] public partial bool IsStable { get; set; } = true;
    public bool IsReRoll { get => !IsStable; set => IsStable = !value; }
    public ObservableCollection<ExtraRow> ExtraRows { get; } = [];
    public OutfitPickerViewModel PiecesPicker { get; }
    [ObservableProperty] public partial bool IsAddingExtra { get; set; }
    [ObservableProperty] public partial string BothText { get; private set; } = "";
    public string SometimesEmptyText => Loc.T("Nothing here yet. Add outfits to hand out at random, or leave this empty.");

    partial void OnIsPickOneChanged(bool value)
    {
        if (Rule is null || loading) return;
        Rule.Sometimes ??= new SometimesSpec();
        Rule.Sometimes.Mode = value ? "PickOne" : "Extras";
        Changed();
    }

    partial void OnIsStableChanged(bool value)
    {
        if (Rule?.Sometimes is not { } s || loading) return;
        s.Stability = value ? Stability.StablePerCharacter : Stability.ReRollEachLaunch;
        Changed();
    }

    [RelayCommand] private void StartAddSometimes() { IsAddingSometimes = !IsAddingSometimes; SometimesPicker.SearchText = ""; }
    [RelayCommand] private void StartAddExtra() { IsAddingExtra = !IsAddingExtra; PiecesPicker.SearchText = ""; }

    public void AddSometimes(FormRefData form)
    {
        if (Rule is null) return;
        Rule.Sometimes ??= new SometimesSpec { KeepOriginalShare = 100 };
        if (Rule.Sometimes.Entries.Any(e => e.Outfit.Key == form.Key)) return;
        if (Shares is null)
        {
            Rule.Sometimes.Entries.Add(new PickOneEntry { Outfit = form.Clone(), Share = 0 });
            Rule.Sometimes.KeepOriginalShare = 100;
            RebuildShares();
            Shares!.EvenSplitCommand.Execute(null);
        }
        else
        {
            Shares.AddOutfit(Name(form));
            var row = Shares.Rows.First(r => r.IsOutfit && !shareOutfits.ContainsKey(r.Id));
            shareOutfits[row.Id] = form.Clone();
            SyncShares();
        }
    }

    private void RebuildShares()
    {
        if (Shares is not null) Shares.PropertyChanged -= OnSharesChanged;
        shareOutfits.Clear();
        var entries = Rule?.Sometimes?.Entries ?? [];
        if (entries.Count == 0) { Shares = null; UpdateShareTexts(); return; }
        var shares = new ShareSliderListViewModel(GroupNoun(), entries.Select(e => (Name(e.Outfit), (int)Math.Round(e.Share))));
        for (var i = 0; i < entries.Count; i++) shareOutfits[$"outfit-{i}"] = entries[i].Outfit;
        foreach (var (row, entry) in shares.Rows.Where(r => r.IsOutfit).Zip(entries)) row.IsLocked = entry.Locked;
        Shares = shares;
        Shares.PropertyChanged += OnSharesChanged;
        IsStable = Rule!.Sometimes!.Stability != Stability.ReRollEachLaunch;
        SyncShares();
    }

    private void OnSharesChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ShareSliderListViewModel.Segments)) SyncShares();
    }

    /// <summary>Copies the slider rows back into the rule (always summing to 100 with "keep").</summary>
    private void SyncShares()
    {
        if (Rule is null || Shares is null) { UpdateShareTexts(); return; }
        var s = Rule.Sometimes ??= new SometimesSpec();
        s.Entries = Shares.Rows.Where(r => r.IsOutfit && shareOutfits.ContainsKey(r.Id))
            .Select(r => new PickOneEntry { Outfit = shareOutfits[r.Id], Share = r.Value, Locked = r.IsLocked }).ToList();
        s.KeepOriginalShare = Shares.Rows.First(r => r.IsKeepNormal).Value;
        if (s.Entries.Count == 0) { s.KeepOriginalShare = 100; Dispatcher.UIThread.Post(RebuildShares); }
        UpdateShareTexts();
        Changed();
    }

    private void UpdateShareTexts()
    {
        var count = MatchCount;
        if (Rule?.Sometimes is not { Entries.Count: > 0 } s || Shares is null) { ShareCountsText = ""; Camp = []; OnPropertyChanged(nameof(HasCamp)); return; }
        var parts = s.Entries.Select(e => Loc.F($"≈ {Math.Round(count * e.Share / 100m):0} wear {Name(e.Outfit)}")).ToList();
        parts.Add(Loc.F($"≈ {Math.Round(count * s.KeepOriginalShare / 100m):0} keep their own"));
        ShareCountsText = Loc.F($"Of your {count} people: ") + string.Join(" · ", parts);
    }

    /// <summary>12 random people with what each would get (05 pattern 16).</summary>
    [RelayCommand] public void RollCamp()
    {
        if (Shares is null) { Camp = []; OnPropertyChanged(nameof(HasCamp)); return; }
        var rows = Shares.Rows.ToList();
        var figures = new List<CampFigure>();
        for (var i = 0; i < 12; i++)
        {
            var roll = random.Next(100);
            var acc = 0;
            var pick = rows.Last();
            foreach (var row in rows) { acc += row.Value; if (roll < acc) { pick = row; break; } }
            figures.Add(new CampFigure(pick.IsKeepNormal ? Loc.T("keeps own") : pick.Label, pick.Swatch, pick.IsKeepNormal));
        }
        Camp = figures;
        OnPropertyChanged(nameof(HasCamp));
    }

    private ExtraRow NewExtraRow(ExtraItem item) => new(item, Name(item.Item), GroupNoun(), RemoveExtra, OnExtrasChanged);

    public void AddExtra(FormRefData form)
    {
        if (Rule is null || Rule.Extras.Any(e => e.Item.Key == form.Key)) return;
        var item = new ExtraItem { Item = form.Clone(), Chance = 30 };
        Rule.Extras.Add(item);
        ExtraRows.Add(NewExtraRow(item));
        OnExtrasChanged();
    }

    private void RemoveExtra(ExtraRow row)
    {
        Rule?.Extras.Remove(row.Item);
        ExtraRows.Remove(row);
        OnExtrasChanged();
    }

    private void OnExtrasChanged()
    {
        var chances = ExtraRows.Select(r => (decimal)r.Chance).Where(c => c > 0).ToList();
        BothText = chances.Count < 2 ? ""
            : chances.Count == 2 ? Loc.F($"About {Math.Round(ChanceMath.Independent(chances).All):0} of 100 get both.")
            : Loc.F($"About {Math.Round(ChanceMath.Independent(chances).All):0} of 100 get all of them.");
        Changed();
    }

    private string SometimesSummary()
    {
        if (Rule is null) return "";
        var parts = new List<string>();
        if (Rule.Sometimes is { Entries.Count: > 0 } s)
            parts.Add(string.Join(", ", s.Entries.Select(e => Loc.F($"{e.Share:0} of 100 {Name(e.Outfit)}"))) + ", " + Loc.F($"{s.KeepOriginalShare:0} keep their own"));
        if (Rule.Extras.Count > 0)
            parts.Add(string.Join(", ", Rule.Extras.Select(e => Loc.F($"{Name(e.Item)} {e.Chance:0} of 100"))));
        return parts.Count == 0 ? Loc.T("Nothing sometimes") : string.Join(" · ", parts);
    }

    // ================================================================== step 4: Check & save

    [ObservableProperty] public partial string PlainSummary { get; private set; } = "";
    [ObservableProperty] public partial IReadOnlyList<NoticeItem> MustFix { get; private set; } = [];
    [ObservableProperty] public partial IReadOnlyList<NoticeItem> ShouldFix { get; private set; } = [];
    [ObservableProperty] public partial IReadOnlyList<NoticeItem> GoodToKnow { get; private set; } = [];
    [ObservableProperty] public partial IReadOnlyList<NoticeItem> IgnoredItems { get; private set; } = [];
    [ObservableProperty] public partial string CheckCountsText { get; private set; } = "";
    [ObservableProperty] public partial string IgnoredCountText { get; private set; } = "";
    [ObservableProperty] public partial bool ShowIgnored { get; set; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanSave))] public partial bool IsChecking { get; private set; }
    [ObservableProperty] public partial string AllClearText { get; private set; } = "";
    [ObservableProperty] public partial string PeopleDiffText { get; private set; } = "";
    [ObservableProperty] public partial string FileChangesText { get; private set; } = "";
    [ObservableProperty] public partial bool ShowFileChanges { get; set; }
    [ObservableProperty] public partial string CompiledLinesText { get; private set; } = "";
    [ObservableProperty] public partial string? CheckError { get; private set; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasResult))] public partial NoticeItem? Result { get; private set; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(PrimaryActionText), nameof(CanSave))] public partial bool IsSaved { get; private set; }
    public bool HasResult => Result is not null;
    public string OutputFolder => Draft.OutputFolder;
    public string OutputFolderText => Draft.OutputFolder.Length == 0 ? Loc.T("No folder chosen yet") : Draft.OutputFolder;
    public bool CanSave => !IsChecking && !saving && !IsSaved && report is not null && report.CanSave && localBlocking.Count == 0 && Draft.OutputFolder.Length > 0 && (plan is not null || (Draft.IsLegacy && legacyReady));
    public string SaveDisabledReason => CanSave ? "" : MustFix.Count > 0 ? Loc.T("Fix the problems marked Must fix first.") : Draft.OutputFolder.Length == 0 ? Loc.T("Choose a folder first.")
        : !IsChecking && CheckError is not null ? Loc.T("Fix the problem shown above first.") : "";
    /// <summary>The folder picker (StorageProvider), set by the view. Tests replace it.</summary>
    public Func<Task<string?>>? PickFolder { get; set; }
    private List<NoticeItem> localBlocking = [];

    public void RequestCheck(bool immediate)
    {
        checkTimer.Stop();
        if (immediate) _ = CheckNowAsync();
        else checkTimer.Start();
    }

    private Task latestCheck = Task.CompletedTask;

    /// <summary>The newest check. A check that a newer one replaces returns early; its callers wait for this one instead.</summary>
    public Task LatestCheck => latestCheck;

    /// <summary>
    /// Compiles, checks and plans the draft (in the background), then fills the Check &amp; save step. Returns when the
    /// newest check has filled the step, even when this call was replaced by a later one (debounce, a fix, a new folder).
    /// </summary>
    public async Task CheckNowAsync()
    {
        checkTimer.Stop();
        var mine = RunCheckAsync(++checkVersion);
        latestCheck = mine;
        await mine;
        await WaitForLatestAsync(mine);
    }

    /// <summary>Runs a check that is waiting for the typing pause now, then waits for the newest check.</summary>
    public Task WhenCheckedAsync() => checkTimer.IsEnabled ? CheckNowAsync() : WaitForLatestAsync(null);

    private async Task WaitForLatestAsync(Task? done)
    {
        while (latestCheck != done) { done = latestCheck; await done; }
    }

    private async Task RunCheckAsync(int version)
    {
        IsChecking = true; CheckError = null;
        try
        {
            var environment = await workspace.EnvironmentAsync(Draft);
            if (version != checkVersion) return;
            if (environment is null) { CheckError = Loc.T("Scan your mods first, so the check knows who is in your game."); return; }
            if (Rule is not null) Rule.Name = RuleName.Trim().Length > 0 ? RuleName.Trim() : SuggestedName();
            var copy = BuildWorkspace.Copy(Draft);
            var ruleId = Rule?.Id;
            // One build environment serves every page; it is used by one background task at a time (it caches as it goes).
            var (newReport, newPlan, planError, summary) = await workspace.RunWithEnvironmentAsync(() => Evaluate(copy, environment, ruleId));
            if (version != checkVersion) { Discard(newPlan); return; }
            Discard(plan);
            report = newReport; plan = newPlan;
            PlainSummary = summary;
            Fill(newReport);
            if (planError is not null) CheckError = planError;
            if (newPlan is { NeedsWindowsCompile: true })
                GoodToKnow = GoodToKnow.Append(new NoticeItem(NoticeSeverity.Fyi, Loc.T("The refresh tool's scripts are not included yet"),
                    [Loc.T("The \"refresh outfits\" tool's scripts must be compiled on Windows first. Its records are saved now, so everything else works; the power does nothing until the compiled scripts are added.")],
                    [], Loc.T(BuildGenerator.WindowsCompileNote))).ToList();
            if (copy.IsLegacy) await CheckLegacyAsync(copy, version);
            if (version != checkVersion) return;
            UpdateCounts();
            PeopleDiffText = copy.IsLegacy ? LegacySummary() : newPlan is null ? "" : newPlan.People.Text + RenameNote(newPlan);
            FileChangesText = newPlan is null ? "" : FileChanges(newPlan);
            CompiledLinesText = Lines(newReport.Compiled, Rule?.Id);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException)
        {
            if (version == checkVersion) CheckError = Loc.F($"The check could not finish: {e.Message}");
        }
        finally
        {
            if (version == checkVersion) IsChecking = false;
            OnPropertyChanged(nameof(CanSave)); OnPropertyChanged(nameof(SaveDisabledReason));
        }
    }

    // ------------------------------------------------------------------ a build moved from the earlier app

    private int legacyOutfits;
    private bool legacyReady;

    /// <summary>
    /// "My existing patch" keeps its earlier file names, so it is saved by the earlier patch writer from a scan of the
    /// mods (made once per setup). Shows what is saved and offers to move the rules into a normal build.
    /// </summary>
    private async Task CheckLegacyAsync(Build copy, int version)
    {
        legacyReady = false;
        var session = workspace.Host.Session;
        var folders = session.OutputFolders;
        var scan = await session.LegacyScanAsync();
        if (version != checkVersion) return;
        var (count, problems, error) = await Task.Run(() =>
        {
            if (copy.OutputFolder.Length == 0) return (0, (IReadOnlyList<string>)[], Loc.T("Choose a folder for this build first."));
            if (OutputFolderGuard.Check(copy.OutputFolder, folders, copy.Name) is { } refused) return (0, [], OutputFolderGuard.Explain(refused));
            var configurations = LegacyBuildGenerator.Configurations(copy, scan, out var issues);
            return (configurations.Count, issues, configurations.Count == 0 ? Loc.T("Nothing in this build can be saved any more: its outfits are not installed.") : null);
        });
        if (version != checkVersion) return;
        legacyOutfits = count; legacyReady = error is null && count > 0;
        if (error is not null) CheckError = error;
        var messages = new List<string>
        {
            Loc.T("This build came from the earlier version of the app. It is saved the same way as before, with the same file names, so your game keeps working."),
            Loc.T("To change its rules with all the new options, move them into a new build. Your earlier files are not touched."),
        };
        messages.AddRange(problems);
        GoodToKnow = GoodToKnow.Prepend(new NoticeItem(NoticeSeverity.Fyi, Loc.T("Saved like your earlier patch"), messages,
            [new NoticeAction(Loc.T("Move these rules into a new build"), MoveToNewBuildCommand)])).ToList();
    }

    private string LegacySummary() => legacyOutfits == 1 ? Loc.T("1 outfit set-up is saved like your earlier patch.") : Loc.F($"{legacyOutfits} outfit set-ups are saved like your earlier patch.");

    [RelayCommand]
    private async Task MoveToNewBuild()
    {
        var build = workspace.Builds.FirstOrDefault(b => b.Id == Draft.Id);
        if (build is null || !await workspace.MoveLegacyToNewBuildAsync(dialog, build)) return;
        shell.CloseEditor("builds");
    }

    private static (BuildCheckReport Report, GenerationPlan? Plan, string? PlanError, string Summary) Evaluate(Build build, BuildEnvironment environment, string? ruleId)
    {
        GenerationPlan? plan = null; string? error = null;
        if (build.IsLegacy) { }
        else if (build.OutputFolder.Length == 0) error = Loc.T("Choose a folder for this build first.");
        else
        {
            try { plan = BuildGenerator.Plan(build, environment); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException) { error = e.Message; }
        }
        var report = plan?.Check ?? AssignmentCompiler.CheckBuild(build, environment);
        var summary = ruleId is not null && build.Assignments.FirstOrDefault(a => a.Id == ruleId) is { } rule
            ? AssignmentCompiler.Summarize(rule, environment, build)
            : report.Compiled.Summary;
        return (report, plan, error, summary);
    }

    private static void Discard(GenerationPlan? old) => old?.Dispose();

    /// <summary>The editor was left: stop pending checks and delete the last plan's temporary files.</summary>
    public void Dispose()
    {
        checkTimer.Stop();
        checkVersion++;
        Discard(plan);
    }

    private void Fill(BuildCheckReport checkReport)
    {
        var items = checkReport.Items.Where(i => Rule is null || i.AssignmentId.Length == 0 || i.AssignmentId == Rule.Id).ToList();
        localBlocking = [];
        if (Rule is not null && Rule.Always is null && Rule.Sometimes?.Entries.Count is null or 0 && Rule.Extras.Count == 0)
            localBlocking.Add(new NoticeItem(NoticeSeverity.Blocking, Loc.T("This rule doesn't give anything yet"),
                [Loc.T("Pick an outfit under Always gets or Sometimes gets.")], [new NoticeAction(Loc.T("Choose an outfit"), GoToCommand, AlwaysStep)]));
        if (Rule is not null && !HasMatches)
            localBlocking.Add(new NoticeItem(NoticeSeverity.Blocking, Loc.T("Nobody matches this rule"), [NoMatchText], [new NoticeAction(Loc.T("Change who"), GoToCommand, WhoStep)]));
        MustFix = localBlocking.Concat(items.Where(i => i.Group == CheckGroup.Blocking).Select(ToNotice)).ToList();
        ShouldFix = items.Where(i => i.Group == CheckGroup.ShouldFix).Select(ToNotice).ToList();
        GoodToKnow = items.Where(i => i.Group == CheckGroup.FYI).Select(ToNotice).ToList();
        IgnoredItems = items.Where(i => i.Group == CheckGroup.Ignored).Select(ToNotice).ToList();
        UpdateCounts();
        IgnoredCountText = Loc.F($"{IgnoredItems.Count} ignored");
        var people = Rule is null ? checkReport.Compiled.Assignments.SelectMany(a => a.Target.Keys).Distinct().Count() : MatchCount;
        AllClearText = MustFix.Count + ShouldFix.Count == 0
            ? Loc.F($"Looks good. {people} people will get new clothes. Nothing else in your game changes. You can undo this any time by turning off this build.")
            : "";
    }

    private void UpdateCounts() =>
        CheckCountsText = Loc.F($"Must fix ({MustFix.Count}) · Should fix ({ShouldFix.Count}) · Good to know ({GoodToKnow.Count}) · Ignored ({IgnoredItems.Count})");

    [RelayCommand] private void GoTo(object? step) { if (step is int index) GoTo(index); }

    private NoticeItem ToNotice(BuildCheckItem item)
    {
        var actions = new List<NoticeAction>();
        // Overlaps get one-click choices (05 pattern 21); their own "leave these people out" fix is one of them.
        foreach (var choice in item.Choices) actions.Add(new NoticeAction(choice.PlainLabel, ChooseOverlapCommand, choice));
        if (item.Choices.Count == 0)
            foreach (var fix in item.Fixes) actions.Add(new NoticeAction(fix.PlainLabel, ApplyFixCommand, (item, fix)));
        if (item.Safety is not null && item.Group is CheckGroup.ShouldFix or CheckGroup.FYI) actions.Add(new NoticeAction(Loc.T("Ignore"), IgnoreCommand, item));
        if (item.Group == CheckGroup.Ignored && item.Safety is not null) actions.Add(new NoticeAction(Loc.T("Stop ignoring"), UnignoreCommand, item));
        if (item.Safety is not null) actions.Add(new NoticeAction(Loc.T("Why?"), WhyCommand, item));
        var message = PlainMessage(item, workspace.Builds.Append(Draft));
        var title = IsBuildCheck && item.AssignmentName.Length > 0 ? Loc.F($"{item.AssignmentName}: {message}") : message;
        var details = item.Safety is { } s ? $"{s.Rule} · {s.Id}\n{s.TechnicalDetail}"
            : item.Optimizer is { } o ? item.Message + "\n" + string.Join("\n", o.Lines.Select(l => l.SourceFile + ": " + l.RawText)) : null;
        var severity = item.Group switch { CheckGroup.Blocking => NoticeSeverity.Blocking, CheckGroup.ShouldFix => NoticeSeverity.ShouldFix, _ => NoticeSeverity.Fyi };
        return new NoticeItem(severity, title, [], actions, details);
    }

    [RelayCommand]
    private async Task ApplyFix(object? parameter)
    {
        if (parameter is not ValueTuple<BuildCheckItem, ProposedChange> (var item, var change)) return;
        var rule = Draft.Assignments.FirstOrDefault(a => a.Id == item.AssignmentId);
        if (rule is null) return;
        if (!AssignmentCompiler.ApplyFix(rule, change.Fix, item.OutfitKey))
        {
            var answer = await dialog.ShowAsync(new DialogRequest(Loc.T("This one needs your choice"),
                Loc.F($"\"{change.PlainLabel}\" can't be done for you. Pick another outfit in this rule, or ignore the warning if you know it's fine."),
                [new DialogButton(Loc.T("Close"), "close", IsCancel: true), new DialogButton(Loc.T("Pick another outfit"), "pick", IsPrimary: true)], NoticeSeverity.Fyi));
            if (answer == "pick" && Rule is not null) GoTo(item.OutfitKeyIsAlways(rule) ? AlwaysStep : SometimesStep);
            return;
        }
        if (rule == Rule) ReloadWhoFromRule();
        Invalidate();
        await CheckNowAsync();
    }

    /// <summary>
    /// The optimizer speaks about files and lines; the default view says who is affected and which rule is used.
    /// The original text stays under "Show details".
    /// </summary>
    public static string PlainMessage(BuildCheckItem item, IEnumerable<Build> builds)
    {
        if (item.Overlap is { } overlap)
        {
            var other = overlap.OtherMod is { Length: > 0 } mod ? Loc.F($"the mod \"{mod}\"")
                : builds.SelectMany(b => b.Assignments).FirstOrDefault(a => a.Id == overlap.OtherAssignmentId) is { Name.Length: > 0 } rule ? Loc.F($"your rule \"{rule.Name}\"")
                : Loc.T("another rule");
            var people = overlap.People.Count;
            return overlap.OursFirst
                ? Loc.F($"{people} people are also dressed by {other}. This rule is used for them.")
                : Loc.F($"{people} people are also dressed by {other}, which is used for them instead of this rule.");
        }
        return item.Optimizer is not null ? Loc.T("A suggestion about the order or overlap of your rules. Show details for the full explanation.") : item.Message;
    }

    /// <summary>"Use my rule" / "Let the other mod dress them" / "Mix them randomly" on an overlap (applied to the draft).</summary>
    [RelayCommand]
    private async Task ChooseOverlap(object? parameter)
    {
        if (parameter is not OverlapChoice choice) return;
        if (!AssignmentCompiler.ApplyOverlapChoice(Draft, choice)) return;
        if (Rule is not null && choice.AssignmentId == Rule.Id) ReloadWhoFromRule();
        if (Rule is not null && choice.Kind == OverlapChoiceKind.MixRandomly)
        {
            // The two rules became one: keep editing whichever of them remains.
            Rule = Draft.Assignments.FirstOrDefault(a => a.Id == Rule.Id) ?? Draft.Assignments.FirstOrDefault(a => a.Id == choice.OtherAssignmentId) ?? Rule;
            RebuildShares();
        }
        Invalidate();
        await CheckNowAsync();
    }

    /// <summary>A fix changed who the rule reaches (e.g. "Only women"): show it in step 1 too.</summary>
    private void ReloadWhoFromRule()
    {
        if (Rule is null) return;
        loading = true;
        try
        {
            var effective = AssignmentCompiler.EffectiveTarget(Rule);
            SelectedSex = SexOptions.First(o => o.Key == effective.Sex switch { SexChoice.Men => "men", SexChoice.Women => "women", _ => "any" });
            ExcludeChildren = effective.Exclude.Children; ExcludeFollowers = effective.Exclude.Followers; ExcludeEssential = effective.Exclude.Essential;
        }
        finally { loading = false; }
        OnWhoChanged();
    }

    [RelayCommand]
    private async Task Ignore(object? parameter)
    {
        if (parameter is not BuildCheckItem { Safety: { } finding } item || Draft.Assignments.FirstOrDefault(a => a.Id == item.AssignmentId) is not { } rule) return;
        if (!rule.IgnoredWarnings.Contains(finding.Id)) rule.IgnoredWarnings.Add(finding.Id);
        Invalidate();
        await CheckNowAsync();
    }

    [RelayCommand]
    private async Task Unignore(object? parameter)
    {
        if (parameter is not BuildCheckItem { Safety: { } finding } item || Draft.Assignments.FirstOrDefault(a => a.Id == item.AssignmentId) is not { } rule) return;
        rule.IgnoredWarnings.Remove(finding.Id);
        Invalidate();
        await CheckNowAsync();
    }

    [RelayCommand]
    private Task Why(object? parameter)
    {
        if (parameter is not BuildCheckItem { Safety: { } finding }) return Task.CompletedTask;
        var steps = finding.Cause.Count == 0 ? finding.PlainMessage : string.Join("\n", finding.Cause.Select(c => "• " + c.Label));
        return dialog.ShowAsync(DialogRequest.Info(Loc.T("Why this matters"), steps));
    }

    [RelayCommand] private void ToggleFileChanges() => ShowFileChanges = !ShowFileChanges;
    [RelayCommand] private void ToggleIgnored() => ShowIgnored = !ShowIgnored;

    [RelayCommand]
    private async Task ChangeFolder()
    {
        var folder = await workspace.ConfirmOutputFolderAsync(dialog, PickFolder is null ? null : await PickFolder(), Draft.Name);
        if (folder is null) return;
        SetOutputFolder(folder);
    }

    public void SetOutputFolder(string folder)
    {
        Draft.OutputFolder = folder;
        OnPropertyChanged(nameof(OutputFolder)); OnPropertyChanged(nameof(OutputFolderText));
        Invalidate();
        RequestCheck(immediate: true);
    }

    [RelayCommand]
    public async Task SaveAsync()
    {
        if (report is null && !IsChecking) await CheckNowAsync();
        if (!CanSave) return;
        saving = true;
        OnPropertyChanged(nameof(CanSave));
        try
        {
            var environment = await workspace.EnvironmentAsync(Draft);
            if (environment is null) return;
            if (Rule is not null && RuleName.Trim().Length == 0) RuleName = SuggestedName();
            if (Rule is not null) Rule.Name = RuleName.Trim();
            var label = Rule is null ? Loc.T("Build saved") : isNew ? Loc.T("Rule added") : Loc.T("Rule changed");
            var final = BuildWorkspace.Copy(Draft);
            bool noChanges; IReadOnlyList<string> keptTheirs = []; string technical;
            if (final.IsLegacy)
            {
                var session = workspace.Host.Session;
                var scan = await session.LegacyScanAsync();
                var folders = session.OutputFolders;
                var legacy = await Task.Run(() => LegacyBuildGenerator.Generate(final, scan, folders: folders));
                final.LastPatch = new LastPatchInfo
                {
                    ManifestPath = Path.Combine(final.OutputFolder, PatchGenerator.ManifestName), LoadOrderFingerprint = environment.LoadOrderFingerprint, GeneratedAtUtc = DateTime.UtcNow,
                };
                noChanges = false;
                technical = Loc.F($"Saved {legacy.OutfitCount} outfit(s) to {final.OutputFolder}. A backup of the previous files was made first.");
            }
            else
            {
                var finalPlan = await workspace.RunWithEnvironmentAsync(() => BuildGenerator.Plan(final, environment));
                var choice = HandEditChoice.Merge;
                if (finalPlan.HandEdited.Count > 0)
                {
                    var answer = await shell.AskRepatchAsync(finalPlan);
                    if (answer is null) { Discard(finalPlan); return; }
                    choice = answer.Value;
                }
                var result = await Task.Run(() => BuildGenerator.Apply(finalPlan, choice));
                noChanges = result.NoChanges; keptTheirs = result.KeptTheirs;
                technical = result.Message + (result.BackupFolder is { } backup ? "\n" + Loc.F($"Backup: {backup}") : "");
            }
            workspace.Commit(final, label);
            Draft = final;
            if (Rule is not null) Rule = Draft.Assignments.First(a => a.Id == Rule.Id);
            var folder = Path.GetFileName(Draft.OutputFolder.TrimEnd('/', '\\'));
            var messages = new List<string>
            {
                noChanges ? Loc.T("Everything was already up to date, so no files changed.") : Loc.F($"Saved as a distribution file inside \"{folder}\"."),
                Loc.T("Turn this mod on in your mod manager, then start the game."),
                Loc.T("People get their new clothes the next time the game loads them. People you have already met may keep their current clothes until you use the outfit reset tool."),
            };
            if (keptTheirs.Count > 0) messages.Add(Loc.T("Your hand-edited file was kept as it was."));
            Result = new NoticeItem(NoticeSeverity.Fyi, Loc.T("Saved"), messages,
                noChanges
                    ? [new NoticeAction(Loc.T("Make another rule"), AnotherRuleCommand), new NoticeAction(Loc.T("See my rules"), SeeRulesCommand)]
                    : [new NoticeAction(Loc.T("Make another rule"), AnotherRuleCommand), new NoticeAction(Loc.T("See my rules"), SeeRulesCommand), new NoticeAction(Loc.T("Undo this save"), UndoSaveCommand)],
                technical);
            IsSaved = true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException)
        {
            Result = new NoticeItem(NoticeSeverity.Blocking, Loc.T("The files could not be written"),
                [Loc.T("Nothing in your game was changed. Check that the folder still exists and isn't open in another program, then try again.")], [], e.Message);
        }
        finally
        {
            saving = false;
            OnPropertyChanged(nameof(CanSave));
        }
    }

    [RelayCommand] private Task AnotherRule() => shell.NewRuleAsync();

    /// <summary>"Undo this save": puts the folder's previous files back (the rules stay saved in the app).</summary>
    [RelayCommand]
    private async Task UndoSave()
    {
        var build = workspace.Builds.FirstOrDefault(b => b.Id == Draft.Id);
        if (build is null || await workspace.UndoLastSaveAsync(dialog, build) is not { } message) return;
        Result = new NoticeItem(NoticeSeverity.Fyi, Loc.T("Save undone"), [message],
            [new NoticeAction(Loc.T("See my rules"), SeeRulesCommand)]);
    }
    [RelayCommand] private void SeeRules() => shell.CloseEditor("rules");

    /// <summary>Turning "my rules win over other mods" on or off renames the files on the next save.</summary>
    private static string RenameNote(GenerationPlan plan)
    {
        if (plan.RenamedFrom is null) return "";
        var note = " · " + Loc.T("This save gives the build's files new names so they are read in the right order.");
        if (plan.Files.Any(f => f.IsPlugin && f.Content is not null))
            note += " " + Loc.T("Afterwards, tick the build's renamed file in your mod manager (in Mod Organizer 2: the list on the right). People already dressed by the old one may lose that outfit.");
        return note;
    }

    private static string FileChanges(GenerationPlan plan)
    {
        var text = new StringBuilder();
        if (plan.RenamedFrom is { } old)
            text.AppendLine(Loc.F($"Renamed: {old.Ini} → {plan.Build.Files.Ini}")).AppendLine();
        foreach (var file in plan.Files.Where(f => f.Change != FileChangeKind.Unchanged))
        {
            if (file.UnifiedDiff is { Length: > 0 } diff) text.AppendLine(diff.TrimEnd());
            else text.AppendLine(file.Change switch
            {
                FileChangeKind.Added => "+++ " + file.RelativePath + "  (" + Loc.T("new file") + ")",
                FileChangeKind.Removed => "--- " + file.RelativePath + "  (" + Loc.T("removed") + ")",
                _ => "*** " + file.RelativePath + "  (" + Loc.T("changed") + ")",
            });
            foreach (var line in file.RecordSummary) text.AppendLine("    " + line);
            text.AppendLine();
        }
        return text.Length == 0 ? Loc.T("No file changes.") : text.ToString().TrimEnd();
    }

    private static string Lines(CompiledBuild compiled, string? ruleId)
    {
        var text = new StringBuilder();
        foreach (var assignment in compiled.Assignments.Where(a => ruleId is null || a.Assignment.Id == ruleId))
            foreach (var line in assignment.Lines)
                text.Append("; ").AppendLine(line.Comment).AppendLine(line.Text);
        return text.Length == 0 ? Loc.T("Nothing is written for this rule yet.") : text.ToString().TrimEnd();
    }

    private string SuggestedName()
    {
        var names = ChosenGroups.Select(n => n.Name).Concat(NamedPicks.Select(p => p.Label)).Take(3).ToList();
        var who = names.Count == 0 ? Loc.T("New rule") : string.Join(" & ", names);
        return Rule?.Always is { } always ? Loc.F($"{who} - {Name(always)}") : who;
    }

    private string Name(FormRefData form) => workspace.Host.Session.Outfits.FirstOrDefault(o => FormRefData.Parse(o.Id)?.Key == form.Key)?.Name ?? form.DisplayName;
}

internal static class BuildCheckItemExtensions
{
    public static bool OutfitKeyIsAlways(this BuildCheckItem item, Assignment rule) => rule.Always?.Key == item.OutfitKey;
}
