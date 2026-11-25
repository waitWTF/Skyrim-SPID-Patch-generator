using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WearableDistributor.Desktop.Controls;

namespace WearableDistributor.Desktop.Dialogs;

/// <summary>One dialog button. <see cref="IsPrimary"/> answers Enter; <see cref="IsCancel"/> answers Esc.</summary>
public sealed record DialogButton(string Label, string Result, bool IsPrimary = false, bool IsCancel = false);

/// <summary>What to ask. Severity adds the NoticeCard icon + word in the dialog header.</summary>
public sealed record DialogRequest(string Title, string Message, IReadOnlyList<DialogButton> Buttons, NoticeSeverity? Severity = null, string? Details = null)
{
    public static DialogRequest Info(string title, string message) =>
        new(title, message, [new DialogButton(Loc.T("OK"), "ok", IsPrimary: true, IsCancel: true)]);

    public static DialogRequest Confirm(string title, string message, string confirmLabel, string cancelLabel) =>
        new(title, message, [new DialogButton(cancelLabel, "cancel", IsCancel: true), new DialogButton(confirmLabel, "ok", IsPrimary: true)]);
}

/// <summary>
/// In-window themed dialog that replaces MessageBox (PLAN §10.1). Async; resolves with the chosen button's
/// <see cref="DialogButton.Result"/>. Esc resolves with the cancel button (or "cancel"); Enter with the primary one.
/// </summary>
public interface IAppDialog
{
    Task<string> ShowAsync(DialogRequest request);
}

/// <summary>The dialog host the main window renders as an overlay. One dialog at a time; later ones queue.</summary>
public sealed partial class AppDialogService : ObservableObject, IAppDialog
{
    private readonly Queue<(DialogRequest Request, TaskCompletionSource<string> Done)> queue = new();
    private TaskCompletionSource<string>? current;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsOpen), nameof(HasSeverity), nameof(SeverityValue))]
    public partial DialogRequest? Current { get; private set; }

    public bool IsOpen => Current is not null;
    public bool HasSeverity => Current?.Severity is not null;
    public NoticeSeverity SeverityValue => Current?.Severity ?? NoticeSeverity.Fyi;

    public Task<string> ShowAsync(DialogRequest request)
    {
        var done = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (Current is null) { current = done; Current = request; }
        else queue.Enqueue((request, done));
        return done.Task;
    }

    [RelayCommand] public void Choose(DialogButton? button)
    {
        if (Current is null || button is null) return;
        Close(button.Result);
    }

    /// <summary>Esc: the cancel button, or "cancel" when the dialog has none.</summary>
    public void Cancel()
    {
        if (Current is null) return;
        Close(Current.Buttons.FirstOrDefault(b => b.IsCancel)?.Result ?? "cancel");
    }

    /// <summary>Enter: the primary button, if any.</summary>
    public bool Accept()
    {
        var primary = Current?.Buttons.FirstOrDefault(b => b.IsPrimary);
        if (primary is null) return false;
        Close(primary.Result);
        return true;
    }

    private void Close(string result)
    {
        var done = current;
        current = null; Current = null;
        done?.TrySetResult(result);
        if (queue.TryDequeue(out var next)) { current = next.Done; Current = next.Request; }
    }
}
