using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WearableDistributor.Assignments;
using WearableDistributor.Builds;
using WearableDistributor.Desktop.Rules;

namespace WearableDistributor.Desktop.ViewModels;

/// <summary>One rule card: drag handle, on/off, name, people, what they wear, who wins, and its actions.</summary>
public sealed partial class RuleRow : ObservableObject
{
    private readonly RulesViewModel owner;

    public RuleRow(RulesViewModel owner, Assignment rule, int position, string people, string what, string wins)
    {
        this.owner = owner; Rule = rule; Position = position; PeopleText = people; WhatText = what; WinsText = wins;
    }

    public Assignment Rule { get; }
    public int Position { get; }
    public string Name => Rule.Name.Length > 0 ? Rule.Name : Loc.T("Unnamed rule");
    public string PositionText => (Position + 1).ToString(Loc.Culture);
    public string PeopleText { get; }
    public string WhatText { get; }
    public string WinsText { get; }
    public bool HasWins => WinsText.Length > 0;
    public bool IsOff => !Rule.Enabled;
    public string OffText => Loc.T("(off)");
    public string ToggleText => Rule.Enabled ? Loc.T("Turn off") : Loc.T("Turn on");
    public string AccessibleName => Loc.F($"Rule {Position + 1}: {Name}, {PeopleText}, {WhatText}") + (Rule.Enabled ? "" : ", " + Loc.T("turned off"));

    /// <summary>The on/off box. Changing it is one undoable edit.</summary>
    public bool IsEnabled
    {
        get => Rule.Enabled;
        set { if (value != Rule.Enabled) owner.SetEnabled(this, value); }
    }

    [RelayCommand] private void Edit() => owner.Edit(this);
    [RelayCommand] private void Duplicate() => owner.Duplicate(this);
    [RelayCommand] private void Toggle() => owner.SetEnabled(this, !Rule.Enabled);
    [RelayCommand] private void Delete() => owner.Delete(this);
    [RelayCommand] private void MoveUp() => owner.Move(this, -1);
    [RelayCommand] private void MoveDown() => owner.Move(this, +1);
}

/// <summary>
/// Rules (PLAN §10.7): the active build's rules in the order SPID applies them, with on/off, Edit / Duplicate /
/// Turn off / Delete (Undo toast), drag or Alt+↑/↓ to reorder, "who wins" in words, and the optimizer's suggestions.
/// Every edit goes through <see cref="BuildWorkspace"/>, so Undo/Redo (Ctrl+Z / Ctrl+Shift+Z) work across pages.
/// </summary>
public sealed partial class RulesViewModel : PageViewModel
{
    private readonly BuildWorkspace workspace;
    private readonly IShellActions shell;
    private readonly DispatcherTimer toastTimer;
    private int suggestionVersion;

