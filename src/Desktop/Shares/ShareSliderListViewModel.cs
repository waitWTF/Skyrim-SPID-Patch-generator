using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WearableDistributor.Desktop.Controls;

namespace WearableDistributor.Desktop.Shares;

/// <summary>One row of the share list: swatch, name, slider, number, lock and a short-lived delta chip.</summary>
public sealed partial class ShareRowViewModel : ObservableObject
{
    private readonly ShareSliderListViewModel owner;
    private int value;
    private string typedText = "0";

    internal ShareRowViewModel(ShareSliderListViewModel owner, string id, string label, IBrush swatch, bool isKeepNormal)
    {
        this.owner = owner; Id = id; Label = label; Swatch = swatch; IsKeepNormal = isKeepNormal;
    }

    public string Id { get; }
    public string Label { get; }
    public IBrush Swatch { get; }
    public bool IsKeepNormal { get; }
    public bool IsOutfit => !IsKeepNormal;

    public int Value => value;

    /// <summary>Slider binding. Dragging does not lock the row (05 §5.3 rule 3).</summary>
    public double SliderValue
    {
        get => value;
        set => owner.RequestChange(this, (int)Math.Round(value, MidpointRounding.AwayFromZero), typed: false);
    }

    /// <summary>Number box binding (committed on Enter or focus loss). Typing an exact number locks the row.</summary>
    public string TypedText
    {
        get => typedText;
        set
        {
            if (int.TryParse(value, NumberStyles.Integer, CultureInfo.CurrentCulture, out var number)) owner.RequestChange(this, number, typed: true);
            else owner.Refresh(this);
        }
    }

    [ObservableProperty] public partial bool IsLocked { get; set; }
    [ObservableProperty] public partial string? DeltaText { get; set; }
    public bool HasDelta => !string.IsNullOrEmpty(DeltaText);

    public string AccessibleName => Loc.F($"{Label}, {value} out of 100 {owner.GroupNoun}");
    public string LockName => IsLocked ? Loc.F($"Unlock {Label}") : Loc.F($"Lock {Label}");

    partial void OnIsLockedChanged(bool value) { OnPropertyChanged(nameof(LockName)); owner.OnLockChanged(); }
    partial void OnDeltaTextChanged(string? value) => OnPropertyChanged(nameof(HasDelta));

    internal void SetValueSilently(int newValue)
    {
        value = newValue;
        typedText = newValue.ToString(CultureInfo.CurrentCulture);
        NotifyValue();
    }

    internal void NotifyValue()
    {
        OnPropertyChanged(nameof(Value)); OnPropertyChanged(nameof(SliderValue));
        OnPropertyChanged(nameof(TypedText)); OnPropertyChanged(nameof(AccessibleName));
    }

    [RelayCommand] private void Remove() => owner.Remove(this);
}

/// <summary>
/// The ShareSliderList: rows with slider + number + lock that always sum to 100, using <see cref="ShareRebalancer"/>.
/// Side-effect rows show a "−5" chip for about 2 s; automatic moves of 10 points or more offer Undo.
/// Also drives a <see cref="ShareBar"/> through <see cref="Segments"/> and <see cref="Caption"/>.
/// </summary>
public sealed partial class ShareSliderListViewModel : ObservableObject
{
    public const int BigMoveThreshold = 10;
    public static readonly TimeSpan DeltaChipDuration = TimeSpan.FromSeconds(2);
    public const string KeepNormalId = "keep-normal";

    private IReadOnlyList<ShareRow>? undoSnapshot;
    private DispatcherTimer? chipTimer;
    private bool updating;

    public ShareSliderListViewModel(string groupNoun, IEnumerable<(string Label, int Value)> outfits, bool startTimers = true)
    {
        GroupNoun = groupNoun;
        StartTimers = startTimers;
        var index = 0;
        foreach (var (label, value) in outfits)
        {
            var row = new ShareRowViewModel(this, $"outfit-{index}", label, ShareBar.Palette[index % ShareBar.Palette.Count], false);
            row.SetValueSilently(value);
            Rows.Add(row); index++;
        }
        var keep = new ShareRowViewModel(this, KeepNormalId, Loc.T("Keep normal clothes"), ShareBar.KeepNormalBrush, true);
        Rows.Add(keep);
        Apply(ShareRebalancer.Normalize(Snapshot()), sideEffects: false);
    }

    /// <summary>Plural group noun from the "Who?" step, e.g. "bandit archers".</summary>
    public string GroupNoun { get; }
    public bool StartTimers { get; }
    public ObservableCollection<ShareRowViewModel> Rows { get; } = [];
    public string Caption => Loc.F($"Out of 100 {GroupNoun}…");
    public IReadOnlyList<ShareSegment> Segments => Rows.Select(r => new ShareSegment(r.Label, r.Value, r.Swatch, r.IsKeepNormal)).ToList();
    public int Sum => Rows.Sum(r => r.Value);

