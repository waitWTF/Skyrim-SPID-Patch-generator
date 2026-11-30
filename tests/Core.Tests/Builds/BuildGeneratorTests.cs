using System.Text;
using Mutagen.Bethesda;
using Mutagen.Bethesda.Skyrim;
using WearableDistributor.Assignments;
using WearableDistributor.Builds;
using WearableDistributor.Core.Tests.Assignments;

namespace WearableDistributor.Core.Tests.Builds;

public sealed class BuildGeneratorTests
{
    public BuildGeneratorTests() => Loc.Initialize("en");

    private static BuildEnvironment Env => DemoBuildFixture.Environment;

    private static Dictionary<string, string> Hashes(string folder) => Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
        .Where(p => !Path.GetFileName(p).StartsWith('.'))
        .ToDictionary(p => Path.GetRelativePath(folder, p), p => BuildManifest.Sha256(File.ReadAllBytes(p)));

    private static Build PoolBuild()
    {
        var build = DemoBuildFixture.NewBuild();
        build.Assignments[1].Sometimes!.Stability = Stability.MayChangeOverTime;
        build.IncludeResetTool = true;
        return build;
    }

    [Fact]
    public void FilesAreNamedByPriorityAndSlugAndThePluginOnlyAppearsWhenRecordsAreNeeded()
    {
        var plain = BuildGenerator.Plan(DemoBuildFixture.NewBuild(), Env);
        Assert.Equal(["!SSPG_10_DemoBuild.manifest.json", "!SSPG_10_DemoBuild_DISTR.ini"], plain.Files.Select(f => f.RelativePath).Order(StringComparer.Ordinal));

        var pools = BuildGenerator.Plan(PoolBuild(), Env);
        var plugin = pools.Files.Single(f => f.RelativePath == "!SSPG_10_DemoBuild.esp");
        var path = Path.Combine(pools.StagingFolder, plugin.RelativePath);
        using var mod = SkyrimMod.CreateFromBinaryOverlay(new Noggog.FilePath(path), SkyrimRelease.SkyrimSE);
        Assert.True(mod.ModHeader.Flags.HasFlag(SkyrimModHeader.HeaderFlag.Small));
        Assert.Contains(mod.Outfits, o => o.EditorID!.EndsWith("_Pick", StringComparison.Ordinal));
        Assert.Contains(mod.Quests, q => q.EditorID == WearableDistributor.ResetTool.ResetToolRecords.QuestEditorId);
        Assert.All(mod.EnumerateMajorRecords(), r => Assert.InRange(r.FormKey.ID, 0x800u, 0xFFFu));
        Assert.True(pools.NeedsWindowsCompile);
        Assert.Contains(pools.Notes, n => n.Contains("Windows", StringComparison.Ordinal));
        Assert.Contains(plugin.RecordSummary, r => r.StartsWith("+ Outfit ", StringComparison.Ordinal));
        var ini = Encoding.UTF8.GetString(pools.Files.Single(f => f.IsIni).Content!);
        var pool = mod.Outfits.Single(o => o.EditorID!.EndsWith("_Pick", StringComparison.Ordinal));
        Assert.Contains($"Outfit = 0x{pool.FormKey.ID:X}~!SSPG_10_DemoBuild.esp|", ini);
    }

    [Fact]
    public void GenerationIsIdempotentAndByteIdentical()
    {
        var build = PoolBuild();
        var first = BuildGenerator.Apply(BuildGenerator.Plan(build, Env));
        Assert.False(first.NoChanges);
        var before = Hashes(build.OutputFolder);
        var again = BuildGenerator.Plan(build, Env);
        Assert.False(again.HasChanges);
        Assert.False(again.People.Any);
        Assert.True(BuildGenerator.Apply(again).NoChanges);
        Assert.Equal(before, Hashes(build.OutputFolder));

        // A fresh folder gets the very same INI and plugin bytes (no timestamps, stable ordering).
        var twin = PoolBuild(); twin.Id = build.Id;
        twin.Assignments.Clear(); twin.Assignments.AddRange(build.Assignments);
        BuildGenerator.Apply(BuildGenerator.Plan(twin, Env));
        var other = Hashes(twin.OutputFolder);
        Assert.Equal(before["!SSPG_10_DemoBuild_DISTR.ini"], other["!SSPG_10_DemoBuild_DISTR.ini"]);
        Assert.Equal(before["!SSPG_10_DemoBuild.esp"], other["!SSPG_10_DemoBuild.esp"]);
    }