    public RulesViewModel(IShellActions shell, BuildWorkspace workspace)
        : base(Loc.T("Rules"), Loc.T("Rules say who wears what. When rules overlap, the higher one wins."))
    {
        this.shell = shell; this.workspace = workspace;
        toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
        toastTimer.Tick += (_, _) => { toastTimer.Stop(); ToastText = null; };
        workspace.Changed += (_, _) => Refresh();
        workspace.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(BuildWorkspace.CanUndo) or nameof(BuildWorkspace.CanRedo) or nameof(BuildWorkspace.UndoLabel) or nameof(BuildWorkspace.RedoLabel))
            { OnPropertyChanged(nameof(CanUndo)); OnPropertyChanged(nameof(CanRedo)); OnPropertyChanged(nameof(UndoTip)); OnPropertyChanged(nameof(RedoTip)); }
        };
        Refresh();
    }

    public ObservableCollection<RuleRow> Rows { get; } = [];
    public bool HasRules => Rows.Count > 0;
    public bool HasNoRules => Rows.Count == 0;
    [ObservableProperty] public partial string Heading { get; private set; } = "";
    public string WhoWinsText => Loc.T("When rules dress the same people, the one higher in this list wins. Drag ⠿ or press Alt+↑ / Alt+↓ to change the order.");
    public string EmptyTitle => Loc.T("No rules yet");
    public string EmptyText => Loc.T("Dress up Skyrim in three steps: choose who, choose what they wear, then check and save. Start with an example: Farmers wear farm clothes.");
    public string EmptyAction => Loc.T("Make my first rule");
    public override string PrimaryActionText => HasRules ? Loc.T("+ New rule") : EmptyAction;
    public override Task PrimaryAsync() => shell.NewRuleAsync();

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasToast))] public partial string? ToastText { get; private set; }
    public bool HasToast => ToastText is not null;
    public bool CanUndo => workspace.CanUndo;
    public bool CanRedo => workspace.CanRedo;
    public string UndoTip => workspace.UndoLabel is { } label ? Loc.F($"Undo: {label}") : Loc.T("Nothing to undo");
    public string RedoTip => workspace.RedoLabel is { } label ? Loc.F($"Redo: {label}") : Loc.T("Nothing to redo");

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasSuggestions), nameof(SuggestionText))] public partial IReadOnlyList<NoticeItem> Suggestions { get; private set; } = [];
    [ObservableProperty] public partial bool ShowSuggestions { get; set; }
    [ObservableProperty] public partial bool CanFixSuggestions { get; private set; }
    public bool HasSuggestions => Suggestions.Count > 0;
    public string SuggestionText => Suggestions.Count == 1 ? Loc.T("ℹ 1 suggestion") : Loc.F($"ℹ {Suggestions.Count} suggestions");
    public string FixTip => CanFixSuggestions ? Loc.T("Apply the suggested changes") : Loc.T("These can't be fixed for you yet. Change the order of the rules or edit them.");

    [RelayCommand] private Task NewRule() => shell.NewRuleAsync();
    [RelayCommand] public void Undo() { workspace.Undo(); ToastText = null; }
    [RelayCommand] public void Redo() => workspace.Redo();
    [RelayCommand] private void UndoToast() { workspace.Undo(); ToastText = null; toastTimer.Stop(); }
    [RelayCommand] private void ToggleSuggestions() => ShowSuggestions = !ShowSuggestions;

    private IReadOnlyList<OverlapChoice> firstChoices = [];

    /// <summary>[Fix]: the first (recommended) choice of every open overlap, as one undoable edit.</summary>
    [RelayCommand] public void FixSuggestions()
    {
        var choices = firstChoices;
        if (choices.Count == 0) return;
        workspace.Edit(workspace.Active, Loc.T("Suggestions applied"), b => { foreach (var choice in choices) AssignmentCompiler.ApplyOverlapChoice(b, choice); });
    }

    /// <summary>One choice button on a suggestion ("Use my rule", "Mix them randomly"…).</summary>
    [RelayCommand] private void Choose(object? parameter)
    {
        if (parameter is OverlapChoice choice)
            workspace.Edit(workspace.Active, choice.PlainLabel, b => AssignmentCompiler.ApplyOverlapChoice(b, choice));
    }

    public void Refresh()
    {
        var build = workspace.Active;
        Heading = Loc.F($"Rules in \"{build.Name}\"");
        var ordered = Ordered(build);
        var reached = new List<(Assignment Rule, IReadOnlySet<NpcKey> Keys)>();
        Rows.Clear();
        for (var i = 0; i < ordered.Count; i++)
        {
            var rule = ordered[i];
            var target = workspace.Resolve(rule);
            var people = target is null ? Loc.T("– people") : Loc.F($"{target.Count} people");
            var wins = "";
            if (target is not null && rule.Enabled)
            {
                var above = reached.Select(r => (r.Rule, Shared: r.Keys.Count(k => target.Keys.Contains(k)))).Where(r => r.Shared > 0).ToList();
                if (above.Count > 0)
                    wins = string.Join(" ", above.Select(a => Loc.F($"{a.Shared} of these people are dressed by \"{Display(a.Rule)}\" above instead.")));
                reached.Add((rule, target.Keys));
            }
            Rows.Add(new RuleRow(this, rule, i, people, What(rule), wins));
        }
        OnPropertyChanged(nameof(HasRules)); OnPropertyChanged(nameof(HasNoRules)); OnPropertyChanged(nameof(PrimaryActionText));
        _ = RefreshSuggestionsAsync();
    }

    private static List<Assignment> Ordered(Build build) => build.Assignments.Select((a, i) => (a, i)).OrderBy(x => x.a.Order).ThenBy(x => x.i).Select(x => x.a).ToList();

    private static string Display(Assignment rule) => rule.Name.Length > 0 ? rule.Name : Loc.T("Unnamed rule");

    /// <summary>"always Farm Clothes" / "40 of 100 Scrap Plate · 35 Patched Leathers".</summary>
    private string What(Assignment rule)
    {
        string Name(FormRefData form) => workspace.Host.Session.Outfits.FirstOrDefault(o => FormRefData.Parse(o.Id)?.Key == form.Key)?.Name ?? form.DisplayName;
        var parts = new List<string>();
        if (rule.Sometimes is { Entries.Count: > 0 } s) parts.Add(string.Join(" · ", s.Entries.Select(e => Loc.F($"{e.Share:0} of 100 {Name(e.Outfit)}"))));
        if (rule.Always is { } always) parts.Add(Loc.F($"always {Name(always)}"));
        if (rule.Extras.Count > 0) parts.Add(Loc.F($"+ {rule.Extras.Count} extras"));
        if (rule.Legacy is not null && parts.Count == 0) parts.Add(Loc.T("kept from your earlier patch"));
        return parts.Count == 0 ? Loc.T("nothing chosen yet") : string.Join(" · ", parts);
    }

    private async Task RefreshSuggestionsAsync()
    {
        var version = ++suggestionVersion;
        var build = BuildWorkspace.Copy(workspace.Active);
        if (build.ActiveAssignments.All(a => a.Legacy is not null && build.IsLegacy)) { Suggestions = []; return; }
        try
        {
            var environment = await workspace.EnvironmentAsync(build);
            if (environment is null || version != suggestionVersion) { if (environment is null) Suggestions = []; return; }
            var report = await workspace.RunWithEnvironmentAsync(() => AssignmentCompiler.CheckBuild(build, environment));
            if (version != suggestionVersion) return;
            var optimizer = report.Items.Where(i => (i.Optimizer is not null || i.Overlap is not null) && i.Group != CheckGroup.Ignored).DistinctBy(i => i.Message).ToList();
            Suggestions = optimizer.Select(i => new NoticeItem(Controls.NoticeSeverity.Fyi, RuleEditorViewModel.PlainMessage(i, workspace.Builds), [],
                i.Choices.Select(c => new Controls.NoticeAction(c.PlainLabel, ChooseCommand, c)).ToList())).ToList();
            firstChoices = optimizer.Where(i => i.Choices.Count > 0).Select(i => i.Choices[0]).ToList();
            CanFixSuggestions = firstChoices.Count > 0;
            OnPropertyChanged(nameof(FixTip));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException)
        {
            Suggestions = [];
        }
    }

    // ------------------------------------------------------------------ actions

    public void Edit(RuleRow row) => shell.EditRule(row.Rule.Id);

    public void SetEnabled(RuleRow row, bool enabled) =>
        workspace.Edit(workspace.Active, enabled ? Loc.T("Rule turned on") : Loc.T("Rule turned off"), b => Find(b, row).Enabled = enabled);

    public void Duplicate(RuleRow row)
    {
        workspace.Edit(workspace.Active, Loc.T("Rule copied"), b =>
        {
            var list = Ordered(b);
            var source = Find(b, row);
            var copy = BuildWorkspace.Copy(source);
            copy.Id = Assignment.NewId();
            copy.Name = Loc.F($"{Display(source)} (copy)");
            list.Insert(list.IndexOf(source) + 1, copy);
            b.Assignments.Add(copy);
            Renumber(list);
        });
        Toast(Loc.T("Rule copied"));
    }

    public void Delete(RuleRow row)
    {
        var name = row.Name;
        workspace.Edit(workspace.Active, Loc.T("Rule deleted"), b =>
        {
            b.Assignments.RemoveAll(a => a.Id == row.Rule.Id);
            Renumber(Ordered(b));
        });
        Toast(Loc.F($"Rule \"{name}\" deleted"));
    }

    public void Move(RuleRow row, int delta) => MoveTo(row.Position, row.Position + delta);

    /// <summary>Moves the rule at <paramref name="from"/> to <paramref name="to"/> (drag and drop, Alt+↑/↓).</summary>
    public void MoveTo(int from, int to)
    {
        var count = Rows.Count;
        if (from < 0 || from >= count) return;
        to = Math.Clamp(to, 0, count - 1);
        if (from == to) return;
        var id = Rows[from].Rule.Id;
        workspace.Edit(workspace.Active, Loc.T("Rule moved"), b =>
        {
            var list = Ordered(b);
            var rule = list.First(a => a.Id == id);
            list.Remove(rule);
            list.Insert(to, rule);
            Renumber(list);
        });
    }

    private static void Renumber(List<Assignment> ordered) { for (var i = 0; i < ordered.Count; i++) ordered[i].Order = i; }

    private static Assignment Find(Build build, RuleRow row) => build.Assignments.First(a => a.Id == row.Rule.Id);

    private void Toast(string text)
    {
        ToastText = text;
        toastTimer.Stop(); toastTimer.Start();
    }
}
