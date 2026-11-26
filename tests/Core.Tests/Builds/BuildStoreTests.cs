using WearableDistributor.Assignments;
using WearableDistributor.Builds;

namespace WearableDistributor.Core.Tests.Builds;

public sealed class BuildStoreTests
{
    public BuildStoreTests() => Loc.Initialize("en");

    private static string SettingsPath() => Path.Combine(TestEnvironment.NewFolder("store"), "settings.json");

    [Fact]
    public void BuildsPersistInSchema8WithABackupOfThePreviousFile()
    {
        var path = SettingsPath();
        var store = BuildStore.Open(path);
        var a = store.Create("My Build", "/tmp/out-a");
        a.Assignments.Add(new Assignment { Name = "Farmers", Who = new TargetSpec { Categories = [new CategoryPick("townsfolk.farmers")] }, Always = new FormRefData("A.esp", 0x801, "AOutfit", "A") });
        store.Update(a);
        var b = store.Create("Second play-through!");
        Assert.Equal("MyBuild", a.Slug);
        Assert.Equal("SecondPlayThrough", b.Slug);
        Assert.Equal(20, b.Priority);
        Assert.True(File.Exists(path + ".bak"));

        var reopened = BuildStore.Open(path);
        Assert.Equal(8, reopened.Preferences.SchemaVersion);
        Assert.Equal(2, reopened.Builds.Count);
        Assert.Equal(a.Id, reopened.Active!.Id);
        var farmers = reopened.Builds[0].Assignments.Single();
        Assert.Equal("townsfolk.farmers", farmers.Who.Categories.Single().Id);
        Assert.Equal(0x801u, farmers.Always!.LocalId);
    }

    [Fact]
    public void SwitchCloneRenameDeleteLinkAndPriority()
    {
        var store = BuildStore.Open(SettingsPath());
        var a = store.Create("Main");
        a.Assignments.Add(new Assignment { Name = "x" });
        store.Update(a);
        var copy = store.Clone(a.Id);
        Assert.NotEqual(a.Id, copy.Id);
        Assert.Equal("Main (copy)", copy.Name);
        Assert.NotEqual(a.Slug, copy.Slug);
        Assert.NotEqual(a.Assignments[0].Id, copy.Assignments[0].Id);
        store.Switch(copy.Id);
        Assert.Equal(copy.Id, store.Active!.Id);
        store.Rename(copy.Id, "Survival run");
        Assert.Equal("SurvivalRun", store.Find(copy.Id).Slug);
        store.LinkProfile(copy.Id, "/mo2", "Survival");
        Assert.Equal("Survival", store.Find(copy.Id).Mo2ProfileLink!.Profile);
        store.SetPriority(copy.Id, 5);
        Assert.Equal("!SSPG_05_SurvivalRun_DISTR.ini", store.Find(copy.Id).Files.Ini);
        Assert.Throws<ArgumentOutOfRangeException>(() => store.SetPriority(copy.Id, 100));

        // Once written, the file names are frozen.
        var written = store.Find(copy.Id);
        written.LastPatch = new LastPatchInfo { LoadOrderFingerprint = "x" };
        store.Rename(copy.Id, "Renamed");
        Assert.Equal("SurvivalRun", store.Find(copy.Id).Slug);
        Assert.Throws<InvalidOperationException>(() => store.SetPriority(copy.Id, 7));

        store.Delete(copy.Id);
        Assert.Single(store.Builds);
        Assert.Equal(a.Id, store.Active!.Id);
    }

    [Fact]
    public void ExportAndImportRoundTripAsANewBuild()
    {
        var store = BuildStore.Open(SettingsPath());
        var a = store.Create("Shared");
        a.Assignments.Add(new Assignment
        {
            Name = "Bandits", Who = new TargetSpec { Categories = [new CategoryPick("bandits")], Sex = SexChoice.Women },
            Sometimes = new SometimesSpec { Entries = [new PickOneEntry { Outfit = new FormRefData("B.esp", 0x802), Share = 40 }], KeepOriginalShare = 60, Stability = Stability.LockIntoSave },
        });
        a.LastPatch = new LastPatchInfo { LoadOrderFingerprint = "abc" };
        store.Update(a);
        var file = Path.Combine(TestEnvironment.NewFolder(), "shared" + BuildStore.ExportExtension);
        store.Export(a.Id, file);
        Assert.Contains("\"format\": \"sspg-build\"", File.ReadAllText(file), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("LockIntoSave", File.ReadAllText(file));

        var imported = store.Import(file, "/tmp/elsewhere");
        Assert.NotEqual(a.Id, imported.Id);
        Assert.NotEqual(a.Slug, imported.Slug);
        Assert.Null(imported.LastPatch);
        Assert.Equal("/tmp/elsewhere", imported.OutputFolder);
        Assert.Equal(SexChoice.Women, imported.Assignments[0].Who.Sex);
        Assert.Equal(Stability.LockIntoSave, imported.Assignments[0].Sometimes!.Stability);

        File.WriteAllText(file, "{\"format\":\"something-else\"}");
        Assert.Throws<InvalidDataException>(() => BuildStore.ReadExport(file));
    }

    [Fact]
    public void SettingsFromANewerAppAreReadOnly()
    {
        var path = SettingsPath();
        File.WriteAllText(path, "{\"SchemaVersion\": 9, \"Language\": \"en\", \"Builds\": [{\"Id\": \"future\", \"Name\": \"Future\"}]}");
        var store = BuildStore.Open(path);
        Assert.True(store.IsReadOnly);
        Assert.Equal("Future", store.Builds.Single().Name);
        Assert.Throws<InvalidOperationException>(() => store.Create("x"));
        Assert.Contains("\"SchemaVersion\": 9", File.ReadAllText(path));
    }
    [Fact]
    public void EnumsAreStoredAsNamesAndNumbersAreStillRead()
    {
        var path = SettingsPath();
        var store = BuildStore.Open(path);
        var build = store.Create("Names");
        build.Assignments.Add(new Assignment
        {
            Name = "x", Who = new TargetSpec { Sex = SexChoice.Women, Level = LevelBand.Strong },
            Sometimes = new SometimesSpec { Stability = Stability.LockIntoSave },
        });
        store.Update(build);
        var text = File.ReadAllText(path);
        Assert.Contains("\"Sex\": \"Women\"", text);
        Assert.Contains("\"Stability\": \"LockIntoSave\"", text);
        Assert.Contains("\"Level\": \"Strong\"", text);

        // Files written with numbers (earlier 0.5 previews) still load.
        File.WriteAllText(path, text.Replace("\"Women\"", "2").Replace("\"LockIntoSave\"", "2").Replace("\"Strong\"", "3"));
        var assignment = BuildStore.Open(path).Builds.Single().Assignments.Single();
        Assert.Equal(SexChoice.Women, assignment.Who.Sex);
        Assert.Equal(Stability.LockIntoSave, assignment.Sometimes!.Stability);
        Assert.Equal(LevelBand.Strong, assignment.Who.Level);

        var session = Path.Combine(Path.GetDirectoryName(path)!, "session.json");
        new WearableDistributor.Session.SessionSettings { SetupKind = GameSetupKind.Demo, FirstRunDone = true }.Save(session);
        Assert.Contains("\"SetupKind\": \"Demo\"", File.ReadAllText(session));
        File.WriteAllText(session, File.ReadAllText(session).Replace("\"Demo\"", ((int)GameSetupKind.Demo).ToString()));
        Assert.Equal(GameSetupKind.Demo, WearableDistributor.Session.SessionSettings.Load(session).SetupKind);
    }
}
