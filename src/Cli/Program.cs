using System.Reflection;
using System.Text.Json;

namespace WearableDistributor.Cli;

/// <summary><c>sspg</c>: headless entry point over WearableDistributor.Core.</summary>
public static class Program
{
    public const int Ok = 0, Failure = 1, Usage = 2, NotImplemented = 3;

    public static int Main(string[] args) => Run(args, Console.Out, Console.Error);

    public static int Run(string[] args, TextWriter output, TextWriter error)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help" or "help") { output.Write(HelpText); return args.Length == 0 ? Usage : Ok; }
        var command = args[0];
        var options = CommandLine.Parse(args.Skip(1));
        if (options.Error is not null) { error.WriteLine(options.Error); return Usage; }
        try
        {
            return command switch
            {
                "version" or "--version" => Version(output),
                "scan" => Scan(options, output, error),
                "discover" => Discover(options, output, error),
                "simulate" or "check" or "generate" or "demo" => Stub(command, error),
                _ => Unknown(command, error)
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException or ArgumentException)
        {
            error.WriteLine("sspg " + command + ": " + ex.Message);
            return Failure;
        }
    }

    public const string HelpText = """
        sspg - Skyrim SPID Patch Generator (headless)

        Usage:
          sspg version
          sspg scan --data <Data folder> [--plugins <plugins.txt>] [--json <report.json>]
          sspg scan --setup <number|best> [--plugins <plugins.txt>] [--json <report.json>]
          sspg discover [--path <Data, game or MO2 folder>] [--json]
          sspg simulate | check | generate | demo     (not yet implemented)

        """;

    private static int Version(TextWriter output)
    {
        var assembly = typeof(WearableScanService).Assembly;
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? assembly.GetName().Version?.ToString() ?? "unknown";
        output.WriteLine($"sspg {informational.Split('+')[0]} (core {BuildInfo.Label}; {System.Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier})");
        return Ok;
    }

    private static int Scan(CommandLine options, TextWriter output, TextWriter error)
    {
        var plugins = options.Get("plugins") is { Length: > 0 } list ? Path.GetFullPath(list) : "";
        string data; string? baseline; WearableScanResult result;
        if (options.Get("setup") is { Length: > 0 } setupArgument)
        {
            var candidates = GameSetupDiscovery.Discover(PlatformProbe.Current, FileSystem.Current).Where(c => c.IsUsable).ToList();
            var index = setupArgument.Equals("best", StringComparison.OrdinalIgnoreCase) ? 1 : int.TryParse(setupArgument, out var n) ? n : 0;
            if (index < 1 || index > candidates.Count) { error.WriteLine($"sspg scan: no usable setup number {setupArgument}. Run 'sspg discover'."); return Failure; }
            var setup = candidates[index - 1];
            error.WriteLine("… using " + setup.Label);
            var view = VirtualDataBuilder.Build(setup, new CachedFileSystem());
            data = view.GameDataPath; baseline = data;
            result = new WearableScanService().Scan(view, new AppPreferences { DataPath = data, PluginListPath = plugins }, new StageReporter(error), CancellationToken.None);
            if (plugins.Length == 0) plugins = view.PluginsTxt;
        }
        else
        {
            if (options.Get("data") is not { Length: > 0 } dataArgument) { error.WriteLine("sspg scan: --data <Data folder> or --setup <number> is required."); return Usage; }
            data = Path.GetFullPath(dataArgument);
            if (!Directory.Exists(data)) { error.WriteLine("sspg scan: Data folder not found: " + data); return Failure; }
            var preferences = new AppPreferences { DataPath = data, PluginListPath = plugins };
            baseline = GameDataLocator.Find(data, plugins) ?? (GameDataLocator.IsGameData(data) ? data : null);
            result = new WearableScanService().Scan(data, preferences, baseline, new StageReporter(error), CancellationToken.None);
        }
        var summary = new ScanSummary(
            data, baseline, plugins.Length > 0 ? plugins : null, result.HasProfileLoadOrder,
            result.LoadOrder.Count, result.Plugins.Count, result.Plugins.Count(p => !p.IsFiltered), result.Plugins.Count(p => p.IsFiltered),
            result.Plugins.Sum(p => p.Pieces.Count), result.Npcs.Count, result.Targets.Count, result.Merchants.Count,
            result.DistributionRules.Count, result.PatchFiles.Count, result.Diagnostics);
        output.WriteLine($"Plugins in load order: {summary.LoadOrder}");
        output.WriteLine($"Outfit source candidates: {summary.SourceCandidates} ({summary.EquipmentOnly} equipment-only, {summary.MixedOrHidden} mixed/hidden)");
        output.WriteLine($"Wearable pieces: {summary.WearablePieces}");
        output.WriteLine($"NPC profiles: {summary.Npcs}  Target choices: {summary.Targets}  Merchants: {summary.Merchants}");
        output.WriteLine($"Existing distribution rules: {summary.DistributionRules}  Generated patch files found: {summary.PatchFiles}");
        if (options.Get("json") is { Length: > 0 } json)
        {
            var path = Path.GetFullPath(json);
            if (Path.GetDirectoryName(path) is { Length: > 0 } folder) Directory.CreateDirectory(folder);
            File.WriteAllText(path, JsonSerializer.Serialize(summary, new JsonSerializerOptions { WriteIndented = true }));
            output.WriteLine("Report: " + path);
        }
        return Ok;
    }

