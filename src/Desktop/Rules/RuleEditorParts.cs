using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WearableDistributor.Assignments;
using WearableDistributor.Builds;
using WearableDistributor.Desktop.Controls;

namespace WearableDistributor.Desktop.Rules;

public enum StepState { Future, Current, Done }

/// <summary>
/// One numbered wizard step (05 pattern 5): open while it is the current one (or always in the expert view),
/// otherwise a one-line summary with [Edit].
/// </summary>
public sealed partial class WizardStep(int index, string title, RuleEditorViewModel owner) : ObservableObject
{
    public int Index { get; } = index;
    public string Title { get; } = title;
    public string NumberText => (Index + 1).ToString(Loc.Culture);

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsCurrent), nameof(IsDone), nameof(IsOpen), nameof(IsCollapsed), nameof(Marker), nameof(AccessibleName))]
    public partial StepState State { get; set; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasSummary), nameof(AccessibleName))] public partial string Summary { get; set; } = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsOpen), nameof(IsCollapsed))] public partial bool IsExpert { get; set; }
    [ObservableProperty] public partial bool IsAvailable { get; set; } = true;

    public bool IsCurrent => State == StepState.Current;
    public bool IsDone => State == StepState.Done;
    public bool IsOpen => IsAvailable && (IsCurrent || IsExpert);
    public bool IsCollapsed => IsAvailable && !IsOpen;
    public bool HasSummary => Summary.Length > 0;
    /// <summary>✓ for done steps, the number otherwise (never colour alone).</summary>
    public string Marker => IsDone ? "✓" : NumberText;
    public string AccessibleName => State switch
    {
        StepState.Done => Loc.F($"Step {NumberText}, {Title}, done: {Summary}"),
        StepState.Current => Loc.F($"Step {NumberText}, {Title}, current step"),
        _ => Loc.F($"Step {NumberText}, {Title}, not started"),
    };

    [RelayCommand] private void Edit() => owner.GoTo(Index);
}

/// <summary>A removable chip ("Lydia ✕") for a hand-picked or left-out person.</summary>
public sealed partial class PersonChip(string label, NpcKey key, Action<PersonChip> remove)
{
    public string Label { get; } = label;
    public NpcKey Key { get; } = key;
    public string RemoveName => Loc.F($"Remove {Label}");
    [RelayCommand] private void Remove() => remove(this);
}

/// <summary>One figure of "Roll a random camp": what one random person would get.</summary>
public sealed record CampFigure(string Label, IBrush Brush, bool IsKeepNormal)
{
    public string AccessibleName => IsKeepNormal ? Loc.T("keeps normal clothes") : Label;
}

/// <summary>"Extras, each on its own chance": one item with its own bar (05 §5.3 rule 8).</summary>
public sealed partial class ExtraRow : ObservableObject
{
    private readonly Action<ExtraRow> remove;
    private readonly Action changed;

    public ExtraRow(ExtraItem item, string name, string groupNoun, Action<ExtraRow> remove, Action changed)
    {
        Item = item; Name = name; GroupNoun = groupNoun; this.remove = remove; this.changed = changed;
        chance = (double)item.Chance;
    }

    public ExtraItem Item { get; }
    public string Name { get; }
    public string GroupNoun { get; }
    private double chance;

    public double Chance
    {
        get => chance;
        set
        {
            var clean = Math.Clamp(Math.Round(value), 0, 100);
            if (!SetProperty(ref chance, clean)) return;
            Item.Chance = (decimal)clean;
            OnPropertyChanged(nameof(Text)); OnPropertyChanged(nameof(Segments)); OnPropertyChanged(nameof(AccessibleName));
            changed();
        }
    }

    public string Text => Loc.F($"About {chance:0} of 100 {GroupNoun} get {Name}.");
    public string Caption => Loc.F($"Out of 100 {GroupNoun}…");
    public string AccessibleName => Loc.F($"{Name}, {chance:0} out of 100 {GroupNoun}");
    public IReadOnlyList<ShareSegment> Segments =>
    [
        new(Name, (int)chance, ShareBar.Palette[2], false),
        new(Loc.T("Don't get it"), 100 - (int)chance, ShareBar.KeepNormalBrush, true),
    ];

    [RelayCommand] private void Remove() => remove(this);
}

/// <summary>The three answers of the repatch dialog (PLAN §10.9).</summary>
public sealed partial class RepatchChoice(HandEditChoice value, string label, string help) : ObservableObject
{
    public HandEditChoice Value { get; } = value;
    public string Label { get; } = label;
    public string Help { get; } = help;
    [ObservableProperty] public partial bool IsSelected { get; set; }
}
