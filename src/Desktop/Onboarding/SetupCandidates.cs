namespace WearableDistributor.Desktop.Onboarding;

public enum SetupKind { ModOrganizer, Vortex, Bottle, GameFolder, Demo, ChooseFolder }

/// <summary>A place the game might be ("Mod Organizer 2 · "Main" profile · 412 mods").</summary>
public sealed record SetupCandidate(SetupKind Kind, string Title, string? Detail = null, string? Path = null, bool IsFound = true);

/// <summary>Progress of the first scan: "Reading your mods… 312 of 948".</summary>
public sealed record ScanProgress(int Done, int Total);

/// <summary>Outcome of the first scan. <see cref="Skipped"/> lists mods that could not be read.</summary>
public sealed record ScanOutcome(int ModsRead, IReadOnlyList<string> Skipped);

/// <summary>
/// Finds setups for the onboarding page and runs the first scan. WS6a ships only <see cref="FakeSetupCandidatesProvider"/>;
/// the real MO2/Vortex/Steam/Wine discovery (WS1) and scanner are wired in later behind this interface.
/// </summary>
public interface ISetupCandidatesProvider
{
    Task<IReadOnlyList<SetupCandidate>> FindAsync(CancellationToken cancellationToken);
    Task<ScanOutcome> ScanAsync(SetupCandidate candidate, IProgress<ScanProgress> progress, CancellationToken cancellationToken);
}

/// <summary>Static candidates from the PLAN §10.3 wireframe. Configurable so tests and screenshots can show every state.</summary>
public sealed class FakeSetupCandidatesProvider : ISetupCandidatesProvider
{
    public TimeSpan Delay { get; init; } = TimeSpan.FromMilliseconds(250);
    public bool FailDiscovery { get; init; }
    public IReadOnlyList<string> SkippedMods { get; init; } = [];
    public int ModCount { get; init; } = 948;

    public static IReadOnlyList<SetupCandidate> Sample =>
    [
        new(SetupKind.ModOrganizer, "Mod Organizer 2", "\"Main\" profile · 412 mods"),
        new(SetupKind.Vortex, "Vortex", "Skyrim Special Edition"),
        new(SetupKind.Bottle, "CrossOver bottle", "\"Skyrim\""),
    ];

    public async Task<IReadOnlyList<SetupCandidate>> FindAsync(CancellationToken cancellationToken)
    {
        if (Delay > TimeSpan.Zero) await Task.Delay(Delay, cancellationToken);
        if (FailDiscovery) throw new IOException("Discovery failed (simulated).");
        return Sample;
    }

    public async Task<ScanOutcome> ScanAsync(SetupCandidate candidate, IProgress<ScanProgress> progress, CancellationToken cancellationToken)
    {
        const int steps = 10;
        for (var i = 1; i <= steps; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Delay > TimeSpan.Zero) await Task.Delay(Delay / steps, cancellationToken);
            progress.Report(new ScanProgress(ModCount * i / steps, ModCount));
        }
        return new ScanOutcome(ModCount - SkippedMods.Count, SkippedMods);
    }
}
