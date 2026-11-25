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
                "demo" => Demo(options, output, error),
                "simulate" or "check" or "generate" => Stub(command, error),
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
        if (options.Get("data") is not { Length: > 0 } dataArgument) { error.WriteLine("sspg scan: --data <Data folder> is required."); return Usage; }
        var data = Path.GetFullPath(dataArgument);
        if (!Directory.Exists(data)) { error.WriteLine("sspg scan: Data folder not found: " + data); return Failure; }
        var plugins = options.Get("plugins") is { Length: > 0 } list ? Path.GetFullPath(list) : "";
        var preferences = new AppPreferences { DataPath = data, PluginListPath = plugins };
        var baseline = GameDataLocator.Find(data, plugins) ?? (GameDataLocator.IsGameData(data) ? data : null);
        var result = new WearableScanService().Scan(data, preferences, baseline, new StageReporter(error), CancellationToken.None);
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

    private static int Demo(CommandLine options, TextWriter output, TextWriter error)
    {
        if (options.Get("out") is not { Length: > 0 } target) { error.WriteLine("sspg demo: --out <folder> is required."); return Usage; }
        var game = DemoGameGenerator.Create(target);
        output.WriteLine($"Demo game written to {game.Root}");
        output.WriteLine($"  MO2 instance: {game.ModOrganizerIni}");
        output.WriteLine($"  Game Data:    {game.DataPath}");
        output.WriteLine($"  Profile:      {game.ProfilePath}");
        output.WriteLine($"  Plugins:      {string.Join(", ", game.Plugins)}");
        output.WriteLine($"  NPCs:         {game.NpcCount}");
        if (options.Get("classify") is "false" or "no") return Ok;
        var scan = new WearableScanService().Scan(game.ModsPath, game.ScanPreferences(), game.DataPath, null, CancellationToken.None);
        var database = NpcDatabase.Build(scan.NpcSource, new NpcDatabaseOptions { ModOfPlugin = game.ModOf });
        database.Classify();
        var correct = game.Expected.Count(pair => database.Find(pair.Key) is { } npc && (pair.Value.Status switch
        {
            CategoryStatus.Auto => npc.Status == CategoryStatus.Auto && npc.CategoryId == pair.Value.CategoryId,
            CategoryStatus.Suggested => npc.Status == CategoryStatus.Suggested && npc.SuggestedCategoryId == pair.Value.CategoryId,
            _ => npc.Status == CategoryStatus.Uncategorized
        }));
        output.WriteLine($"  Classified:   {database.Records.Count(n => n.Status == CategoryStatus.Auto)} automatic, {database.Records.Count(n => n.Status == CategoryStatus.Suggested)} suggested, {database.Records.Count(n => n.Status == CategoryStatus.Uncategorized)} uncategorized");
        output.WriteLine($"  Matches demo expectations: {correct}/{game.Expected.Count} ({(double)correct / Math.Max(1, game.Expected.Count):P1})");
        var counts = database.CountByCategory();
        foreach (var group in TaxonomyTree.Default.Groups.Where(g => counts.ContainsKey(g.Id)))
            output.WriteLine($"    {group.DisplayName}: {counts[group.Id]}");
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
            else { result.Error = $"Option '--{name}' needs a value."; return result; }
            result.values[name] = value;
        }
        return result;
    }
}