    [Fact]
    public void RecordIdsStayStableWhenTheBuildChanges()
    {
        var build = PoolBuild();
        BuildGenerator.Apply(BuildGenerator.Plan(build, Env));
        var ids = BuildManifest.TryRead(Path.Combine(build.OutputFolder, build.Files.Manifest))!.RecordIds;
        build.Assignments[1].Sometimes!.Entries[0].Share = 30;
        build.Assignments[1].Sometimes!.KeepOriginalShare = 35;
        var plan = BuildGenerator.Plan(build, Env);
        Assert.Contains(plan.Files, f => f.IsIni && f.Change == FileChangeKind.Modified);
        BuildGenerator.Apply(plan);
        var after = BuildManifest.TryRead(Path.Combine(build.OutputFolder, build.Files.Manifest))!.RecordIds;
        foreach (var (id, value) in ids) Assert.Equal(value, after[id]);
    }

    [Fact]
    public void ABackupExistsBeforeEveryWrite()
    {
        var build = DemoBuildFixture.NewBuild();
        BuildGenerator.Apply(BuildGenerator.Plan(build, Env));
        var iniPath = Path.Combine(build.OutputFolder, build.Files.Ini);
        var original = File.ReadAllBytes(iniPath);
        build.Assignments[1].Sometimes!.Entries[1].Share = 20;
        build.Assignments[1].Sometimes!.KeepOriginalShare = 40;
        var result = BuildGenerator.Apply(BuildGenerator.Plan(build, Env));
        Assert.False(result.NoChanges);
        var backups = Directory.GetDirectories(PatchOutputTransaction.BackupRootFor(build.OutputFolder)).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(2, backups.Count);
        var latest = backups[^1];
        var snapshot = File.ReadAllText(Path.Combine(latest, "backup.json"));
        Assert.Contains("!SSPG_10_DemoBuild_DISTR.ini", snapshot);
        Assert.Contains(Directory.GetFiles(latest, "*.bin"), f => File.ReadAllBytes(f).AsSpan().SequenceEqual(original));
        Assert.NotEqual(original, File.ReadAllBytes(iniPath));

        BuildGenerator.RestoreLastBackup(build.OutputFolder);
        Assert.Equal(original, File.ReadAllBytes(iniPath));
    }

    [Fact]
    public void HandEditedIniIsDetectedAndMergeKeepsForeignLines()
    {
        var build = DemoBuildFixture.NewBuild();
        BuildGenerator.Apply(BuildGenerator.Plan(build, Env));
        var iniPath = Path.Combine(build.OutputFolder, build.Files.Ini);
        var text = File.ReadAllText(iniPath);
        const string mine = "Keyword = MyOwnKeyword|NONE|BanditFaction";
        File.WriteAllText(iniPath, text + "; my own note\r\n" + mine + "\r\n");

        build.Assignments[1].Sometimes!.Entries[0].Share = 30;
        build.Assignments[1].Sometimes!.KeepOriginalShare = 35;
        var plan = BuildGenerator.Plan(build, Env);
        var ini = plan.Files.Single(f => f.IsIni);
        Assert.True(ini.HandEdited);
        Assert.Contains("+Outfit = ", ini.UnifiedDiff);
        // The preview matches the choice: merge keeps their lines, overwrite removes them, keep changes nothing.
        var mergeDiff = BuildGenerator.DiffFor(plan, ini, HandEditChoice.Merge)!;
        Assert.DoesNotContain("-" + mine, mergeDiff);
        Assert.DoesNotContain("-; my own note", mergeDiff);
        Assert.Contains(" " + mine, mergeDiff); // it moves above the managed block and is shown as kept
        Assert.Contains("-" + mine, BuildGenerator.DiffFor(plan, ini, HandEditChoice.Overwrite));
        Assert.Null(BuildGenerator.DiffFor(plan, ini, HandEditChoice.KeepTheirs));
        BuildGenerator.Apply(plan, HandEditChoice.Merge);

        var merged = File.ReadAllText(iniPath);
        var marker = merged.IndexOf(AssignmentCompiler.ManagedMarker, StringComparison.Ordinal);
        Assert.True(merged.IndexOf(mine, StringComparison.Ordinal) is var at && at >= 0 && at < marker);
        Assert.Contains("; my own note", merged[..marker]);
        Assert.Contains("|NONE|30!", merged[marker..]);
        Assert.Equal(1, merged.Split(mine).Length - 1);

        // The merged file is now ours: no hand-edit warning, nothing to do, and the foreign lines stay on later saves.
        var next = BuildGenerator.Plan(build, Env);
        Assert.False(next.HasChanges);
        build.Assignments[1].Sometimes!.Entries[0].Share = 40;
        build.Assignments[1].Sometimes!.KeepOriginalShare = 25;
        var later = BuildGenerator.Plan(build, Env);
        Assert.False(later.Files.Single(f => f.IsIni).HandEdited);
        BuildGenerator.Apply(later);
        Assert.Contains(mine, File.ReadAllText(iniPath));
    }

