using Mutagen.Bethesda.Plugins;

namespace WearableDistributor.Safety;

/// <summary>
/// Checks one outfit against the people who will wear it (docs/PLAN.md §7, docs/research/02-visibility.md §2–3).
/// Pure: reads the chain, the targets and the context; returns findings with fixes as data.
/// </summary>
public static class SafetyValidator
{
    public static SafetyReport Check(OutfitChain chain, IReadOnlyList<SafetyTarget> targets, SafetyContext context)
    {
        var findings = new List<SafetyFinding>();
        var run = new Run(chain, targets, context, findings);
        run.References();
        run.Composition();
        run.Models();
        run.Meshes();
        run.Skin();
        run.Targets();
        var ordered = findings.OrderBy(finding => finding.Severity).ThenBy(finding => finding.Id, StringComparer.Ordinal).ToList();
        return (context.Ignored ?? new SafetyIgnoreList()).Apply(ordered, context.AssignmentId);
    }

    /// <summary>Addons that draw for a race: listed for the race itself or for any race in its armour-race chain.</summary>
    public static IReadOnlyList<ArmorAddonNode> AddonsFor(ArmorNode armor, FormKey race, IRaceLookup races)
    {
        var chain = RaceChain(race, races);
        return armor.Addons.Where(addon => chain.Any(addon.ListsRace)).ToList();
    }

    /// <summary>The race followed by its armour race, that race's armour race, and so on (cycle-safe).</summary>
    public static IReadOnlyList<FormKey> RaceChain(FormKey race, IRaceLookup races)
    {
        var result = new List<FormKey>(); FormKey? current = race;
        while (current is { } key && !result.Contains(key))
        {
            result.Add(key);
            current = races.Race(key)?.ArmorRace;
        }
        return result;
    }

    /// <summary>Slots an item can fill at a level, and slots it always fills.</summary>
    internal static (uint Possible, uint Guaranteed) Masks(ChainNode node, int level, bool ignoreChance = false)
    {
        switch (node)
        {
            case ArmorNode armor: return (armor.SlotMask, armor.SlotMask);
            case LeveledNode list:
                var eligible = list.Entries.Where(entry => entry.Level <= level).ToList();
                if (!list.CalculateFromAllLevels && !list.UseAll && eligible.Count > 0)
                {
                    // Without "all levels" the game only picks among the highest eligible level.
                    var top = eligible.Max(entry => entry.Level);
                    eligible = eligible.Where(entry => entry.Level == top).ToList();
                }
                if (eligible.Count == 0) return (0, 0);
                var masks = eligible.Select(entry => Masks(entry.Item, level, ignoreChance)).ToList();
                var possible = masks.Aggregate(0u, (all, mask) => all | mask.Possible);
                uint guaranteed;
                if (list.MaySkip && !ignoreChance) guaranteed = 0;
                else if (list.UseAll) guaranteed = masks.Aggregate(0u, (all, mask) => all | mask.Guaranteed);
                else guaranteed = masks.Aggregate(uint.MaxValue, (all, mask) => all & mask.Guaranteed);
                return (possible, guaranteed);
            default: return (0, 0);
        }
    }

    private static int People(IEnumerable<SafetyTarget> targets) => targets.Sum(target => Math.Max(0, target.Count));

    private static string Plain(string name) => name.Length > 0 ? name : Loc.T("an unnamed item");
    private static string Plain(ArmorNode armor) => Plain(armor.Name.Length > 0 ? armor.Name : armor.Source.EditorId);
    private static string Plain(ChainNode node) => node switch
    {
        ArmorNode armor => Plain(armor),
        LeveledNode list => Plain(list.Source.EditorId),
        _ => Plain(node.Source.EditorId)
    };

