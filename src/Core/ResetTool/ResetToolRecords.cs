using Mutagen.Bethesda;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Plugins.Records;
using Mutagen.Bethesda.Skyrim;

namespace WearableDistributor.ResetTool;

/// <summary>One armour that has no model for some races, as found by the app's static analysis.</summary>
public sealed record RaceInvalidArmorEntry(FormKey Armor, IReadOnlyList<FormKey> Races);

/// <summary>Inputs for the in-game outfit reset tool. Defaults match the safe behaviour described in docs/PLAN.md §7.</summary>
public sealed record ResetToolOptions
{
    /// <summary>Outfits created by the build (OTFT records in the build's ESL).</summary>
    public IReadOnlyList<FormKey> ManagedOutfits { get; init; } = [];
    /// <summary>Armour pieces reachable from the managed outfits; loose copies are removed before the reset.</summary>
    public IReadOnlyList<FormKey> ManagedArmor { get; init; } = [];
    /// <summary>Plugin file names the build distributes outfits from; their loose armour is removed before the reset.</summary>
    public IReadOnlyList<string> ManagedPluginNames { get; init; } = [];
    /// <summary>Armour/race combinations without a model, for the post-run report.</summary>
    public IReadOnlyList<RaceInvalidArmorEntry> RaceInvalidArmor { get; init; } = [];
    public bool IncludeFollowers { get; init; }
    public bool IncludeEssential { get; init; }
    public bool IncludeUnique { get; init; } = true;
    public bool OnlyManagedActors { get; init; } = true;
    public bool DryRun { get; init; }
    public bool ResetOnCellLoad { get; init; } = true;
    public bool WriteReport { get; init; } = true;
    public bool GivePowerToPlayer { get; init; } = true;
    public float SettleDelaySeconds { get; init; } = 0.5f;
}

/// <summary>The records <see cref="ResetToolRecords.AddTo"/> created or updated.</summary>
public sealed record ResetToolRecordSet(
    Quest Quest,
    Spell Power,
    MagicEffect PowerEffect,
    Outfit EmptyOutfit,
    FormList ManagedOutfits,
    FormList ManagedArmor,
    FormList ProcessedActors,
    FormList RaceInvalidArmor,
    IReadOnlyList<FormList> RaceInvalidEntries);

/// <summary>
/// Adds the outfit reset tool (quest, lesser power, magic effect, form lists, empty outfit) to the build's ESL.
/// The scripts themselves (papyrus/source) are compiled separately; this only writes the records and their VMAD data.
/// Calling it again on the same mod updates the existing records in place, so FormIDs stay stable across rebuilds.
/// </summary>
public static class ResetToolRecords
{
    public const string QuestScriptName = "SSPG_OutfitResetQuest";
    public const string SpellScriptName = "SSPG_OutfitResetSpell";
    public const string ReportScriptName = "SSPG_OutfitReport";
    public static readonly IReadOnlyList<string> ScriptNames = [QuestScriptName, SpellScriptName, ReportScriptName];

    public const string QuestEditorId = "SSPG_OutfitResetQuest";
    public const string PowerEditorId = "SSPG_RefreshOutfitsPower";
    public const string PowerEffectEditorId = "SSPG_RefreshOutfitsEffect";
    public const string EmptyOutfitEditorId = "SSPG_EmptyOutfit";
    public const string ManagedOutfitsEditorId = "SSPG_ManagedOutfits";
    public const string ManagedArmorEditorId = "SSPG_ManagedArmor";
    public const string ProcessedActorsEditorId = "SSPG_ProcessedActors";
    public const string RaceInvalidArmorEditorId = "SSPG_RaceInvalidArmor";
    public const string RaceInvalidEntryPrefix = "SSPG_RaceInvalid_";

    public const string PowerName = "Refresh outfits nearby";

    /// <summary>Skyrim.esm CurrentFollowerFaction.</summary>
    public static readonly FormKey CurrentFollowerFaction = FormKey.Factory("05C84E:Skyrim.esm");
    /// <summary>Skyrim.esm VoiceEquip, the equip slot used by powers and shouts.</summary>
    public static readonly FormKey VoiceEquipSlot = FormKey.Factory("025BEE:Skyrim.esm");