    /// <summary>"Unlock another outfit to give this one more." when a move was clamped.</summary>
    [ObservableProperty] public partial string? Message { get; set; }
    [ObservableProperty] public partial string? UndoText { get; set; }
    public bool CanUndo => undoSnapshot is not null;

    public IReadOnlyList<ShareRow> Snapshot() => Rows.Select(r => new ShareRow(r.Id, r.Value, r.IsLocked, r.IsKeepNormal)).ToList();

    internal void RequestChange(ShareRowViewModel row, int requested, bool typed)
    {
        if (updating) return;
        var before = Snapshot();
        if (typed && !row.IsLocked) { updating = true; row.IsLocked = true; updating = false; before = Snapshot(); }
        var result = ShareRebalancer.SetValue(before, row.Id, requested);
        Message = result.ClampReason is null ? null : Loc.T(result.ClampReason);
        Apply(result.Rows, sideEffects: true, changed: row, previous: before);
        // Re-announce the target even when unchanged, so a clamped slider or rejected number snaps back.
        Dispatcher.UIThread.Post(row.NotifyValue);
    }

    internal void Refresh(ShareRowViewModel row) => Dispatcher.UIThread.Post(row.NotifyValue);

    internal void OnLockChanged() { if (!updating) Message = null; }

    public void AddOutfit(string label)
    {
        var before = Snapshot();
        var id = $"outfit-{Guid.NewGuid():N}";
        var outfitCount = Rows.Count(r => r.IsOutfit);
        var row = new ShareRowViewModel(this, id, label, ShareBar.Palette[outfitCount % ShareBar.Palette.Count], false);
        Rows.Insert(Rows.Count - 1, row);
        var result = ShareRebalancer.Add(before, new ShareRow(id, 0));
        Apply(result.Rows, sideEffects: true, changed: row, previous: before.Append(new ShareRow(id, 0)).ToList());
    }

    internal void Remove(ShareRowViewModel row)
    {
        if (row.IsKeepNormal) return;
        var before = Snapshot();
        var next = ShareRebalancer.Remove(before, row.Id);
        Rows.Remove(row);
        Apply(next, sideEffects: true, changed: null, previous: before);
    }

    [RelayCommand] private void Preset(SharePreset preset)
    {
        var before = Snapshot();
        Apply(ShareRebalancer.ApplyPreset(before, preset), sideEffects: false);
        RememberUndo(before, Loc.T("Shares changed."));
    }

    [RelayCommand] private void EvenSplit() => Preset(SharePreset.EvenSplit);
    [RelayCommand] private void MostlyFirst() => Preset(SharePreset.MostlyFirst);
    [RelayCommand] private void RareExtra() => Preset(SharePreset.RareExtra);
    [RelayCommand] private void Reset() => Preset(SharePreset.Reset);

    [RelayCommand] private void Undo()
    {
        if (undoSnapshot is null) return;
        var snapshot = undoSnapshot;
        Apply(snapshot, sideEffects: false);
        undoSnapshot = null; UndoText = null; Message = null;
        OnPropertyChanged(nameof(CanUndo));
    }

    private void Apply(IReadOnlyList<ShareRow> rows, bool sideEffects, ShareRowViewModel? changed = null, IReadOnlyList<ShareRow>? previous = null)
    {
        updating = true;
        try
        {
            var automaticMove = 0;
            foreach (var row in rows)
            {
                var vm = Rows.FirstOrDefault(r => r.Id == row.Id);
                if (vm is null) continue;
                var old = previous?.FirstOrDefault(p => p.Id == row.Id)?.Value ?? vm.Value;
                vm.IsLocked = row.Locked;
                vm.SetValueSilently(row.Value);
                var delta = row.Value - old;
                if (sideEffects && vm != changed && delta != 0)
                {
                    vm.DeltaText = delta > 0 ? $"+{delta}" : $"−{-delta}";
                    automaticMove += Math.Abs(delta);
                }
                else if (sideEffects) vm.DeltaText = null;
            }
            if (sideEffects && Rows.Any(r => r.HasDelta)) ScheduleChipClear();
            // Undo needs every snapshot row to still exist (a removed row cannot be restored this way).
            if (sideEffects && previous is not null && automaticMove >= BigMoveThreshold && previous.All(p => Rows.Any(r => r.Id == p.Id)))
                RememberUndo(previous, Loc.F($"{automaticMove} points moved on their own."));
        }
        finally { updating = false; }
        OnPropertyChanged(nameof(Segments)); OnPropertyChanged(nameof(Sum));
    }

    private void RememberUndo(IReadOnlyList<ShareRow> before, string text)
    {
        undoSnapshot = before; UndoText = text;
        OnPropertyChanged(nameof(CanUndo));
    }

    private void ScheduleChipClear()
    {
        if (!StartTimers) return;
        chipTimer?.Stop();
        chipTimer = new DispatcherTimer { Interval = DeltaChipDuration };
        chipTimer.Tick += (_, _) => { chipTimer?.Stop(); ClearDeltaChips(); };
        chipTimer.Start();
    }

    public void ClearDeltaChips() { foreach (var r in Rows) r.DeltaText = null; }
}