    private sealed class Run(OutfitChain chain, IReadOnlyList<SafetyTarget> targets, SafetyContext context, List<SafetyFinding> findings)
    {
        private readonly IRaceLookup races = context.Races;
        private readonly string outfitName = Plain(chain.Name.Length > 0 ? chain.Name : chain.Outfit.EditorId);
        private Dictionary<FormKey, List<ChainNode>>? paths;

        private void Add(string rule, string subject, SafetySeverity severity, string message, string detail,
            IReadOnlyList<SafetyTarget> affected, IReadOnlyList<CauseStep> cause, params AutoFix[] fixes) =>
            findings.Add(new SafetyFinding(subject.Length > 0 ? rule + ":" + subject : rule, rule, severity, message, detail,
                People(affected), affected, cause, fixes));

        private CauseStep Step(ChainNode node) => node switch
        {
            ArmorNode armor => new CauseStep("Armor", armor.DisplayName, armor.Source),
            LeveledNode list => new CauseStep("List", list.DisplayName, list.Source),
            ArmorAddonNode addon => new CauseStep("Model", addon.Source.EditorId, addon.Source),
            _ => new CauseStep("Item", node.Source.EditorId, node.Source)
        };

        /// <summary>Outfit → lists → node, for click-through.</summary>
        private List<CauseStep> CauseTo(ChainNode node)
        {
            if (paths is null)
            {
                paths = [];
                void Visit(ChainNode current, List<ChainNode> trail)
                {
                    var next = trail.Append(current).ToList();
                    paths.TryAdd(current.Source.Key, next);
                    if (current is LeveledNode list && trail.Count < 32) foreach (var entry in list.Entries) Visit(entry.Item, next);
                }
                foreach (var item in chain.Items) Visit(item, []);
            }
            var steps = new List<CauseStep> { new("Outfit", chain.DisplayName, chain.Outfit) };
            if (paths.TryGetValue(node.Source.Key, out var trail)) steps.AddRange(trail.Select(Step));
            else steps.Add(Step(node));
            return steps;
        }

