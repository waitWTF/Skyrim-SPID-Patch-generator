namespace WearableDistributor.Safety;

/// <summary>A finding the user chose to ignore for one assignment (persisted by the caller).</summary>
public sealed record IgnoredFinding(string FindingId, string AssignmentId);

/// <summary>
/// Per-assignment ignore list. Blocking findings can't be ignored: they stay in the report.
/// </summary>
public sealed class SafetyIgnoreList
{
    private readonly HashSet<IgnoredFinding> entries = [];

    public SafetyIgnoreList() { }
    public SafetyIgnoreList(IEnumerable<IgnoredFinding> saved) { foreach (var entry in saved) entries.Add(entry); }

    public IReadOnlyCollection<IgnoredFinding> Entries => entries.OrderBy(entry => entry.AssignmentId, StringComparer.Ordinal).ThenBy(entry => entry.FindingId, StringComparer.Ordinal).ToList();

    public bool Ignore(string findingId, string assignmentId) => entries.Add(new IgnoredFinding(findingId, assignmentId));
    public bool Unignore(string findingId, string assignmentId) => entries.Remove(new IgnoredFinding(findingId, assignmentId));
    public bool IsIgnored(string findingId, string assignmentId) => entries.Contains(new IgnoredFinding(findingId, assignmentId));

    /// <summary>Splits findings into shown and ignored. Blocking findings are always shown.</summary>
    public SafetyReport Apply(IEnumerable<SafetyFinding> findings, string assignmentId)
    {
        var shown = new List<SafetyFinding>(); var hidden = new List<SafetyFinding>();
        foreach (var finding in findings)
            (finding.Severity != SafetySeverity.Blocking && IsIgnored(finding.Id, assignmentId) ? hidden : shown).Add(finding);
        return new SafetyReport(shown, hidden);
    }
}
