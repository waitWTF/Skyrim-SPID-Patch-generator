namespace WearableDistributor;

/// <summary>
/// Finds every plausible Skyrim SE/AE setup on this host (03 §6.1) without writing anything:
/// MO2 portable and global instances (with <c>CurrentInstance</c> from the registry or a Wine <c>user.reg</c>),
/// Vortex deployments, Steam/GOG/Epic installs, and all of these inside Wine prefixes
/// (CrossOver, Whisky, Proton, Lutris, Bottles, Heroic, NaK, plain Wine).
/// Results are scored and sorted, best first. A manual override is <see cref="Validate"/>.
/// </summary>
public static class GameSetupDiscovery
{
    /// <summary>When the best two usable candidates are closer than this, the UI should ask the user to choose.</summary>
    public const int ChoiceThreshold = 15;

    private const string Mo2RegistryKey = @"Software\Mod Organizer Team\Mod Organizer";
    private const int PortableSearchBudget = 4000;
    private static readonly HashSet<string> SkipWhileSearching = new(["windows", "AppData", "Application Data", "Local Settings", "Microsoft", "Common Files",
        "Windows NT", "Internet Explorer", "Windows Media Player", "steamapps", "Data", "mods", "profiles", "overwrite", "downloads", "webcache",
        "meshes", "textures", "node_modules", ".git", "Library", "$Recycle.Bin", "System Volume Information", "ProgramData"], StringComparer.OrdinalIgnoreCase);

    /// <summary>One place to look: a Wine prefix, or the native host (prefix null).</summary>
    private sealed record SearchContext(WinePrefix? Prefix, IReadOnlyList<string> LocalAppData, string? CurrentInstance);

