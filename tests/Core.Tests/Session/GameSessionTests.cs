using WearableDistributor.Safety;
using WearableDistributor.Session;

namespace WearableDistributor.Core.Tests.Session;

public sealed class GameSessionTests
{
    private static GameSessionOptions Options(string root) => new()
    {
        DemoFolder = Path.Combine(root, "demo"), CorrectionsPath = Path.Combine(root, "corrections.json"), Cache = new ScanCache(Path.Combine(root, "cache"))
    };

    /// <summary>One demo session shared by the read-only tests (the demo takes a few seconds to generate and read).</summary>
    private static readonly Lazy<(GameSession Session, SessionOpenResult Result, List<SessionProgress> Progress, string Root)> Shared = new(() =>
    {
        Loc.Initialize("en"); // names below are asserted in English; other tests may leave another language active
        var root = TestEnvironment.NewFolder("shared-session");
        var session = new GameSession(Options(root));
        var progress = new List<SessionProgress>();
        var result = session.OpenAsync(session.DemoCandidate, new SyncProgress<SessionProgress>(progress.Add)).GetAwaiter().GetResult();
        return (session, result, progress, root);
    });

    private sealed class SyncProgress<T>(Action<T> report) : IProgress<T> { public void Report(T value) => report(value); }

    [Fact]
    public async Task Discover_always_offers_the_demo_last()
    {
        var session = new GameSession(Options(TestEnvironment.NewFolder()));
        var found = await session.DiscoverAsync(TestContext.Current.CancellationToken);
        Assert.Equal(GameSetupKind.Demo, found[^1].Kind);
        Assert.Equal("Demo game · no Skyrim needed", GameSession.LabelFor(found[^1]));
    }

    [Fact]
    public void Opening_the_demo_creates_it_and_reports_reading_progress()
    {
        var (session, result, progress, root) = Shared.Value;
        Assert.True(File.Exists(Path.Combine(root, "demo", DemoGameGenerator.ManifestName)));
        Assert.True(session.IsOpen);
        Assert.Equal(GameSetupKind.Demo, session.Setup!.Kind);
        Assert.True(session.ResolvedSetup!.IsMo2);
        Assert.Equal("Demo game · no Skyrim needed", session.SetupLabel);
        Assert.Equal(6, result.ModsRead);
        Assert.Empty(result.Skipped);
        Assert.Contains(progress, p => p.Stage == SessionStage.Reading && p.Total == 6);
        Assert.Equal(SessionStage.Done, progress[^1].Stage);
        Assert.True(session.Npcs.Count > 200);
        Assert.All(session.Npcs, npc => Assert.True(npc.Record.IsHumanoid));
    }

    [Fact]
    public void Categories_have_counts_and_uncategorized_folders_per_mod()
    {
        var session = Shared.Value.Session;
        Loc.Initialize("en");
        var bandits = session.Categories.Single(c => c.Id == "bandits");
        Assert.Equal("Bandits", bandits.Name);
        Assert.True(bandits.Count > 0);
        Assert.Equal(bandits.Count, bandits.Children.Sum(c => c.Count));
        var uncategorized = session.Categories[^1];
        Assert.Equal(TaxonomyTree.UncategorizedGroupId, uncategorized.Id);
        Assert.Contains(uncategorized.Children, c => c.IsUncategorizedFromMod && c.Name == $"Uncategorized (from {DemoGameGenerator.FolkMod})");
        Assert.All(session.Categories.SelectMany(c => c.Children), leaf => Assert.True(leaf.Count > 0));
    }

    [Fact]
    public void Third_party_distribution_files_dress_hunters_and_bandits()
    {
        var session = Shared.Value.Session;
        Assert.Equal(2, session.DistributionFiles.Count);
        var dressed = session.Npcs.Where(n => n.Dress.IsDressedByRule).ToList();
        Assert.NotEmpty(dressed);
        var hunter = dressed.First(n => n.Record.InFaction("HunterFaction"));
        var rule = hunter.Dress.Rules.First(r => r.Applies);
        Assert.Equal(DemoGameGenerator.RangerMod, rule.ProvidingMod);
        Assert.Equal(0.6, rule.Chance, 3);
        Assert.Equal("Demo Ranger Outfit", rule.OutfitName);
        Assert.NotNull(rule.OutfitId);
        Assert.Contains(hunter.Dress.Explanations, e => e.Contains("about 60 of 100 times", StringComparison.Ordinal));
        Assert.Contains(dressed, n => n.Dress.Rules.Any(r => r.Applies && r.ProvidingMod == DemoGameGenerator.BanditMod));
        Assert.Contains(session.Npcs, n => !n.Dress.IsDressedByRule);
    }

