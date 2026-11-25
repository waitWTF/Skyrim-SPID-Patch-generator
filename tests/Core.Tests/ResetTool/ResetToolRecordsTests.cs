using Mutagen.Bethesda;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Plugins.Records;
using Mutagen.Bethesda.Skyrim;
using WearableDistributor.ResetTool;

namespace WearableDistributor.Core.Tests.ResetTool;

public sealed class ResetToolRecordsTests
{
    private static readonly ModKey BuildKey = ModKey.FromFileName("SSPG_TestBuild.esl");
    private static readonly FormKey ArmorA = FormKey.Factory("000801:OutfitMod.esp");
    private static readonly FormKey ArmorB = FormKey.Factory("000802:OutfitMod.esp");
    private static readonly FormKey KhajiitRace = FormKey.Factory("013745:Skyrim.esm");
    private static readonly FormKey ArgonianRace = FormKey.Factory("013740:Skyrim.esm");

    private static (SkyrimMod Mod, Outfit Distributed) NewBuild()
    {
        var mod = new SkyrimMod(BuildKey, SkyrimRelease.SkyrimSE);
        mod.ModHeader.Flags |= SkyrimModHeader.HeaderFlag.Small;
        var outfit = mod.Outfits.AddNew("SSPG_Outfit_Test");
        outfit.Items = [ArmorA.ToLink<IOutfitTargetGetter>(), ArmorB.ToLink<IOutfitTargetGetter>()];
        return (mod, outfit);
    }

    private static ResetToolOptions Options(Outfit distributed) => new()
    {
        ManagedOutfits = [distributed.FormKey],
        ManagedArmor = [ArmorA, ArmorB],
        ManagedPluginNames = ["OutfitMod.esp", "outfitmod.esp", ""],
        RaceInvalidArmor = [new RaceInvalidArmorEntry(ArmorA, [KhajiitRace, ArgonianRace]), new RaceInvalidArmorEntry(ArmorB, [])],
        DryRun = true,
    };

    private static string WriteAndPath(SkyrimMod mod)
    {
        var dir = Path.Combine(TestEnvironment.Root, "reset-tool", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, BuildKey.FileName);
        mod.WriteToBinary(path);
        return path;
    }

    private static IScriptEntryGetter Script(IAVirtualMachineAdapterGetter? adapter, string name)
    {
        Assert.NotNull(adapter);
        return Assert.Single(adapter!.Scripts, s => s.Name == name);
    }

    private static T Property<T>(IScriptEntryGetter script, string name) where T : class, IScriptPropertyGetter
        => Assert.IsAssignableFrom<T>(Assert.Single(script.Properties, p => p.Name == name));

    [Fact]
    public void RecordsRoundTripThroughAnEslWithScriptsAndProperties()
    {
        var (mod, distributed) = NewBuild();
        var set = ResetToolRecords.AddTo(mod, Options(distributed));
        var path = WriteAndPath(mod);

        using var read = SkyrimMod.CreateFromBinaryOverlay(new Noggog.FilePath(path), SkyrimRelease.SkyrimSE);
        Assert.True(read.ModHeader.Flags.HasFlag(SkyrimModHeader.HeaderFlag.Small));

        var quest = Assert.Single(read.Quests);
        Assert.Equal(ResetToolRecords.QuestEditorId, quest.EditorID);
        Assert.True(quest.Flags.HasFlag(Quest.Flag.StartGameEnabled));
        var questScript = Script(quest.VirtualMachineAdapter, ResetToolRecords.QuestScriptName);
        Assert.Equal(set.ManagedOutfits.FormKey, Property<IScriptObjectPropertyGetter>(questScript, "ManagedOutfits").Object.FormKey);
        Assert.Equal(set.ManagedArmor.FormKey, Property<IScriptObjectPropertyGetter>(questScript, "ManagedArmor").Object.FormKey);
        Assert.Equal(set.ProcessedActors.FormKey, Property<IScriptObjectPropertyGetter>(questScript, "ProcessedActors").Object.FormKey);
        Assert.Equal(set.RaceInvalidArmor.FormKey, Property<IScriptObjectPropertyGetter>(questScript, "RaceInvalidArmor").Object.FormKey);
        Assert.Equal(set.EmptyOutfit.FormKey, Property<IScriptObjectPropertyGetter>(questScript, "EmptyOutfit").Object.FormKey);
        Assert.Equal(set.Power.FormKey, Property<IScriptObjectPropertyGetter>(questScript, "RefreshPower").Object.FormKey);
        Assert.Equal(ResetToolRecords.CurrentFollowerFaction, Property<IScriptObjectPropertyGetter>(questScript, "CurrentFollowerFaction").Object.FormKey);
        Assert.Equal(["OutfitMod.esp"], Property<IScriptStringListPropertyGetter>(questScript, "ManagedPluginNames").Data);
        Assert.False(Property<IScriptBoolPropertyGetter>(questScript, "IncludeFollowers").Data);
        Assert.False(Property<IScriptBoolPropertyGetter>(questScript, "IncludeEssential").Data);
        Assert.True(Property<IScriptBoolPropertyGetter>(questScript, "IncludeUnique").Data);
        Assert.True(Property<IScriptBoolPropertyGetter>(questScript, "DryRun").Data);
        Assert.Equal(0.5f, Property<IScriptFloatPropertyGetter>(questScript, "SettleDelay").Data);

        var effect = Assert.Single(read.MagicEffects);
        Assert.Equal(ResetToolRecords.PowerEffectEditorId, effect.EditorID);
        Assert.Equal(MagicEffectArchetype.TypeEnum.Script, Assert.IsAssignableFrom<IMagicEffectArchetypeGetter>(effect.Archetype).Type);
        var effectScript = Script(effect.VirtualMachineAdapter, ResetToolRecords.SpellScriptName);
        Assert.Equal(quest.FormKey, Property<IScriptObjectPropertyGetter>(effectScript, "ResetQuest").Object.FormKey);

        var power = Assert.Single(read.Spells);
        Assert.Equal(ResetToolRecords.PowerEditorId, power.EditorID);
        Assert.Equal(SpellType.LesserPower, power.Type);
        Assert.Equal(ResetToolRecords.PowerName, power.Name?.String);
        Assert.Equal(effect.FormKey, Assert.Single(power.Effects).BaseEffect.FormKey);
        Assert.Equal(ResetToolRecords.VoiceEquipSlot, power.EquipmentType.FormKey);
    }