    public static ResetToolRecordSet AddTo(ISkyrimMod mod, ResetToolOptions options)
    {
        ArgumentNullException.ThrowIfNull(mod);
        ArgumentNullException.ThrowIfNull(options);

        var emptyOutfit = GetOrAdd(mod.Outfits, EmptyOutfitEditorId);
        emptyOutfit.Items = null;

        var managedOutfits = FillList(GetOrAdd(mod.FormLists, ManagedOutfitsEditorId), options.ManagedOutfits);
        var managedArmor = FillList(GetOrAdd(mod.FormLists, ManagedArmorEditorId), options.ManagedArmor);
        // Filled by the script at runtime; must be empty in the plugin.
        var processed = FillList(GetOrAdd(mod.FormLists, ProcessedActorsEditorId), []);

        var entries = new List<FormList>();
        var validEntries = options.RaceInvalidArmor.Where(e => !e.Armor.IsNull && e.Races.Count > 0).ToList();
        for (var i = 0; i < validEntries.Count; i++)
        {
            var entry = validEntries[i];
            var list = GetOrAdd(mod.FormLists, $"{RaceInvalidEntryPrefix}{i + 1:D4}");
            // Layout read by SSPG_OutfitReport.IsRaceInvalid: the armour first, then the races.
            FillList(list, [entry.Armor, .. entry.Races.Distinct()]);
            entries.Add(list);
        }
        RemoveStaleRaceEntries(mod, validEntries.Count);
        var raceInvalid = FillList(GetOrAdd(mod.FormLists, RaceInvalidArmorEditorId), entries.Select(e => e.FormKey));

        var quest = GetOrAdd(mod.Quests, QuestEditorId);
        var effect = GetOrAdd(mod.MagicEffects, PowerEffectEditorId);
        var power = GetOrAdd(mod.Spells, PowerEditorId);

        ConfigureEffect(effect, quest, options);
        ConfigurePower(power, effect);
        ConfigureQuest(quest, options, emptyOutfit, managedOutfits, managedArmor, processed, raceInvalid, power);

        return new ResetToolRecordSet(quest, power, effect, emptyOutfit, managedOutfits, managedArmor, processed, raceInvalid, entries);
    }

    private static void ConfigureQuest(Quest quest, ResetToolOptions options, Outfit emptyOutfit, FormList managedOutfits,
        FormList managedArmor, FormList processed, FormList raceInvalid, Spell power)
    {
        quest.Name = "SSPG Outfit Reset";
        quest.Flags = Quest.Flag.StartGameEnabled;
        quest.Priority = 0;
        quest.Type = Quest.TypeEnum.None;
        quest.VirtualMachineAdapter = new QuestAdapter
        {
            Scripts =
            {
                new ScriptEntry
                {
                    Name = QuestScriptName,
                    Properties =
                    {
                        ObjectProperty("ManagedOutfits", managedOutfits.FormKey),
                        ObjectProperty("ManagedArmor", managedArmor.FormKey),
                        StringListProperty("ManagedPluginNames", options.ManagedPluginNames),
                        ObjectProperty("ProcessedActors", processed.FormKey),
                        ObjectProperty("RaceInvalidArmor", raceInvalid.FormKey),
                        ObjectProperty("EmptyOutfit", emptyOutfit.FormKey),
                        ObjectProperty("CurrentFollowerFaction", CurrentFollowerFaction),
                        ObjectProperty("RefreshPower", power.FormKey),
                        BoolProperty("GivePowerToPlayer", options.GivePowerToPlayer),
                        BoolProperty("IncludeFollowers", options.IncludeFollowers),
                        BoolProperty("IncludeEssential", options.IncludeEssential),
                        BoolProperty("IncludeUnique", options.IncludeUnique),
                        BoolProperty("OnlyManagedActors", options.OnlyManagedActors),
                        BoolProperty("DryRun", options.DryRun),
                        BoolProperty("ResetOnCellLoad", options.ResetOnCellLoad),
                        BoolProperty("WriteReport", options.WriteReport),
                        new ScriptFloatProperty { Name = "SettleDelay", Flags = ScriptProperty.Flag.Edited, Data = options.SettleDelaySeconds },
                    },
                },
            },
        };
    }