    private static int Discover(CommandLine options, TextWriter output, TextWriter error)
    {
        var probe = PlatformProbe.Current;
        var fileSystem = new CachedFileSystem();
        IReadOnlyList<GameSetupCandidate> candidates;
        if (options.Get("path") is { Length: > 0 } manual)
        {
            if (GameSetupDiscovery.Validate(manual, probe, fileSystem) is not { } chosen) { error.WriteLine("sspg discover: no Skyrim Special Edition Data, game or MO2 folder at " + Path.GetFullPath(manual)); return Failure; }
            candidates = [chosen];
        }
        else candidates = GameSetupDiscovery.Discover(probe, fileSystem);
        if (options.Has("json"))
        {
            output.WriteLine(JsonSerializer.Serialize(new { candidates, needsChoice = GameSetupDiscovery.NeedsUserChoice(candidates) },
                new JsonSerializerOptions { WriteIndented = true, Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } }));
            return Ok;
        }
        if (candidates.Count == 0)
        {
            output.WriteLine("No Skyrim Special Edition setup was found. Run 'sspg discover --path <folder>' with your game, Data or Mod Organizer 2 folder.");
            return Ok;
        }
        for (var i = 0; i < candidates.Count; i++)
        {
            var c = candidates[i];
            output.WriteLine($"{i + 1}. {c.Label}{(c.IsUsable ? "" : "  (game folder missing)")}  [score {c.Score}]");
            if (c.Location.Length > 0) output.WriteLine("   Where:   " + c.Location);
            if (c.DataPath.Length > 0) output.WriteLine("   Data:    " + c.DataPath);
            if (c.PluginsTxt.Length > 0) output.WriteLine("   Plugins: " + c.PluginsTxt);
            foreach (var line in c.Evidence) output.WriteLine("   + " + line);
            foreach (var line in c.Warnings) output.WriteLine("   ! " + line);
        }
        if (GameSetupDiscovery.NeedsUserChoice(candidates)) output.WriteLine("The first two look equally likely. Pick one with 'sspg scan --setup <number>'.");
        return Ok;
    }

    private static int Stub(string command, TextWriter error)
    {
        error.WriteLine($"sspg {command}: not yet implemented");
        return NotImplemented;
    }

    private static int Unknown(string command, TextWriter error)
    {
        error.WriteLine($"sspg: unknown command '{command}'. Run 'sspg --help'.");
        return Usage;
    }

    public sealed record ScanSummary(string Data, string? BaseGameData, string? PluginList, bool HasProfileLoadOrder,
        int LoadOrder, int SourceCandidates, int EquipmentOnly, int MixedOrHidden, int WearablePieces, int Npcs, int Targets,
        int Merchants, int DistributionRules, int PatchFiles, IReadOnlyList<string> Diagnostics);

    private sealed class StageReporter(TextWriter error) : IProgress<ScanProgress>
    {
        private string previous = "";
        public void Report(ScanProgress value)
        {
            if (value.Stage == previous) return;
            previous = value.Stage;
            error.WriteLine("… " + value.Stage);
        }
    }
}

/// <summary>Minimal <c>--name value</c> / <c>--name=value</c> parser.</summary>
public sealed class CommandLine
{
    private readonly Dictionary<string, string> values = new(StringComparer.OrdinalIgnoreCase);
    public string? Error { get; private set; }
    public string? Get(string name) => values.GetValueOrDefault(name);
    public bool Has(string name) => values.ContainsKey(name);

    /// <summary>Options that may appear without a value.</summary>
    private static readonly HashSet<string> Flags = new(["json"], StringComparer.OrdinalIgnoreCase);

    public static CommandLine Parse(IEnumerable<string> arguments)
    {
        var result = new CommandLine();
        var list = arguments.ToList();
        for (var i = 0; i < list.Count; i++)
        {
            var argument = list[i];
            if (!argument.StartsWith("--", StringComparison.Ordinal) || argument.Length == 2) { result.Error = $"Unexpected argument '{argument}'."; return result; }
            var name = argument[2..];
            string value;
            if (name.IndexOf('=') is var equals and > 0) { value = name[(equals + 1)..]; name = name[..equals]; }
            else if (i + 1 < list.Count && !list[i + 1].StartsWith("--", StringComparison.Ordinal)) value = list[++i];
            else if (Flags.Contains(name)) value = "";
            else { result.Error = $"Option '--{name}' needs a value."; return result; }
            result.values[name] = value;
        }
        return result;
    }
}