    [Fact]
    public void FormListsAndEmptyOutfitHaveTheExpectedContent()
    {
        var (mod, distributed) = NewBuild();
        ResetToolRecords.AddTo(mod, Options(distributed));
        using var read = SkyrimMod.CreateFromBinaryOverlay(new Noggog.FilePath(WriteAndPath(mod)), SkyrimRelease.SkyrimSE);

        var lists = read.FormLists.ToDictionary(f => f.EditorID!, f => f.Items.Select(i => i.FormKey).ToList());
        Assert.Equal([distributed.FormKey], lists[ResetToolRecords.ManagedOutfitsEditorId]);
        Assert.Equal([ArmorA, ArmorB], lists[ResetToolRecords.ManagedArmorEditorId]);
        Assert.Empty(lists[ResetToolRecords.ProcessedActorsEditorId]);

        // Entries without races are dropped; each entry is [armour, races...].
        var entry = Assert.Single(lists[ResetToolRecords.RaceInvalidArmorEditorId]);
        var entryList = read.FormLists.Single(f => f.FormKey == entry);
        Assert.Equal(ResetToolRecords.RaceInvalidEntryPrefix + "0001", entryList.EditorID);
        Assert.Equal([ArmorA, KhajiitRace, ArgonianRace], lists[entryList.EditorID!]);

        var empty = read.Outfits.Single(o => o.EditorID == ResetToolRecords.EmptyOutfitEditorId);
        Assert.True(empty.Items is null || empty.Items.Count == 0);
        Assert.All(read.EnumerateMajorRecords(), r => Assert.StartsWith("SSPG_", r.EditorID));
    }

    [Fact]
    public void RunningTwiceUpdatesInPlaceAndKeepsFormKeys()
    {
        var (mod, distributed) = NewBuild();
        var first = ResetToolRecords.AddTo(mod, Options(distributed));
        var second = ResetToolRecords.AddTo(mod, Options(distributed) with { RaceInvalidArmor = [], DryRun = false, IncludeFollowers = true });

        Assert.Equal(first.Quest.FormKey, second.Quest.FormKey);
        Assert.Equal(first.Power.FormKey, second.Power.FormKey);
        Assert.Equal(first.PowerEffect.FormKey, second.PowerEffect.FormKey);
        Assert.Single(mod.Quests);
        Assert.Single(mod.Spells);
        Assert.DoesNotContain(mod.FormLists, f => f.EditorID!.StartsWith(ResetToolRecords.RaceInvalidEntryPrefix, StringComparison.Ordinal));
        Assert.Empty(second.RaceInvalidArmor.Items);

        var script = Assert.Single(second.Quest.VirtualMachineAdapter!.Scripts);
        Assert.False(Assert.IsType<ScriptBoolProperty>(script.Properties.Single(p => p.Name == "DryRun")).Data);
        Assert.True(Assert.IsType<ScriptBoolProperty>(script.Properties.Single(p => p.Name == "IncludeFollowers")).Data);
    }

    [Fact]
    public void QuestPropertiesMatchThePapyrusScriptDeclarations()
    {
        // Every property the builder fills must be declared in the .psc, or the game ignores it silently.
        var root = PapyrusAssetCheckTests.FindPapyrusRoot();
        var (mod, distributed) = NewBuild();
        var set = ResetToolRecords.AddTo(mod, Options(distributed));
        AssertDeclared(Path.Combine(root, "source", ResetToolRecords.QuestScriptName + ".psc"), set.Quest.VirtualMachineAdapter!);
        AssertDeclared(Path.Combine(root, "source", ResetToolRecords.SpellScriptName + ".psc"), set.PowerEffect.VirtualMachineAdapter!);
    }

    private static void AssertDeclared(string psc, IAVirtualMachineAdapterGetter adapter)
    {
        var text = File.ReadAllText(psc);
        foreach (var property in adapter.Scripts.SelectMany(s => s.Properties))
            Assert.Matches($@"(?m)^\s*\S+\s+Property\s+{property.Name}\b", text);
    }
}