    [Fact]
    public void KeepTheirsLeavesAHandEditedFileAloneAndOverwriteReplacesIt()
    {
        var build = DemoBuildFixture.NewBuild();
        BuildGenerator.Apply(BuildGenerator.Plan(build, Env));
        var iniPath = Path.Combine(build.OutputFolder, build.Files.Ini);
        File.AppendAllText(iniPath, "; edited\r\n");
        var edited = File.ReadAllBytes(iniPath);
        var keep = BuildGenerator.Apply(BuildGenerator.Plan(build, Env), HandEditChoice.KeepTheirs);
        Assert.Contains(build.Files.Ini, keep.KeptTheirs);
        Assert.Equal(edited, File.ReadAllBytes(iniPath));
        BuildGenerator.Apply(BuildGenerator.Plan(build, Env), HandEditChoice.Overwrite);
        Assert.DoesNotContain("; edited", File.ReadAllText(iniPath));
    }

    [Fact]
    public void PeopleDiffCountsNewChangedAndRestoredPeople()
    {
        var build = DemoBuildFixture.NewBuild();
        var plan = BuildGenerator.Plan(build, Env);
        Assert.True(plan.People.NewClothes > 0);
        Assert.Equal(0, plan.People.BackToNormal);
        Assert.StartsWith("+", plan.People.Text);
        BuildGenerator.Apply(plan);
        build.Assignments.RemoveAt(0);
        var removed = BuildGenerator.Plan(build, Env);
        Assert.True(removed.People.BackToNormal > 0);
    }

    [Fact]
    public void NoLongerNeededPluginIsRemoved()
    {
        var build = PoolBuild();
        BuildGenerator.Apply(BuildGenerator.Plan(build, Env));
        Assert.True(File.Exists(Path.Combine(build.OutputFolder, build.Files.Plugin)));
        build.IncludeResetTool = false;
        build.Assignments[1].Sometimes!.Stability = Stability.StablePerCharacter;
        var plan = BuildGenerator.Plan(build, Env);
        Assert.Contains(plan.Files, f => f.IsPlugin && f.Change == FileChangeKind.Removed);
        var result = BuildGenerator.Apply(plan);
        Assert.Contains(build.Files.Plugin, result.Removed);
        Assert.False(File.Exists(Path.Combine(build.OutputFolder, build.Files.Plugin)));
    }

    [Fact]
    public void ModListChangesAskForARepatch()
    {
        var build = DemoBuildFixture.NewBuild();
        Assert.False(BuildGenerator.NeedsRepatch(build, Env.LoadOrderFingerprint));
        BuildGenerator.Apply(BuildGenerator.Plan(build, Env));
        Assert.Equal(Env.LoadOrderFingerprint, build.LastPatch!.LoadOrderFingerprint);
        Assert.False(BuildGenerator.NeedsRepatch(build, Env.LoadOrderFingerprint));
        Assert.True(BuildGenerator.NeedsRepatch(build, "different"));
    }

    [Fact]
    public void LegacyBuildsAreNotWrittenByTheNewGenerator()
    {
        var build = DemoBuildFixture.NewBuild();
        build.IsLegacy = true;
        Assert.Equal("WearableDistributor_DISTR.ini", build.Files.Ini);
        Assert.Throws<InvalidOperationException>(() => BuildGenerator.Plan(build, Env));
    }
}