    [Fact]
    public void Beast_races_skip_the_scrap_plate_rule()
    {
        var session = Shared.Value.Session;
        var khajiit = session.Npcs.Where(n => n.Record.Race?.EditorId is "KhajiitRace" or "ArgonianRace")
            .SelectMany(n => n.Dress.Rules).Where(r => r.OutfitName.Contains("Scrap Plate", StringComparison.Ordinal) || r.OutfitName.Contains("Plate", StringComparison.Ordinal)).ToList();
        Assert.All(khajiit, rule => { Assert.False(rule.CanWear); Assert.Equal(0, rule.WinProbability); });
    }

    [Fact]
    public void Outfit_catalog_lists_mod_outfits_with_sex_support_givers_and_safety()
    {
        var session = Shared.Value.Session;
        Assert.DoesNotContain(session.Outfits, o => o.Plugin is "Skyrim.esm" or "Dawnguard.esm");
        Assert.Contains(session.OutfitMods, m => m.Mod == DemoGameGenerator.RangerMod && m.Count == 2);
        var huntress = session.Outfits.Single(o => o.EditorId == "DemoRangerHuntressOutfit");
        Assert.Equal(SexSupport.WomenOnly, huntress.Sex);
        Assert.Contains(huntress.Safety.Findings, f => f.Rule == SafetyRules.FemaleOnlyModel && f.Severity == SafetySeverity.Blocking);
        Assert.True(huntress.HasWarnings);
        Assert.False(huntress.IsGivenOut);

        var ranger = session.Outfits.Single(o => o.EditorId == "DemoRangerOutfit");
        Assert.Equal(SexSupport.Both, ranger.Sex);
        Assert.True(ranger.IsGivenOut);
        Assert.Contains(ranger.GivenBy, g => g.ProvidingMod == DemoGameGenerator.RangerMod && g.People > 0 && Math.Abs(g.AverageChance - 0.6) < 0.01);

        var plate = session.Outfits.Single(o => o.EditorId == "DemoBanditPlateOutfit");
        Assert.True(plate.IsGivenOut);
        Assert.Contains(plate.Safety.Findings, f => f.Rule == SafetyRules.RaceNotCovered);
        Assert.Contains(session.Outfits.Single(o => o.EditorId == "DemoNobleEmptyOutfit").Safety.Findings, f => f.Rule == SafetyRules.EmptyOutfit);
        Assert.Contains(session.Outfits.Single(o => o.EditorId == "DemoNobleLayeredOutfit").Safety.Findings, f => f.Rule == SafetyRules.SlotConflict);
    }

    [Fact]
    public void Plain_explanations_and_names_avoid_jargon()
    {
        var session = Shared.Value.Session;
        string[] jargon = ["FormID", "EditorID", "OTFT", "keyword", "faction", "LVLN", "_DISTR", ".esp", ".esm", "0x"];
        foreach (var npc in session.Npcs)
            foreach (var text in npc.Dress.Explanations.Append(npc.Dress.MostLikely.Name))
                Assert.DoesNotContain(jargon, j => text.Contains(j, StringComparison.OrdinalIgnoreCase));
        Assert.Equal("Farm Clothes", PlainNames.FromEditorId("MDF_FarmClothes02"));
        Assert.Equal("Demo Ranger Huntress Outfit", PlainNames.FromEditorId("DemoRangerHuntressOutfit"));
        Assert.Equal("about 40 of 100 times", GameSession.AboutOutOf100(0.4));
    }

