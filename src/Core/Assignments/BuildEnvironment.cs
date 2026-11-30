using Mutagen.Bethesda;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Plugins.Aspects;
using Mutagen.Bethesda.Plugins.Cache;
using Mutagen.Bethesda.Skyrim;
using WearableDistributor.Safety;
using WearableDistributor.Spid;

namespace WearableDistributor.Assignments;

/// <summary>
/// Everything about the current game set-up that compiling, checking and generating a build needs:
/// the NPC database, the loaded plugins (for outfit safety and pick lists), the other mods' <c>_DISTR.ini</c> files
/// and the load-order fingerprint. Plugins are optional: without them, safety checks are skipped and say so.
/// Not thread-safe: it fills its caches as it goes, so use one instance from one thread at a time.
/// </summary>
public sealed class BuildEnvironment
{
    private NpcSpidWorld? world;
    private OutfitChainResolver? outfits;
    private ILinkCache<ISkyrimMod, ISkyrimModGetter>? linkCache;
    private readonly Dictionary<(string Outfit, FormKey Race), bool> wearCache = [];
    private readonly Dictionary<string, OutfitChain?> chainCache = new(StringComparer.Ordinal);

    public BuildEnvironment(NpcDatabase npcs) { Npcs = npcs; }

    public NpcDatabase Npcs { get; }
    /// <summary>Active plugins in load order (first = lowest priority). Empty = no record access.</summary>
    public IReadOnlyList<ISkyrimModGetter> LoadOrder { get; init; } = [];
    /// <summary>Other mods' (and older) <c>_DISTR.ini</c> files as SPID sees them, by their Data-relative name.</summary>
    public IReadOnlyList<SpidSourceFile> OtherDistrFiles { get; init; } = [];
    /// <summary>The mod that ships each of <see cref="OtherDistrFiles"/>, by file name (case-insensitive). Optional.</summary>
    public IReadOnlyDictionary<string, string> DistrProviders { get; init; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>"Demo Bandit Armors" for <c>DemoBanditArmors_DISTR.ini</c>: the providing mod, else the file name without <c>_DISTR.ini</c>.</summary>
    public string ModOfDistr(string path)
    {
        var name = Path.GetFileName(path.Replace('\\', '/'));
        if (DistrProviders.TryGetValue(name, out var mod) && mod.Length > 0) return mod;
        var cut = name.IndexOf("_DISTR", StringComparison.OrdinalIgnoreCase);
        return cut > 0 ? name[..cut] : Path.GetFileNameWithoutExtension(name);
    }
    public string LoadOrderFingerprint { get; init; } = "";
    public IMeshStatusSource? Meshes { get; init; }
    /// <summary>The app's <c>papyrus</c> folder (for the reset tool's compiled scripts).</summary>
    public string? PapyrusRoot { get; init; }
    public string AppVersion { get; init; } = BuildInfo.Label;
    /// <summary>The setup's game and mod-manager folders, so a build is never saved into them (<see cref="WearableDistributor.Builds.OutputFolderGuard"/>).</summary>
    public WearableDistributor.Builds.GameFolders? Folders { get; init; }

    public NpcSpidWorld World => world ??= new NpcSpidWorld(Npcs);
    public bool HasRecords => LoadOrder.Count > 0;
    public OutfitChainResolver? Outfits => !HasRecords ? null : outfits ??= new OutfitChainResolver(LoadOrder);
    private ILinkCache<ISkyrimMod, ISkyrimModGetter>? Cache => !HasRecords ? null : linkCache ??= LoadOrder.ToImmutableLinkCache();

    /// <summary>Resolves an outfit chain (cached). Null when the outfit does not exist or no plugins are loaded.</summary>
    public OutfitChain? Chain(FormRefData outfit)
    {
        if (Outfits is null || FormKeyOf(outfit) is not { } key) return null;
        if (!chainCache.TryGetValue(outfit.Key, out var chain)) chainCache[outfit.Key] = chain = Outfits.Resolve(key);
        return chain;
    }

    /// <summary>The direct items of an outfit record (for random pick lists). Null when unknown.</summary>
    public IReadOnlyList<FormKey>? OutfitItems(FormRefData outfit)
    {
        if (Cache is null || FormKeyOf(outfit) is not { } key) return null;
        return Cache.TryResolve<IOutfitGetter>(key, out var record)
            ? (record.Items ?? []).Where(i => !i.IsNull).Select(i => i.FormKey).ToList() : null;
    }

    /// <summary>The record's in-game name, falling back to the cached name and EditorID.</summary>
    public string DisplayName(FormRefData form)
    {
        if (form.Name.Length > 0) return form.Name;
        if (Cache is not null && FormKeyOf(form) is { } key && Cache.TryResolve<Mutagen.Bethesda.Plugins.Records.IMajorRecordGetter>(key, out var record))
            return record is INamedGetter { Name: { Length: > 0 } name } ? name : record.EditorID ?? form.DisplayName;
        return form.DisplayName;
    }

    /// <summary>SPID's "can wear" check: every armour piece of the outfit has a model for the actor's race.</summary>
    public SpidCanWear CanWear() => (actor, outfit) =>
    {
        if (Outfits is null || actor is not NpcSpidActor npc || npc.Record.Race is not { } race || !NpcKey.TryParse(race.Form, out var raceKey)) return true;
        if (outfit.Kind != SpidFormRefKind.FormIdPlugin) return true;
        var form = new FormRefData(outfit.Plugin, outfit.LocalId);
        var raceForm = new FormKey(ModKey.FromFileName(raceKey.Plugin), raceKey.LocalId);
        if (wearCache.TryGetValue((form.Key, raceForm), out var cached)) return cached;
        var chain = Chain(form);
        var result = chain is null || chain.AllArmor().All(armor => SafetyValidator.AddonsFor(armor, raceForm, Outfits).Count > 0);
        return wearCache[(form.Key, raceForm)] = result;
    };

    public static FormKey? FormKeyOf(FormRefData form) => form.HasFormId ? new FormKey(ModKey.FromFileName(form.Plugin), form.LocalId) : null;
    public static FormKey? FormKeyOf(string? text) => NpcKey.TryParse(text, out var key) ? new FormKey(ModKey.FromFileName(key.Plugin), key.LocalId) : null;

    /// <summary>Reads plugins by file name with Mutagen (binary overlays, read-only).</summary>
    public static IReadOnlyList<ISkyrimModGetter> LoadPlugins(IEnumerable<string> loadOrder, Func<string, string?> locate)
    {
        var mods = new List<ISkyrimModGetter>();
        foreach (var plugin in loadOrder)
            if (locate(plugin) is { } path && File.Exists(path))
                mods.Add(SkyrimMod.CreateFromBinaryOverlay(new ModPath(ModKey.FromFileName(plugin), path), SkyrimRelease.SkyrimSE));
        return mods;
    }
}
