using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WearableDistributor.Builds;

namespace WearableDistributor.Desktop.Rules;

/// <summary>
/// "Your distribution file was changed outside the app" (PLAN §10.9): three choices, the differences on request,
/// and Continue. A backup is always made first (<see cref="BuildGenerator.Apply"/>). Esc = don't save.
/// </summary>
public sealed partial class RepatchViewModel : ObservableObject
{
    private readonly TaskCompletionSource<HandEditChoice?> done = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private readonly GenerationPlan plan;

    public RepatchViewModel(GenerationPlan plan)
    {
        this.plan = plan;
        var folder = Path.GetFileName(plan.OutputFolder.TrimEnd('/', '\\'));
        Message = Loc.F($"Someone edited \"{folder}\" after the last save. What should happen to their changes?");
        Choices =
        [
            new(HandEditChoice.KeepTheirs, Loc.T("Keep their version – don't save"), Loc.T("Their file stays exactly as it is. Your new rules are not written into it.")),
            new(HandEditChoice.Merge, Loc.T("Keep their extra lines and add mine"), Loc.T("Lines they added by hand stay at the top; your rules are written below them.")),
            new(HandEditChoice.Overwrite, Loc.T("Replace with mine"), Loc.T("Their changes are replaced. You can get them back from the backup.")),
        ];
        foreach (var choice in Choices) choice.PropertyChanged += (s, e) =>
        {
            if (e.PropertyName == nameof(RepatchChoice.IsSelected) && s is RepatchChoice { IsSelected: true } picked) Selected = picked;
        };
        Selected = Choices[1];
        Files = plan.HandEdited.Select(f => f.RelativePath).ToList();
    }

    /// <summary>What the chosen option does to their file, line by line (refreshed when the choice changes).</summary>
    public string Differences
    {
        get
        {
            var diff = new StringBuilder();
            foreach (var file in plan.HandEdited)
            {
                var text = BuildGenerator.DiffFor(plan, file, Selected.Value);
                diff.AppendLine(text is { Length: > 0 } ? text.TrimEnd()
                    : Selected.Value == HandEditChoice.KeepTheirs || file.IsIni ? Loc.F($"{file.RelativePath}: stays exactly as it is.")
                    : Loc.F($"{file.RelativePath}: this file changes (it can't be shown as text)."));
                diff.AppendLine();
            }
            return diff.ToString().TrimEnd();
        }
    }

    public string Title => Loc.T("Your distribution file was changed outside the app");
    public string Message { get; }
    public IReadOnlyList<RepatchChoice> Choices { get; }
    public IReadOnlyList<string> Files { get; }
    public string BackupNote => Loc.T("A backup is always made first.");
    [ObservableProperty] public partial RepatchChoice Selected { get; set; }
    [ObservableProperty] public partial bool ShowDifferences { get; set; }

    partial void OnSelectedChanged(RepatchChoice value)
    {
        foreach (var c in Choices) c.IsSelected = c == value;
        OnPropertyChanged(nameof(Differences));
    }

    public Task<HandEditChoice?> Result => done.Task;

    [RelayCommand] private void ToggleDifferences() => ShowDifferences = !ShowDifferences;
    [RelayCommand] public void Continue() => done.TrySetResult(Selected.Value);
    [RelayCommand] public void Cancel() => done.TrySetResult(null);

    public void Choose(HandEditChoice choice) => Selected = Choices.First(c => c.Value == choice);
}