    [Fact]
    public async Task Confirming_a_suggestion_persists_and_survives_reopening()
    {
        var root = TestEnvironment.NewFolder();
        var session = new GameSession(Options(root));
        await session.OpenAsync(session.DemoCandidate, cancellationToken: TestContext.Current.CancellationToken);
        var suggested = session.Npcs.First(n => n.Record.Status == CategoryStatus.Suggested).Record;
        var target = suggested.SuggestedCategoryId!;
        var before = session.Categories.SelectMany(c => c.Children).Single(c => c.Id == target).Count;
        var changed = 0;
        session.CategoriesChanged += (_, _) => changed++;

        session.CorrectCategory(suggested, target);
        Assert.Equal(1, changed);
        Assert.Equal(CategoryStatus.Corrected, suggested.Status);
        Assert.Equal(before + 1, session.Categories.SelectMany(c => c.Children).Single(c => c.Id == target).Count);
        Assert.True(File.Exists(Path.Combine(root, "corrections.json")));

        var again = new GameSession(Options(root));
        var reopened = await again.OpenAsync(again.DemoCandidate, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(reopened.FromCache);
        var record = again.Find(suggested.Key)!.Record;
        Assert.Equal(target, record.CategoryId);
        Assert.Equal(CategoryStatus.Corrected, record.Status);
    }

    [Fact]
    public async Task Changed_mods_are_noticed_and_the_cache_is_keyed_by_the_load_order()
    {
        var root = TestEnvironment.NewFolder();
        var session = new GameSession(Options(root));
        var first = await session.OpenAsync(session.DemoCandidate, cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(first.FromCache);
        Assert.False(session.HasChangedSinceOpen());

        var distr = Path.Combine(root, "demo", "mods", DemoGameGenerator.RangerMod, "DemoRangerOutfits_DISTR.ini");
        File.AppendAllText(distr, "; touched\n");
        File.SetLastWriteTimeUtc(distr, DateTime.UtcNow.AddMinutes(1));
        Assert.True(session.HasChangedSinceOpen());

        var second = await session.RescanAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(second.FromCache);
        Assert.False(session.HasChangedSinceOpen());
        var third = await session.RescanAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(third.FromCache);
    }

    [Fact]
    public async Task Opening_can_be_cancelled()
    {
        var session = new GameSession(Options(TestEnvironment.NewFolder()));
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.OpenAsync(session.DemoCandidate, cancellationToken: cancel.Token));
        Assert.False(session.IsOpen);
    }

    [Fact]
    public void Session_settings_remember_the_setup_and_the_first_run()
    {
        var path = Path.Combine(TestEnvironment.NewFolder(), "session.json");
        Assert.False(SessionSettings.Load(path).FirstRunDone);
        var settings = new SessionSettings();
        settings.Remember(GameSetupDiscovery.Demo("/tmp/demo/Game/Data"), "Demo game");
        settings.Save(path);
        var loaded = SessionSettings.Load(path);
        Assert.True(loaded.FirstRunDone);
        Assert.Equal(GameSetupKind.Demo, loaded.SetupKind);
        Assert.True(loaded.HasSetup);
    }

    [Fact]
    public void Skipped_mods_are_read_from_the_scan_diagnostics()
    {
        var view = VirtualDataBuilder.BuildPlain(TestEnvironment.NewFolder());
        var skipped = GameSession.SkippedFrom(["Cannot scan Broken.esp: bad record. Partial records were discarded.", "Cannot read Old.esp: header", "Plugin scan folder: x"], view);
        Assert.Equal(["Broken.esp", "Old.esp"], skipped.Select(s => s.Plugin));
        Assert.Equal("Broken", skipped[0].Mod);
    }

    [Fact]
    public void Safety_targets_group_people_by_race_and_sex()
    {
        var session = Shared.Value.Session;
        var targets = GameSession.TargetsFor(session.Npcs.Select(n => n.Record));
        Assert.Equal(session.Npcs.Count(n => n.Record.Race is not null && n.Record.Sex != NpcSex.Varies)
            + 2 * session.Npcs.Count(n => n.Record.Race is not null && n.Record.Sex == NpcSex.Varies), targets.Sum(t => t.Count));
        var huntress = session.Outfits.Single(o => o.EditorId == "DemoRangerHuntressOutfit");
        var women = targets.Where(t => t.Sex == TargetSex.Female && !t.IsChild).ToList();
        Assert.DoesNotContain(session.CheckSafety(huntress, women).Findings, f => f.Rule == SafetyRules.FemaleOnlyModel);
    }
}
