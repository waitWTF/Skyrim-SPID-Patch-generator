using System.Reflection;
using System.Text.Json;
using WearableDistributor.Spid;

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
                "check" => Check(options, output, error),
                "simulate" => Simulate(options, output, error),
                "demo" => Demo(options, output, error),
                "generate" => Generate(options, output, error),
                "demo-build" => DemoBuild(options, output, error),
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
          sspg check --distr <folder> [--spid 7.3|7.2|6.x] [--order AtoZ|ZtoA]
          sspg simulate --distr <folder> --actors <actors.json> [--spid ...] [--order ...] [--json <result.json>]
          sspg simulate (--demo <demo folder> | --setup <number|best> | --data <Data folder>) [--distr <extra folder>]
                        [--who <name, EditorID or group>] [--spid ...] [--order ...] [--json <result.json>]
                        (people and the mods' own _DISTR.ini files come from a scan; --distr adds your files)
          sspg demo --out <folder>     (creates a synthetic test game, then scans and classifies it)
          sspg generate (--setup <number|best> | --data <Data folder> [--plugins <plugins.txt>] | --demo <demo folder>)
                        --build <file.sspgbuild.json> --out <output folder> [--dry-run] [--hand-edits merge|keep|overwrite]
                        [--reset-tool]  (adds the "refresh outfits" power; needs SKSE and powerofthree's Papyrus Extender)
          sspg demo-build --demo <demo folder> --out <file.sspgbuild.json>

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

    private static SpidOptions? SpidSettings(CommandLine options, string command, TextWriter error)
    {
        if (!SpidOptions.TryParseVersion(options.Get("spid"), out var version))
        {
            error.WriteLine($"sspg {command}: unknown SPID version '{options.Get("spid")}'. Use 7.3, 7.2 or 6.x.");
            return null;
        }
        var settings = SpidOptions.For(version);
        switch (options.Get("order")?.ToLowerInvariant())
        {
            case null: break;
            case "atoz": settings = settings with { CrossFileOrder = SpidCrossFileOrder.AtoZ }; break;
            case "ztoa": settings = settings with { CrossFileOrder = SpidCrossFileOrder.ZtoA }; break;
            default: error.WriteLine($"sspg {command}: --order must be AtoZ or ZtoA."); return null;
        }
        return settings;
    }

    private static string? DistrFolder(CommandLine options, string command, TextWriter error)
    {
        if (options.Get("distr") is not { Length: > 0 } argument) { error.WriteLine($"sspg {command}: --distr <folder> is required."); return null; }
        var folder = Path.GetFullPath(argument);
        if (!Directory.Exists(folder)) { error.WriteLine($"sspg {command}: folder not found: " + folder); return null; }
        return folder;
    }

    private static int Check(CommandLine options, TextWriter output, TextWriter error)
    {
        if (DistrFolder(options, "check", error) is not { } folder || SpidSettings(options, "check", error) is not { } settings) return Usage;
        var files = SpidFiles.Read(folder, settings).Select(f => SpidParser.ParseFile(f.Path, f.Content, settings)).ToList();
        output.WriteLine($"SPID files in the order SPID {settings.Version.ToString().TrimStart('V').Replace('_', '.')} checks them ({settings.CrossFileOrder}):");
        foreach (var (file, i) in files.Select((f, i) => (f, i + 1)))
            output.WriteLine($"  {i}. {Path.GetFileName(file.Path)} ({file.Lines.Count} lines)");
        var diagnostics = files.SelectMany(f => f.AllDiagnostics).OrderBy(d => d.SourceFile, StringComparer.Ordinal).ThenBy(d => d.LineNumber).ToList();
        output.WriteLine(diagnostics.Count == 0 ? "No problems found in the syntax." : "Syntax notes:");
        foreach (var diagnostic in diagnostics) output.WriteLine("  " + diagnostic);
        var findings = SpidOptimizer.Analyze(files, settings);
        if (findings.Count > 0) output.WriteLine("Suggestions:");
        foreach (var finding in findings) output.WriteLine("  " + finding);
        var errors = diagnostics.Count(d => d.Severity == SpidSeverity.Error);
        output.WriteLine($"{errors} error(s), {diagnostics.Count(d => d.Severity == SpidSeverity.Warning)} warning(s), {findings.Count} suggestion(s).");
        return errors > 0 ? Failure : Ok;
    }

    private static int Simulate(CommandLine options, TextWriter output, TextWriter error)
    {
        if (SpidSettings(options, "simulate", error) is not { } settings) return Usage;
        var fromScan = options.Has("demo") || options.Has("setup") || options.Has("data");
        string? folder = null;
        if (!fromScan || options.Has("distr"))
            if (DistrFolder(options, "simulate", error) is { } distr) folder = distr; else return Usage;
        SpidSimulation simulation;
        if (fromScan)
        {
            // People from a scan of the game, with every outfit of the loaded mods known by name.
            if (Environment(options, "simulate", error, null) is not { } environment) return Usage;
            var outfits = environment.LoadOrder.SelectMany(m => m.Outfits)
                .Select(o => (new Assignments.FormRefData(o.FormKey.ModKey.FileName, o.FormKey.ID, o.EditorID ?? "", o.EditorID ?? ""), SpidFormKind.Outfit));
            var world = new Assignments.NpcSpidWorld(environment.Npcs, outfits);
            IEnumerable<Assignments.NpcSpidActor> actors = world.Actors.Where(a => a.Record.IsHumanoid);
            if (options.Get("who") is { Length: > 0 } who)
                actors = actors.Where(a => a.Record.Name.Contains(who, StringComparison.OrdinalIgnoreCase) || a.Record.EditorId.Contains(who, StringComparison.OrdinalIgnoreCase)
                    || a.Record.CategoryId.Contains(who, StringComparison.OrdinalIgnoreCase)
                    || TaxonomyTree.Default.Find(a.Record.CategoryId)?.DisplayName.Contains(who, StringComparison.OrdinalIgnoreCase) == true);
            var files = environment.OtherDistrFiles.Concat(folder is null ? [] : SpidFiles.Read(folder, settings)).ToList();
            simulation = new SpidSimulator(settings, world.Resolver, environment.CanWear()).Simulate(files, actors.Cast<ISpidActor>().ToList());
        }
        else
        {
            if (options.Get("actors") is not { Length: > 0 } actorsArgument) { error.WriteLine("sspg simulate: --actors <actors.json>, or --demo / --setup / --data to read the people from a scan, is required."); return Usage; }
            var actorsPath = Path.GetFullPath(actorsArgument);
            if (!File.Exists(actorsPath)) { error.WriteLine("sspg simulate: actor file not found: " + actorsPath); return Failure; }
            SpidActorJson.Loaded loaded;
            try { loaded = SpidActorJson.Load(File.ReadAllText(actorsPath)); }
            catch (JsonException ex) { error.WriteLine("sspg simulate: the actor file is not valid JSON: " + ex.Message); return Failure; }
            simulation = new SpidSimulator(settings, loaded.Resolver, loaded.CanWear).Simulate(SpidFiles.Read(folder!, settings), loaded.Actors);
        }
        foreach (var result in simulation.Actors)
        {
            output.WriteLine(SpidSimulator.ActorName(result.Actor) + ":");
            foreach (var outcome in result.Outcomes)
                output.WriteLine($"  {SpidSimulator.Percent(outcome.Probability),9}  {(outcome.IsOriginal ? "keeps " : "")}{outcome.DisplayName}");
            foreach (var item in result.Items)
                output.WriteLine($"  {SpidSimulator.Percent(item.Probability),9}  {(item.OnDeath ? "on death: " : "item: ")}{item.DisplayName} x{item.Count}");
            foreach (var line in result.Explanations) output.WriteLine("    " + line);
        }
        if (options.Get("json") is { Length: > 0 } json)
        {
            var path = Path.GetFullPath(json);
            if (Path.GetDirectoryName(path) is { Length: > 0 } parent) Directory.CreateDirectory(parent);
            var report = simulation.Actors.Select(r => new
            {
                Actor = SpidSimulator.ActorName(r.Actor),
                MostLikely = r.MostLikely.DisplayName,
                Outcomes = r.Outcomes.Select(o => new { o.DisplayName, Outfit = o.Outfit?.Text, o.IsOriginal, o.Probability, Lines = o.FromLines.Select(l => l.Location) }),
                Lines = r.OutfitLines.Select(c => new { c.Line.Location, Line = SpidWriter.Write(c.Line), c.Chance, c.ReachProbability, c.WinProbability, c.CanWear }),
                Items = r.Items.Select(i => new { i.DisplayName, i.Probability, Count = i.Count.ToString(), i.OnDeath }),
                r.Explanations,
                r.Approximate,
            });
            File.WriteAllText(path, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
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

    /// <summary>The virtual Data from --demo, --setup or --data (null and a message when none or invalid).</summary>
    private static VirtualDataView? View(CommandLine options, string command, TextWriter error)
    {
        if (options.Get("demo") is { Length: > 0 } demo) return Builds.BuildEnvironmentLoader.DemoView(Path.GetFullPath(demo));
        if (options.Get("setup") is { Length: > 0 } setupArgument)
        {
            var candidates = GameSetupDiscovery.Discover(PlatformProbe.Current, FileSystem.Current).Where(c => c.IsUsable).ToList();
            var index = setupArgument.Equals("best", StringComparison.OrdinalIgnoreCase) ? 1 : int.TryParse(setupArgument, out var n) ? n : 0;
            if (index < 1 || index > candidates.Count) { error.WriteLine($"sspg {command}: no usable setup number {setupArgument}. Run 'sspg discover'."); return null; }
            error.WriteLine("… using " + candidates[index - 1].Label);
            return VirtualDataBuilder.Build(candidates[index - 1], new CachedFileSystem());
        }
        if (options.Get("data") is { Length: > 0 } data)
        {
            var folder = Path.GetFullPath(data);
            if (!Directory.Exists(folder)) { error.WriteLine($"sspg {command}: Data folder not found: " + folder); return null; }
            return VirtualDataBuilder.BuildPlain(folder, new CachedFileSystem(), options.Get("plugins") is { Length: > 0 } p ? Path.GetFullPath(p) : "");
        }
        error.WriteLine($"sspg {command}: --setup <number|best>, --data <Data folder> or --demo <demo folder> is required.");
        return null;
    }

    private static Assignments.BuildEnvironment? Environment(CommandLine options, string command, TextWriter error, string? output) =>
        View(options, command, error) is { } view ? Builds.BuildEnvironmentLoader.FromView(view, output) : null;

    /// <summary>A migrated "My existing patch" build: saved by the earlier patch writer, keeping its file names.</summary>
    private static int GenerateLegacy(Builds.Build build, CommandLine options, TextWriter output, TextWriter error)
    {
        if (View(options, "generate", error) is not { } view) return Usage;
        var folders = Builds.GameFolders.From(view);
        if (Builds.OutputFolderGuard.Check(build.OutputFolder, folders, build.Name) is { } refused) { error.WriteLine("sspg generate: " + Builds.OutputFolderGuard.Explain(refused)); return Failure; }
        var scan = Builds.BuildEnvironmentLoader.LegacyScan(view, new StageReporter(error));
        var configurations = Builds.LegacyBuildGenerator.Configurations(build, scan, out var problems);
        output.WriteLine($"Build \"{build.Name}\" (moved from an earlier version, keeps its file names) → {build.OutputFolder}");
        output.WriteLine($"Outfits it saves: {configurations.Count}");
        foreach (var problem in problems) output.WriteLine("  ! " + problem);
        if (configurations.Count == 0) { error.WriteLine("sspg generate: nothing in this build can be saved any more; nothing was written."); return Failure; }
        if (options.Has("dry-run")) { output.WriteLine("Dry run: nothing was written."); return Ok; }
        var result = Builds.LegacyBuildGenerator.Generate(build, scan, folders: folders);
        output.WriteLine($"Saved {result.OutfitCount} outfit(s) to {build.OutputFolder}. A backup of the previous files was made first.");
        return Ok;
    }

    private static int Generate(CommandLine options, TextWriter output, TextWriter error)
    {
        if (options.Get("build") is not { Length: > 0 } buildFile) { error.WriteLine("sspg generate: --build <file.sspgbuild.json> is required."); return Usage; }
        if (options.Get("out") is not { Length: > 0 } outArgument) { error.WriteLine("sspg generate: --out <output folder> is required."); return Usage; }
        var choice = (options.Get("hand-edits") ?? "merge").ToLowerInvariant() switch
        {
            "merge" => (Builds.HandEditChoice?)Builds.HandEditChoice.Merge, "keep" => Builds.HandEditChoice.KeepTheirs, "overwrite" => Builds.HandEditChoice.Overwrite, _ => null
        };
        if (choice is null) { error.WriteLine("sspg generate: --hand-edits must be merge, keep or overwrite."); return Usage; }
        var outFolder = Path.GetFullPath(outArgument);
        if (!File.Exists(buildFile)) { error.WriteLine("sspg generate: build file not found: " + Path.GetFullPath(buildFile)); return Failure; }
        var build = Builds.BuildStore.ReadExport(buildFile);
        build.OutputFolder = outFolder;
        if (options.Has("reset-tool")) build.IncludeResetTool = options.Get("reset-tool") is not ("false" or "no" or "off");
        if (build.IsLegacy) return GenerateLegacy(build, options, output, error);
        // Quick refusal from the markers on disk; Plan checks again with the setup's own folders.
        if (Builds.OutputFolderGuard.Check(outFolder, null, build.Name) is { } refused) { error.WriteLine("sspg generate: " + Builds.OutputFolderGuard.Explain(refused)); return Failure; }
        if (Environment(options, "generate", error, outFolder) is not { } environment) return Usage;
        var plan = Builds.BuildGenerator.Plan(build, environment);
        output.WriteLine($"Build \"{build.Name}\" → {outFolder}");
        output.WriteLine("What it does:");
        foreach (var assignment in plan.Compiled.Assignments) output.WriteLine("  • " + assignment.Summary);
        output.WriteLine("Safety check:");
        if (plan.Check.Items.Count == 0) output.WriteLine("  No problems found.");
        foreach (var group in plan.Check.Items.GroupBy(i => i.Group).OrderBy(g => g.Key))
        {
            output.WriteLine($"  {group.Key} ({group.Count()}):");
            // The same finding for two outfits of one rule reads the same: print it once.
            foreach (var item in group.DistinctBy(i => (i.AssignmentName, i.Message)))
                output.WriteLine("    - " + (item.AssignmentName.Length > 0 ? item.AssignmentName + ": " : "") + item.Message +
                    (item.Fixes.Count > 0 ? "  [Fix: " + string.Join(" | ", item.Fixes.Select(f => f.PlainLabel)) + "]" : ""));
        }
        foreach (var note in plan.Notes) output.WriteLine("Note: " + note);
        output.WriteLine("Changes: " + plan.People.Text.TrimEnd('.') + ".");
        foreach (var file in plan.Files.Where(f => f.Change != Builds.FileChangeKind.Unchanged))
        {
            output.WriteLine($"  {file.Change}: {file.RelativePath}{(file.HandEdited ? " (changed by hand)" : "")}");
            var shown = file.HandEdited ? Builds.BuildGenerator.DiffFor(plan, file, choice.Value) : file.UnifiedDiff;
            if (shown is { Length: > 0 } diff) foreach (var line in diff.Split('\n', StringSplitOptions.RemoveEmptyEntries)) output.WriteLine("    " + line);
            foreach (var record in file.RecordSummary) output.WriteLine("    " + record);
        }
        if (!plan.Check.CanSave) { plan.Dispose(); error.WriteLine("sspg generate: fix the blocking problems first; nothing was written."); return Failure; }
        if (options.Has("dry-run")) { output.WriteLine(plan.HasChanges ? "Dry run: nothing was written." : "Dry run: everything is already up to date."); plan.Dispose(); return Ok; }
        var result = Builds.BuildGenerator.Apply(plan, choice.Value);
        output.WriteLine(result.Message);
        foreach (var kept in result.KeptTheirs) output.WriteLine("  Kept your hand-edited " + kept);
        return Ok;
    }

    private static int DemoBuild(CommandLine options, TextWriter output, TextWriter error)
    {
        if (options.Get("demo") is not { Length: > 0 } demo) { error.WriteLine("sspg demo-build: --demo <demo folder> is required."); return Usage; }
        if (options.Get("out") is not { Length: > 0 } target) { error.WriteLine("sspg demo-build: --out <file.sspgbuild.json> is required."); return Usage; }
        var environment = Builds.BuildEnvironmentLoader.FromDemo(Path.GetFullPath(demo));
        var build = Builds.DemoBuildFactory.Create(environment);
        var path = Path.GetFullPath(target);
        if (Path.GetDirectoryName(path) is { Length: > 0 } folder) Directory.CreateDirectory(folder);
        Builds.BuildStore.WriteExport(build, path);
        output.WriteLine("Demo build written to " + path);
        foreach (var assignment in Assignments.AssignmentCompiler.Compile(build, environment).Assignments) output.WriteLine("  • " + assignment.Summary);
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
    private static readonly HashSet<string> Flags = new(["json", "dry-run", "reset-tool"], StringComparer.OrdinalIgnoreCase);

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
