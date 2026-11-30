using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Skyrim;
using WearableDistributor.Safety;
using WearableDistributor.Spid;

namespace WearableDistributor.Session;

/// <summary>Where the session keeps the demo, corrections and cache. Defaults use the per-user folders of <see cref="PlatformPaths"/>.</summary>
public sealed class GameSessionOptions
{
    /// <summary>Folder of the generated demo game (created on demand).</summary>
    public string? DemoFolder { get; init; }
    /// <summary>The user's category corrections file.</summary>
    public string? CorrectionsPath { get; init; }
    public ScanCache? Cache { get; init; }
    /// <summary>False reads every mod again even when the load order did not change.</summary>
    public bool UseCache { get; init; } = true;
    public IPlatformProbe? Probe { get; init; }
    public SpidOptions? Spid { get; init; }

    public static string DefaultDemoFolder => Path.Combine(PlatformPaths.LocalApplicationData, PlatformPaths.AppFolderName, "DemoGame");
}

/// <summary>
/// UI-agnostic facade over discovery, scanning, the NPC database, the SPID simulator and the safety checks (PLAN §6–7):
/// <see cref="DiscoverAsync"/> lists setups (the demo is always offered), <see cref="OpenAsync"/> reads one and
/// answers "who is in the game, what do they wear now, and which outfits do my mods add". Async, cancellable and
/// progress-reporting; never writes into the game or the mods.
/// </summary>
public sealed class GameSession
{
    /// <summary>Bumped when the cached payload changes shape.</summary>
    private const string CacheSuffix = "-session1";
    private readonly GameSessionOptions options;
    private readonly IPlatformProbe probe;
    private readonly NpcClassifier classifier = new();
    private CategoryCorrections corrections = new();
    private VirtualDataView? view;
    private string openFingerprint = "";
    private Dictionary<NpcKey, SessionNpc> byKey = [];
    private Dictionary<string, OutfitEntry> outfitsByIdentity = new(StringComparer.OrdinalIgnoreCase);
    private IRaceLookup? races;
    private IMeshStatusSource? meshes;
    private BuildState? opened;
    private WearableDistributor.Assignments.BuildEnvironment? environment;

    public GameSession(GameSessionOptions? options = null)
    {
        this.options = options ?? new GameSessionOptions();
        probe = this.options.Probe ?? PlatformProbe.Current;
    }

    public string DemoFolder => options.DemoFolder ?? GameSessionOptions.DefaultDemoFolder;
    public string CorrectionsPath => options.CorrectionsPath ?? CategoryCorrections.DefaultPath;

    /// <summary>The demo choice: generated on first open into <see cref="DemoFolder"/>, no game needed.</summary>
    public GameSetupCandidate DemoCandidate => GameSetupDiscovery.Demo(Path.Combine(DemoFolder, "Game", "Data"));

    public bool IsOpen => view is not null;
    /// <summary>The candidate the user chose (the demo stays <see cref="GameSetupKind.Demo"/>).</summary>
    public GameSetupCandidate? Setup { get; private set; }
    /// <summary>The expanded setup that was read (for the demo: its MO2 instance).</summary>
    public GameSetupCandidate? ResolvedSetup { get; private set; }
    public VirtualDataView? View => view;
    public NpcDatabase? Database { get; private set; }
    /// <summary>Humanoid NPCs (people), sorted by name.</summary>
    public IReadOnlyList<SessionNpc> Npcs { get; private set; } = [];
    /// <summary>Category tree with people counts, groups and leaves without people left out; "Uncategorized (from <i>Mod</i>)" folders last.</summary>
    public IReadOnlyList<CategoryCount> Categories { get; private set; } = [];
    /// <summary>Outfits and loose armour sets from non-official mods.</summary>
    public IReadOnlyList<OutfitEntry> Outfits { get; private set; } = [];
    /// <summary>Outfit mods with the number of outfits each adds.</summary>
    public IReadOnlyList<(string Mod, int Count)> OutfitMods { get; private set; } = [];
    public IReadOnlyList<SkippedMod> Skipped { get; private set; } = [];
    public IReadOnlyList<DistrIndexEntry> DistributionFiles { get; private set; } = [];
    public int ModCount { get; private set; }
    /// <summary>The simulation of every distribution file over every person.</summary>
    public SpidSimulation? Simulation { get; private set; }
    public IFormResolver? Resolver { get; private set; }

    /// <summary>"Demo game · no Skyrim needed" or the setup's own plain label.</summary>
    /// <summary>The open setup's game and mod-manager folders, where a build must never be saved (<see cref="WearableDistributor.Builds.OutputFolderGuard"/>).</summary>
    public WearableDistributor.Builds.GameFolders? OutputFolders { get; private set; }

    /// <summary>Null when a build may be saved into <paramref name="folder"/>; otherwise why not, in plain words.</summary>
    public WearableDistributor.Builds.OutputFolderProblem? CheckOutputFolder(string folder, string buildName) =>
        WearableDistributor.Builds.OutputFolderGuard.Check(folder, OutputFolders, buildName);

    public string SetupLabel => Setup is null ? "" : LabelFor(Setup);