    private static void ConfigureEffect(MagicEffect effect, Quest quest, ResetToolOptions options)
    {
        effect.Name = PowerName;
        effect.Archetype = new MagicEffectArchetype(MagicEffectArchetype.TypeEnum.Script);
        effect.CastType = CastType.FireAndForget;
        effect.TargetType = TargetType.Self;
        effect.Flags = MagicEffect.Flag.NoDuration | MagicEffect.Flag.NoMagnitude | MagicEffect.Flag.NoArea | MagicEffect.Flag.Painless;
        effect.MagicSkill = ActorValue.None;
        effect.ResistValue = ActorValue.None;
        effect.SecondActorValue = ActorValue.None;
        effect.BaseCost = 0;
        effect.Description = "Refreshes the outfits of the people around you.";
        effect.VirtualMachineAdapter = new VirtualMachineAdapter
        {
            Scripts =
            {
                new ScriptEntry
                {
                    Name = SpellScriptName,
                    Properties =
                    {
                        ObjectProperty("ResetQuest", quest.FormKey),
                        BoolProperty("ShowNotification", true),
                    },
                },
            },
        };
    }

    private static void ConfigurePower(Spell power, MagicEffect effect)
    {
        power.Name = PowerName;
        power.ObjectBounds ??= new ObjectBounds();
        power.Type = SpellType.LesserPower;
        power.CastType = CastType.FireAndForget;
        power.TargetType = TargetType.Self;
        power.Flags = SpellDataFlag.ManualCostCalc;
        power.BaseCost = 0;
        power.ChargeTime = 0;
        power.CastDuration = 0;
        power.Range = 0;
        power.EquipmentType.SetTo(VoiceEquipSlot);
        power.Description = "Refreshes the outfits of the people around you.";
        power.Effects.Clear();
        power.Effects.Add(new Effect
        {
            BaseEffect = effect.ToNullableLink(),
            Data = new EffectData { Magnitude = 0, Area = 0, Duration = 0 },
        });
    }

    private static ScriptObjectProperty ObjectProperty(string name, FormKey target) => new()
    {
        Name = name,
        Flags = ScriptProperty.Flag.Edited,
        Object = target.ToLink<ISkyrimMajorRecordGetter>(),
    };

    private static ScriptBoolProperty BoolProperty(string name, bool value) => new()
    {
        Name = name,
        Flags = ScriptProperty.Flag.Edited,
        Data = value,
    };

    private static ScriptStringListProperty StringListProperty(string name, IEnumerable<string> values)
    {
        var property = new ScriptStringListProperty { Name = name, Flags = ScriptProperty.Flag.Edited };
        property.Data.AddRange(values.Where(v => !string.IsNullOrWhiteSpace(v)).Distinct(StringComparer.OrdinalIgnoreCase));
        return property;
    }

    private static FormList FillList(FormList list, IEnumerable<FormKey> items)
    {
        list.Items.Clear();
        foreach (var key in items.Where(k => !k.IsNull).Distinct())
            list.Items.Add(key.ToLink<ISkyrimMajorRecordGetter>());
        return list;
    }

    private static T GetOrAdd<T>(ISkyrimGroup<T> group, string editorId) where T : SkyrimMajorRecord, ISkyrimMajorRecordInternal
    {
        var existing = group.FirstOrDefault(r => string.Equals(r.EditorID, editorId, StringComparison.OrdinalIgnoreCase));
        return existing ?? group.AddNew(editorId);
    }

    private static void RemoveStaleRaceEntries(ISkyrimMod mod, int keepCount)
    {
        var stale = mod.FormLists
            .Where(f => f.EditorID is { } id && id.StartsWith(RaceInvalidEntryPrefix, StringComparison.OrdinalIgnoreCase)
                && (!int.TryParse(id[RaceInvalidEntryPrefix.Length..], out var n) || n > keepCount))
            .Select(f => f.FormKey)
            .ToList();
        foreach (var key in stale)
            mod.FormLists.Remove(key);
    }
}
