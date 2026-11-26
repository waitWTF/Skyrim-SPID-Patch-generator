using WearableDistributor.Desktop.Session;
using WearableDistributor.Session;

namespace WearableDistributor.Desktop.Onboarding;

public enum SetupKind { ModOrganizer, Vortex, Bottle, GameFolder, Demo, ChooseFolder }

/// <summary>A place the game might be ("Mod Organizer 2 · "Main" profile · 412 mods"). <see cref="Setup"/> is the Core candidate, when real.</summary>
public sealed record SetupCandidate(SetupKind Kind, string Title, string? Detail = null, string? Path = null, bool IsFound = true)
{
    public GameSetupCandidate? Setup { get; init; }
}

/// <summary>Progress of the first scan: "Reading your mods… 312 of 948".</summary>
public sealed record ScanProgress(int Done, int Total);

/// <summary>Outcome of the first scan. <see cref="Skipped"/> lists mods that could not be read.</summary>
public sealed record ScanOutcome(int ModsRead, IReadOnlyList<string> Skipped);

/// <summary>The folder the user chose is not a game, Data or mod manager folder.</summary>
public sealed class SetupNotFoundException(string path) : Exception("No Skyrim setup in " + path)
{
    public string FolderPath { get; } = path;
}

/// <summary>Finds setups for the onboarding page and runs the first scan.</summary>
public interface ISetupCandidatesProvider
{
    Task<IReadOnlyList<SetupCandidate>> FindAsync(CancellationToken cancellationToken);
    Task<ScanOutcome> ScanAsync(SetupCandidate candidate, IProgress<ScanProgress> progress, CancellationToken cancellationToken);
}

/// <summary>
/// The real provider: <see cref="GameSession.DiscoverAsync"/> for the list, <see cref="SessionHost.OpenAsync"/> for the scan
/// (the demo is created or opened, a chosen folder is checked with <see cref="GameSetupDiscovery.Validate"/>).
/// </summary>
public sealed class SessionSetupCandidatesProvider(SessionHost host) : ISetupCandidatesProvider
{
    public async Task<IReadOnlyList<SetupCandidate>> FindAsync(CancellationToken cancellationToken)
    {
        var found = await host.Session.DiscoverAsync(cancellationToken);
        return found.Where(c => c.Kind != GameSetupKind.Demo).Select(ToChoice).ToList();
    }

    public static SetupCandidate ToChoice(GameSetupCandidate c)
    {
        var kind = c.Kind switch
        {
            GameSetupKind.MO2Portable or GameSetupKind.MO2Instance => SetupKind.ModOrganizer,
            GameSetupKind.Vortex => SetupKind.Vortex,
            GameSetupKind.Demo => SetupKind.Demo,
            _ => c.PrefixPath.Length > 0 ? SetupKind.Bottle : SetupKind.GameFolder,
        };
        return new SetupCandidate(kind, c.Label, c.Location.Length > 0 ? c.Location : null, c.DataPath, c.IsUsable) { Setup = c };
    }

    /// <summary>Resolves the choice to a Core candidate (demo, chosen folder or found setup).</summary>
    public GameSetupCandidate Resolve(SetupCandidate candidate) => candidate.Kind switch
    {
        SetupKind.Demo => host.Session.DemoCandidate,
        SetupKind.ChooseFolder => host.Session.ValidateFolder(candidate.Path ?? "") ?? throw new SetupNotFoundException(candidate.Path ?? ""),
        _ => candidate.Setup ?? host.Session.ValidateFolder(candidate.Path ?? "") ?? throw new SetupNotFoundException(candidate.Path ?? ""),
    };

    public async Task<ScanOutcome> ScanAsync(SetupCandidate candidate, IProgress<ScanProgress> progress, CancellationToken cancellationToken)
    {
        var setup = Resolve(candidate);
        var relay = new Progress<SessionProgress>(p =>
        {
            if (p.Stage == SessionStage.Reading) progress.Report(new ScanProgress(p.Done, p.Total));
        });
        var result = await host.OpenAsync(setup, relay, cancellationToken) ?? throw new OperationCanceledException(cancellationToken);
        host.RememberSetup(setup);
        return new ScanOutcome(result.ModsRead - result.Skipped.Count,
            result.Skipped.Select(s => s.Mod == Path.GetFileNameWithoutExtension(s.Plugin) ? s.Mod : $"{s.Mod} ({s.Plugin})").ToList());
    }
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