        // ---- broken references and missing masters (Blocking) -------------------------------------
        public void References()
        {
            var missingByFile = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var broken in chain.AllBroken())
            {
                if (broken.MissingPlugin)
                {
                    var file = broken.Source.Key.ModKey.FileName.String;
                    (missingByFile.TryGetValue(file, out var list) ? list : missingByFile[file] = []).Add(broken.Source.Key + " from " + broken.ReferencedFrom);
                    continue;
                }
                Add(SafetyRules.BrokenReference, broken.Source.Key.ToString(), SafetySeverity.Blocking,
                    Loc.F($"{outfitName} points to something that no longer exists, so it can't be used safely. Pick another outfit or update the mod that provides it."),
                    $"Unresolved reference {broken.Source.Key} from {broken.ReferencedFrom}.",
                    targets, [new("Outfit", chain.DisplayName, chain.Outfit), new("Missing", broken.Source.Key.ToString(), broken.Source)],
                    new AutoFix(AutoFixKind.PickAnotherOutfit));
            }
            foreach (var (plugin, absent) in chain.MissingMasters)
                foreach (var master in absent)
                    (missingByFile.TryGetValue(master, out var list) ? list : missingByFile[master] = []).Add("master of " + plugin);
            foreach (var (file, details) in missingByFile.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase))
                Add(SafetyRules.MissingMod, file, SafetySeverity.Blocking,
                    Loc.F($"{outfitName} needs the mod file \"{file}\", which is not active. Turn it on in your mod manager or pick another outfit."),
                    $"Missing or inactive plugin {file}: " + string.Join("; ", details.Distinct()) + ".",
                    targets, [new("Outfit", chain.DisplayName, chain.Outfit), new("MissingFile", file)],
                    new AutoFix(AutoFixKind.PickAnotherOutfit));
        }

        // ---- outfit composition: empty, body slot, lists that can roll nothing, slot conflicts ------
        public void Composition()
        {
            var usable = OutfitChain.Walk(chain.Items).OfType<ArmorNode>().Any();
            if (!usable)
            {
                Add(SafetyRules.EmptyOutfit, "", SafetySeverity.ShouldFix,
                    Loc.F($"{outfitName} has no clothing in it, so it can't dress anyone. Pick another outfit."),
                    $"Outfit {chain.Outfit} has {chain.Items.Count} entries and none resolves to armour.",
                    targets, [new("Outfit", chain.DisplayName, chain.Outfit)], new AutoFix(AutoFixKind.PickAnotherOutfit));
                return;
            }
            var anyLevel = Union(short.MaxValue, ignoreChance: true);
            if ((anyLevel.Possible & BipedSlots.Body) == 0)
            {
                Add(SafetyRules.NoBody, "", SafetySeverity.ShouldFix,
                    Loc.F($"Nothing in {outfitName} covers the body, so {People(targets)} people would look undressed. Pick an outfit with body clothing."),
                    "No item in the expanded outfit uses biped slot 32 (body).",
                    targets, [new("Outfit", chain.DisplayName, chain.Outfit)], new AutoFix(AutoFixKind.PickAnotherOutfit));
            }
            else
            {
                var chance = new List<SafetyTarget>(); var gated = new List<SafetyTarget>();
                foreach (var target in targets)
                {
                    var level = target.Level ?? 1;
                    if ((Union(level).Guaranteed & BipedSlots.Body) != 0) continue;
                    ((Union(level, ignoreChance: true).Guaranteed & BipedSlots.Body) != 0 ? chance : gated).Add(target);
                }
                var bodyLists = chain.AllLists().Where(list => (Masks(list, short.MaxValue, true).Possible & BipedSlots.Body) != 0).ToList();
                if (chance.Count > 0)
                {
                    var skipping = bodyLists.Where(list => list.MaySkip).ToList();
                    var percent = skipping.Count == 0 ? 0 : skipping.Max(list => list.ChanceNone);
                    var name = skipping.Count > 0 ? Plain(skipping[0]) : outfitName;
                    Add(SafetyRules.BodyMaySkip, "", SafetySeverity.ShouldFix,
                        percent > 0
                            ? Loc.F($"{name} sometimes hands out no body clothing ({percent}% of the time), so some of {People(chance)} people would look undressed.")
                            : Loc.F($"{name} sometimes hands out no body clothing, so some of {People(chance)} people would look undressed."),
                        "Body slot 32 is not guaranteed: " + string.Join("; ", skipping.Select(list => $"{list.Source} chance none {list.ChanceNone}%" + (list.ChanceNoneGlobal is { } global ? $", global {global}" : ""))) + ".",
                        chance, skipping.Count > 0 ? CauseTo(skipping[0]) : [new("Outfit", chain.DisplayName, chain.Outfit)],
                        new AutoFix(AutoFixKind.PickAnotherOutfit));
                }
                if (gated.Count > 0)
                {
                    var minimum = bodyLists.SelectMany(list => list.Entries).Where(entry => (Masks(entry.Item, short.MaxValue, true).Possible & BipedSlots.Body) != 0)
                        .Select(entry => (int)entry.Level).DefaultIfEmpty(1).Min();
                    var name = bodyLists.Count > 0 ? Plain(bodyLists[0]) : outfitName;
                    Add(SafetyRules.BodyLevelGated, "", SafetySeverity.ShouldFix,
                        Loc.F($"{name} only gives body clothing from level {minimum} on, so {People(gated)} lower-level people would look undressed."),
                        "Body slot 32 is level-gated: lowest entry level with a body item is " + minimum + "; target levels " +
                            string.Join(", ", gated.Select(target => target.Level?.ToString() ?? "unknown (1)").Distinct()) + ".",
                        gated, bodyLists.Count > 0 ? CauseTo(bodyLists[0]) : [new("Outfit", chain.DisplayName, chain.Outfit)],
                        new AutoFix(AutoFixKind.ExcludeTargets) { TargetIds = gated.Select(target => target.Id).ToList() },
                        new AutoFix(AutoFixKind.PickAnotherOutfit));
                }
                foreach (var list in chain.AllLists().Where(list => list.MaySkip && !bodyLists.Contains(list)))
                    Add(SafetyRules.ListMaySkip, list.Source.Key.ToString(), SafetySeverity.FYI,
                        list.ChanceNone > 0
                            ? Loc.F($"{Plain(list)} is sometimes left out ({list.ChanceNone}% of the time), so some people get fewer pieces.")
                            : Loc.F($"{Plain(list)} is sometimes left out, so some people get fewer pieces."),
                        $"{list.Source}: chance none {list.ChanceNone}%" + (list.ChanceNoneGlobal is { } global ? $", global {global}" : "") + ".",
                        targets, CauseTo(list));
            }
            Conflicts();
        }

        private (uint Possible, uint Guaranteed) Union(int level, bool ignoreChance = false) => chain.Items
            .Select(item => Masks(item, level, ignoreChance))
            .Aggregate((0u, 0u), (all, mask) => (all.Item1 | mask.Possible, all.Item2 | mask.Guaranteed));

        private void Conflicts()
        {
            // Items worn together: outfit entries, plus the entries of "use all" lists.
            var worn = new List<ChainNode>();
            void Expand(ChainNode node)
            {
                if (node is LeveledNode { UseAll: true } list) foreach (var entry in list.Entries) Expand(entry.Item);
                else if (node is ArmorNode or LeveledNode) worn.Add(node);
            }
            foreach (var item in chain.Items) Expand(item);
            worn = worn.DistinctBy(node => node.Source.Key).ToList();
            for (var i = 0; i < worn.Count; i++)
                for (var j = i + 1; j < worn.Count; j++)
                {
                    var a = worn[i]; var b = worn[j];
                    var ma = Masks(a, short.MaxValue, true).Possible; var mb = Masks(b, short.MaxValue, true).Possible;
                    var shared = ma & mb;
                    if (shared == 0) continue;
                    // Suggest dropping the piece that covers less, but never the only body piece.
                    var drop = (ma & BipedSlots.Body) != 0 && (mb & BipedSlots.Body) == 0 ? b
                        : (mb & BipedSlots.Body) != 0 && (ma & BipedSlots.Body) == 0 ? a
                        : BipedSlots.Count(ma) <= BipedSlots.Count(mb) ? a : b;
                    var where = string.Join(", ", BipedSlots.Numbers(shared).Select(BipedSlots.PlainName));
                    var message = (shared & BipedSlots.Body) != 0
                        ? Loc.F($"{Plain(a)} and {Plain(b)} both cover {where}, so only one of them will be worn and people could end up without body clothing.")
                        : Loc.F($"{Plain(a)} and {Plain(b)} both cover {where}, so only one of them will be worn.");
                    var keys = new[] { a.Source.Key.ToString(), b.Source.Key.ToString() }.Order(StringComparer.Ordinal);
                    Add(SafetyRules.SlotConflict, string.Join("+", keys), SafetySeverity.ShouldFix, message,
                        $"{a.Source} slots [{string.Join(",", BipedSlots.Numbers(ma))}] overlaps {b.Source} slots [{string.Join(",", BipedSlots.Numbers(mb))}] on [{string.Join(",", BipedSlots.Numbers(shared))}].",
                        targets, CauseTo(a).Concat(CauseTo(b).Skip(1)).ToList(),
                        new AutoFix(AutoFixKind.DropPiece) { Pieces = [drop.Source.Key] });
                }
        }

        // ---- race coverage and per-sex models ------------------------------------------------------
        public void Models()
        {
            foreach (var armor in chain.AllArmor())
            {
                if (armor.Addons.Count == 0)
                {
                    if (armor.BrokenAddons.Count > 0) continue; // already reported as a broken reference
                    Add(SafetyRules.NoModel, armor.Source.Key.ToString(), SafetySeverity.Blocking,
                        Loc.F($"{Plain(armor)} has no 3D model at all, so {People(targets)} people would be invisible in it."),
                        $"{armor.Source} has no armour addons (MODL) and no usable template armour.",
                        targets, CauseTo(armor), new AutoFix(AutoFixKind.DropPiece) { Pieces = [armor.Source.Key] }, new AutoFix(AutoFixKind.PickAnotherOutfit));
                    continue;
                }
                var uncovered = new List<SafetyTarget>(); var menInvisible = new List<SafetyTarget>(); var womenFallback = new List<SafetyTarget>();
                var noModel = new List<SafetyTarget>();
                var femaleOnly = new HashSet<ArmorAddonNode>(); var maleOnly = new HashSet<ArmorAddonNode>(); var empty = new HashSet<ArmorAddonNode>();
                foreach (var target in targets)
                {
                    var addons = AddonsFor(armor, target.Race, races);
                    if (addons.Count == 0) { uncovered.Add(target); continue; }
                    var none = addons.Where(addon => !addon.HasMaleModel && !addon.HasFemaleModel).ToList();
                    if (none.Count > 0) { noModel.Add(target); empty.UnionWith(none); continue; }
                    if (target.Sex == TargetSex.Male)
                    {
                        var bad = addons.Where(addon => addon.HasFemaleModel && !addon.HasMaleModel).ToList();
                        if (bad.Count > 0) { menInvisible.Add(target); femaleOnly.UnionWith(bad); }
                    }
                    else
                    {
                        var fallback = addons.Where(addon => addon.HasMaleModel && !addon.HasFemaleModel).ToList();
                        if (fallback.Count > 0) { womenFallback.Add(target); maleOnly.UnionWith(fallback); }
                    }
                }
                var key = armor.Source.Key.ToString();
                if (menInvisible.Count > 0)
                    Add(SafetyRules.FemaleOnlyModel, key, SafetySeverity.Blocking,
                        Loc.F($"{People(menInvisible)} men would be invisible in {Plain(armor)}: it has no model for men."),
                        "Female-only armour addons (MOD3 set, MOD2 empty): " + string.Join("; ", femaleOnly.Select(addon => addon.Source + " female " + addon.Models.Female)) + ".",
                        menInvisible, CauseTo(armor).Append(Step(femaleOnly.First())).ToList(),
                        new AutoFix(AutoFixKind.LimitToSex) { Sex = TargetSex.Female },
                        new AutoFix(AutoFixKind.SplitBySex),
                        new AutoFix(AutoFixKind.DropPiece) { Pieces = [armor.Source.Key] });
                if (womenFallback.Count > 0)
                    Add(SafetyRules.MaleOnlyModel, key, SafetySeverity.FYI,
                        Loc.F($"{People(womenFallback)} women will wear the men's version of {Plain(armor)}: it has no model for women. It stays visible but may clip."),
                        "Male-only armour addons (MOD2 set, MOD3 empty; the engine shows MOD2 on women): " + string.Join("; ", maleOnly.Select(addon => addon.Source + " male " + addon.Models.Male)) + ".",
                        womenFallback, CauseTo(armor).Append(Step(maleOnly.First())).ToList());
                if (noModel.Count > 0)
                    Add(SafetyRules.NoModel, key, SafetySeverity.Blocking,
                        Loc.F($"{Plain(armor)} has no 3D model at all, so {People(noModel)} people would be invisible in it."),
                        "Armour addons without any world model (MOD2 and MOD3 empty): " + string.Join("; ", empty.Select(addon => addon.Source.ToString())) + ".",
                        noModel, CauseTo(armor).Append(Step(empty.First())).ToList(),
                        new AutoFix(AutoFixKind.DropPiece) { Pieces = [armor.Source.Key] }, new AutoFix(AutoFixKind.PickAnotherOutfit));
                if (uncovered.Count > 0)
                {
                    var raceKeys = uncovered.Select(target => target.Race).Distinct().ToList();
                    var names = string.Join(", ", raceKeys.Select(RaceName).Distinct());
                    Add(SafetyRules.RaceNotCovered, key, SafetySeverity.ShouldFix,
                        Loc.F($"{People(uncovered)} people would be invisible in {Plain(armor)}: it has no model for these races: {names}."),
                        $"{armor.Source}: no addon lists these races (primary race, additional races, or armour-race chain): " +
                            string.Join("; ", raceKeys.Select(race => string.Join(" -> ", RaceChain(race, races)))) +
                            ". Addons: " + string.Join("; ", armor.Addons.Select(addon => addon.Source + " race " + (addon.PrimaryRace?.ToString() ?? "none") + " + [" + string.Join(", ", addon.AdditionalRaces) + "]")) + ".",
                        uncovered, CauseTo(armor),
                        new AutoFix(AutoFixKind.ExcludeRaces) { Races = raceKeys },
                        new AutoFix(AutoFixKind.SplitByRace) { Races = raceKeys },
                        new AutoFix(AutoFixKind.DropPiece) { Pieces = [armor.Source.Key] });
                }
            }
        }

        private string RaceName(FormKey race) => races.Race(race) is { } node && (node.Name.Length > 0 || node.Source.EditorId.Length > 0)
            ? (node.Name.Length > 0 ? node.Name : node.Source.EditorId) : Loc.T("an unknown race");

        // ---- mesh files present (loose or loaded archive) ------------------------------------------
        public void Meshes()
        {
            if (context.Meshes is not { } meshes) return;
            foreach (var armor in chain.AllArmor())
                foreach (var sex in new[] { TargetSex.Male, TargetSex.Female })
                {
                    var affected = new List<SafetyTarget>(); var missing = new List<(ArmorAddonNode Addon, string Path, string Status)>();
                    foreach (var target in targets.Where(target => target.Sex == sex))
                    {
                        var hit = false;
                        foreach (var addon in AddonsFor(armor, target.Race, races))
                        {
                            // Women fall back to the male model when no female model is set.
                            var useSex = sex == TargetSex.Female && !addon.HasFemaleModel ? "Male" : sex.ToString();
                            foreach (var path in OutfitMeshPolicy.Paths(addon.Models, useSex).Distinct(StringComparer.OrdinalIgnoreCase))
                            {
                                var status = meshes.Status(path);
                                if (status is not ("Missing" or "Empty" or "Invalid")) continue;
                                hit = true;
                                if (!missing.Any(item => item.Path.Equals(path, StringComparison.OrdinalIgnoreCase))) missing.Add((addon, path, status));
                            }
                        }
                        if (hit) affected.Add(target);
                    }
                    if (affected.Count == 0) continue;
                    var who = sex == TargetSex.Male ? Loc.T("men") : Loc.T("women");
                    Add(SafetyRules.MissingMesh, armor.Source.Key + ":" + sex, SafetySeverity.ShouldFix,
                        Loc.F($"{Plain(armor)} is missing a 3D model file for {who}, so {People(affected)} people would be invisible in it. Reinstall or turn on the mod that provides it, or pick another outfit."),
                        "Missing meshes (loose files and loaded archives checked): " + string.Join("; ", missing.Select(item => $"{item.Status}: {MeshAssetIndex.Display(MeshAssetIndex.Normalize(item.Path) ?? item.Path)} ({item.Addon.Source})")) + ".",
                        affected, CauseTo(armor).Append(Step(missing[0].Addon)).Append(new CauseStep("File", missing[0].Path, Path: missing[0].Path)).ToList(),
                        new AutoFix(AutoFixKind.PickAnotherOutfit), new AutoFix(AutoFixKind.DropPiece) { Pieces = [armor.Source.Key] });
                }
        }

        // ---- race skin (WNAM): invisible when undressed; not caused by the outfit (FYI) ------------
        public void Skin()
        {
            foreach (var group in targets.GroupBy(target => target.Race))
            {
                if (races.Race(group.Key) is not { Skin: { } skinKey } race) continue;
                if (races.Armor(skinKey) is not { } skin) continue;
                var addons = AddonsFor(skin, group.Key, races);
                var affected = group.Where(target => addons.Count == 0 || addons.All(addon => target.Sex == TargetSex.Male ? !addon.HasMaleModel : !addon.HasMaleModel && !addon.HasFemaleModel)).ToList();
                if (affected.Count == 0) continue;
                Add(SafetyRules.RaceSkin, group.Key.ToString(), SafetySeverity.FYI,
                    Loc.F($"{People(affected)} people ({race.DisplayName}) would be invisible when undressed: their body has no model for them. Another mod causes this, not this outfit."),
                    $"Race {race.Source} skin {skin.Source} has no addon with a model for this race and sex.",
                    affected, [new("Race", race.DisplayName, race.Source), new("Armor", skin.DisplayName, skin.Source)]);
            }
        }

        // ---- who is targeted ----------------------------------------------------------------------
        public void Targets()
        {
            void Group(string rule, TargetGroup group, SafetySeverity severity, Func<SafetyTarget, bool> match, Func<int, string> message, string detail)
            {
                var affected = targets.Where(match).ToList();
                if (affected.Count == 0) return;
                Add(rule, "", severity, message(People(affected)), detail + " " + string.Join(", ", affected.Select(target => target.Id)) + ".", affected,
                    [new("Outfit", chain.DisplayName, chain.Outfit)],
                    new AutoFix(AutoFixKind.ExcludeTargets) { Group = group, TargetIds = affected.Select(target => target.Id).ToList() });
            }
            Group(SafetyRules.NoDefaultOutfit, TargetGroup.NoDefaultOutfit, SafetySeverity.FYI, target => !target.HasDefaultOutfit,
                count => Loc.F($"{count} people have no everyday outfit to replace, so this outfit can't be given to them. They keep what they wear now."),
                "No default outfit (DOFT) after template resolution; SPID's CanEquipOutfit refuses these:");
            Group(SafetyRules.TemplateInventory, TargetGroup.TemplateInventory, SafetySeverity.ShouldFix, target => target.UsesTemplateInventory,
                count => Loc.F($"{count} people copy their clothes from another character, so this outfit may not show on them. Leave them out."),
                "Template flag Use Inventory (0x100): outfit and inventory come from TPLT:");
            Group(SafetyRules.InventoryItems, TargetGroup.InventoryItems, SafetySeverity.ShouldFix, target => target.CarriesOutfitItemsInInventory,
                count => Loc.F($"{count} people carry their own clothes in their bags, which can mix with this outfit or replace parts of it. Leave them out."),
                "Base inventory (CNTO) holds armour overlapping the outfit:");
            Group(SafetyRules.Children, TargetGroup.Children, SafetySeverity.ShouldFix, target => target.IsChild || races.Race(target.Race)?.IsChild == true,
                count => Loc.F($"This group includes {count} children. Adult clothing doesn't fit children and can make them invisible. Leave children out."),
                "Child NPCs or child-flagged races:");
            Group(SafetyRules.Followers, TargetGroup.Followers, SafetySeverity.ShouldFix, target => target.IsFollower,
                count => Loc.F($"This group includes {count} companions whose clothes you usually choose yourself. Leave companions out."),
                "Followers:");
            Group(SafetyRules.Essential, TargetGroup.Essential, SafetySeverity.ShouldFix, target => target.IsEssential,
                count => Loc.F($"This group includes {count} important story characters. Changing their clothes can clash with quests. Leave them out."),
                "Essential or protected NPCs:");
        }
    }
}