    public static IReadOnlyList<GameSetupCandidate> Discover(IPlatformProbe probe, IFileSystem fileSystem)
    {
        var host = probe.Kind;
        var contexts = new List<SearchContext>();
        if (host == PlatformKind.Windows)
        {
            var current = probe.ReadRegistryString(@"HKEY_CURRENT_USER\" + Mo2RegistryKey, "CurrentInstance");
            contexts.Add(new SearchContext(null, probe.WindowsLocalAppData is { Length: > 0 } local ? [local] : [], current));
        }
        foreach (var prefix in FindPrefixes(probe, fileSystem))
            contexts.Add(new SearchContext(prefix, prefix.LocalAppDataFolders(fileSystem),
                WineRegistryFile.ReadString(fileSystem, prefix.UserRegistry, Mo2RegistryKey, "CurrentInstance")));

        var mo2 = new List<(Mo2Instance Instance, SearchContext Context, bool Current)>();
        var seenIni = new HashSet<string>(PathComparer(host));
        var games = new Dictionary<string, SearchContext?>(PathComparer(host));

        foreach (var context in contexts)
        {
            // Global instances: <LocalAppData>/ModOrganizer/<instance>/ModOrganizer.ini
            foreach (var local in context.LocalAppData)
            {
                if (fileSystem.ResolveCaseInsensitive(local, "ModOrganizer") is not { } instances) continue;
                foreach (var folder in fileSystem.List(instances).Where(entry => entry.IsDirectory).Take(100))
                    if (fileSystem.ResolveCaseInsensitive(folder.FullPath, "ModOrganizer.ini") is { } ini && fileSystem.FileExists(ini) && seenIni.Add(Path.GetFullPath(ini))
                        && Mo2Instance.Load(ini, false, context.Prefix, fileSystem, host) is { } instance)
                        mo2.Add((instance, context, context.CurrentInstance is { } name && name.Equals(folder.Name, StringComparison.OrdinalIgnoreCase)));
            }
            // Portable instances inside the prefix (or on fixed drives natively).
            var searchRoots = context.Prefix is { } p ? [p.DriveC] : probe.FixedDriveRoots();
            foreach (var ini in FindPortableIni(searchRoots, context.Prefix is null ? 3 : 4, fileSystem))
                if (seenIni.Add(Path.GetFullPath(ini)) && Mo2Instance.Load(ini, true, context.Prefix, fileSystem, host) is { } instance)
                    mo2.Add((instance, context, false));
            // Steam inside the prefix, then GOG / Epic default folders.
            if (context.Prefix is { } prefix)
            {
                foreach (var steam in new[] { "Program Files (x86)/Steam", "Program Files/Steam" })
                    if (fileSystem.ResolveCaseInsensitive(prefix.DriveC, steam) is { } steamRoot)
                        foreach (var game in SteamGameRoots(steamRoot, prefix, fileSystem, host)) games.TryAdd(game, context);
                foreach (var store in new[] { "GOG Games", "Program Files (x86)/GOG Galaxy/Games", "Program Files/GOG Galaxy/Games", "Program Files/Epic Games", "Program Files (x86)/Epic Games" })
                    if (fileSystem.ResolveCaseInsensitive(prefix.DriveC, store) is { } storeRoot)
                        foreach (var folder in fileSystem.List(storeRoot).Where(entry => entry.IsDirectory)) games.TryAdd(folder.FullPath, context);
            }
        }

        // Native host: Steam libraries (Linux games run through Proton prefix 489830), registry install paths.
        foreach (var steamRoot in HostSteamRoots(probe, fileSystem))
            foreach (var game in SteamGameRoots(steamRoot, null, fileSystem, host))
            {
                var library = Path.GetFullPath(Path.Combine(game, "..", "..", ".."));
                var pfx = fileSystem.ResolveCaseInsensitive(library, $"steamapps/compatdata/{GameRootInspector.SteamAppId}/pfx");
                var context = pfx is null ? contexts.FirstOrDefault(c => c.Prefix is null)
                    : contexts.FirstOrDefault(c => c.Prefix is { } x && PathComparer(host).Equals(Path.GetFullPath(x.Root), Path.GetFullPath(pfx)));
                games.TryAdd(game, context);
            }
        if (host == PlatformKind.Windows)
            foreach (var (key, value) in new[] { (@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Bethesda Softworks\Skyrim Special Edition", "Installed Path"),
                (@"HKEY_LOCAL_MACHINE\SOFTWARE\Bethesda Softworks\Skyrim Special Edition", "Installed Path"), (@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\GOG.com\Games\1711230643", "path") })
                if (probe.ReadRegistryString(key, value) is { Length: > 0 } installed) games.TryAdd(installed.TrimEnd('\\', '/'), contexts.FirstOrDefault());
        // Folders the app already knows (saved Data, its own folder): portable MO2 above them, or a game root.
        foreach (var origin in probe.ContextFolders)
            foreach (var folder in Ancestors(origin, 6))
            {
                if (fileSystem.ResolveCaseInsensitive(folder, "ModOrganizer.ini") is { } ini && fileSystem.FileExists(ini) && seenIni.Add(Path.GetFullPath(ini))
                    && Mo2Instance.Load(ini, true, null, fileSystem, host) is { } instance)
                    mo2.Add((instance, contexts.FirstOrDefault(c => c.Prefix is { } p && IsBelow(folder, p.Root)) ?? new SearchContext(null, [], null), false));
                if (GameRootInspector.GameRootFor(folder, fileSystem) is { } root) games.TryAdd(root, null);
            }
        if (host == PlatformKind.Linux)
            foreach (var native in NativeMo2Folders(probe, fileSystem))
                if (seenIni.Add(Path.GetFullPath(native)) && Mo2Instance.Load(native, true, null, fileSystem, host) is { } instance)
                    mo2.Add((instance, new SearchContext(null, [], null), false));

        var candidates = new List<GameSetupCandidate>();
        foreach (var (instance, context, current) in mo2)
            if (instance.IsSkyrimSpecialEdition && FromMo2(instance, context.Prefix, current, fileSystem, probe.UtcNow) is { } candidate)
                candidates.Add(candidate);
        foreach (var (root, context) in games)
            if (FromGameRoot(root, context, fileSystem, probe.UtcNow, GameSetupKind.PlainData) is { } candidate) candidates.Add(candidate);
        return Rank(candidates, host);
    }

    /// <summary>True when the user should pick between the top two (scores too close).</summary>
    public static bool NeedsUserChoice(IReadOnlyList<GameSetupCandidate> ranked)
    {
        var usable = ranked.Where(c => c.IsUsable).Take(2).ToList();
        return usable.Count == 2 && usable[0].Score - usable[1].Score < ChoiceThreshold;
    }

    /// <summary>
    /// The user's own choice always wins. Accepts a Data folder, a game folder, an MO2 instance folder or its
    /// <c>ModOrganizer.ini</c>. Returns null when nothing usable is there.
    /// </summary>
    public static GameSetupCandidate? Validate(string path, IPlatformProbe probe, IFileSystem fileSystem)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        var full = Path.GetFullPath(path);
        var ini = fileSystem.FileExists(full) && Path.GetFileName(full).Equals("ModOrganizer.ini", StringComparison.OrdinalIgnoreCase) ? full
            : fileSystem.ResolveCaseInsensitive(full, "ModOrganizer.ini") is { } found && fileSystem.FileExists(found) ? found : null;
        if (ini is not null && Mo2Instance.Load(ini, true, null, fileSystem, probe.Kind) is { } instance && FromMo2(instance, instance.Prefix, false, fileSystem, probe.UtcNow) is { } mo2)
            return mo2;
        if (GameRootInspector.GameRootFor(full, fileSystem) is { } root)
        {
            var prefix = WinePrefix.Containing(fileSystem, root);
            var context = new SearchContext(prefix, prefix?.LocalAppDataFolders(fileSystem) ?? (probe.Kind == PlatformKind.Windows ? [probe.WindowsLocalAppData] : []), null);
            return FromGameRoot(root, context, fileSystem, probe.UtcNow, GameSetupKind.Manual) is { } manual ? manual : null;
        }
        // A copied Data folder without the game root: usable when Skyrim.esm is there.
        if (fileSystem.ResolveCaseInsensitive(full, "Skyrim.esm") is { } esm && fileSystem.FileExists(esm))
            return new GameSetupCandidate { Kind = GameSetupKind.Manual, Label = "Chosen Data folder", DataPath = full, GameRoot = Path.GetDirectoryName(full) ?? "", Score = 50 };
        return null;
    }

    /// <summary>A candidate for a generated demo game (WS3 demo generator).</summary>
    public static GameSetupCandidate Demo(string dataPath, string pluginsTxt = "")
        => new() { Kind = GameSetupKind.Demo, Label = "Demo game · sample mods, nothing installed", DataPath = dataPath, GameRoot = Path.GetDirectoryName(dataPath) ?? "", PluginsTxt = pluginsTxt };


    // ---------- candidates ----------

    private static GameSetupCandidate? FromMo2(Mo2Instance instance, WinePrefix? prefix, bool current, IFileSystem fileSystem, DateTime now)
    {
        var info = instance.GameRoot is { } root ? GameRootInspector.Inspect(root, fileSystem) : null;
        var modList = instance.ReadModList(fileSystem);
        var enabled = Mo2ModList.EnabledAscending(modList).ToList();
        var kind = instance.IsPortable ? GameSetupKind.MO2Portable : GameSetupKind.MO2Instance;
        var name = instance.IsPortable ? "Mod Organizer 2" : $"Mod Organizer 2 ({instance.InstanceName})";
        var label = $"{name} · profile {(instance.ProfileName.Length == 0 ? "?" : instance.ProfileName)} · {enabled.Count} mod{(enabled.Count == 1 ? "" : "s")}";
        var modified = LatestWrite(fileSystem, instance.ModListPath, instance.PluginsTxtPath);
        var candidate = new GameSetupCandidate
        {
            Kind = kind, Label = label, Location = prefix?.Label ?? "", DataPath = info?.DataPath ?? (instance.GameRoot is { } r ? Path.Combine(r, "Data") : ""),
            GameRoot = instance.GameRoot ?? "", ProfilePath = instance.ProfileDirectory,
            PluginsTxt = fileSystem.FileExists(instance.PluginsTxtPath) ? instance.PluginsTxtPath : "", Store = info?.Store ?? GameStore.Unknown,
            IsUsable = info?.IsUsable == true, ModCount = enabled.Count, LastModifiedUtc = modified,
            Mo2IniPath = instance.IniPath, Mo2ModsPath = instance.ModsDirectory, Mo2OverwritePath = instance.OverwriteDirectory,
            Mo2ProfileName = instance.ProfileName, Mo2Profiles = instance.Profiles, IsCurrentMo2Instance = current, PrefixPath = prefix?.Root ?? "", Mo2 = instance
        };
        candidate.Evidence.Add($"Found ModOrganizer.ini at {instance.IniPath}");
        if (instance.GameRoot is { } game) candidate.Evidence.Add($"Game folder: {game}");
        if (current) candidate.Evidence.Add("This is the instance MO2 opens by default.");
        candidate.Evidence.AddRange(instance.Evidence);
        candidate.Warnings.AddRange(instance.Warnings);
        // SPID can come from any enabled mod, not just the real Data folder.
        var spid = info?.HasSpid == true || enabled.Any(mod => fileSystem.ResolveCaseInsensitive(instance.ModsDirectory, mod.Name + "/" + GameRootInspector.SpidDll) is { } dll && fileSystem.FileExists(dll))
            || fileSystem.ResolveCaseInsensitive(instance.OverwriteDirectory, GameRootInspector.SpidDll) is { } o && fileSystem.FileExists(o);
        AddGameNotes(candidate, info, spid, now);
        candidate.Score = Score(candidate, info, instance, spid, now);
        return candidate;
    }

    private static GameSetupCandidate? FromGameRoot(string root, SearchContext? context, IFileSystem fileSystem, DateTime now, GameSetupKind kind)
    {
        if (!fileSystem.DirectoryExists(root)) return null;
        var info = GameRootInspector.Inspect(root, fileSystem);
        if (!info.HasMasterFile) return null;
        var manifest = info.DataPath is { } data ? VortexDeployment.Find(fileSystem, data) : null;
        var deployment = manifest is null ? null : VortexDeployment.Load(fileSystem, manifest);
        var plugins = (context?.LocalAppData ?? []).Select(local => fileSystem.ResolveCaseInsensitive(local, info.AppDataFolderName + "/plugins.txt"))
            .FirstOrDefault(path => path is not null && fileSystem.FileExists(path)) ?? "";
        var isVortex = deployment is not null && kind != GameSetupKind.Manual;
        var store = info.Store == GameStore.Unknown ? "" : " · " + StoreName(info.Store);
        var label = kind == GameSetupKind.Manual ? "Chosen game folder" + store
            : isVortex ? $"Vortex · {deployment!.ModCount} deployed mod{(deployment.ModCount == 1 ? "" : "s")}{store}"
            : $"Skyrim Special Edition{store} · no mod manager";
        var candidate = new GameSetupCandidate
        {
            Kind = isVortex ? GameSetupKind.Vortex : kind, Label = label, Location = context?.Prefix?.Label ?? "", DataPath = info.DataPath!, GameRoot = root,
            PluginsTxt = plugins, Store = info.Store, IsUsable = info.IsUsable, ModCount = deployment?.ModCount ?? 0,
            LastModifiedUtc = LatestWrite(fileSystem, plugins, manifest ?? ""), VortexManifestPath = manifest ?? "", PrefixPath = context?.Prefix?.Root ?? ""
        };
        candidate.Evidence.Add($"Game folder: {root}");
        if (deployment is not null) candidate.Evidence.Add($"Vortex deployment manifest lists {deployment.Files.Count} files.");
        if (deployment is { IsSkyrimSpecialEdition: false }) candidate.Warnings.Add($"The Vortex manifest is for \"{deployment.GameId}\", not Skyrim Special Edition.");
        if (plugins.Length > 0) candidate.Evidence.Add($"Active plugin list: {plugins}");
        AddGameNotes(candidate, info, info.HasSpid, now);
        candidate.Score = Score(candidate, info, null, info.HasSpid, now, deployment);
        return candidate;
    }

    private static void AddGameNotes(GameSetupCandidate candidate, GameRootInfo? info, bool spid, DateTime now)
    {
        if (info is null) return;
        if (!info.HasExecutable) candidate.Warnings.Add("SkyrimSE.exe is not next to the Data folder. This looks like a copied folder.");
        if (info.Store == GameStore.MicrosoftStore) candidate.Warnings.Add("Microsoft Store / Game Pass version: SKSE does not work with it, so SPID files have no effect.");
        if (info.IsEnderal) candidate.Warnings.Add("This is Enderal, not Skyrim Special Edition.");
        if (info.IsOtherSkyrim) candidate.Warnings.Add("This is Skyrim VR or the original Skyrim (LE), not Skyrim Special Edition.");
        if (info.HasSkse) candidate.Evidence.Add("SKSE is installed.");
        else if (info.HasExecutable) candidate.Warnings.Add("SKSE (skse64_loader.exe) was not found. SPID needs SKSE.");
        if (spid) candidate.Evidence.Add("SPID is installed.");
        else candidate.Warnings.Add("SPID (po3_SpellPerkItemDistributor.dll) was not found. Install it so the generated files take effect.");
        if (candidate.LastModifiedUtc is { } changed) candidate.Evidence.Add($"Load order last changed {Age(now - changed)}.");
    }

    // ---------- scoring (03 §6.1) ----------

    private static int Score(GameSetupCandidate candidate, GameRootInfo? info, Mo2Instance? mo2 = null, bool spid = false, DateTime? now = null, VortexDeployment? vortex = null)
    {
        var score = 0;
        if (info?.IsValid == true) score += 50;
        else if (info?.IsUsable == true) score += 35; // copied Data folder without the exe
        if (mo2 is not null && mo2.GameName.Contains("Skyrim Special Edition", StringComparison.OrdinalIgnoreCase) && info?.IsValid == true) score += 30;
        if (candidate.IsCurrentMo2Instance) score += 20;
        if (vortex is { IsSkyrimSpecialEdition: true } && vortex.GameId.Length > 0) score += 15;
        if (info?.HasSkse == true) score += 10;
        if (spid) score += 10;
        if (candidate.LastModifiedUtc is { } changed && now is { } at)
            score += (int)Math.Round(10 * Math.Clamp(1 - (at - changed).TotalDays / 90, 0, 1));
        if (info?.Store == GameStore.MicrosoftStore) score -= 40;
        if (info is { IsEnderal: true } or { IsOtherSkyrim: true }) score -= 100;
        return score;
    }

    private static IReadOnlyList<GameSetupCandidate> Rank(List<GameSetupCandidate> candidates, PlatformKind host)
    {
        var comparer = PathComparer(host);
        // An MO2 setup absorbs the plain game candidate for the same game folder.
        var managed = candidates.Where(c => c.IsMo2 && c.GameRoot.Length > 0).Select(c => Path.GetFullPath(c.GameRoot)).ToHashSet(comparer);
        foreach (var plain in candidates.Where(c => c.Kind == GameSetupKind.PlainData && managed.Contains(Path.GetFullPath(c.GameRoot))).ToList())
        {
            candidates.Remove(plain);
            foreach (var owner in candidates.Where(c => c.IsMo2 && comparer.Equals(Path.GetFullPath(c.GameRoot), Path.GetFullPath(plain.GameRoot))))
                owner.Evidence.Add("The game folder was also found directly" + (plain.Location.Length > 0 ? " in " + plain.Location : "") + ".");
        }
        return candidates.GroupBy(c => c.Id, comparer).Select(group => group.OrderByDescending(c => c.Score).First())
            .OrderByDescending(c => c.IsUsable).ThenByDescending(c => c.Score).ThenBy(c => c.Label, StringComparer.OrdinalIgnoreCase).ToList();
    }

    // ---------- probes ----------

    /// <summary>Every Wine/Proton prefix this host is known to use (03 §5.1, §5.2).</summary>
    public static IReadOnlyList<WinePrefix> FindPrefixes(IPlatformProbe probe, IFileSystem fileSystem)
    {
        var home = probe.HomeDirectory;
        var found = new List<WinePrefix>();
        void AddChildren(string parent, WineRunner runner, string? below = null)
        {
            foreach (var entry in fileSystem.List(parent).Where(e => e.IsDirectory))
            {
                var root = below is null ? entry.FullPath : fileSystem.ResolveCaseInsensitive(entry.FullPath, below);
                if (root is not null && WinePrefix.IsPrefix(fileSystem, root)) found.Add(new WinePrefix(root, runner, entry.Name));
            }
        }
        void AddOne(string? root, WineRunner runner, string name)
        {
            if (!string.IsNullOrWhiteSpace(root) && WinePrefix.IsPrefix(fileSystem, root)) found.Add(new WinePrefix(root, runner, name));
        }
        switch (probe.Kind)
        {
            case PlatformKind.MacOS:
                AddChildren(Path.Combine(home, "Library", "Application Support", "CrossOver", "Bottles"), WineRunner.CrossOver);
                foreach (var bundle in new[] { "com.isaacmarovitz.Whisky", "com.franke.Whisky" })
                    AddChildren(Path.Combine(home, "Library", "Containers", bundle, "Bottles"), WineRunner.Whisky);
                foreach (var wineskin in new[] { Path.Combine(home, "Applications", "Wineskin"), Path.Combine(home, "Wineskin") })
                    AddChildren(wineskin, WineRunner.Wineskin, "Contents/SharedSupport/prefix");
                break;
            case PlatformKind.Linux:
                foreach (var steam in HostSteamRoots(probe, fileSystem))
                    foreach (var library in Libraries(steam, null, fileSystem, PlatformKind.Linux).Prepend(steam))
                        if (fileSystem.ResolveCaseInsensitive(library, "steamapps/compatdata") is { } compat)
                            foreach (var entry in fileSystem.List(compat).Where(e => e.IsDirectory))
                                if (fileSystem.ResolveCaseInsensitive(entry.FullPath, "pfx") is { } pfx && WinePrefix.IsPrefix(fileSystem, pfx))
                                    found.Add(new WinePrefix(pfx, WineRunner.Proton, entry.Name == GameRootInspector.SteamAppId ? "489830 (Skyrim SE)" : entry.Name));
                foreach (var yml in fileSystem.List(Path.Combine(home, ".config", "lutris", "games")).Where(e => !e.IsDirectory && e.Name.EndsWith(".yml", StringComparison.OrdinalIgnoreCase)))
                    if (fileSystem.TryReadText(yml.FullPath) is { } text)
                        foreach (var line in text.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("prefix:", StringComparison.Ordinal)))
                            AddOne(line[7..].Trim().Trim('"', '\'').Replace("~", home), WineRunner.Lutris, Path.GetFileNameWithoutExtension(yml.Name));
                AddChildren(Path.Combine(home, "Games"), WineRunner.Lutris);
                AddChildren(Path.Combine(home, ".local", "share", "bottles", "bottles"), WineRunner.Bottles);
                AddChildren(Path.Combine(home, ".var", "app", "com.usebottles.bottles", "data", "bottles", "bottles"), WineRunner.Bottles);
                AddChildren(Path.Combine(home, "Games", "Heroic", "Prefixes"), WineRunner.Heroic);
                // NaK keeps its own prefixes (folder names unverified); most NaK setups are Steam compatdata prefixes found above.
                AddChildren(Path.Combine(home, "NaK", "Prefixes"), WineRunner.NaK);
                AddChildren(Path.Combine(home, "NaK", "Prefixes"), WineRunner.NaK, "pfx");
                break;
        }
        if (probe.Kind != PlatformKind.Windows)
        {
            AddOne(Path.Combine(home, ".wine"), WineRunner.Wine, ".wine");
            AddOne(probe.GetEnvironmentVariable("WINEPREFIX"), WineRunner.Wine, "WINEPREFIX");
        }
        return found.DistinctBy(prefix => Path.GetFullPath(prefix.Root), PathComparer(probe.Kind)).ToList();
    }

    /// <summary>Steam installs on the host itself (not inside a prefix).</summary>
    public static IReadOnlyList<string> HostSteamRoots(IPlatformProbe probe, IFileSystem fileSystem)
    {
        var home = probe.HomeDirectory;
        var roots = probe.Kind switch
        {
            PlatformKind.MacOS => new List<string> { Path.Combine(home, "Library", "Application Support", "Steam") },
            PlatformKind.Linux => [Path.Combine(home, ".local", "share", "Steam"), Path.Combine(home, ".steam", "steam"), Path.Combine(home, ".steam", "root"),
                Path.Combine(home, ".var", "app", "com.valvesoftware.Steam", ".local", "share", "Steam"), Path.Combine(home, ".var", "app", "com.valvesoftware.Steam", "data", "Steam"),
                Path.Combine(home, "snap", "steam", "common", ".local", "share", "Steam")],
            _ => [probe.ReadRegistryString(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath") ?? "",
                probe.ReadRegistryString(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath") ?? "", @"C:\Program Files (x86)\Steam"]
        };
        var unique = new List<string>();
        foreach (var root in roots.Where(r => r.Length > 0 && fileSystem.DirectoryExists(r)))
        {
            // ~/.steam/steam is usually a symlink to ~/.local/share/Steam: keep one.
            var real = Path.GetFullPath(root);
            try { if (Directory.ResolveLinkTarget(real, true) is { } target) real = target.FullName; } catch (IOException) { }
            if (!unique.Contains(real, PathComparer(probe.Kind))) unique.Add(real);
        }
        return unique;
    }

    private static IEnumerable<string> Libraries(string steamRoot, WinePrefix? prefix, IFileSystem fileSystem, PlatformKind host)
    {
        if (fileSystem.ResolveCaseInsensitive(steamRoot, "steamapps/libraryfolders.vdf") is not { } vdf || fileSystem.TryReadText(vdf) is not { } text) return [];
        return SteamLibraryFolders.Parse(text).Select(library => WindowsPathTranslator.ToHost(library.Path, prefix, fileSystem, host)).OfType<string>().Where(fileSystem.DirectoryExists);
    }

    private static IEnumerable<string> SteamGameRoots(string steamRoot, WinePrefix? prefix, IFileSystem fileSystem, PlatformKind host)
    {
        foreach (var library in Libraries(steamRoot, prefix, fileSystem, host).Prepend(steamRoot).Distinct(PathComparer(host)))
            if (fileSystem.ResolveCaseInsensitive(library, "steamapps/common/" + GameRootInspector.SteamFolderName) is { } game && fileSystem.DirectoryExists(game))
                yield return game;
    }

    /// <summary>Portable MO2: <c>ModOrganizer.ini</c> next to <c>ModOrganizer.exe</c> (or a <c>portable.txt</c> lock). Bounded breadth-first search.</summary>
    private static IEnumerable<string> FindPortableIni(IEnumerable<string> roots, int maxDepth, IFileSystem fileSystem)
    {
        var budget = PortableSearchBudget;
        var queue = new Queue<(string Folder, int Depth)>(roots.Where(fileSystem.DirectoryExists).Select(root => (root, 0)));
        while (queue.TryDequeue(out var item) && budget-- > 0)
        {
            var entries = fileSystem.List(item.Folder);
            bool HasFile(string name) => entries.Any(e => !e.IsDirectory && e.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (HasFile("ModOrganizer.ini") && (HasFile("ModOrganizer.exe") || HasFile("portable.txt")))
                yield return entries.First(e => e.Name.Equals("ModOrganizer.ini", StringComparison.OrdinalIgnoreCase)).FullPath;
            if (item.Depth >= maxDepth) continue;
            foreach (var child in entries.Where(e => e.IsDirectory && !e.IsLink && !SkipWhileSearching.Contains(e.Name) && !e.Name.StartsWith('.')))
                queue.Enqueue((child.FullPath, item.Depth + 1));
        }
    }

    /// <summary>Linux MO2 helpers install MO2 natively, for example <c>~/Games/mod-organizer-2-skyrimspecialedition</c>.</summary>
    private static IEnumerable<string> NativeMo2Folders(IPlatformProbe probe, IFileSystem fileSystem)
        => FindPortableIni([Path.Combine(probe.HomeDirectory, "Games"), Path.Combine(probe.HomeDirectory, "NaK"), Path.Combine(probe.HomeDirectory, "Modding")], 2, fileSystem);

    // ---------- helpers ----------

    internal static StringComparer PathComparer(PlatformKind host) => host == PlatformKind.Linux ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;

    private static IEnumerable<string> Ancestors(string path, int depth)
    {
        if (string.IsNullOrWhiteSpace(path)) yield break;
        DirectoryInfo? folder;
        try { folder = new DirectoryInfo(Path.GetFullPath(path)); } catch (Exception ex) when (ex is ArgumentException or NotSupportedException) { yield break; }
        for (var i = 0; folder is not null && i < depth; i++, folder = folder.Parent) yield return folder.FullName;
    }

    private static bool IsBelow(string path, string root) => Path.GetFullPath(path).StartsWith(Path.GetFullPath(root).TrimEnd('/', '\\') + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private static DateTime? LatestWrite(IFileSystem fileSystem, params string[] paths)
        => paths.Where(p => p.Length > 0).Select(fileSystem.Stat).Where(s => s is not null).Select(s => (DateTime?)s!.Value.LastWriteUtc).Max();

    private static string StoreName(GameStore store) => store switch { GameStore.Gog => "GOG", GameStore.MicrosoftStore => "Microsoft Store", _ => store.ToString() };

    private static string Age(TimeSpan age) => age.TotalHours < 1 ? "less than an hour ago" : age.TotalDays < 1 ? $"{(int)age.TotalHours} hours ago"
        : age.TotalDays < 2 ? "yesterday" : $"{(int)age.TotalDays} days ago";
}
