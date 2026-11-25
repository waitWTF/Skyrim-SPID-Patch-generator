namespace WearableDistributor;

public sealed record ActivityEntry(string Time, string Action);

/// <summary>
/// Local, memory-only user activity. Never serialized or attached to support reports.
/// UI-agnostic: front ends subscribe to <see cref="Added"/> / <see cref="Cleared"/> and marshal to their own UI thread.
/// </summary>
public static class ActivityHistory
{
    public const int MaxEntries = 1000, MaxActionLength = 3000;
    private static readonly object Gate = new();
    private static readonly List<ActivityEntry> entries = [];

    /// <summary>Raised after an entry is appended (on the caller's thread).</summary>
    public static event Action<ActivityEntry>? Added;
    /// <summary>Raised after the history is emptied (on the caller's thread), before the "cleared" entry is added.</summary>
    public static event Action? Cleared;

    public static IReadOnlyList<ActivityEntry> Snapshot() { lock (Gate) return entries.ToList(); }

    public static void Add(string action)
    {
        if (string.IsNullOrWhiteSpace(action)) return;
        var entry = new ActivityEntry(DateTime.Now.ToString("HH:mm:ss"), action.Length > MaxActionLength ? action[..MaxActionLength] + "…" : action);
        lock (Gate)
        {
            if (entries.LastOrDefault()?.Action == entry.Action) return;
            entries.Add(entry);
            while (entries.Count > MaxEntries) entries.RemoveAt(0);
        }
        Added?.Invoke(entry);
    }

    public static void Clear()
    {
        lock (Gate) entries.Clear();
        Cleared?.Invoke();
        Add("Activity history cleared.");
    }
}