    /// <summary>Raised after a correction changed categories and counts.</summary>
    public event EventHandler? CategoriesChanged;

    public static string LabelFor(GameSetupCandidate setup) => setup.Kind == GameSetupKind.Demo
        ? Loc.T("Demo game · no Skyrim needed")
        : setup.Location.Length > 0 ? $"{setup.Label} · {setup.Location}" : setup.Label;

    // ------------------------------------------------------------------ discovery

    /// <summary>Every plausible setup on this computer, best first, then the demo (always offered).</summary>
    public async Task<IReadOnlyList<GameSetupCandidate>> DiscoverAsync(CancellationToken cancellationToken = default)
    {
        var found = await Task.Run(() => GameSetupDiscovery.Discover(probe, new CachedFileSystem()), cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return found.Append(DemoCandidate).ToList();
    }

    /// <summary>A folder the user picked: Data, game, MO2 instance or <c>ModOrganizer.ini</c>. Null when nothing usable is there.</summary>
    public GameSetupCandidate? ValidateFolder(string path) => GameSetupDiscovery.Validate(path, probe, FileSystem.Current);

    /// <summary>Finds a saved setup again: by id among the discovered ones, else by its saved path. The demo always resolves.</summary>
    public async Task<GameSetupCandidate?> RestoreAsync(SessionSettings saved, CancellationToken cancellationToken = default)
    {
        if (!saved.HasSetup) return null;
        if (saved.SetupKind == GameSetupKind.Demo) return DemoCandidate;
        var direct = saved.SetupPath.Length > 0 ? ValidateFolder(saved.SetupPath) : null;
        if (direct is not null && direct.Id == saved.SetupId) return direct;
        var found = await DiscoverAsync(cancellationToken).ConfigureAwait(false);
        return found.FirstOrDefault(c => c.Id == saved.SetupId) ?? direct;
    }

    // ------------------------------------------------------------------ open

    /// <summary>
    /// Reads <paramref name="candidate"/>: virtual Data, scan (cached by the load-order fingerprint), NPC database with
    /// the user's corrections, every distribution file simulated over every person, and the outfit catalog with safety.
    /// </summary>
    public async Task<SessionOpenResult> OpenAsync(GameSetupCandidate candidate, IProgress<SessionProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        var state = await Task.Run(() => Build(candidate, progress, cancellationToken), cancellationToken).ConfigureAwait(false);
        Apply(state);
        progress?.Report(new SessionProgress(SessionStage.Done, 1, 1));
        return new SessionOpenResult(state.ModCount, Npcs.Count, Outfits.Count, Skipped, state.FromCache);
    }

    /// <summary>Opens the same setup again (Scan button), reading changed mods.</summary>
    public Task<SessionOpenResult> RescanAsync(IProgress<SessionProgress>? progress = null, CancellationToken cancellationToken = default) =>
        Setup is null ? throw new InvalidOperationException("No setup is open.") : OpenAsync(Setup, progress, cancellationToken);

    /// <summary>"Your mods changed since the last save": the load order differs from when it was opened.</summary>
    public bool HasChangedSinceOpen()
    {
        if (view is null) return false;
        try { return !LoadOrderFingerprint.Compute(view, FileSystem.Current).Equals(openFingerprint, StringComparison.OrdinalIgnoreCase); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return true; }
    }

    // ------------------------------------------------------------------ people

    public SessionNpc? Find(NpcKey key) => byKey.GetValueOrDefault(key);

    public OutfitEntry? FindOutfit(string id) => outfitsByIdentity.GetValueOrDefault(id);

    /// <summary>Puts <paramref name="npc"/> into <paramref name="categoryId"/> (a leaf) and saves the choice; it wins over the guess from now on.</summary>
    public void CorrectCategory(NpcRecord npc, string categoryId)
    {
        if (Database is null) throw new InvalidOperationException("No setup is open.");
        corrections.Set(npc, categoryId);
        if (!corrections.IsReadOnly) corrections.Save(CorrectionsPath);
        classifier.Apply(npc, corrections);
        Categories = BuildCategories(Database);
        CategoriesChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Plain name of a category, leaf, group or "Uncategorized (from <i>Mod</i>)" folder.</summary>
    public static string CategoryName(string id) => TaxonomyTree.Default.Find(id)?.DisplayName ?? id;

    /// <summary>Safety targets for people: one per race and sex, children and people without everyday clothes kept as their own entries.</summary>
    public static IReadOnlyList<SafetyTarget> TargetsFor(IEnumerable<NpcRecord> people)
    {
        var targets = new List<SafetyTarget>();
        foreach (var group in people.Where(p => p.Race is not null).GroupBy(p => (Race: p.Race!.Form, Sex: p.Sex, Child: p.IsChild || p.IsChildRace, Outfit: p.DefaultOutfit is not null)))
        {
            if (!TryFormKey(group.Key.Race, out var race)) continue;
            var count = group.Count();
            var label = group.First().Race!.EditorId;
            void Add(TargetSex sex) => targets.Add(new SafetySetup(sex, race, label, count, group.Key.Child, group.Key.Outfit, group.Any(p => p.Flags.HasFlag(NpcFlags.Essential)), group.Any(p => p.HasTag("follower")), group.Key.Race).Target);
            if (group.Key.Sex is NpcSex.Male or NpcSex.Varies) Add(TargetSex.Male);
            if (group.Key.Sex is NpcSex.Female or NpcSex.Varies) Add(TargetSex.Female);
        }
        return targets;
    }

    /// <summary>Checks an outfit against <paramref name="targets"/> (for the rule wizard); the catalog already holds the default check.</summary>
    public SafetyReport CheckSafety(OutfitEntry outfit, IReadOnlyList<SafetyTarget> targets, string assignmentId = "", SafetyIgnoreList? ignored = null)
    {
        if (outfit.Chain is null || races is null) return new SafetyReport([], []);
        return SafetyValidator.Check(outfit.Chain, targets, new SafetyContext(races) { Meshes = meshes, AssignmentId = assignmentId, Ignored = ignored });
    }

    // ------------------------------------------------------------------ builds bridge

    /// <summary>
    /// The open setup as a <see cref="WearableDistributor.Assignments.BuildEnvironment"/> for compiling, checking and saving builds,
    /// without scanning again: the session's NPC database (with the user's category corrections), every mod's
    /// <c>_DISTR.ini</c> and their mods, and the plugins opened read-only. Cached until the setup is opened again.
    /// </summary>
    public WearableDistributor.Assignments.BuildEnvironment BuildEnvironment()
    {
        if (opened is null || Database is null) throw new InvalidOperationException("No setup is open.");
        if (environment is not null) return environment;
        var state = opened;
        var plugins = WearableDistributor.Assignments.BuildEnvironment.LoadPlugins(state.LoadOrder,
            plugin => state.View.Resolve(plugin)?.AbsolutePath ?? FileSystem.Current.ResolveCaseInsensitive(state.View.GameDataPath, plugin));
        return environment = new WearableDistributor.Assignments.BuildEnvironment(Database)
        {
            LoadOrder = plugins, OtherDistrFiles = state.Files, DistrProviders = new Dictionary<string, string>(state.Providers, StringComparer.OrdinalIgnoreCase),
            LoadOrderFingerprint = state.Fingerprint, Meshes = state.Meshes, PapyrusRoot = WearableDistributor.Builds.BuildEnvironmentLoader.FindPapyrusRoot(),
            Folders = OutputFolders,
        };
    }

    private Task<WearableScanResult>? legacyScan;

    /// <summary>
    /// The scan the earlier patch writer needs to save a migrated "My existing patch" build (<see cref="WearableDistributor.Builds.LegacyBuildGenerator"/>).
    /// Read once per opened setup, in the background, only when asked for.
    /// </summary>
    public Task<WearableScanResult> LegacyScanAsync()
    {
        if (opened is null) throw new InvalidOperationException("No setup is open.");
        var view = opened.View;
        return legacyScan ??= Task.Run(() => WearableDistributor.Builds.BuildEnvironmentLoader.LegacyScan(view));
    }

    /// <summary>
    /// Runs the simulator again with <paramref name="build"/>'s compiled lines in place of its saved file (unsaved rules
    /// included), so the People page can show "will most likely wear X". The open session itself is not changed.
    /// </summary>
    public BuildSimulation Simulate(WearableDistributor.Builds.Build build)
    {
        if (opened is null) throw new InvalidOperationException("No setup is open.");
        var state = opened;
        var compiled = WearableDistributor.Assignments.AssignmentCompiler.Compile(build, BuildEnvironment());
        var ini = WearableDistributor.Assignments.AssignmentCompiler.WriteIni(compiled).Text;
        var name = build.Files.Ini;
        var files = state.Files.Where(f => !WearableDistributor.Builds.BuildFileNames.IsOwnIni(build, f.Path)).Append(new SpidSourceFile(name, ini)).ToList();
        var spidOptions = build.SpidTarget.ToOptions();
        var simulation = new SpidSimulator(spidOptions, state.Resolver, state.CanWear).Simulate(files, state.Actors);
        var providers = new Dictionary<string, string>(state.Providers, StringComparer.Ordinal) { [name] = build.Name };
        var dress = new Dictionary<NpcKey, CurrentDress>(state.People.Count);
        for (var i = 0; i < state.People.Count; i++)
            dress[state.People[i].Key] = DressFrom(simulation.Actors[i], state.People[i], state.Resolver, providers, state.ByIdentity);
        return new BuildSimulation(build, name, simulation, dress);
    }

    // ------------------------------------------------------------------ build (background thread)

    private sealed class BuildState
    {
        public required GameSetupCandidate Setup, Resolved;
        public required VirtualDataView View;
        public required string Fingerprint;
        public required NpcDatabase Database;
        public required CategoryCorrections Corrections;
        public required List<SessionNpc> Npcs;
        public required List<OutfitEntry> Outfits;
        public required List<SkippedMod> Skipped;
        public required List<DistrIndexEntry> Distr;
        public required SpidSimulation Simulation;
        public required IFormResolver Resolver;
        public required IRaceLookup Races;
        public required IMeshStatusSource Meshes;
        public required List<SpidSourceFile> Files;
        public required List<NpcRecord> People;
        public required List<SessionActor> Actors;
        public required SpidCanWear CanWear;
        public required Dictionary<string, string> Providers;
        public required Dictionary<string, OutfitEntry> ByIdentity;
        public required List<string> LoadOrder;
        public int ModCount;
        public bool FromCache;
    }

    /// <summary>The cached part of a scan: the raw NPC records and which mods were skipped.</summary>
    public sealed class CachePayload
    {
        public NpcSourceData Source { get; set; } = new();
        public List<SkippedMod> Skipped { get; set; } = [];
    }

    private BuildState Build(GameSetupCandidate candidate, IProgress<SessionProgress>? progress, CancellationToken token)
    {
        progress?.Report(new SessionProgress(SessionStage.Preparing, 0, 0));
        var resolved = candidate.Kind == GameSetupKind.Demo ? OpenDemo() : candidate;
        var view = VirtualDataBuilder.Build(resolved, new CachedFileSystem());
        token.ThrowIfCancellationRequested();
        var fingerprint = LoadOrderFingerprint.Compute(view, FileSystem.Current);
        var cache = options.Cache ?? new ScanCache();
        CachePayload? payload = null;
        var fromCache = options.UseCache && cache.TryLoad(fingerprint + CacheSuffix, out payload) && payload is not null && payload.Source.Npcs.Count > 0;
        if (!fromCache)
        {
            var scan = new WearableScanService().Scan(view, new AppPreferences(), new ScanProgressAdapter(progress), token);
            payload = new CachePayload { Source = scan.NpcSource, Skipped = SkippedFrom(scan.Diagnostics, view) };
            if (options.UseCache)
                try { cache.Save(fingerprint + CacheSuffix, payload); cache.Prune(); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Diagnostics.Write(DiagnosticEvent.PreferencesLoadFailed, ex, DiagnosticLevel.Warning); }
        }
        else payload!.Source = Normalize(payload.Source);
        var source = payload!.Source;
        token.ThrowIfCancellationRequested();

        progress?.Report(new SessionProgress(SessionStage.Sorting, 0, source.Npcs.Count));
        string ModOf(string plugin) => PlainNames.ModOrGame(view.Resolve(plugin)?.Provider ?? "", plugin);
        var database = NpcDatabase.Build(source, new NpcDatabaseOptions { ModOfPlugin = ModOf });
        database.LoadOrderFingerprint = fingerprint;
        var userCorrections = CategoryCorrections.Load(CorrectionsPath);
        if (userCorrections.Rekey(database).Count > 0 && !userCorrections.IsReadOnly) userCorrections.Save(CorrectionsPath);
        database.Classify(classifier, userCorrections);
        token.ThrowIfCancellationRequested();

        var overlays = new List<ISkyrimModDisposableGetter>();
        try
        {
            foreach (var plugin in source.LoadOrder)
            {
                var path = view.Resolve(plugin)?.AbsolutePath ?? FileSystem.Current.ResolveCaseInsensitive(view.GameDataPath, plugin);
                if (path is null || !File.Exists(path)) continue;
                try { overlays.Add(SkyrimMod.CreateFromBinaryOverlay(new Noggog.FilePath(path), SkyrimRelease.SkyrimSE)); }
                catch (Exception ex) when (ex is not OperationCanceledException) { Diagnostics.Write(DiagnosticEvent.PluginReadFailed, ex, DiagnosticLevel.Warning); }
            }
            var chains = new OutfitChainResolver(overlays.Cast<ISkyrimModGetter>().ToList(), plugin => ModOf(plugin));
            progress?.Report(new SessionProgress(SessionStage.Outfits, 0, overlays.Count));
            var outfits = BuildCatalog(overlays, chains, ModOf, token);
            var raceLookup = SnapshotRaces(source, chains);
            var meshIndex = new MeshAssetIndex(view);
            meshIndex.UseActivePlugins(source.LoadOrder);
            meshIndex.RefreshArchives(token);

            progress?.Report(new SessionProgress(SessionStage.Rules, 0, database.Count));
            var resolver = BuildResolver(source, outfits);
            var distr = DistrIndex.Build(view).ToList();
            var files = distr.Select(entry => new SpidSourceFile(entry.FileName, ReadText(entry.AbsolutePath))).ToList();
            var people = database.Records.Where(npc => npc.IsHumanoid).ToList();
            var actors = people.Select(npc => new SessionActor(npc)).ToList();
            var wearCache = new Dictionary<(string, string), bool>();
            var byIdentity = outfits.Where(o => o.Chain is not null).ToDictionary(o => SpidParser.ParseFormRef(o.Id).IdentityKey, StringComparer.OrdinalIgnoreCase);
            bool CanWear(ISpidActor actor, SpidFormRef outfit)
            {
                if (actor is not SessionActor { Record.Race: { } race }) return true;
                var identity = resolver.Resolve(outfit)?.Identity.IdentityKey ?? outfit.IdentityKey;
                if (!byIdentity.TryGetValue(identity, out var entry) || !TryFormKey(race.Form, out var raceKey)) return true;
                if (wearCache.TryGetValue((race.Form, identity), out var known)) return known;
                var ok = entry.Chain!.AllArmor().All(armor => armor.Addons.Count == 0 || SafetyValidator.AddonsFor(armor, raceKey, raceLookup).Count > 0);
                return wearCache[(race.Form, identity)] = ok;
            }
            var spidOptions = options.Spid ?? SpidOptions.Default;
            var simulation = new SpidSimulator(spidOptions, resolver, CanWear).Simulate(files, actors);
            token.ThrowIfCancellationRequested();

            var providers = distr.ToDictionary(entry => entry.FileName, entry => PlainNames.ModOrGame(entry.Provider, entry.FileName), StringComparer.Ordinal);
            var sessionNpcs = new List<SessionNpc>(people.Count);
            for (var i = 0; i < people.Count; i++)
                sessionNpcs.Add(new SessionNpc(people[i], DressFrom(simulation.Actors[i], people[i], resolver, providers, byIdentity)));
            sessionNpcs.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
            Givers(outfits, sessionNpcs);

            var everyone = TargetsFor(people.Where(p => !p.IsChild && !p.IsChildRace && p.DefaultOutfit is not null && !p.Flags.HasFlag(NpcFlags.CharGenPreset)));
            // The default check is about the outfit itself; who to leave out (children, companions…) is the rule wizard's job.
            foreach (var outfit in outfits.Where(o => o.Chain is not null))
            {
                var report = SafetyValidator.Check(outfit.Chain!, everyone, new SafetyContext(raceLookup) { Meshes = meshIndex });
                outfit.Safety = report with { Findings = report.Findings.Where(f => !f.Rule.StartsWith("target.", StringComparison.Ordinal)).ToList() };
            }

            return new BuildState
            {
                Setup = candidate, Resolved = resolved, View = view, Fingerprint = fingerprint, Database = database, Corrections = userCorrections,
                Npcs = sessionNpcs, Outfits = outfits, Skipped = payload.Skipped, Distr = distr, Simulation = simulation, Resolver = resolver,
                Races = raceLookup, Meshes = meshIndex, ModCount = source.LoadOrder.Count, FromCache = fromCache,
                Files = files, People = people, Actors = actors, CanWear = CanWear, Providers = providers, ByIdentity = byIdentity, LoadOrder = source.LoadOrder.ToList()
            };
        }
        finally
        {
            foreach (var overlay in overlays) overlay.Dispose();
        }
    }

    private void Apply(BuildState state)
    {
        Setup = state.Setup; ResolvedSetup = state.Resolved; view = state.View; openFingerprint = state.Fingerprint;
        Database = state.Database; corrections = state.Corrections; Npcs = state.Npcs; Outfits = state.Outfits; Skipped = state.Skipped;
        DistributionFiles = state.Distr; Simulation = state.Simulation; Resolver = state.Resolver; races = state.Races; meshes = state.Meshes;
        opened = state; environment = null; legacyScan = null;
        OutputFolders = WearableDistributor.Builds.GameFolders.From(state.Resolved);
        ModCount = state.ModCount;
        byKey = state.Npcs.ToDictionary(n => n.Key);
        outfitsByIdentity = state.Outfits.ToDictionary(o => o.Id, StringComparer.OrdinalIgnoreCase);
        OutfitMods = state.Outfits.GroupBy(o => o.Mod, StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase)
            .Select(g => (g.Key, g.Count())).ToList();
        Categories = BuildCategories(state.Database);
    }

    private GameSetupCandidate OpenDemo()
    {
        var folder = DemoFolder;
        var manifest = Path.Combine(folder, DemoGameGenerator.ManifestName);
        if (!File.Exists(manifest) || !File.Exists(Path.Combine(folder, "Game", "Data", "Skyrim.esm"))) DemoGameGenerator.Create(folder);
        return GameSetupDiscovery.Validate(folder, probe, FileSystem.Current)
            ?? throw new InvalidOperationException("The demo game could not be opened: " + folder);
    }

    private static string ReadText(string path)
    {
        try { return File.ReadAllText(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ""; }
    }

    /// <summary>Plugins the scan could not use, from its diagnostics, mapped to their mods.</summary>
    internal static List<SkippedMod> SkippedFrom(IEnumerable<string> diagnostics, VirtualDataView view)
    {
        var result = new List<SkippedMod>();
        foreach (var line in diagnostics)
        {
            var prefix = new[] { "Cannot scan ", "Cannot read ", "Skipped unusable plugin records: " }.FirstOrDefault(p => line.StartsWith(p, StringComparison.Ordinal));
            if (prefix is null) continue;
            var rest = line[prefix.Length..];
            var colon = rest.IndexOf(": ", StringComparison.Ordinal);
            var plugin = colon < 0 ? rest : rest[..colon];
            if (result.Any(s => s.Plugin.Equals(plugin, StringComparison.OrdinalIgnoreCase))) continue;
            result.Add(new SkippedMod(PlainNames.ModOrGame(view.Resolve(plugin)?.Provider ?? "", plugin), plugin, colon < 0 ? "" : rest[(colon + 2)..]));
        }
        return result;
    }

    /// <summary>JSON gives back case-sensitive dictionaries; the scanner's keys must match in any case.</summary>
    private static NpcSourceData Normalize(NpcSourceData source) => new()
    {
        LoadOrder = source.LoadOrder,
        Npcs = new(source.Npcs, StringComparer.OrdinalIgnoreCase), LeveledNpcs = new(source.LeveledNpcs, StringComparer.OrdinalIgnoreCase),
        Races = new(source.Races, StringComparer.OrdinalIgnoreCase), Forms = new(source.Forms, StringComparer.OrdinalIgnoreCase),
        VendorFactions = new(source.VendorFactions, StringComparer.OrdinalIgnoreCase), PlacedCounts = new(source.PlacedCounts, StringComparer.OrdinalIgnoreCase),
        QuestReferenced = new(source.QuestReferenced, StringComparer.OrdinalIgnoreCase)
    };

    private sealed class ScanProgressAdapter(IProgress<SessionProgress>? target) : IProgress<ScanProgress>
    {
        public void Report(ScanProgress value)
        {
            if (target is null || value.Total == 0) return;
            target.Report(new SessionProgress(SessionStage.Reading, value.Completed, value.Total, value.CurrentPlugin));
        }
    }

    // ------------------------------------------------------------------ catalog

    private static List<OutfitEntry> BuildCatalog(IReadOnlyList<ISkyrimModDisposableGetter> overlays, OutfitChainResolver chains, Func<string, string> modOf, CancellationToken token)
    {
        var result = new List<OutfitEntry>();
        foreach (var mod in overlays)
        {
            token.ThrowIfCancellationRequested();
            var plugin = mod.ModKey.FileName.String;
            if (WearableFilterService.IsOfficialContent(plugin) || NpcDatabase.IsOfficialPlugin(plugin)) continue;
            var inOutfits = new HashSet<FormKey>();
            foreach (var outfit in mod.Outfits)
            {
                if (outfit.IsDeleted || !outfit.FormKey.ModKey.Equals(mod.ModKey)) continue;
                var chain = chains.Resolve(outfit.FormKey);
                if (chain is null) continue;
                var armor = chain.AllArmor().ToList();
                inOutfits.UnionWith(armor.Select(a => a.Source.Key));
                // Outfits have only an internal name; the plain one is used in every safety sentence too.
                var name = PlainNames.FromEditorId(outfit.EditorID ?? "") is { Length: > 0 } plain ? plain : Loc.F($"Outfit from {modOf(plugin)}");
                result.Add(new OutfitEntry
                {
                    Id = NpcSourceData.Form(outfit.FormKey), Kind = OutfitKind.Outfit, Name = name,
                    EditorId = outfit.EditorID ?? "", Plugin = plugin, Mod = modOf(plugin), Sex = SexOf(armor), PieceNames = armor.Select(a => a.DisplayName).ToList(),
                    Chain = chain with { Name = name }
                });
            }
            // Pieces no outfit of this mod uses become one "loose pieces" set, so nothing the mod adds is hidden.
            var loose = mod.Armors.Where(a => !a.IsDeleted && a.FormKey.ModKey.Equals(mod.ModKey) && !inOutfits.Contains(a.FormKey)
                    && !a.MajorFlags.HasFlag(Armor.MajorFlag.NonPlayable) && a.Name?.String is { Length: > 0 })
                .Select(a => chains.Armor(a.FormKey)).OfType<ArmorNode>().ToList();
            if (loose.Count > 0)
            {
                var first = loose[0].Source;
                var chain = new OutfitChain(first with { EditorId = "" }, Loc.F($"Separate pieces from {modOf(plugin)}"), loose, new Dictionary<string, IReadOnlyList<string>>());
                result.Add(new OutfitEntry
                {
                    Id = "set:" + plugin, Kind = OutfitKind.ArmorSet, Name = chain.Name, Plugin = plugin, Mod = modOf(plugin), Sex = SexOf(loose),
                    PieceNames = loose.Select(a => a.DisplayName).ToList(), Chain = chain
                });
            }
        }
        return result.OrderBy(o => o.Mod, StringComparer.CurrentCultureIgnoreCase).ThenBy(o => o.Kind).ThenBy(o => o.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Women only when any piece has a model for women but none for men; a men-only model is still worn by women.</summary>
    private static SexSupport SexOf(IEnumerable<ArmorNode> pieces) =>
        pieces.Any(piece => piece.Addons.Any(addon => addon.HasFemaleModel && !addon.HasMaleModel)) ? SexSupport.WomenOnly : SexSupport.Both;

    /// <summary>Copies every race (and its armour-race chain and skin) out of the load order, so checks work after the plugins are closed.</summary>
    private static IRaceLookup SnapshotRaces(NpcSourceData source, OutfitChainResolver chains)
    {
        var lookup = new SnapshotRaceLookup();
        var pending = new Queue<FormKey>();
        foreach (var form in source.Races.Keys) if (TryFormKey(form, out var key)) pending.Enqueue(key);
        while (pending.TryDequeue(out var key))
        {
            if (lookup.RaceNodes.ContainsKey(key)) continue;
            var node = chains.Race(key);
            // Races without a display name would show their internal name in safety sentences.
            if (node is { Name.Length: 0 } && node.Source.EditorId.Length > 0)
                node = node with { Name = PlainNames.FromEditorId(node.Source.EditorId.Replace("Race", " ", StringComparison.Ordinal)).Trim() };
            lookup.RaceNodes[key] = node;
            if (node?.ArmorRace is { } armorRace) pending.Enqueue(armorRace);
            if (node?.Skin is { } skin && !lookup.ArmorNodes.ContainsKey(skin)) lookup.ArmorNodes[skin] = chains.Armor(skin);
        }
        return lookup;
    }

    private sealed class SnapshotRaceLookup : IRaceLookup
    {
        public Dictionary<FormKey, RaceNode?> RaceNodes { get; } = [];
        public Dictionary<FormKey, ArmorNode?> ArmorNodes { get; } = [];
        public RaceNode? Race(FormKey key) => RaceNodes.GetValueOrDefault(key);
        public ArmorNode? Armor(FormKey key) => ArmorNodes.GetValueOrDefault(key);
    }

    private static DictionaryFormResolver BuildResolver(NpcSourceData source, IReadOnlyList<OutfitEntry> outfits)
    {
        var resolver = new DictionaryFormResolver();
        static string? Id(string editorId) => editorId.Length > 0 ? editorId : null;
        foreach (var (form, npc) in source.Npcs) resolver.Add(SpidFormKind.Npc, Id(npc.EditorId), SpidParser.ParseFormRef(form), npc.Name.Length > 0 ? npc.Name : npc.EditorId);
        foreach (var (form, race) in source.Races) resolver.Add(SpidFormKind.Race, Id(race.EditorId), SpidParser.ParseFormRef(form), race.EditorId);
        foreach (var (form, raw) in source.Forms)
        {
            if (!Enum.TryParse<SpidFormKind>(raw.Kind, true, out var kind)) continue;
            var name = kind == SpidFormKind.Outfit ? PlainNames.FromEditorId(raw.EditorId) : raw.EditorId;
            resolver.Add(kind, Id(raw.EditorId), SpidParser.ParseFormRef(form), name);
        }
        foreach (var outfit in outfits.Where(o => o.Chain is not null))
        {
            foreach (var node in OutfitChain.Walk(outfit.Chain!.Items))
                if (node is ArmorNode armor) resolver.Add(SpidFormKind.Armor, Id(armor.Source.EditorId), FormRef(armor.Source.Key), armor.DisplayName);
                else if (node is LeveledNode list) resolver.Add(SpidFormKind.LeveledItem, Id(list.Source.EditorId), FormRef(list.Source.Key), list.DisplayName);
            if (outfit.Kind == OutfitKind.Outfit) resolver.Add(SpidFormKind.Outfit, Id(outfit.EditorId), SpidParser.ParseFormRef(outfit.Id), outfit.Name);
        }
        return resolver;
    }

    private static SpidFormRef FormRef(FormKey key) => SpidFormRef.FormId(key.ID, key.ModKey.FileName);

    internal static bool TryFormKey(string form, out FormKey key)
    {
        key = FormKey.Null;
        var parsed = SpidParser.ParseFormRef(form);
        if (parsed.Kind != SpidFormRefKind.FormIdPlugin) return false;
        key = new FormKey(ModKey.FromFileName(parsed.Plugin), parsed.LocalId);
        return true;
    }

    // ------------------------------------------------------------------ dress

    private static CurrentDress DressFrom(SpidActorResult result, NpcRecord npc, IFormResolver resolver, IReadOnlyDictionary<string, string> providers,
        IReadOnlyDictionary<string, OutfitEntry> byIdentity)
    {
        string? CatalogId(SpidFormRef? outfit) => outfit is null ? null
            : byIdentity.TryGetValue(resolver.Resolve(outfit)?.Identity.IdentityKey ?? outfit.IdentityKey, out var entry) ? entry.Id : null;
        string NameOf(SpidFormRef outfit) => resolver.Resolve(outfit)?.DisplayName is { Length: > 0 } shown ? shown : PlainNames.FromEditorId(outfit.Text);
        var everyday = npc.DefaultOutfit is { } own ? (own.EditorId.Length > 0 ? PlainNames.FromEditorId(own.EditorId) : own.Form) : null;
        var rules = result.OutfitLines.Select(c => new DressRule(NameOf(c.Line.Target), CatalogId(c.Line.Target), c.Chance, c.WinProbability,
            providers.GetValueOrDefault(c.Line.SourceFile, Path.GetFileNameWithoutExtension(c.Line.SourceFile)), c.CanWear,
            c.Line.SourceFile, c.Line.LineNumber, c.Line.RawText)).ToList();
        var outcomes = result.Outcomes.Select(o => o.IsOriginal
            ? new DressOutcome(everyday ?? Loc.T("what they have now"), o.Probability, true, null)
            : new DressOutcome(NameOf(o.Outfit!), o.Probability, false, CatalogId(o.Outfit))).ToList();
        var mostLikely = outcomes.OrderByDescending(o => o.Probability).ThenBy(o => o.KeepsOwn).First();
        var name = npc.DisplayName;
        var plain = new List<string>();
        if (everyday is null) plain.Add(Loc.F($"{name} has no everyday outfit, so rules can't change what they wear."));
        else if (rules.Count == 0) plain.Add(Loc.F($"No rule gives {name} an outfit, so they keep their everyday clothes."));
        foreach (var rule in rules)
        {
            if (everyday is null) continue;
            if (!rule.CanWear) plain.Add(Loc.F($"A rule from {rule.ProvidingMod} would give {rule.OutfitName}, but it has no model for {name}'s race, so the rule is skipped."));
            else if (rule.WinProbability <= 0 && rule.Chance > 0) plain.Add(Loc.F($"A rule from {rule.ProvidingMod} for {rule.OutfitName} is never used: an earlier rule always applies first."));
            else if (rule.WinProbability > 0) plain.Add(Loc.F($"A rule from {rule.ProvidingMod} gives {rule.OutfitName} {AboutOutOf100(rule.WinProbability)}."));
        }
        if (everyday is not null && rules.Any(r => r.Applies)) plain.Add(Loc.F($"Keeps their everyday clothes {AboutOutOf100(result.KeepOriginalProbability)}."));
        return new CurrentDress(everyday, npc.DefaultOutfit?.EditorId, rules, mostLikely, outcomes, plain, result.Explanations);
    }

    /// <summary>"about 40 of 100 times" (natural frequencies, 05 §5.1). Never a bare percentage.</summary>
    public static string AboutOutOf100(double probability)
    {
        var n = (int)Math.Round(probability * 100, MidpointRounding.AwayFromZero);
        return n >= 100 ? Loc.T("every time") : n <= 0 ? Loc.T("almost never") : Loc.F($"about {n} of 100 times");
    }

    private static void Givers(IReadOnlyList<OutfitEntry> outfits, IReadOnlyList<SessionNpc> npcs)
    {
        var byId = outfits.ToDictionary(o => o.Id, StringComparer.OrdinalIgnoreCase);
        var wearers = new Dictionary<string, List<(SessionNpc Npc, double P, string Mod)>>(StringComparer.OrdinalIgnoreCase);
        foreach (var npc in npcs)
            foreach (var rule in npc.Dress.Rules.Where(r => r.Applies && r.OutfitId is not null))
                (wearers.TryGetValue(rule.OutfitId!, out var list) ? list : wearers[rule.OutfitId!] = []).Add((npc, rule.WinProbability, rule.ProvidingMod));
        foreach (var (id, list) in wearers)
        {
            if (!byId.TryGetValue(id, out var outfit)) continue;
            outfit.Wearers = list.Select(w => w.Npc.Key).Distinct().ToList();
            outfit.GivenBy = list.GroupBy(w => (w.Npc.Record.CategoryId, w.Mod))
                .Select(g => new OutfitGiver(g.Key.CategoryId, CategoryName(g.Key.CategoryId), g.Select(w => w.Npc.Key).Distinct().Count(), g.Average(w => w.P), g.Key.Mod))
                .OrderByDescending(g => g.People).ThenBy(g => g.GroupName, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
    }

    // ------------------------------------------------------------------ categories

    private static List<CategoryCount> BuildCategories(NpcDatabase database)
    {
        var counts = database.CountByCategory();
        var tree = TaxonomyTree.Default;
        var result = new List<CategoryCount>();
        foreach (var group in tree.Groups)
        {
            if (group.Id == TaxonomyTree.UncategorizedGroupId) continue;
            var leaves = group.Children.Where(leaf => counts.GetValueOrDefault(leaf.Id) > 0)
                .Select(leaf => new CategoryCount(leaf.Id, leaf.DisplayName, counts[leaf.Id], [])).ToList();
            if (leaves.Count > 0) result.Add(new CategoryCount(group.Id, group.DisplayName, counts.GetValueOrDefault(group.Id), leaves));
        }
        var uncategorized = TaxonomyTree.UncategorizedNodes(database).Select(node => new CategoryCount(node.Id, node.DisplayName, counts.GetValueOrDefault(node.Id), [])).ToList();
        if (uncategorized.Count > 0)
            result.Add(new CategoryCount(TaxonomyTree.UncategorizedGroupId, tree.Find(TaxonomyTree.UncategorizedGroupId)!.DisplayName, uncategorized.Sum(n => n.Count), uncategorized));
        return result;
    }
}

/// <summary>Builds one <see cref="SafetyTarget"/>; keeps <see cref="GameSession.TargetsFor"/> readable.</summary>
internal readonly record struct SafetySetup(TargetSex Sex, FormKey Race, string Label, int Count, bool Child, bool HasOutfit, bool Essential, bool Follower, string RaceForm)
{
    public SafetyTarget Target => new($"{RaceForm}|{Sex}|{(Child ? "child" : "adult")}|{(HasOutfit ? "outfit" : "none")}", $"{Label} ({Sex})", Race, Sex, Count)
    {
        IsChild = Child, HasDefaultOutfit = HasOutfit, IsEssential = Essential, IsFollower = Follower
    };
}
