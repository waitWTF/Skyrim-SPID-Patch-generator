namespace WearableDistributor;

/// <summary>
/// Static diagnostics facade for Core. Writes privacy-safe entries through <see cref="SupportLog"/>.
/// Replaces the former WPF-only <c>App.WriteDiagnostic</c>; the WPF app forwards to it.
/// </summary>
internal static class Diagnostics
{
    /// <summary>Returns the support log file path when the entry was persisted, otherwise null.</summary>
    internal static string? Write(DiagnosticEvent eventId, Exception? exception = null, DiagnosticLevel level = DiagnosticLevel.Error)
        => SupportLog.Record(eventId, exception, level);
}
